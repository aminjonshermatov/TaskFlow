#!/usr/bin/env python3
"""M5 acceptance scenario (spec §12, issue #168): traces in Tempo, logs in Loki, the on-call dashboard and the alerts,
against the compose stack of this repository started with `--profile full --scale worker=3 --scale coordinator=2`.

Tempo, Loki and Prometheus are queried through the Grafana data source proxy of otel-lgtm. Nothing else may use the
stack while the script runs (no UI tab, no simulate_users.py): the idle check expects no traces at all for a minute.

The alert checks take about ten minutes. They publish a message that is not a MassTransit envelope to `job-state`
and take it back out of `job-state_error`, move `started_at` of a running attempt an hour back (and restore it), and
stop all workers (restored in `finally`).
"""

import base64
import json
import secrets
import sys
import time
import urllib.error
import urllib.parse
import urllib.request
from dataclasses import dataclass
from typing import Any, Callable

from acceptance import (Api, CheckFailed, base_parser, connect, expect, psql_scalar, run, run_checks, wait_for,
                        wait_for_terminal)

WORKERS = 3
WORKER_SERVICE = "worker"
TEMPO = "tempo"
LOKI = "loki"
PROMETHEUS = "prometheus"
DASHBOARD_UID = "taskflow-overview"
INGEST_TIMEOUT = 60.0
IDLE_SECONDS = 60
QUIET_BEFORE_IDLE = 10
ALERT_FIRE_TIMEOUT = 300.0
ALERT_RESOLVE_TIMEOUT = 240.0
ERROR_QUEUE = "job-state_error"
WATCHDOG_TIMEOUT = 60.0

RABBIT_API = r"""
set -eu
auth="Authorization: Basic $(printf %s:%s "$RABBITMQ_DEFAULT_USER" "$RABBITMQ_DEFAULT_PASS" | base64 | tr -d '\n')"
if [ -n "${2-}" ]; then
  wget -qO- --header "$auth" --header "Content-Type: application/json" --post-data "$2" "http://localhost:15672/api/$1"
else
  wget -qO- --header "$auth" "http://localhost:15672/api/$1"
fi
"""


@dataclass
class Span:
    service: str
    name: str
    span_id: str
    parent_id: str | None
    kind: str
    start: int
    links: list[str]
    attributes: dict[str, Any]


@dataclass
class Context:
    api: Api
    gateway: Api
    grafana: str
    args: Any
    echo_job: str = ""
    echo_worker: str = ""
    attempt_trace: str = ""


def grafana_json(ctx: Context, path: str, params: dict[str, Any] | None = None) -> Any:
    url = f"{ctx.grafana}{path}" + (f"?{urllib.parse.urlencode(params)}" if params else "")
    try:
        with urllib.request.urlopen(url, timeout=30) as response:
            return json.load(response)
    except urllib.error.HTTPError as error:
        with error:
            raise CheckFailed(f"GET {url}: {error.code} {error.read()[:300]!r}") from None


def datasource(ctx: Context, uid: str, path: str, params: dict[str, Any] | None = None) -> Any:
    return grafana_json(ctx, f"/api/datasources/proxy/uid/{uid}{path}", params)


def hex_id(value: str) -> str:
    return base64.b64decode(value).hex()


def traces_of_job(ctx: Context, job_id: str) -> list[dict[str, Any]]:
    now = int(time.time())
    query = f'{{ span.taskflow.job.id = "{job_id}" }}'
    found = datasource(ctx, TEMPO, "/api/search", {"q": query, "start": now - 3600, "end": now, "limit": 50})["traces"]
    return sorted(found, key=lambda t: int(t["startTimeUnixNano"]))


def trace_id(found: dict[str, Any]) -> str:
    return found["traceID"].zfill(32)


def spans(ctx: Context, trace: str) -> list[Span]:
    result: list[Span] = []
    for resource_spans in datasource(ctx, TEMPO, f"/api/v2/traces/{trace}").get("trace", {}).get("resourceSpans", []):
        resource = {a["key"]: a["value"].get("stringValue") for a in resource_spans["resource"]["attributes"]}
        for scope_spans in resource_spans["scopeSpans"]:
            for s in scope_spans["spans"]:
                result.append(Span(
                    service=resource.get("service.name") or "",
                    name=s["name"],
                    span_id=hex_id(s["spanId"]),
                    parent_id=hex_id(s["parentSpanId"]) if s.get("parentSpanId") else None,
                    kind=s.get("kind", ""),
                    start=int(s["startTimeUnixNano"]),
                    links=[hex_id(link["traceId"]) for link in s.get("links", [])],
                    attributes={a["key"]: next(iter(a["value"].values())) for a in s.get("attributes", [])},
                ))
    return sorted(result, key=lambda s: s.start)


def roots(trace: list[Span]) -> list[Span]:
    ids = {s.span_id for s in trace}
    return [s for s in trace if s.parent_id is None or s.parent_id not in ids]


def submit(ctx: Context, command: str, timeout_seconds: int = 60, retry: dict[str, Any] | None = None) -> str:
    body: dict[str, Any] = {"command": command, "timeoutSeconds": timeout_seconds}
    if retry is not None:
        body["retry"] = retry
    return ctx.api.submit_job(body)["id"]


def attempt_trace_complete(trace: list[Span]) -> bool:
    finished = [s for s in trace if s.service == "TaskFlow.Worker" and s.name.endswith(":JobFinished send")]
    return bool(finished) and any(s.name.startswith("coordinator-ui-") and s.name.endswith(" receive")
                                  and s.start > finished[0].start for s in trace)


def check_attempt_trace(ctx: Context) -> str:
    job_id = submit(ctx, "echo hi")
    job = wait_for_terminal(ctx.api, job_id, ctx.args.job_timeout)
    expect(job["status"] == "succeeded", f"job {job_id}: expected succeeded, got {job['status']}")
    ctx.echo_job, ctx.echo_worker = job_id, job["attempts"][0]["workerId"]

    found = wait_for(f"job {job_id}: creation and attempt traces in Tempo", lambda: traces_of_job(ctx, job_id),
                     lambda t: len(t) >= 2, INGEST_TIMEOUT, interval=2)
    expect(len(found) == 2, f"job {job_id}: expected 2 traces, got {[(t['traceID'], t.get('rootTraceName')) for t in found]}")
    creation = next((t for t in found if t.get("rootTraceName") == "POST /api/jobs/"), None)
    attempt = next((t for t in found if t.get("rootTraceName") == "dispatch job"), None)
    expect(creation is not None and attempt is not None,
           f"job {job_id}: expected roots POST /api/jobs/ and dispatch job, got {[t.get('rootTraceName') for t in found]}")
    assert creation is not None and attempt is not None
    ctx.attempt_trace = trace_id(attempt)

    trace = wait_for(f"trace {ctx.attempt_trace}: the final JobStatusChanged consumed", lambda: spans(ctx, ctx.attempt_trace),
                     attempt_trace_complete, INGEST_TIMEOUT, interval=2)
    root = roots(trace)
    expect(len(root) == 1 and root[0].name == "dispatch job", f"trace {ctx.attempt_trace}: roots {[r.name for r in root]}")
    names = [(s.service, s.name) for s in trace]
    for expected in [("TaskFlow.Coordinator", "job-state receive"), ("TaskFlow.Coordinator", "run-job send"),
                     ("TaskFlow.Worker", "run-job receive"), ("TaskFlow.Worker", "TaskFlow.Contracts.Jobs:JobStarted send"),
                     ("TaskFlow.Worker", "TaskFlow.Contracts.Jobs:JobFinished send")]:
        expect(expected in names, f"trace {ctx.attempt_trace}: no span {expected[1]} in {expected[0]}")
    saga = [s for s in trace if s.name == "job-state receive" and s.attributes.get("taskflow.job.id") == job_id]
    expect(len(saga) >= 3, f"trace {ctx.attempt_trace}: {len(saga)} saga receive spans, expected JobDue, JobStarted, JobFinished")

    links = root[0].links
    expect(trace_id(creation) in links, f"trace {ctx.attempt_trace}: links {links} do not include the POST trace {trace_id(creation)}")
    for linked in links:
        expect(bool(spans(ctx, linked)), f"trace {ctx.attempt_trace}: linked trace {linked} is not in Tempo")
    ui = sum(1 for s in trace if s.name.startswith("coordinator-ui-") and s.name.endswith(" receive"))
    return (f"job {job_id}: attempt trace {ctx.attempt_trace} ({len(trace)} spans, {len(saga)} saga receives, "
            f"{ui} SSE receives) links to POST trace {trace_id(creation)} and {len(links) - 1} more")


def check_retry_traces(ctx: Context) -> str:
    job_id = submit(ctx, "echo failing; exit 1", retry={"maxAttempts": 2, "retryOn": ["failed"], "backoffSeconds": 1})
    job = wait_for_terminal(ctx.api, job_id, ctx.args.job_timeout)
    expect(job["status"] == "failed" and len(job["attempts"]) == 2, f"job {job_id}: {job['status']}, attempts {job['attempts']}")
    found = wait_for(f"job {job_id}: 3 traces in Tempo", lambda: traces_of_job(ctx, job_id), lambda t: len(t) >= 3,
                     INGEST_TIMEOUT, interval=2)
    root_names = sorted(t.get("rootTraceName") or "" for t in found)
    expect(root_names == ["POST /api/jobs/", "dispatch job", "dispatch job"], f"job {job_id}: trace roots {root_names}")
    return f"job {job_id}: TraceQL finds {len(found)} traces: {', '.join(root_names)}"


def loki_lines(ctx: Context, query: str) -> list[tuple[dict[str, str], str]]:
    now = time.time_ns()
    body = datasource(ctx, LOKI, "/loki/api/v1/query_range",
                      {"query": query, "start": now - 3600 * 10**9, "end": now, "limit": 200})
    return [(stream["stream"], line) for stream in body["data"]["result"] for _, line in stream["values"]]


def check_trace_to_logs(ctx: Context) -> str:
    expect(bool(ctx.attempt_trace), "no attempt trace from check 1")
    settings = grafana_json(ctx, f"/api/datasources/uid/{TEMPO}")["jsonData"].get("tracesToLogsV2") or {}
    template = settings.get("query", "")
    tags = {t["key"]: t.get("value") or t["key"] for t in settings.get("tags", [])}
    expect(settings.get("datasourceUid") == LOKI and "${__trace.traceId}" in template and "${__tags}" in template
           and tags.get("service.name") == "service_name",
           f"Tempo data source: trace to logs is not set up as expected: {settings}")

    def query(service: str) -> str:
        return template.replace("${__tags}", f'service_name="{service}"').replace("${__trace.traceId}", ctx.attempt_trace)

    worker = wait_for(f"worker logs of trace {ctx.attempt_trace} in Loki", lambda: loki_lines(ctx, query("TaskFlow.Worker")),
                      bool, INGEST_TIMEOUT, interval=2)
    for labels, line in worker:
        expect(labels.get("JobId") == ctx.echo_job and labels.get("Attempt") == "1" and labels.get("WorkerId") == ctx.echo_worker,
               f"worker line {line!r}: JobId {labels.get('JobId')}, Attempt {labels.get('Attempt')}, WorkerId {labels.get('WorkerId')}")
    coordinator = loki_lines(ctx, query("TaskFlow.Coordinator"))
    return (f"trace {ctx.attempt_trace}: {len(worker)} worker lines with JobId, Attempt = 1, WorkerId = {ctx.echo_worker}; "
            f"{len(coordinator)} coordinator lines")


def check_server_continues_browser_trace(ctx: Context) -> str:
    trace, parent = secrets.token_hex(16), secrets.token_hex(8)
    response = ctx.gateway.request("POST", "/api/jobs", {"command": "echo traced", "timeoutSeconds": 30},
                                   {"traceparent": f"00-{trace}-{parent}-01"})
    expect(response.status == 201, f"POST /api/jobs through the gateway: {response.status} {response.body}")
    job_id = response.body["id"]
    wait_for_terminal(ctx.api, job_id, ctx.args.job_timeout)

    def server_span() -> Span | None:
        try:
            return next((s for s in spans(ctx, trace) if s.name == "POST /api/jobs/" and s.kind == "SPAN_KIND_SERVER"), None)
        except CheckFailed:
            return None

    span = wait_for(f"trace {trace} in Tempo", server_span, lambda s: s is not None, INGEST_TIMEOUT, interval=2)
    assert span is not None
    expect(span.parent_id == parent, f"trace {trace}: POST /api/jobs/ has parent {span.parent_id}, expected {parent}")
    expect(span.attributes.get("taskflow.job.id") == job_id, f"trace {trace}: POST span is tagged {span.attributes.get('taskflow.job.id')}")
    return (f"job {job_id}: traceparent through the gateway -> server POST /api/jobs/ is a child of span {parent} "
            "(the browser side is the UI e2e run, ADR-40)")


def check_idle_minute(ctx: Context) -> str:
    workers = wait_for(f"{WORKERS} live workers", ctx.api.workers, lambda w: len(w) == WORKERS, 30, interval=1)
    time.sleep(QUIET_BEFORE_IDLE)
    start = int(time.time())
    time.sleep(IDLE_SECONDS)
    end = int(time.time())
    still = ctx.api.workers()
    expect({w["id"] for w in still} == {w["id"] for w in workers}, f"workers changed during the idle minute: {still}")
    time.sleep(20)
    found = datasource(ctx, TEMPO, "/api/search", {"q": "{}", "start": start, "end": end, "limit": 20})["traces"]
    expect(not found, f"{len(found)} traces during the idle minute: "
                      f"{[(t.get('rootServiceName'), t.get('rootTraceName')) for t in found]}")
    return f"{end - start} s without jobs, {WORKERS} workers sending heartbeats: no traces in Tempo"


def dashboard_targets(ctx: Context) -> dict[str, list[dict[str, Any]]]:
    dashboard = grafana_json(ctx, f"/api/dashboards/uid/{DASHBOARD_UID}")["dashboard"]
    panels: dict[str, list[dict[str, Any]]] = {}
    pending = list(dashboard["panels"])
    while pending:
        panel = pending.pop()
        pending += panel.get("panels", [])
        panels[panel["title"]] = panel.get("targets", [])
    return panels


def promql(expr: str) -> str:
    return expr.replace("$env", ".*").replace("$__rate_interval", "2m").replace("$__range", "1h")


def prometheus_range(ctx: Context, expr: str, seconds: int = 900) -> list[dict[str, Any]]:
    now = int(time.time())
    body = datasource(ctx, PROMETHEUS, "/api/v1/query_range", {"query": expr, "start": now - seconds, "end": now, "step": 15})
    return [series for series in body["data"]["result"] if any(v != "NaN" for _, v in series["values"])]


def check_dashboard(ctx: Context) -> str:
    panels = dashboard_targets(ctx)
    summary = []
    for title, wanted in [("Throughput", {"submitted", "dispatched"}), ("Schedule lag", {"p95"}), ("Queue depth", {"run-job ready"})]:
        expect(title in panels, f"dashboard {DASHBOARD_UID}: no panel {title}")
        series: set[str] = set()
        for target in panels[title]:
            for found in prometheus_range(ctx, promql(target["expr"])):
                legend = target.get("legendFormat", "")
                for name, value in found["metric"].items():
                    legend = legend.replace("{{" + name + "}}", value)
                series.add(legend)
        expect(wanted <= series, f"panel {title}: series with data {sorted(series)}, expected {sorted(wanted)}")
        summary.append(f"{title}: {', '.join(sorted(wanted))}")

    p95 = next(t for t in panels["Schedule lag"] if t.get("exemplar"))
    now = int(time.time())
    exemplars = datasource(ctx, PROMETHEUS, "/api/v1/query_exemplars",
                           {"query": promql(p95["expr"]), "start": now - 1800, "end": now})["data"]
    traces = [e["labels"]["trace_id"] for group in exemplars for e in group["exemplars"] if "trace_id" in e["labels"]]
    expect(bool(traces), "schedule lag p95 has no exemplars with a trace_id")
    target = ctx.attempt_trace if ctx.attempt_trace in traces else traces[-1]
    root = roots(spans(ctx, target))
    expect([r.name for r in root] == ["dispatch job"], f"exemplar trace {target}: roots {[r.name for r in root]}")
    return f"{'; '.join(summary)}; {len(traces)} p95 exemplars, trace {target} opens with root dispatch job"


def alert_states(ctx: Context) -> dict[str, str]:
    states: dict[str, str] = {}
    for alert in datasource(ctx, PROMETHEUS, "/api/v1/alerts")["data"]["alerts"]:
        name = alert["labels"]["alertname"]
        if "queue" in alert["labels"]:
            name += f"{{{alert['labels']['queue']}}}"
        if states.get(name) != "firing":
            states[name] = alert["state"]
    return states


def wait_alerts(ctx: Context, names: list[str], started: float, state: str | None, timeout: float) -> dict[str, float]:
    reached: dict[str, float] = {}
    deadline = time.monotonic() + timeout
    while True:
        current = alert_states(ctx)
        for name in names:
            if name not in reached and current.get(name) == state:
                reached[name] = time.monotonic() - started
        if len(reached) == len(names):
            return reached
        if time.monotonic() >= deadline:
            missing = [n for n in names if n not in reached]
            raise CheckFailed(f"after {timeout:.0f} s {missing} are not {state or 'inactive'}; alerts now: {current}")
        time.sleep(5)


def rabbit(path: str, body: dict[str, Any] | None = None) -> Any:
    result = run(["docker", "compose", "exec", "-T", "rabbitmq", "sh", "-c", RABBIT_API, "sh", path,
                  json.dumps(body) if body is not None else ""])
    expect(result.returncode == 0, f"RabbitMQ management API {path}: {result.stderr.strip()}")
    return json.loads(result.stdout) if result.stdout.strip() else None


def error_queue_payloads(ackmode: str, count: int) -> list[str]:
    taken = rabbit(f"queues/%2F/{ERROR_QUEUE}/get", {"count": count, "ackmode": ackmode, "encoding": "auto"})
    return [m["payload"] for m in taken]


def check_alerts_error_queue_and_stuck_job(ctx: Context) -> str:
    names = [f"MessagesInErrorQueues{{{ERROR_QUEUE}}}"]
    active = {n: s for n, s in alert_states(ctx).items() if n.split("{")[0] in {"MessagesInErrorQueues", "JobsStuckRunning"}}
    expect(not active, f"alerts already active before the check: {active}")
    expect(rabbit(f"queues/%2F/{ERROR_QUEUE}")["messages"] == 0, f"{ERROR_QUEUE} is not empty before the check")

    job_id = submit(ctx, "sleep 600", timeout_seconds=900)
    wait_for(f"job {job_id} running", lambda: ctx.api.get_job(job_id),
             lambda j: j["status"] == "running" and (j["attempts"] or [{}])[-1].get("startedAt"), ctx.args.job_timeout)
    payload = f"m5 acceptance {secrets.token_hex(4)}: not a message"
    shifted = published = False
    try:
        started = time.monotonic()
        moved = psql_scalar("WITH u AS (UPDATE job_attempts SET started_at = started_at - interval '1 hour' "
                            "WHERE job_id = :'job' AND attempt = 1 RETURNING 1) SELECT count(*) FROM u", job=job_id)
        expect(moved == "1", f"job {job_id}: moved started_at of {moved} attempts")
        shifted = True
        routed = rabbit("exchanges/%2F/job-state/publish", {
            "properties": {"content_type": "application/vnd.masstransit+json"}, "routing_key": "",
            "payload": payload, "payload_encoding": "string"})
        expect(routed.get("routed") is True, f"publish to job-state was not routed: {routed}")
        published = True
        overdue = wait_for(f"job {job_id}: the watchdog takes the stuck attempt", lambda: ctx.api.get_job(job_id),
                           lambda j: j["status"] == "lost", WATCHDOG_TIMEOUT, interval=1)
        taken_after = time.monotonic() - started
        error = overdue["attempts"][0]["error"] or ""
        expect(error.startswith("attempt overdue"), f"job {job_id}: attempt 1 error is {error!r}, expected an overdue attempt")
        fired = wait_alerts(ctx, names, started, "firing", ALERT_FIRE_TIMEOUT)
        stuck = {n: s for n, s in alert_states(ctx).items() if n.startswith("JobsStuckRunning") and s == "firing"}
        expect(not stuck, f"JobsStuckRunning is firing although the watchdog took the attempt: {stuck}")
    finally:
        cleanup_started = time.monotonic()
        ctx.api.cancel(job_id)
        wait_for_terminal(ctx.api, job_id, ctx.args.job_timeout)
        if shifted:
            psql_scalar("UPDATE job_attempts SET started_at = started_at + interval '1 hour' WHERE job_id = :'job' AND attempt = 1",
                        job=job_id)
        if published:
            waiting = wait_for(f"{ERROR_QUEUE}: the published message", lambda: error_queue_payloads("ack_requeue_true", 10),
                               bool, 30, interval=1)
            expect(waiting == [payload], f"{ERROR_QUEUE} holds {waiting}, expected only {payload!r}; nothing was removed")
            taken = error_queue_payloads("ack_requeue_false", 1)
            expect(taken == [payload], f"{ERROR_QUEUE}: removed {taken}, expected {payload!r}")
    resolved = wait_alerts(ctx, names, cleanup_started, None, ALERT_RESOLVE_TIMEOUT)
    return (f"stuck attempt lost as overdue after {taken_after:.0f} s, JobsStuckRunning silent; "
            + "; ".join(f"{n} firing after {fired[n]:.0f} s, gone {resolved[n]:.0f} s after cleanup" for n in names))


def restore_workers(ctx: Context) -> None:
    up = run(["docker", "compose", "--profile", "full", "up", "-d", "--no-recreate", "--scale", f"{WORKER_SERVICE}={WORKERS}",
              WORKER_SERVICE], timeout=180)
    expect(up.returncode == 0, f"docker compose up worker failed: {up.stderr.strip()}")
    wait_for(f"{WORKERS} live workers", ctx.api.workers, lambda w: len(w) == WORKERS, 60, interval=1)


def check_alerts_no_workers(ctx: Context) -> str:
    names = ["NoLiveWorkers", "JobsWaitingTooLong"]
    active = {n: s for n, s in alert_states(ctx).items() if n in names}
    expect(not active, f"alerts already active before the check: {active}")
    job_id = ""
    try:
        stopped = run(["docker", "compose", "stop", WORKER_SERVICE], timeout=120)
        expect(stopped.returncode == 0, f"docker compose stop worker failed: {stopped.stderr.strip()}")
        started = time.monotonic()
        job_id = submit(ctx, "echo back")
        fired = wait_alerts(ctx, names, started, "firing", ALERT_FIRE_TIMEOUT)
    finally:
        restore_started = time.monotonic()
        restore_workers(ctx)
    job = wait_for_terminal(ctx.api, job_id, ctx.args.job_timeout)
    expect(job["status"] == "succeeded", f"job {job_id}: expected succeeded after workers came back, got {job['status']}")
    resolved = wait_alerts(ctx, names, restore_started, None, ALERT_RESOLVE_TIMEOUT)
    return (f"job {job_id} waited for workers; "
            + "; ".join(f"{n} firing after {fired[n]:.0f} s, gone {resolved[n]:.0f} s after restart" for n in names))


CHECKS: list[tuple[str, Callable[[Context], str]]] = [
    ("1. echo hi: attempt trace from dispatch job through saga and worker to the last JobStatusChanged, link to POST",
     check_attempt_trace),
    ("2. exit 1 with maxAttempts 2: TraceQL by taskflow.job.id finds 3 traces", check_retry_traces),
    ("3. trace -> logs: worker lines in Loki carry JobId, Attempt, WorkerId", check_trace_to_logs),
    ("4. traceparent from the browser: server POST /api/jobs is its child", check_server_continues_browser_trace),
    ("5. a minute without jobs: no traces from the Dispatcher or heartbeats", check_idle_minute),
    ("6. dashboard: throughput, schedule lag p95, queue depth with data; p95 exemplar opens the attempt trace",
     check_dashboard),
    ("7. alerts: message in job-state_error -> firing, then gone; a stuck running job is taken by the watchdog (M6), "
     "JobsStuckRunning stays silent", check_alerts_error_queue_and_stuck_job),
    ("8. alerts: no live workers, job queued too long -> firing, then gone", check_alerts_no_workers),
]


def main() -> int:
    parser = base_parser(__doc__)
    parser.add_argument("--grafana-url", default="http://localhost:3000", help="Grafana of otel-lgtm")
    parser.add_argument("--gateway-url", default="http://localhost:8080", help="the gateway that serves the UI and /api")
    args = parser.parse_args()
    api = connect(args)
    if api is None:
        return 1
    ctx = Context(api, Api(args.gateway_url, args.request_timeout), args.grafana_url.rstrip("/"), args)
    try:
        grafana_json(ctx, "/api/health")
        restore_workers(ctx)
    except (CheckFailed, urllib.error.URLError) as error:
        print(f"FAIL  the stack is not ready: {error}", flush=True)
        return 1
    return run_checks(CHECKS, ctx)


if __name__ == "__main__":
    sys.exit(main())
