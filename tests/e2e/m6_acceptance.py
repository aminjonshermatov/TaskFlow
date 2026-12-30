#!/usr/bin/env python3
"""M6 acceptance scenario (spec §12, issue #208): attempt reliability against the compose stack of this repository
started with `--profile full --scale worker=3 --scale coordinator=2`.

Nothing else may use the stack while the script runs. The checks pause a worker container, move `started_at` of a
running attempt an hour back, stop and restart the workers (restored in `finally`) and run simulate_users.py.
"""

import re
import sys
import time
from dataclasses import dataclass
from datetime import datetime, timezone
from typing import Any, Callable

from acceptance import (REPO_ROOT, Api, CheckFailed, attempt_leftovers, base_parser, connect, expect, psql_scalar, run,
                        run_checks, wait_for, wait_for_terminal, worker_container)

WORKERS = 3
WORKER_SERVICE = "worker"
FROZEN_LOST_LIMIT = 60.0
OVERDUE_LOST_LIMIT = 45.0
UNPAUSE_SETTLE = 15.0
CANCELED_BEFORE_START = "Canceled before start."


@dataclass
class Context:
    api: Api
    args: Any


def submit(ctx: Context, command: str, timeout_seconds: int = 60, retry: dict[str, Any] | None = None) -> str:
    body: dict[str, Any] = {"command": command, "timeoutSeconds": timeout_seconds}
    if retry is not None:
        body["retry"] = retry
    return ctx.api.submit_job(body)["id"]


def running_attempt(ctx: Context, job_id: str, attempt: int) -> dict[str, Any]:
    job = wait_for(f"job {job_id}: attempt {attempt} running", lambda: ctx.api.get_job(job_id),
                   lambda j: j["status"] == "running" and len(j["attempts"]) >= attempt
                   and j["attempts"][attempt - 1]["startedAt"] is not None, ctx.args.job_timeout)
    return job["attempts"][attempt - 1]


def cancel_quietly(ctx: Context, job_id: str) -> None:
    ctx.api.cancel(job_id)
    wait_for_terminal(ctx.api, job_id, ctx.args.job_timeout)


def restore_workers(ctx: Context) -> None:
    up = run(["docker", "compose", "--profile", "full", "up", "-d", "--no-recreate", "--scale", f"{WORKER_SERVICE}={WORKERS}",
              WORKER_SERVICE], timeout=180)
    expect(up.returncode == 0, f"docker compose up worker failed: {up.stderr.strip()}")
    wait_for(f"{WORKERS} live workers", ctx.api.workers, lambda w: len(w) == WORKERS, 60, interval=1)


def lost_attempts_since(started_at: datetime) -> list[str]:
    rows = psql_scalar(
        "SELECT a.job_id || ' ' || a.attempt || ' ' || coalesce(a.error, '') FROM job_attempts a JOIN jobs j "
        "ON j.correlation_id = a.job_id WHERE j.created_at >= :'since' AND a.result = 5 ORDER BY 1",
        since=started_at.isoformat())
    return [row for row in rows.splitlines() if row]


def check_no_false_lost_under_load(ctx: Context) -> str:
    started_at = datetime.now(timezone.utc)
    load = run([sys.executable, str(REPO_ROOT / "tests" / "e2e" / "simulate_users.py"),
                "--users", str(ctx.args.load_users), "--duration", str(ctx.args.load_seconds)],
               timeout=ctx.args.load_seconds + 120)
    expect(load.returncode == 0, f"simulate_users.py failed ({load.returncode}): {load.stderr.strip()[-500:]}")
    pending = psql_scalar("SELECT count(*) FROM jobs WHERE created_at >= :'since' AND current_state IN "
                          "('scheduled', 'queued', 'running', 'retrying')", since=started_at.isoformat())
    if pending != "0":
        wait_for("jobs of the load to settle", lambda: psql_scalar(
            "SELECT count(*) FROM jobs WHERE created_at >= :'since' AND current_state IN ('queued', 'running', 'retrying') "
            "AND (start_at IS NULL OR start_at <= now())", since=started_at.isoformat()),
            lambda n: n == "0", 180, interval=2)
    total = psql_scalar("SELECT count(*) FROM job_attempts a JOIN jobs j ON j.correlation_id = a.job_id "
                        "WHERE j.created_at >= :'since'", since=started_at.isoformat())
    lost = lost_attempts_since(started_at)
    expect(not lost, f"{len(lost)} lost attempts under load: {lost[:10]}")
    summary = load.stdout.strip().splitlines()[-1] if load.stdout.strip() else ""
    return f"{total} attempts in {ctx.args.load_seconds:.0f} s, none lost; {summary}"


def check_frozen_worker(ctx: Context) -> str:
    job_id = submit(ctx, "echo started; sleep 600", timeout_seconds=900,
                    retry={"maxAttempts": 2, "retryOn": ["lost"], "backoffSeconds": 0})
    first = running_attempt(ctx, job_id, 1)
    container = worker_container(first["workerId"])
    paused = run(["docker", "pause", container])
    expect(paused.returncode == 0, f"docker pause failed: {paused.stderr.strip()}")
    frozen_at = time.monotonic()
    unpaused = False
    try:
        job = wait_for(f"job {job_id}: attempt 1 lost and attempt 2 running",
                       lambda: ctx.api.get_job(job_id),
                       lambda j: len(j["attempts"]) >= 2 and j["attempts"][1]["startedAt"] is not None,
                       FROZEN_LOST_LIMIT + 30, interval=1)
        lost_after = time.monotonic() - frozen_at
        old, retry = job["attempts"][0], job["attempts"][1]
        expect(old["result"] == "lost", f"job {job_id}: attempt 1 is {old['result']}, expected lost")
        expect(lost_after <= FROZEN_LOST_LIMIT, f"job {job_id}: attempt 2 started {lost_after:.0f} s after the pause")
        expect(retry["workerId"] != first["workerId"], f"job {job_id}: retry ran on the frozen worker {first['workerId']}")
        unpause = run(["docker", "unpause", container])
        expect(unpause.returncode == 0, f"docker unpause failed: {unpause.stderr.strip()}")
        unpaused = True
        time.sleep(UNPAUSE_SETTLE)
        after = ctx.api.get_job(job_id)
        expect(after["attempts"][0]["result"] == "lost",
               f"job {job_id}: attempt 1 changed to {after['attempts'][0]['result']} after the unpause")
        expect(after["status"] == "running" and after["currentAttempt"] == 2,
               f"job {job_id}: expected attempt 2 running after the unpause, got {after['status']} / {after['currentAttempt']}")
        leftovers = attempt_leftovers(job_id, old)
        expect(not leftovers, f"job {job_id}: attempt 1 left on {old['workerId']}: {leftovers}")
    finally:
        if not unpaused:
            run(["docker", "unpause", container])
        cancel_quietly(ctx, job_id)
    return (f"paused {first['workerId']}: attempt 1 lost, attempt 2 on {retry['workerId']} after {lost_after:.0f} s; "
            f"after the unpause attempt 1 stays lost and its processes are gone")


def check_overdue_attempt(ctx: Context) -> str:
    job_id = submit(ctx, "echo started; sleep 600", timeout_seconds=60,
                    retry={"maxAttempts": 2, "retryOn": ["lost"], "backoffSeconds": 0})
    first = running_attempt(ctx, job_id, 1)
    try:
        moved = psql_scalar("WITH u AS (UPDATE job_attempts SET started_at = started_at - interval '1 hour' "
                            "WHERE job_id = :'job' AND attempt = 1 RETURNING 1) SELECT count(*) FROM u", job=job_id)
        expect(moved == "1", f"job {job_id}: moved started_at of {moved} attempts")
        shifted_at = time.monotonic()
        job = wait_for(f"job {job_id}: attempt 1 overdue and attempt 2 running", lambda: ctx.api.get_job(job_id),
                       lambda j: len(j["attempts"]) >= 2 and j["attempts"][1]["startedAt"] is not None,
                       OVERDUE_LOST_LIMIT + 30, interval=1)
        lost_after = time.monotonic() - shifted_at
        old = job["attempts"][0]
        expect(old["result"] == "lost" and (old["error"] or "").startswith("attempt overdue"),
               f"job {job_id}: attempt 1 is {old['result']} / {old['error']!r}, expected lost as overdue")
        expect(lost_after <= OVERDUE_LOST_LIMIT, f"job {job_id}: attempt 2 started {lost_after:.0f} s after the shift")
        leftovers = wait_for(f"job {job_id}: attempt 1 killed on {first['workerId']}",
                             lambda: attempt_leftovers(job_id, old), lambda found: not found, 15, interval=1)
        expect(not leftovers, f"job {job_id}: attempt 1 left: {leftovers}")
        stopped = run(["docker", "logs", "--since", "2m", worker_container(first["workerId"])])
        expect("StopAttempt" in stopped.stdout + stopped.stderr,
               f"job {job_id}: no StopAttempt in the log of {first['workerId']}")
    finally:
        cancel_quietly(ctx, job_id)
    return (f"attempt 1 on {first['workerId']} lost as overdue {lost_after:.0f} s after the shift, StopAttempt killed it; "
            f"attempt 2 on {job['attempts'][1]['workerId']}")


def expect_canceled_before_start(ctx: Context, job_id: str) -> dict[str, Any]:
    job = wait_for_terminal(ctx.api, job_id, ctx.args.job_timeout)
    expect(job["status"] == "canceled", f"job {job_id}: expected canceled, got {job['status']}")
    attempt = job["attempts"][-1]
    expect(attempt["result"] == "canceled" and attempt["error"] == CANCELED_BEFORE_START,
           f"job {job_id}: attempt is {attempt['result']} / {attempt['error']!r}, expected {CANCELED_BEFORE_START!r}")
    expect(attempt["startedAt"] is None, f"job {job_id}: attempt started at {attempt['startedAt']}")
    lines, _ = ctx.api.log_history(job_id)
    expect(not lines, f"job {job_id}: {len(lines)} log lines, expected none: {lines[:3]}")
    return attempt


def check_cancel_without_workers(ctx: Context) -> str:
    job_id = ""
    try:
        stopped = run(["docker", "compose", "stop", WORKER_SERVICE], timeout=120)
        expect(stopped.returncode == 0, f"docker compose stop worker failed: {stopped.stderr.strip()}")
        job_id = submit(ctx, "echo SHOULD-NOT-RUN; sleep 5")
        wait_for(f"job {job_id} queued", lambda: ctx.api.get_job(job_id), lambda j: j["status"] == "queued",
                 ctx.args.job_timeout)
        canceled = ctx.api.cancel(job_id)
        expect(canceled.status == 202, f"cancel of {job_id}: expected 202, got {canceled.status}")
        time.sleep(2)
        expect(ctx.api.get_job(job_id)["status"] == "queued", f"job {job_id}: left queued without workers")
    finally:
        restore_workers(ctx)
    attempt = expect_canceled_before_start(ctx, job_id)
    return f"workers stopped, job canceled while queued; {attempt['workerId']} did not run it, no log lines"


def check_cancel_forgotten_by_workers(ctx: Context) -> str:
    slots = sum(worker["slots"] for worker in ctx.api.workers())
    blockers = [submit(ctx, f"echo blocker {i}; sleep 300", timeout_seconds=600) for i in range(slots)]
    job_id = ""
    try:
        for blocker in blockers:
            running_attempt(ctx, blocker, 1)
        job_id = submit(ctx, "echo SHOULD-NOT-RUN; sleep 5")
        wait_for(f"job {job_id} queued behind busy workers", lambda: ctx.api.get_job(job_id),
                 lambda j: j["status"] == "queued", ctx.args.job_timeout)
        canceled = ctx.api.cancel(job_id)
        expect(canceled.status == 202, f"cancel of {job_id}: expected 202, got {canceled.status}")
        time.sleep(2)
        restarted = run(["docker", "compose", "restart", WORKER_SERVICE], timeout=240)
        expect(restarted.returncode == 0, f"docker compose restart worker failed: {restarted.stderr.strip()}")
        wait_for(f"{WORKERS} live workers", ctx.api.workers, lambda w: len(w) == WORKERS, 60, interval=1)
    finally:
        for blocker in blockers:
            cancel_quietly(ctx, blocker)
    attempt = expect_canceled_before_start(ctx, job_id)
    return (f"RunJob waited behind {slots} busy slots, cancel sent, workers restarted (no memory of the cancel, "
            f"as after the old TTL); {attempt['workerId']} did not run it")


def check_spec_decisions(_: Context) -> str:
    spec = (REPO_ROOT / "docs" / "spec.md").read_text(encoding="utf-8")
    open_questions = spec[spec.index("## 16. Открытые вопросы"):spec.index("## История изменений")]
    for number in (2, 7, 10, 11, 18):
        expect(re.search(rf"^{number}\. ~~", open_questions, re.MULTILINE) is not None,
               f"§16 question {number} is not marked as decided")
    for adr in ("ADR-42", "ADR-43", "ADR-44"):
        expect(f"### {adr}." in spec, f"{adr} is missing")
    return "§16 questions 2, 7, 10, 11, 18 decided; ADR-42, ADR-43, ADR-44 present"


CHECKS: list[tuple[str, Callable[[Context], str]]] = [
    ("1. load from simulate_users.py: no false lost attempts", check_no_false_lost_under_load),
    ("2. docker pause of a worker mid-job: attempt lost by the broker heartbeat, retry elsewhere, old process killed",
     check_frozen_worker),
    ("3. attempt without a result after timeout + grace: lost as overdue, StopAttempt kills it, retry runs",
     check_overdue_attempt),
    ("4. cancel of a queued job without live workers: the worker that comes up does not run it", check_cancel_without_workers),
    ("5. cancel the workers forgot (restart, like the old TTL): the RunJob is not run", check_cancel_forgotten_by_workers),
    ("6. decisions on MassTransit v8 and 40001 retries are in the spec", check_spec_decisions),
]


def main() -> int:
    parser = base_parser(__doc__)
    parser.add_argument("--load-seconds", type=float, default=120, help="how long simulate_users.py runs")
    parser.add_argument("--load-users", type=int, default=8, help="users of simulate_users.py")
    args = parser.parse_args()
    api = connect(args)
    if api is None:
        return 1
    ctx = Context(api, args)
    try:
        restore_workers(ctx)
    except CheckFailed as error:
        print(f"FAIL  the stack is not ready: {error}", flush=True)
        return 1
    return run_checks(CHECKS, ctx)


if __name__ == "__main__":
    raise SystemExit(main())
