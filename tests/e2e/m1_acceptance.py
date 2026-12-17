#!/usr/bin/env python3
"""M1 acceptance scenario (spec §12, issue #35) against the compose stack of this repository.

The coordinator URL is taken from `docker compose port coordinator 8080` unless --base-url is given.
Checks 3 and 5 always inspect the local compose stack (psql, worker containers), so --base-url must
point to the same stack.
"""

import argparse
import sys
import threading
import uuid
from concurrent.futures import ThreadPoolExecutor
from dataclasses import dataclass
from datetime import datetime, timedelta, timezone
from typing import Callable

from acceptance import (TERMINAL_STATUSES, Api, Response, attempt_leftovers, base_parser, connect,
                        expect, has_started_attempt, is_terminal, parse_time, psql_scalar, run_checks,
                        single_attempt, wait_for, wait_for_terminal)

DELAYED_START = timedelta(seconds=10)
START_TOLERANCE = timedelta(seconds=1)
PARALLEL_SUBMITS = 10
TIMEOUT_SECONDS = 5
MAX_TIMED_OUT_DURATION = timedelta(seconds=16)


@dataclass
class Context:
    api: Api
    args: argparse.Namespace
    timed_out_job_id: str | None = None


def check_echo_hi(ctx: Context) -> str:
    api, args = ctx.api, ctx.args
    created = api.submit_job({"command": "echo hi", "timeoutSeconds": 30})
    job = wait_for_terminal(api, created["id"], args.job_timeout)

    expect(job["status"] == "succeeded", f"job {job['id']}: expected status succeeded, got {job['status']}")
    expect(job["finishedAt"] is not None, f"job {job['id']}: finishedAt is null")

    attempt = single_attempt(job)
    expect(attempt["result"] == "succeeded", f"job {job['id']}: attempt result is {attempt['result']}")
    expect(attempt["exitCode"] == 0, f"job {job['id']}: attempt exitCode is {attempt['exitCode']}")
    expect(bool(attempt["workerId"]), f"job {job['id']}: attempt workerId is empty")

    return f"job {job['id']} on worker {attempt['workerId']}"


def check_delayed_start(ctx: Context) -> str:
    api, args = ctx.api, ctx.args
    requested_start = datetime.now(timezone.utc) + DELAYED_START
    created = api.submit_job({"command": "echo hi", "timeoutSeconds": 30, "startAt": requested_start.isoformat()})
    expect(created["status"] == "scheduled", f"job {created['id']}: expected status scheduled, got {created['status']}")

    start_at = parse_time(created["startAt"])
    expect(abs(start_at - requested_start) < timedelta(milliseconds=1),
           f"job {created['id']}: startAt {created['startAt']} differs from requested {requested_start.isoformat()}")

    job = wait_for(
        f"job {created['id']} attempt to report startedAt",
        lambda: api.get_job(created["id"]),
        lambda job: has_started_attempt(job) or (is_terminal(job) and job["status"] != "succeeded"),
        DELAYED_START.total_seconds() + args.job_timeout,
    )
    expect(not is_terminal(job) or job["status"] == "succeeded",
           f"job {job['id']}: finished with status {job['status']} before reporting startedAt")
    started_at = parse_time(single_attempt(job)["startedAt"])
    lag = started_at - start_at
    expect(abs(lag) <= START_TOLERANCE,
           f"job {job['id']}: started {lag.total_seconds():+.3f} s from startAt, "
           f"expected within ±{START_TOLERANCE.total_seconds():.0f} s")

    return f"job {job['id']} started {lag.total_seconds():+.3f} s from startAt"


def check_idempotent_submit(ctx: Context) -> str:
    api = ctx.api
    key = str(uuid.uuid4())
    body = {"command": "echo idempotent", "timeoutSeconds": 30}
    barrier = threading.Barrier(PARALLEL_SUBMITS)

    def submit() -> Response:
        barrier.wait(timeout=10)
        return api.request("POST", "/api/jobs", body, headers={"Idempotency-Key": key})

    with ThreadPoolExecutor(max_workers=PARALLEL_SUBMITS) as pool:
        futures = [pool.submit(submit) for _ in range(PARALLEL_SUBMITS)]
        responses = [future.result() for future in futures]

    statuses = sorted(response.status for response in responses)
    expect(statuses == [200] * (PARALLEL_SUBMITS - 1) + [201],
           f"expected one 201 and {PARALLEL_SUBMITS - 1} x 200, got {statuses}; "
           f"bodies: {[r.body for r in responses if r.status not in (200, 201)]}")

    ids = {response.body["id"] for response in responses}
    expect(len(ids) == 1, f"expected one job id for key {key}, got {sorted(ids)}")

    replays = [r for r in responses if r.status == 200]
    expect(all(r.headers.get("idempotent-replayed") == "true" for r in replays),
           f"200 responses without Idempotent-Replayed: true: {[r.headers for r in replays]}")

    count = psql_scalar("select count(*) from jobs where idempotency_key = :'key';", key=key)
    expect(count == "1", f"expected exactly one row in jobs for key {key}, got {count}")

    return f"job {ids.pop()}: 1 x 201, {len(replays)} x 200 (replayed), 1 row in jobs"


def check_timeout(ctx: Context) -> str:
    api, args = ctx.api, ctx.args
    created = api.submit_job({"command": "sleep 60", "timeoutSeconds": TIMEOUT_SECONDS})
    ctx.timed_out_job_id = created["id"]
    job = wait_for_terminal(api, created["id"], MAX_TIMED_OUT_DURATION.total_seconds() + args.job_timeout)

    expect(job["status"] == "timed_out", f"job {job['id']}: expected status timed_out, got {job['status']}")
    attempt = single_attempt(job)
    expect(attempt["result"] == "timed_out", f"job {job['id']}: attempt result is {attempt['result']}")

    duration = parse_time(job["finishedAt"]) - parse_time(job["createdAt"])
    expect(duration <= MAX_TIMED_OUT_DURATION,
           f"job {job['id']}: timed_out after {duration.total_seconds():.1f} s, "
           f"expected <= {MAX_TIMED_OUT_DURATION.total_seconds():.0f} s")

    ran = ""
    if attempt["startedAt"] and attempt["finishedAt"]:
        ran = f", process ran {(parse_time(attempt['finishedAt']) - parse_time(attempt['startedAt'])).total_seconds():.1f} s"
    return f"job {job['id']}: timed_out {duration.total_seconds():.1f} s after creation{ran}"


def check_no_leftovers(ctx: Context) -> str:
    api, args = ctx.api, ctx.args
    created = api.submit_job({"command": "sleep 999 & echo started", "timeoutSeconds": 30})
    orphan_job = wait_for_terminal(api, created["id"], args.job_timeout)
    expect(orphan_job["status"] == "succeeded",
           f"job {orphan_job['id']}: expected status succeeded, got {orphan_job['status']}")

    expect(ctx.timed_out_job_id is not None, "no job from check 4 to inspect (did check 4 run?)")
    timed_out_job = api.get_job(ctx.timed_out_job_id)
    expect(timed_out_job["status"] in TERMINAL_STATUSES,
           f"job {timed_out_job['id']}: still {timed_out_job['status']}")

    problems = []
    for job in (orphan_job, timed_out_job):
        attempt = single_attempt(job)
        problems += [f"{attempt['workerId']}: {leftover}" for leftover in attempt_leftovers(job["id"], attempt)]
    expect(not problems, "leftovers after the final status:\n      " + "\n      ".join(problems))

    return (f"jobs {orphan_job['id']} (sleep 999 &) and {timed_out_job['id']} (timed out): "
            f"no processes, attempt cgroups removed")


CHECKS: list[tuple[str, Callable[[Context], str]]] = [
    ("1. echo hi -> succeeded, exitCode 0, workerId and finishedAt set", check_echo_hi),
    ("2. startAt = now + 10 s -> attempt starts within ±1 s of startAt", check_delayed_start),
    ("3. 10 parallel POSTs with one Idempotency-Key -> one job", check_idempotent_submit),
    ("4. sleep 60 with timeoutSeconds 5 -> timed_out within 16 s", check_timeout),
    ("5. no attempt processes or cgroups left (sleep 999 &, timed out job)", check_no_leftovers),
]


def main() -> int:
    args = base_parser(__doc__).parse_args()
    api = connect(args)
    if api is None:
        return 1
    return run_checks(CHECKS, Context(api, args))


if __name__ == "__main__":
    sys.exit(main())
