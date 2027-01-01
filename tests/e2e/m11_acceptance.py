#!/usr/bin/env python3
"""M11 acceptance scenario (spec §12, ADR-60, issue #335): priorities against the compose stack of this repository
started with `--profile full --scale worker=3 --scale coordinator=2`. The stack must be idle.

Every check fills all slots, puts jobs into the `run-job` queue one by one and frees a single slot, so the waiting jobs
run one after another and the start times of their attempts show the order. A job counts as waiting once its
status is `queued`: RabbitMQ refreshes the length of a quorum queue only every few seconds.

The idle check always runs first, and nothing is submitted when it fails.
The schedule check waits for a cron minute. Priorities in the browser are covered by the UI e2e test `21-priority`.
Jobs still running at the end are canceled, templates are archived and triggers are deleted.
"""

import secrets
import time
from collections.abc import Callable
from dataclasses import dataclass, field
from typing import Any

from acceptance import (Api, base_parser, connect, expect, has_started_attempt, is_terminal, parse_time, run,
                        run_checks, single_attempt, wait_for, wait_for_terminal, worker_container)

COORDINATORS = 2
WORKERS = 3
GATEWAY_URL = "http://localhost:8080"
QUEUE = "run-job"
JOB_TIMEOUT_SECONDS = 300
CRON_WAIT_SECONDS = 90
PUBLISH_SECONDS = 0.3
HOLD = "exec sleep 280"
COUNT = 12
FAIL_FIRST_ATTEMPT = 'sleep 0.5; [ "$TASKFLOW_ATTEMPT" -gt 1 ]'


@dataclass
class Context:
    api: Api
    args: Any
    jobs: list[str] = field(default_factory=list)
    templates: list[str] = field(default_factory=list)
    triggers: list[str] = field(default_factory=list)


def created(ctx: Context, path: str, body: dict[str, Any]) -> dict[str, Any]:
    response = ctx.api.request("POST", path, body)
    expect(response.status == 201, f"POST {path}: expected 201, got {response.status}: {response.body}")
    return response.body


def submit(ctx: Context, command: str = "true", **fields: Any) -> str:
    job = ctx.api.submit_job({"command": command, "timeoutSeconds": JOB_TIMEOUT_SECONDS, "memoryMiB": 64, **fields})
    ctx.jobs.append(job["id"])
    return job["id"]


def task(key: str, **fields: Any) -> dict[str, Any]:
    return {"key": key, "command": "true", "timeoutSeconds": JOB_TIMEOUT_SECONDS, **fields}


def create_template(ctx: Context, priority: str, tasks: list[dict[str, Any]]) -> str:
    template = created(ctx, "/api/templates", {
        "name": f"m11-{secrets.token_hex(4)}", "definition": {"priority": priority, "tasks": tasks}, "params": []})
    ctx.templates.append(template["id"])
    return template["id"]


def create_trigger(ctx: Context, **body: Any) -> str:
    trigger = created(ctx, "/api/triggers", {"name": f"m11-{secrets.token_hex(4)}", "cron": "* * * * *", **body})
    ctx.triggers.append(trigger["id"])
    return trigger["id"]


def task_jobs(ctx: Context, run_id: str) -> dict[str, str]:
    response = ctx.api.request("GET", f"/api/runs/{run_id}")
    expect(response.status == 200, f"GET /api/runs/{run_id}: expected 200, got {response.status}: {response.body}")
    jobs = {t["key"]: t["jobId"] for t in response.body["tasks"]}
    ctx.jobs.extend(job_id for job_id in jobs.values() if job_id not in ctx.jobs)
    return jobs


def queue_depth() -> int:
    listed = run(["docker", "compose", "exec", "-T", "rabbitmq",
                  "rabbitmqctl", "-q", "--no-table-headers", "list_queues", "name", "messages_ready"])
    expect(listed.returncode == 0, f"rabbitmqctl failed: {listed.stderr.strip()}")
    depths = dict(line.split("\t") for line in listed.stdout.splitlines() if "\t" in line)
    expect(QUEUE in depths, f"no queue {QUEUE}: {sorted(depths)}")
    return int(depths[QUEUE])


def enqueue(ctx: Context, jobs: list[dict[str, Any]]) -> list[str]:
    ids = []
    for job in jobs:
        ids.append(submit(ctx, **job))
        wait_until_queued(ctx, ids[-1])
    return ids


def fill_slots(ctx: Context, first: str = HOLD) -> list[str]:
    cancel_all(ctx, unfinished(ctx))
    capacity = sum(worker["slots"] for worker in ctx.api.workers())
    jobs = [submit(ctx, first)] + [submit(ctx, HOLD) for _ in range(capacity - 1)]
    for job_id in jobs:
        wait_until_running(ctx, job_id)
    return jobs


def wait_until_running(ctx: Context, job_id: str) -> None:
    wait_for(f"job {job_id} to run", lambda: ctx.api.get_job(job_id), lambda job: job["status"] == "running",
             ctx.args.job_timeout)


def wait_until_queued(ctx: Context, *job_ids: str) -> None:
    for job_id in job_ids:
        wait_for(f"job {job_id} to be queued", lambda: ctx.api.get_job(job_id),
                 lambda job: job["status"] == "queued", ctx.args.job_timeout, interval=0.05)
    time.sleep(PUBLISH_SECONDS)


def unfinished(ctx: Context) -> list[str]:
    return [job_id for job_id in ctx.jobs if not is_terminal(ctx.api.get_job(job_id))]


def wait_for_idle(ctx: Context) -> list[dict[str, Any]]:
    return wait_for(f"{WORKERS} live workers without jobs", ctx.api.workers,
                    lambda w: len(w) == WORKERS and not any(worker["runningJobIds"] for worker in w), 30, interval=0.5)


def cancel_all(ctx: Context, job_ids: list[str]) -> None:
    for job_id in job_ids:
        ctx.api.cancel(job_id)
    for job_id in job_ids:
        wait_for_terminal(ctx.api, job_id, ctx.args.job_timeout)


def expect_untouched(ctx: Context, job_ids: list[str]) -> None:
    for job_id in job_ids:
        job = ctx.api.get_job(job_id)
        expect(job["status"] == "running" and single_attempt(job)["attempt"] == 1,
               f"job {job_id} was interrupted: {job['status']}, {job['attempts']}")


def expect_priorities(ctx: Context, expected: dict[str, str]) -> None:
    actual = {job_id: ctx.api.get_job(job_id)["priority"] for job_id in expected}
    expect(actual == expected, f"priorities: expected {expected}, got {actual}")


def start_order(ctx: Context, names: dict[str, str], held: str | None) -> list[str]:
    starts = []
    for job_id, name in names.items():
        job = wait_for_terminal(ctx.api, job_id, ctx.args.job_timeout)
        expected = "canceled" if job_id == held else "succeeded"
        expect(job["status"] == expected, f"{name} ({job_id}): expected {expected}, got {job['status']}")
        for attempt in job["attempts"]:
            suffix = "" if attempt["attempt"] == 1 else f"#{attempt['attempt']}"
            starts.append((parse_time(attempt["startedAt"]), name + suffix))
    return [name for _, name in sorted(starts)]


def expect_order(ctx: Context, names: dict[str, str], expected: list[str], held: str | None = None) -> str:
    order = start_order(ctx, names, held)
    expect(order == expected, f"start order: expected {expected}, got {order}")
    return " -> ".join(order)


def check_stack(ctx: Context) -> str:
    listed = run(["docker", "compose", "ps", "-q", "--status", "running", "coordinator"])
    coordinators = len(listed.stdout.split())
    expect(coordinators == COORDINATORS, f"expected {COORDINATORS} coordinators, got {coordinators}")
    live = wait_for_idle(ctx)
    for worker in live:
        worker_container(worker["id"])
    wait_for(f"{QUEUE} to be empty", queue_depth, lambda depth: depth == 0, ctx.args.job_timeout)
    return f"{coordinators} coordinators, {len(live)} workers, slots: {[worker['slots'] for worker in live]}"


def check_order(ctx: Context) -> str:
    busy = fill_slots(ctx)
    ids = enqueue(ctx, [{"priority": "low"}, {}, {"priority": "normal"}, {"priority": "high"}, {"priority": "high"}])
    names = dict(zip(ids, ["low", "normal-1", "normal-2", "high-1", "high-2"], strict=True))
    expect_untouched(ctx, busy)
    cancel_all(ctx, busy[:1])
    order = expect_order(ctx, names, ["high-1", "high-2", "normal-1", "normal-2", "low"])
    expect_untouched(ctx, busy[1:])
    cancel_all(ctx, busy[1:])
    return f"queued as {' -> '.join(names.values())}, started as {order}"


def check_run(ctx: Context) -> str:
    busy = fill_slots(ctx)
    [single] = enqueue(ctx, [{"command": HOLD}])
    started = created(ctx, "/api/runs", {"name": "m11-run", "priority": "high", "tasks": [
        task("own", priority="low"), task("inherits"), task("child", dependsOn=["inherits"])]})
    jobs = task_jobs(ctx, started["id"])
    wait_until_queued(ctx, jobs["own"], jobs["inherits"])
    expect(started["priority"] == "high", f"run priority: {started['priority']}")
    expect_priorities(ctx, {jobs["own"]: "low", jobs["inherits"]: "high", jobs["child"]: "high"})
    expect_untouched(ctx, busy)
    cancel_all(ctx, busy[:1])
    wait_until_running(ctx, single)
    wait_until_queued(ctx, jobs["child"])
    cancel_all(ctx, [single])
    order = expect_order(ctx, {single: "single normal", **{job_id: key for key, job_id in jobs.items()}},
                         ["inherits", "single normal", "child", "own"], held=single)
    expect_untouched(ctx, busy[1:])
    cancel_all(ctx, busy[1:])
    return f"run high, task own low: {order}; the child joined the queue while the single job ran"


def check_template_and_schedule(ctx: Context) -> str:
    template = create_template(ctx, "high", [task("t")])
    busy = fill_slots(ctx)
    [single] = enqueue(ctx, [{}])
    from_template = created(ctx, f"/api/templates/{template}/runs", {"params": {}})
    wait_until_queued(ctx, *task_jobs(ctx, from_template["id"]).values())
    lowered = created(ctx, f"/api/templates/{template}/runs", {"params": {}, "priority": "low"})
    wait_until_queued(ctx, *task_jobs(ctx, lowered["id"]).values())
    triggers = {
        "scheduled job high": create_trigger(ctx, job={"command": "true", "timeoutSeconds": 60, "priority": "high"}),
        "scheduled template low": create_trigger(ctx, template={"templateId": template, "priority": "low"}),
    }
    fires = {name: first_fire(ctx, trigger_id) for name, trigger_id in triggers.items()}
    scheduled_job = fires["scheduled job high"]["jobId"]
    ctx.jobs.append(scheduled_job)
    scheduled_task = task_jobs(ctx, fires["scheduled template low"]["runId"])["t"]
    wait_until_queued(ctx, scheduled_job, scheduled_task)
    names = {
        single: "single normal",
        task_jobs(ctx, from_template["id"])["t"]: "template high",
        task_jobs(ctx, lowered["id"])["t"]: "template low",
        scheduled_job: "scheduled job high",
        scheduled_task: "scheduled template low",
    }
    expect_priorities(ctx, {job_id: name.rsplit(" ", 1)[1] for job_id, name in names.items()})
    expect_untouched(ctx, busy)
    cancel_all(ctx, busy[:1])
    order = expect_order(ctx, names, ["template high", "scheduled job high", "single normal", "template low",
                                      "scheduled template low"])
    expect_untouched(ctx, busy[1:])
    cancel_all(ctx, busy[1:])
    return order


def first_fire(ctx: Context, trigger_id: str) -> dict[str, Any]:
    fires = wait_for(f"trigger {trigger_id} to fire",
                     lambda: ctx.api.request("GET", f"/api/triggers/{trigger_id}/fires?limit=10").body["items"],
                     bool, CRON_WAIT_SECONDS, interval=0.5)
    paused = ctx.api.request("POST", f"/api/triggers/{trigger_id}/pause")
    expect(paused.status in (200, 202, 204), f"pause of {trigger_id}: {paused.status}: {paused.body}")
    expect(len(fires) == 1 and fires[0]["outcome"] == "created", f"fires of {trigger_id}: {fires}")
    return fires[0]


def check_retry(ctx: Context) -> str:
    failed = submit(ctx, FAIL_FIRST_ATTEMPT, priority="high")
    job = wait_for_terminal(ctx.api, failed, ctx.args.job_timeout)
    expect(job["status"] == "failed", f"job {failed}: expected failed, got {job['status']}")

    busy = fill_slots(ctx)
    ids = enqueue(ctx, [
        {"command": FAIL_FIRST_ATTEMPT, "priority": "high",
         "retry": {"maxAttempts": 2, "retryOn": ["failed"], "backoffSeconds": 1}},
        {"command": HOLD}, {}, {}])
    cancel_all(ctx, busy[:1])
    wait_until_running(ctx, ids[1])
    wait_until_queued(ctx, ids[0])
    cancel_all(ctx, [ids[1]])
    automatic = expect_order(ctx, dict(zip(ids, ["high", "normal-1", "normal-2", "normal-3"], strict=True)),
                             ["high", "normal-1", "high#2", "normal-2", "normal-3"], held=ids[1])

    refill = submit(ctx, HOLD)
    wait_until_running(ctx, refill)
    waiting = enqueue(ctx, [{}, {}])
    retried = ctx.api.request("POST", f"/api/jobs/{failed}/retry", {"attempt": 1, "downstream": "skipped"})
    expect(retried.status == 202, f"retry of {failed}: expected 202, got {retried.status}: {retried.body}")
    wait_until_queued(ctx, failed)
    cancel_all(ctx, [refill])
    manual = expect_order(ctx, {failed: "high", waiting[0]: "normal-1", waiting[1]: "normal-2"},
                          ["high", "high#2", "normal-1", "normal-2"])
    expect_untouched(ctx, busy[1:])
    cancel_all(ctx, busy[1:])
    return f"automatic: {automatic}; manual: {manual}"


def check_no_preemption(ctx: Context) -> str:
    busy = fill_slots(ctx, first=f"for i in $(seq {COUNT}); do echo $i; sleep 0.5; done")
    [high] = enqueue(ctx, [{"priority": "high"}])
    time.sleep(1)
    expect(not has_started_attempt(ctx.api.get_job(high)), f"job {high} started while every slot was busy")
    expect_untouched(ctx, busy)

    counting = wait_for_terminal(ctx.api, busy[0], ctx.args.job_timeout)
    started = wait_for_terminal(ctx.api, high, ctx.args.job_timeout)
    expect(counting["status"] == "succeeded", f"job {busy[0]}: {counting['status']}")
    output = wait_for(f"the output of {busy[0]}", lambda: [line["text"] for line in ctx.api.log_history(busy[0])[0]],
                      lambda lines: len(lines) >= COUNT, ctx.args.job_timeout)
    expect(output == [str(i) for i in range(1, COUNT + 1)], f"output of {busy[0]}: {output}")
    gap = parse_time(single_attempt(started)["startedAt"]) - parse_time(single_attempt(counting)["finishedAt"])
    expect(gap.total_seconds() >= 0, f"job {high} started {-gap.total_seconds():.2f} s before a slot was free")
    expect_untouched(ctx, busy[1:])
    cancel_all(ctx, busy[1:])
    return (f"{len(busy)} running jobs went on; the high job started {gap.total_seconds():.2f} s "
            "after one of them had finished by itself")


CHECKS: list[tuple[str, Callable[[Context], str]]] = [
    ("0. stack: 2 coordinators, 3 idle workers", check_stack),
    ("1. a high job created last starts first, a low one starts last", check_order),
    ("2. tasks take the priority of the run, their own is stronger", check_run),
    ("3. jobs from a template and from a schedule start with the given priority", check_template_and_schedule),
    ("4. a retry of a high job, automatic or manual, overtakes waiting normal jobs", check_retry),
    ("5. running attempts are not interrupted", check_no_preemption),
]


def clean_up(ctx: Context) -> list[str]:
    requests = [
        *(("DELETE", f"/api/triggers/{trigger_id}") for trigger_id in ctx.triggers),
        *(("DELETE", f"/api/templates/{template_id}") for template_id in ctx.templates),
        *(("POST", f"/api/jobs/{job_id}/cancel") for job_id in ctx.jobs),
    ]
    problems = []
    for method, path in requests:
        try:
            response = ctx.api.request(method, path)
        except OSError as error:
            problems.append(f"{method} {path}: {error!r}")
            continue
        already_finished = method == "POST" and response.status == 409
        if response.status not in (200, 202, 204) and not already_finished:
            problems.append(f"{method} {path}: {response.status}: {response.body}")
    return problems


def main() -> int:
    parser = base_parser(__doc__)
    parser.set_defaults(base_url=GATEWAY_URL)
    parser.add_argument("--only", help="comma-separated numbers of the checks to run after the idle check, e.g. 1,4")
    args = parser.parse_args()
    api = connect(args)
    if api is None:
        return 1
    ctx = Context(api, args)
    if run_checks(CHECKS[:1], ctx) != 0:
        return 1
    selected = CHECKS[1:] if args.only is None else [
        check for check in CHECKS[1:] if check[0].split(".", 1)[0] in args.only.split(",")]
    try:
        result = run_checks(selected, ctx)
    finally:
        problems = clean_up(ctx)
        for problem in problems:
            print(f"NOT CLEANED UP  {problem}", flush=True)
    return 1 if problems else result


if __name__ == "__main__":
    raise SystemExit(main())
