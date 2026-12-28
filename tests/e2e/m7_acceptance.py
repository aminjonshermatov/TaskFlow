#!/usr/bin/env python3
"""M7 acceptance scenario (spec §12, §15, issue #226): runs of tasks (DAG) against the compose stack of this repository
started with `--profile full --scale worker=3 --scale coordinator=2`.

Nothing else may use the stack while the script runs. The live graph of the big run is checked by hand in the UI;
the script checks that the run finishes and that the event stream carries every task of it.
"""

import secrets
import threading
import time
from collections import Counter
from dataclasses import dataclass, field
from typing import Any, Callable

from acceptance import (Api, CheckFailed, SseStream, attempt_leftovers, base_parser, connect, expect, parse_time, run,
                        run_checks, wait_for)

COORDINATORS = 2
WORKERS = 3
RUN_STATE_QUEUE = "run-state"
TASK_TIMEOUT_SECONDS = 60
FAILS_FIRST_ATTEMPT = 'test "$TASKFLOW_ATTEMPT" -gt 1'
TERMINAL_RUN_STATUSES = frozenset({"succeeded", "failed", "canceled"})


@dataclass
class Context:
    api: Api
    args: Any
    notes: list[str] = field(default_factory=list)


def task(key: str, command: str = "true", depends_on: list[str] | None = None, rule: str | None = None,
         timeout_seconds: int = TASK_TIMEOUT_SECONDS) -> dict[str, Any]:
    body: dict[str, Any] = {"key": key, "command": command, "timeoutSeconds": timeout_seconds}
    if depends_on:
        body["dependsOn"] = depends_on
    if rule is not None:
        body["triggerRule"] = rule
    return body


def submit_run(ctx: Context, name: str, tasks: list[dict[str, Any]], key: str | None = None) -> dict[str, Any]:
    headers = {"Idempotency-Key": key} if key is not None else None
    response = ctx.api.request("POST", "/api/runs", {"name": name, "tasks": tasks}, headers=headers)
    expect(response.status == 201, f"POST /api/runs {name}: expected 201, got {response.status}: {response.body}")
    return response.body


def get_run(ctx: Context, run_id: str) -> dict[str, Any]:
    response = ctx.api.request("GET", f"/api/runs/{run_id}")
    expect(response.status == 200, f"GET /api/runs/{run_id}: expected 200, got {response.status}: {response.body}")
    return response.body


def wait_for_run(ctx: Context, run_id: str, predicate: Callable[[dict[str, Any]], bool], description: str,
                 timeout: float | None = None) -> dict[str, Any]:
    return wait_for(f"run {run_id}: {description}", lambda: get_run(ctx, run_id), predicate,
                    timeout if timeout is not None else ctx.args.run_timeout, interval=0.5)


def finished(run_body: dict[str, Any]) -> bool:
    return run_body["status"] in TERMINAL_RUN_STATUSES


def statuses(run_body: dict[str, Any]) -> dict[str, str]:
    return {t["key"]: t["status"] for t in run_body["tasks"]}


def task_jobs(ctx: Context, run_body: dict[str, Any]) -> dict[str, dict[str, Any]]:
    return {t["key"]: ctx.api.get_job(t["jobId"]) for t in run_body["tasks"]}


def parents_of(tasks: list[dict[str, Any]]) -> dict[str, list[str]]:
    return {t["key"]: t.get("dependsOn", []) for t in tasks}


def expect_after_parents(jobs: dict[str, dict[str, Any]], parents: dict[str, list[str]]) -> None:
    for key, keys in parents.items():
        attempts = jobs[key]["attempts"] or []
        if not attempts or attempts[0]["startedAt"] is None:
            continue
        started = parse_time(attempts[0]["startedAt"])
        for parent in keys:
            parent_end = jobs[parent]["finishedAt"]
            expect(parent_end is not None and parse_time(parent_end) <= started,
                   f"task {key} started at {started} before its parent {parent} finished ({parent_end})")


def check_stack(ctx: Context) -> str:
    coordinators = run(["docker", "compose", "--profile", "full", "ps", "-q", "--status", "running", "coordinator"])
    count = len(coordinators.stdout.split())
    expect(count == COORDINATORS, f"expected {COORDINATORS} running coordinators, found {count}")
    workers = wait_for(f"{WORKERS} live workers", ctx.api.workers, lambda w: len(w) == WORKERS, 60, interval=1)
    queues = run(["docker", "compose", "exec", "-T", "rabbitmq", "rabbitmqctl", "-q", "list_queues", "name", "consumers"])
    expect(queues.returncode == 0, f"rabbitmqctl list_queues failed: {queues.stderr.strip()}")
    rows = (line.split() for line in queues.stdout.splitlines())
    consumers = {row[0]: int(row[1]) for row in rows if len(row) == 2 and row[1].isdigit()}
    expect(consumers.get(RUN_STATE_QUEUE) == COORDINATORS,
           f"{RUN_STATE_QUEUE}: expected {COORDINATORS} consumers, got {consumers.get(RUN_STATE_QUEUE)}")
    return f"{count} coordinators, {len(workers)} workers, {RUN_STATE_QUEUE} has {COORDINATORS} consumers"


def spec_example() -> list[dict[str, Any]]:
    return [
        task("fetch", "echo fetch; sleep 1"),
        task("build", "echo build; sleep 1", ["fetch"]),
        task("test", "echo test; sleep 1", ["build"]),
        task("lint", "echo lint; sleep 2", ["fetch"]),
        task("report", "echo report", ["test", "lint"], "all_done"),
    ]


def check_spec_example(ctx: Context) -> str:
    tasks = spec_example()
    key = secrets.token_hex(16)
    name = f"m7-nightly-{key[:8]}"
    created = submit_run(ctx, name, tasks, key)
    again = ctx.api.request("POST", "/api/runs", {"name": name, "tasks": tasks}, headers={"Idempotency-Key": key})
    expect(again.status == 200 and again.body["id"] == created["id"],
           f"same Idempotency-Key and body: expected 200 with run {created['id']}, got {again.status}: {again.body}")
    other = ctx.api.request("POST", "/api/runs", {"name": name, "tasks": tasks[:1]}, headers={"Idempotency-Key": key})
    expect(other.status == 422, f"same Idempotency-Key, other body: expected 422, got {other.status}: {other.body}")

    done = wait_for_run(ctx, created["id"], finished, "finished")
    expect(done["status"] == "succeeded" and done["finishedAt"] is not None,
           f"run {done['id']}: expected succeeded with finishedAt, got {done['status']} / {done['finishedAt']}")
    expect(set(statuses(done).values()) == {"succeeded"}, f"run {done['id']}: task statuses {statuses(done)}")
    jobs = task_jobs(ctx, done)
    for key_, job in jobs.items():
        expect(len(job["attempts"]) == 1, f"task {key_}: {len(job['attempts'])} attempts, expected 1")
        expect(job["runId"] == done["id"] and job["taskKey"] == key_,
               f"task {key_}: runId {job['runId']} / taskKey {job['taskKey']}")
    expect_after_parents(jobs, parents_of(tasks))

    listed = ctx.api.request("GET", "/api/runs?limit=50")
    expect(listed.status == 200, f"GET /api/runs: {listed.status}")
    item = next((r for r in listed.body["items"] if r["id"] == done["id"]), None)
    expect(item is not None and item["taskCount"] == 5 and item["taskStatusCounts"] == {"succeeded": 5},
           f"run {done['id']} in the list: {item}")
    by_run = ctx.api.request("GET", f"/api/jobs?runId={done['id']}")
    expect(by_run.status == 200 and len(by_run.body["items"]) == 5,
           f"GET /api/jobs?runId: {by_run.status}, {len(by_run.body.get('items', [])) if by_run.status == 200 else ''}")
    seconds = (parse_time(done["finishedAt"]) - parse_time(done["createdAt"])).total_seconds()
    return (f"5 tasks succeeded in {seconds:.1f} s, each started after its parents, one attempt each; "
            f"Idempotency-Key -> 200 / 422; listed with counts; GET /api/jobs?runId= returns its 5 jobs")


def check_two_parents_race(ctx: Context) -> str:
    runs = [submit_run(ctx, f"m7-race-{i}", [
        task("a", "sleep 1"),
        task("b", "sleep 1"),
        task("c", "echo child", ["a", "b"]),
    ]) for i in range(ctx.args.races)]
    gaps: list[float] = []
    for created in runs:
        done = wait_for_run(ctx, created["id"], finished, "finished")
        expect(done["status"] == "succeeded", f"run {done['id']}: {done['status']}, tasks {statuses(done)}")
        jobs = task_jobs(ctx, done)
        child = jobs["c"]
        expect(len(child["attempts"]) == 1 and child["reopens"] == 0,
               f"run {done['id']}: child has {len(child['attempts'])} attempts, reopens {child['reopens']}")
        ends = [parse_time(jobs[p]["finishedAt"]) for p in ("a", "b")]
        gaps.append(abs((ends[0] - ends[1]).total_seconds()))
    close = sum(1 for gap in gaps if gap < 0.1)
    expect(close > 0, f"no race: parents never finished within 100 ms of each other (gaps {sorted(gaps)[:5]})")
    return (f"{len(runs)} runs: the child ran exactly once in each; parents finished within 100 ms of each other in "
            f"{close} of them (median gap {sorted(gaps)[len(gaps) // 2] * 1000:.0f} ms) while {COORDINATORS} "
            f"coordinators consume {RUN_STATE_QUEUE}")


def check_failed_test(ctx: Context) -> str:
    tasks = [
        task("fetch", "echo fetch"),
        task("build", "echo build", ["fetch"]),
        task("test", "echo test; exit 1", ["build"]),
        task("lint", "echo lint", ["fetch"]),
        task("deploy", "echo SHOULD-NOT-RUN", ["test", "lint"]),
        task("notify", "echo SHOULD-NOT-RUN", ["deploy"]),
        task("report", "echo report", ["test", "lint"], "all_done"),
    ]
    created = submit_run(ctx, "m7-failed-test", tasks)
    done = wait_for_run(ctx, created["id"], finished, "finished")
    expected = {"fetch": "succeeded", "build": "succeeded", "test": "failed", "lint": "succeeded",
                "deploy": "upstream_failed", "notify": "upstream_failed", "report": "succeeded"}
    expect(done["status"] == "failed", f"run {done['id']}: expected failed, got {done['status']}")
    expect(statuses(done) == expected, f"run {done['id']}: tasks {statuses(done)}, expected {expected}")
    jobs = task_jobs(ctx, done)
    for key in ("deploy", "notify"):
        expect(not jobs[key]["attempts"], f"skipped task {key} has attempts: {jobs[key]['attempts']}")
    expect_after_parents(jobs, parents_of(tasks))
    return "test failed -> report (all_done) succeeded, deploy and its child notify upstream_failed without attempts; run failed"


def check_cancel_run(ctx: Context) -> str:
    created = submit_run(ctx, "m7-cancel", [
        task("long", "echo started; sleep 300", timeout_seconds=600),
        task("side", "echo started; sleep 300", timeout_seconds=600),
        task("after", "echo SHOULD-NOT-RUN", ["long"]),
        task("last", "echo SHOULD-NOT-RUN", ["after", "side"], "all_done"),
    ])
    run_id = created["id"]
    wait_for_run(ctx, run_id, lambda r: statuses(r)["long"] == "running" and statuses(r)["side"] == "running",
                 "long and side running")
    running = {key: ctx.api.get_job(t["jobId"]) for t in get_run(ctx, run_id)["tasks"]
               if (key := t["key"]) in ("long", "side")}
    wait_for("attempts started", lambda: [j["attempts"] for j in
                                          (ctx.api.get_job(job["id"]) for job in running.values())],
             lambda attempts: all(a and a[0]["startedAt"] for a in attempts), 30)
    canceled = ctx.api.request("POST", f"/api/runs/{run_id}/cancel")
    expect(canceled.status == 202, f"cancel of run {run_id}: expected 202, got {canceled.status}: {canceled.body}")
    started = time.monotonic()
    done = wait_for_run(ctx, run_id, finished, "canceled", timeout=60)
    took = time.monotonic() - started
    expect(done["status"] == "canceled", f"run {run_id}: expected canceled, got {done['status']}")
    expect(set(statuses(done).values()) == {"canceled"}, f"run {run_id}: tasks {statuses(done)}")
    again = ctx.api.request("POST", f"/api/runs/{run_id}/cancel")
    expect(again.status == 409, f"cancel of a canceled run: expected 409, got {again.status}")
    jobs = task_jobs(ctx, done)
    for key in ("after", "last"):
        expect(not jobs[key]["attempts"], f"blocked task {key} ran: {jobs[key]['attempts']}")
    for key in ("long", "side"):
        attempt = jobs[key]["attempts"][0]
        expect(attempt["result"] == "canceled", f"task {key}: attempt result {attempt['result']}")
        leftovers = wait_for(f"task {key}: processes gone", lambda a=attempt, k=key: attempt_leftovers(jobs[k]["id"], a),
                             lambda found: not found, 15, interval=1)
        expect(not leftovers, f"task {key}: leftovers {leftovers}")
    return (f"run canceled {took:.1f} s after the request: 2 running tasks stopped (processes gone), "
            f"2 blocked tasks canceled without attempts; second cancel -> 409")


def check_manual_retry(ctx: Context) -> str:
    created = submit_run(ctx, "m7-retry", [
        task("test", FAILS_FIRST_ATTEMPT),
        task("deploy", "echo deploy", ["test"]),
        task("report", "echo report", ["test"], "all_done"),
    ])
    run_id = created["id"]
    failed = wait_for_run(ctx, run_id, finished, "failed")
    expect(failed["status"] == "failed" and statuses(failed)["deploy"] == "upstream_failed",
           f"run {run_id}: {failed['status']}, tasks {statuses(failed)}")
    test_id = next(t["jobId"] for t in failed["tasks"] if t["key"] == "test")
    retried = ctx.api.request("POST", f"/api/jobs/{test_id}/retry", {"attempt": 1, "downstream": "skipped"})
    expect(retried.status == 202, f"retry of test: expected 202, got {retried.status}: {retried.body}")
    done = wait_for_run(ctx, run_id, lambda r: r["status"] == "succeeded", "succeeded after the retry")
    expect(set(statuses(done).values()) == {"succeeded"}, f"run {run_id}: tasks {statuses(done)}")
    jobs = task_jobs(ctx, done)
    expect(len(jobs["test"]["attempts"]) == 2 and jobs["test"]["reopens"] == 1,
           f"test: {len(jobs['test']['attempts'])} attempts, reopens {jobs['test']['reopens']}")
    expect(jobs["deploy"]["reopens"] == 1 and len(jobs["deploy"]["attempts"]) == 1,
           f"deploy: reopens {jobs['deploy']['reopens']}, {len(jobs['deploy']['attempts'])} attempts")
    expect(jobs["report"]["reopens"] == 0 and len(jobs["report"]["attempts"]) == 1,
           f"report: reopens {jobs['report']['reopens']}, {len(jobs['report']['attempts'])} attempts")
    return "failed run: retry of test (attempt 2) -> deploy from upstream_failed ran, report kept, run failed -> succeeded"


def big_run(size: int) -> list[dict[str, Any]]:
    return [task(f"t{i:03d}", "true", [f"t{(i - 1) // 2:03d}"] if i > 0 else None) for i in range(size)]


def read_run_events(stream: SseStream, run_id: str, seen: dict[str, Counter[str]], stop: threading.Event,
                    errors: list[str]) -> None:
    try:
        for event in stream.events(timeout=3600):
            if event.type == "job-updated" and event.data.get("runId") == run_id:
                seen.setdefault(event.data["jobId"], Counter())[event.data["status"]] += 1
            elif event.type == "run-updated" and event.data.get("runId") == run_id \
                    and event.data["status"] in TERMINAL_RUN_STATUSES:
                stop.set()
                return
            if stop.is_set():
                return
        errors.append("the event stream closed before the run finished")
    except Exception as error:
        if not stop.is_set():
            errors.append(repr(error))
    finally:
        stop.set()


def check_big_run(ctx: Context) -> str:
    size = ctx.args.big_run
    seen: dict[str, Counter[str]] = {}
    errors: list[str] = []
    stop = threading.Event()
    with ctx.api.open_sse("/api/events/stream", read_timeout=60) as stream:
        created = submit_run(ctx, f"m7-big-{size}", big_run(size))
        run_id = created["id"]
        reader = threading.Thread(target=read_run_events, args=(stream, run_id, seen, stop, errors), daemon=True)
        reader.start()
        started = time.monotonic()
        done = wait_for_run(ctx, run_id, finished, "finished", timeout=ctx.args.big_run_timeout)
        took = time.monotonic() - started
        stop.wait(30)
        reader.join(5)
    expect(done["status"] == "succeeded", f"run {run_id}: {done['status']}, {Counter(statuses(done).values())}")
    expect(not errors, f"event stream: {errors}")
    succeeded = sum(1 for counts in seen.values() if counts["succeeded"] > 0)
    expect(succeeded == size, f"event stream: {succeeded} of {size} tasks seen succeeded ({len(seen)} tasks seen at all)")
    events = sum(sum(counts.values()) for counts in seen.values())
    ctx.notes.append(f"big run {run_id}: open /runs/{run_id} in the UI to check the live graph by hand")
    return (f"{size} tasks (binary tree, depth {size.bit_length()}) succeeded in {took:.0f} s; the event stream carried "
            f"{events} job-updated events of the run, every task seen succeeded, the stream stayed open")


CHECKS: list[tuple[str, Callable[[Context], str]]] = [
    ("0. stack: 2 coordinators share run-state, 3 workers", check_stack),
    ("1. the run of §15.2 passes: order, one attempt per task, Idempotency-Key, list counts", check_spec_example),
    ("2. two parents finishing at once start the child exactly once", check_two_parents_race),
    ("3. failed test -> report (all_done) runs, the other children upstream_failed", check_failed_test),
    ("4. cancel of a run stops running and blocked tasks", check_cancel_run),
    ("5. manual retry of a failed task brings its skipped child back (v1.39)", check_manual_retry),
    ("6. a run of 500 tasks passes and its events reach the stream", check_big_run),
]


def main() -> int:
    parser = base_parser(__doc__)
    parser.add_argument("--run-timeout", type=float, default=90, help="seconds to wait for a small run to finish")
    parser.add_argument("--races", type=int, default=20, help="runs in the two-parents race")
    parser.add_argument("--big-run", type=int, default=500, help="tasks in the big run")
    parser.add_argument("--big-run-timeout", type=float, default=600, help="seconds to wait for the big run")
    args = parser.parse_args()
    api = connect(args)
    if api is None:
        return 1
    ctx = Context(api, args)
    result = run_checks(CHECKS, ctx)
    for note in ctx.notes:
        print(f"NOTE  {note}")
    return result


if __name__ == "__main__":
    raise SystemExit(main())
