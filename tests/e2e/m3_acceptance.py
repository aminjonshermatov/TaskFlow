#!/usr/bin/env python3
"""M3 acceptance scenario (spec §12, issue #81): cancel, job logs (live, history, archive), the event stream
and the worker list, against the compose stack of this repository started with `--scale worker=3`.

Checks that restart the coordinator or kill a worker run last and bring the stack back in `finally`.
"""

import argparse
import sys
import time
from dataclasses import dataclass
from datetime import datetime, timedelta, timezone
from typing import Any, Callable

from acceptance import (Api, CheckFailed, attempt_leftovers, base_parser, connect, expect, is_terminal,
                        parse_time, published_coordinator_url, run, run_checks, wait_for, wait_for_terminal,
                        worker_container)

WORKERS = 3
WORKER_SERVICE = "worker"
COORDINATOR_SERVICE = "coordinator"

CANCEL_LIMIT = 2.0
KILL_GRACE = 10.0
KILL_GRACE_UPPER = 16.0
LIVE_LINE_LIMIT = 1.0
WORKER_GONE_LIMIT = 20.0
STREAM_TIMEOUT = 60.0


@dataclass
class Context:
    api: Api
    args: argparse.Namespace


def submit(ctx: Context, command: str, timeout_seconds: int = 120, start_in: float | None = None,
           retry: dict[str, Any] | None = None) -> str:
    body: dict[str, Any] = {"command": command, "timeoutSeconds": timeout_seconds}
    if start_in is not None:
        body["startAt"] = (datetime.now(timezone.utc) + timedelta(seconds=start_in)).isoformat()
    if retry is not None:
        body["retry"] = retry
    return ctx.api.submit_job(body)["id"]


def current_attempt(job: dict[str, Any]) -> dict[str, Any] | None:
    attempts = [a for a in job.get("attempts") or [] if a["attempt"] == job["currentAttempt"]]
    return attempts[0] if attempts else None


def wait_running(ctx: Context, job_id: str) -> dict[str, Any]:
    job = wait_for(
        f"job {job_id} to start running",
        lambda: ctx.api.get_job(job_id),
        lambda j: is_terminal(j) or (j["status"] == "running" and (current_attempt(j) or {}).get("startedAt")),
        ctx.args.job_timeout,
    )
    expect(not is_terminal(job), f"job {job_id}: finished ({job['status']}) before it could be canceled")
    return job


def cancel_accepted(ctx: Context, job_id: str) -> float:
    response = ctx.api.cancel(job_id)
    expect(response.status == 202, f"POST cancel {job_id}: expected 202, got {response.status}: {response.body}")
    return time.monotonic()


def complete_history(ctx: Context, job_id: str, expected_lines: int, limit: int = 1000) -> tuple[list[dict[str, Any]], int]:
    return wait_for(
        f"job {job_id}: {expected_lines} lines in the archive",
        lambda: ctx.api.log_history(job_id, limit),
        lambda result: len(result[0]) >= expected_lines,
        timeout=20,
        interval=0.25,
    )


def keys(lines: list[dict[str, Any]]) -> list[tuple[int, int]]:
    return [(line["attempt"], line["seq"]) for line in lines]


def gaps(seen: set[int], expected: int) -> list[int]:
    return [seq for seq in range(expected) if seq not in seen]


def check_cancel_running(ctx: Context) -> str:
    job_id = submit(ctx, "sleep 60")
    attempt = current_attempt(wait_running(ctx, job_id))
    assert attempt is not None
    accepted = cancel_accepted(ctx, job_id)

    empty_after: float | None = None
    canceled_after: float | None = None
    leftovers: list[str] = []
    job: dict[str, Any] = {}
    while time.monotonic() - accepted < 10 and (empty_after is None or canceled_after is None):
        if empty_after is None:
            leftovers = attempt_leftovers(job_id, attempt)
            if not leftovers:
                empty_after = time.monotonic() - accepted
        if canceled_after is None:
            job = ctx.api.get_job(job_id)
            if job["status"] == "canceled":
                canceled_after = time.monotonic() - accepted
        time.sleep(0.05)

    expect(empty_after is not None, f"job {job_id}: attempt still has processes or a cgroup 10 s after 202: {leftovers}")
    expect(canceled_after is not None, f"job {job_id}: not canceled 10 s after 202, status {job.get('status')}")
    assert empty_after is not None and canceled_after is not None
    expect(empty_after <= CANCEL_LIMIT, f"job {job_id}: cgroup empty {empty_after:.2f} s after 202, expected <= {CANCEL_LIMIT} s")
    expect(canceled_after <= CANCEL_LIMIT, f"job {job_id}: canceled {canceled_after:.2f} s after 202, expected <= {CANCEL_LIMIT} s")
    result = (current_attempt(job) or {}).get("result")
    expect(result == "canceled", f"job {job_id}: attempt result {result}, expected canceled")
    return f"job {job_id}: cgroup empty after {empty_after:.2f} s, status canceled after {canceled_after:.2f} s"


def check_cancel_scheduled_and_finished(ctx: Context) -> str:
    job_id = submit(ctx, "echo never", start_in=60)
    cancel_accepted(ctx, job_id)
    job = wait_for_terminal(ctx.api, job_id, ctx.args.job_timeout)
    expect(job["status"] == "canceled", f"job {job_id}: expected canceled, got {job['status']}")
    expect(job.get("attempts") == [], f"job {job_id}: expected no attempts, got {job.get('attempts')}")
    again = ctx.api.cancel(job_id)
    expect(again.status == 409, f"cancel of canceled job {job_id}: expected 409, got {again.status}: {again.body}")
    return f"job {job_id}: canceled without attempts; second cancel -> 409"


def check_cancel_stops_retries(ctx: Context) -> str:
    job_id = submit(ctx, "sleep 5; exit 1", retry={"maxAttempts": 3, "retryOn": ["failed"], "backoffSeconds": 1})
    wait_running(ctx, job_id)
    cancel_accepted(ctx, job_id)
    job = wait_for_terminal(ctx.api, job_id, ctx.args.job_timeout)
    expect(job["status"] == "canceled", f"job {job_id}: expected canceled, got {job['status']}: {job.get('attempts')}")
    time.sleep(7)
    job = ctx.api.get_job(job_id)
    attempts = job.get("attempts") or []
    expect(len(attempts) == 1, f"job {job_id}: expected one attempt, got {attempts}")
    expect(attempts[0]["result"] == "canceled", f"job {job_id}: attempt result {attempts[0]['result']}, expected canceled")
    return f"job {job_id}: canceled in attempt 1, no attempt 2 after the 5 s the command would have run + backoff"


def check_cancel_ignoring_sigterm(ctx: Context) -> str:
    job_id = submit(ctx, "trap '' TERM; sleep 60")
    attempt = current_attempt(wait_running(ctx, job_id))
    assert attempt is not None
    accepted = cancel_accepted(ctx, job_id)
    job = wait_for_terminal(ctx.api, job_id, KILL_GRACE_UPPER + 10)
    took = time.monotonic() - accepted
    expect(job["status"] == "canceled", f"job {job_id}: expected canceled, got {job['status']}")
    expect(KILL_GRACE - 1 <= took <= KILL_GRACE_UPPER,
           f"job {job_id}: canceled {took:.1f} s after 202, expected kill grace {KILL_GRACE:.0f} s .. {KILL_GRACE_UPPER:.0f} s "
           "(much faster means SIGTERM was not ignored)")
    leftovers = attempt_leftovers(job_id, attempt)
    expect(not leftovers, f"job {job_id}: leftovers after cgroup.kill: {leftovers}")
    return f"job {job_id}: canceled {took:.1f} s after 202 (kill grace {KILL_GRACE:.0f} s + cgroup.kill), cgroup empty"


def check_live_logs(ctx: Context) -> str:
    job_id = submit(ctx, "echo a; sleep 2; echo b", start_in=3)
    received: dict[str, datetime] = {}
    end: dict[str, Any] | None = None
    try:
        with ctx.api.open_sse(f"/api/jobs/{job_id}/logs/stream") as stream:
            for event in stream.events(STREAM_TIMEOUT):
                if event.type == "log":
                    for line in event.data["lines"]:
                        received.setdefault(line["text"], event.received_at)
                elif event.type == "end":
                    end = event.data
    except CheckFailed as error:
        error.add_note(f"job {job_id}: received lines {sorted(received)}, end event {end}")
        raise

    expect(end is not None, f"job {job_id}: stream closed without an end event")
    assert end is not None
    expect(end == {"status": "succeeded", "reason": "completed"}, f"job {job_id}: end event {end}")
    expect(set(received) == {"a", "b"}, f"job {job_id}: expected lines a and b, got {sorted(received)}")
    started_at = parse_time(ctx.api.get_job(job_id)["attempts"][0]["startedAt"])
    delay = (received["a"] - started_at).total_seconds()
    expect(delay < LIVE_LINE_LIMIT, f"job {job_id}: line a arrived {delay:.2f} s after startedAt, expected < {LIVE_LINE_LIMIT} s")
    gap = (received["b"] - received["a"]).total_seconds()
    expect(gap >= 1.5, f"job {job_id}: b arrived {gap:.2f} s after a — lines were not streamed live")
    return f"job {job_id}: a {delay:.2f} s after startedAt, b {gap:.2f} s after a, then end(succeeded, completed) and close"


def finished_stream(ctx: Context, job_id: str) -> tuple[list[dict[str, Any]], float]:
    started = time.monotonic()
    events: list[dict[str, Any]] = []
    try:
        with ctx.api.open_sse(f"/api/jobs/{job_id}/logs/stream") as stream:
            for event in stream.events(STREAM_TIMEOUT):
                events.append({"type": event.type, "data": event.data})
    except CheckFailed as error:
        error.add_note(f"job {job_id}: events received {events}")
        raise
    return events, time.monotonic() - started


def check_history_of_finished_jobs(ctx: Context) -> str:
    plain = submit(ctx, "echo one; echo two >&2; echo three")
    retried = submit(ctx, 'echo "try $TASKFLOW_ATTEMPT"; exit 1',
                     retry={"maxAttempts": 2, "retryOn": ["failed"], "backoffSeconds": 1})
    expect(wait_for_terminal(ctx.api, plain, ctx.args.job_timeout)["status"] == "succeeded", f"job {plain} did not succeed")
    expect(wait_for_terminal(ctx.api, retried, ctx.args.job_timeout)["status"] == "failed", f"job {retried} did not fail")

    lines, _ = complete_history(ctx, plain, 3)
    by_stream = {name: [l["text"] for l in lines if l["stream"] == name] for name in ("stdout", "stderr")}
    expect(by_stream == {"stdout": ["one", "three"], "stderr": ["two"]} and keys(lines) == [(1, 0), (1, 1), (1, 2)],
           f"job {plain}: history {lines}")
    events, took = finished_stream(ctx, plain)
    expect(events == [{"type": "end", "data": {"status": "succeeded", "reason": "completed"}}],
           f"job {plain}: stream of a finished, archived job: {events}")

    retried_lines, _ = complete_history(ctx, retried, 2)
    expect([(l["attempt"], l["text"]) for l in retried_lines] == [(1, "try 1"), (2, "try 2")],
           f"job {retried}: history {retried_lines}")
    retried_events, _ = finished_stream(ctx, retried)
    expect([e["type"] for e in retried_events] == ["end"], f"job {retried}: stream {retried_events}")
    return (f"job {plain}: 3 lines in order (stdout/stderr), stream -> end only in {took * 1000:.0f} ms; "
            f"job {retried}: lines of attempts 1 and 2")


def check_event_stream(ctx: Context) -> str:
    expected = {"scheduled", "queued", "running", "succeeded"}
    statuses: list[str] = []
    job_id = "(not submitted)"
    try:
        with ctx.api.open_sse("/api/events/stream") as stream:
            job_id = submit(ctx, "echo a; sleep 2; echo b")
            for event in stream.events(STREAM_TIMEOUT):
                if event.type == "job-updated" and event.data["jobId"] == job_id:
                    statuses.append(event.data["status"])
                    if set(statuses) >= expected:
                        break
    except CheckFailed as error:
        error.add_note(f"job {job_id}: job-updated received {statuses}, missing {sorted(expected - set(statuses))}")
        raise
    expect(statuses.count("succeeded") == 1, f"job {job_id}: statuses {statuses}")
    return f"job {job_id}: job-updated {' -> '.join(statuses)}"


def check_history_pages(ctx: Context) -> str:
    total = 500
    job_id = submit(ctx, f"for i in $(seq 1 {total}); do echo line $i; done")
    expect(wait_for_terminal(ctx.api, job_id, ctx.args.job_timeout)["status"] == "succeeded", f"job {job_id} did not succeed")
    lines, pages = complete_history(ctx, job_id, total, limit=50)
    expect(keys(lines) == [(1, seq) for seq in range(total)], f"job {job_id}: seq not 0..{total - 1} exactly once: "
           f"gaps {gaps({l['seq'] for l in lines}, total)[:10]}, {len(lines)} lines")
    expect([l["text"] for l in lines] == [f"line {i}" for i in range(1, total + 1)], f"job {job_id}: texts out of order")
    expect(pages == total // 50, f"job {job_id}: {pages} pages of 50, expected {total // 50}")
    return f"job {job_id}: {total} lines in {pages} pages of 50, oldest first, no gaps or repeats"


def check_history_and_stream_seam(ctx: Context) -> str:
    total = 300
    job_id = submit(ctx, f"for i in $(seq 1 {total}); do echo line $i; sleep 0.02; done")
    wait_for(f"job {job_id}: first lines archived", lambda: len(ctx.api.log_history(job_id)[0]), lambda n: n >= 50, 30, 0.1)
    history: list[dict[str, Any]] = []
    streamed: list[tuple[int, int]] = []
    try:
        with ctx.api.open_sse(f"/api/jobs/{job_id}/logs/stream") as stream:
            history, _ = ctx.api.log_history(job_id)
            for event in stream.events(STREAM_TIMEOUT):
                if event.type == "log":
                    first = event.data["firstSeq"]
                    streamed += [(event.data["attempt"], first + i) for i in range(len(event.data["lines"]))]
    except CheckFailed as error:
        last = streamed[-1] if streamed else None
        error.add_note(f"job {job_id}: history {len(history)} lines, streamed {len(streamed)} lines, last streamed {last}")
        raise
    from_history = set(keys(history))
    union = from_history | set(streamed)
    expect(bool(history) and bool(streamed), f"job {job_id}: history {len(history)}, streamed {len(streamed)} — no seam to check")
    missing = gaps({seq for _, seq in union}, total)
    expect(not missing, f"job {job_id}: lines missing in history + stream: {missing[:20]}")
    repeated = len(from_history & set(streamed))
    return (f"job {job_id}: history {len(history)} lines + stream {len(streamed)} lines = 0..{total - 1} without gaps "
            f"({repeated} repeated at the seam)")


def reconnect_coordinator(ctx: Context) -> None:
    """After a restart compose may publish the coordinator on another port of its 8080-8084 range."""
    base_url = ctx.args.base_url or wait_for("the coordinator port after restart", published_coordinator_url, bool,
                                             ctx.args.ready_timeout, interval=0.5)
    ctx.api = Api(base_url, ctx.args.request_timeout)
    wait_for("coordinator readiness after restart", ctx.api.is_ready, bool, ctx.args.ready_timeout, interval=0.5)


def check_archive_survives_coordinator_restart(ctx: Context) -> str:
    total = 400
    job_id = submit(ctx, f"for i in $(seq 1 {total}); do echo line $i; sleep 0.02; done")
    wait_running(ctx, job_id)
    time.sleep(2)
    status = ctx.api.get_job(job_id)["status"]
    archived = len(ctx.api.log_history(job_id)[0])
    expect(status == "running" and 0 < archived < total,
           f"job {job_id}: the restart would not land mid-output — status {status}, {archived} of {total} lines archived")
    try:
        restarted = run(["docker", "compose", "--profile", "full", "restart", COORDINATOR_SERVICE], timeout=120)
        expect(restarted.returncode == 0, f"docker compose restart failed: {restarted.stderr.strip()}")
    finally:
        reconnect_coordinator(ctx)
    job = wait_for_terminal(ctx.api, job_id, ctx.args.job_timeout)
    expect(job["status"] == "succeeded", f"job {job_id}: expected succeeded, got {job['status']}")
    lines, _ = complete_history(ctx, job_id, total)
    expect(keys(lines) == [(1, seq) for seq in range(total)],
           f"job {job_id}: after a restart expected seq 0..{total - 1} once, got {len(lines)} lines, "
           f"gaps {gaps({l['seq'] for l in lines}, total)[:10]}")
    return (f"job {job_id}: coordinator restarted while running with {archived} of {total} lines archived; "
            f"archive has {total} lines exactly once")


def restore_workers(ctx: Context) -> None:
    up = run(["docker", "compose", "--profile", "full", "up", "-d", "--no-recreate", "--scale", f"{WORKER_SERVICE}={WORKERS}",
              WORKER_SERVICE], timeout=180)
    expect(up.returncode == 0, f"docker compose up worker failed: {up.stderr.strip()}")
    wait_for(f"{WORKERS} live workers", ctx.api.workers, lambda w: len(w) == WORKERS, 60, interval=1)


def check_workers(ctx: Context) -> str:
    workers = wait_for(f"{WORKERS} live workers", ctx.api.workers, lambda w: len(w) == WORKERS, 30, interval=1)
    victim = workers[0]["id"]
    container = worker_container(victim)
    try:
        killed = run(["docker", "kill", container])
        expect(killed.returncode == 0, f"docker kill {container} failed: {killed.stderr.strip()}")
        started = time.monotonic()
        remaining = wait_for(f"{victim} to leave /api/workers", ctx.api.workers,
                             lambda w: victim not in {x["id"] for x in w}, WORKER_GONE_LIMIT + 10, interval=0.5)
        took = time.monotonic() - started
    finally:
        restore_workers(ctx)
    expect(took <= WORKER_GONE_LIMIT, f"{victim} left the list {took:.1f} s after docker kill, expected <= {WORKER_GONE_LIMIT:.0f} s")
    expect(len(remaining) == WORKERS - 1, f"after killing {victim}: {[w['id'] for w in remaining]}")
    return f"{WORKERS} workers; {victim} gone {took:.1f} s after docker kill, {WORKERS - 1} left; restored to {WORKERS}"


CHECKS: list[tuple[str, Callable[[Context], str]]] = [
    ("1. cancel running sleep 60 -> cgroup empty and canceled within 2 s of 202", check_cancel_running),
    ("2. cancel scheduled job -> canceled without attempts; cancel again -> 409", check_cancel_scheduled_and_finished),
    ("3. cancel during attempt 1 of a retried job -> canceled, no attempt 2", check_cancel_stops_retries),
    ("4. cancel a command ignoring SIGTERM -> canceled after kill grace + cgroup.kill", check_cancel_ignoring_sigterm),
    ("5. live logs: a < 1 s after startedAt, b live, stream ends by itself", check_live_logs),
    ("6. finished jobs: history has every line (both attempts), stream -> end only", check_history_of_finished_jobs),
    ("7. /api/events/stream: every status change of a job", check_event_stream),
    ("8. history pages: 500 lines in pages of 50, no gaps or repeats", check_history_pages),
    ("9. history + stream mid-job: no gap at the seam", check_history_and_stream_seam),
    ("10. coordinator restart mid-output: archive without gaps or duplicates", check_archive_survives_coordinator_restart),
    ("11. /api/workers: 3 workers, docker kill one -> 2 within 20 s", check_workers),
]


def main() -> int:
    args = base_parser(__doc__).parse_args()
    api = connect(args)
    if api is None:
        return 1
    ctx = Context(api, args)
    try:
        restore_workers(ctx)
    except CheckFailed as error:
        print(f"FAIL  workers are not ready: {error}", flush=True)
        return 1
    return run_checks(CHECKS, ctx)


if __name__ == "__main__":
    sys.exit(main())
