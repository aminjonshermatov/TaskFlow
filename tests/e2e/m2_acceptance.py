#!/usr/bin/env python3
"""M2 acceptance scenario (spec §12, issue #62): retries, chaos and the sandbox, against the compose stack
of this repository started with `--scale worker=3`.

Chaos checks kill, disconnect and stop worker containers one at a time; each one waits for its own job to
finish and brings the workers back (three consumers on `run-job`) before the next check starts.
"""

import argparse
import sys
import time
from collections.abc import Iterator
from contextlib import contextmanager
from dataclasses import dataclass, field
from datetime import datetime, timedelta, timezone
from typing import Any, Callable

from acceptance import (Api, CheckFailed, attempt_leftovers, base_parser, connect, expect, is_terminal,
                        parse_time, run, run_checks, wait_for, wait_for_terminal, worker_container)

WORKERS = 3
RUN_JOB_QUEUE = "run-job"
WORKER_SERVICE = "worker"

RETRY_BACKOFF_SECONDS = 2
RETRY_ATTEMPTS = 3
SHUTDOWN_DEADLINE = timedelta(seconds=40)

SANDBOX_WRITES_SCRIPT = r"""
touch /app/taskflow-probe 2>/dev/null && exit 10
touch /var/lib/taskflow/jobs/taskflow-probe 2>/dev/null && exit 11
echo $$ > /sys/fs/cgroup/cgroup.procs 2>/dev/null && exit 12
touch /etc/taskflow-probe 2>/dev/null && exit 13
touch ./probe || exit 20
touch /tmp/probe || exit 21
exit 0
"""
SANDBOX_WRITE_FAILURES = {
    10: "write to /app succeeded",
    11: "write to the jobs directory outside the workdir succeeded",
    12: "moving the job to another cgroup succeeded",
    13: "write to /etc succeeded",
    20: "write to the workdir failed",
    21: "write to /tmp failed",
}
SANDBOX_PROCESSES_SCRIPT = r"""
others=$(ps -e -o comm= | grep -cvxE 'bwrap|bash|ps|grep')
test "$others" -eq 0
"""
SANDBOX_NETWORK_SCRIPT = "curl -sSf -o /dev/null --max-time 10 http://coordinator:8080/healthz/ready"


@dataclass
class Context:
    api: Api
    args: argparse.Namespace
    disconnected: list[tuple[str, str]] = field(default_factory=list)


def submit(ctx: Context, command: str, timeout_seconds: int = 60, retry: dict[str, Any] | None = None) -> str:
    body: dict[str, Any] = {"command": command, "timeoutSeconds": timeout_seconds}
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
    expect(not is_terminal(job), f"job {job_id}: finished ({job['status']}) before the chaos step")
    attempt = current_attempt(job)
    expect(attempt is not None and bool(attempt["workerId"]), f"job {job_id}: running attempt has no workerId")
    return attempt


def run_job_consumers() -> int:
    result = run(["docker", "compose", "exec", "-T", "rabbitmq", "rabbitmqctl", "-q", "list_queues", "name", "consumers"])
    if result.returncode != 0:
        return -1
    for line in result.stdout.splitlines():
        parts = line.split()
        if len(parts) == 2 and parts[0] == RUN_JOB_QUEUE:
            return int(parts[1])
    return 0


def restore_workers(ctx: Context) -> None:
    failures = []
    while ctx.disconnected:
        network, container = ctx.disconnected.pop()
        connected = run(["docker", "network", "connect", network, container])
        if connected.returncode != 0:
            failures.append(f"docker network connect {network} {container}: {connected.stderr.strip()}")
    expect(not failures, "cannot reconnect a worker:\n      " + "\n      ".join(failures))
    up = run(["docker", "compose", "--profile", "full", "up", "-d", "--no-recreate", "--scale", f"{WORKER_SERVICE}={WORKERS}",
              WORKER_SERVICE], timeout=120)
    expect(up.returncode == 0, f"docker compose up worker failed: {up.stderr.strip()}")
    wait_for(f"{WORKERS} consumers on {RUN_JOB_QUEUE}", run_job_consumers, lambda n: n == WORKERS,
             ctx.args.ready_timeout, interval=1)


@contextmanager
def restoring_workers(ctx: Context) -> Iterator[None]:
    """Brings the workers back after a chaos step without hiding the step's own failure."""
    try:
        yield
    except BaseException as error:
        try:
            restore_workers(ctx)
        except Exception as restore_error:
            error.add_note(f"restoring the workers also failed: {restore_error}")
        raise
    restore_workers(ctx)


def container_networks(container: str) -> list[str]:
    result = run(["docker", "inspect", "-f", "{{range $name, $_ := .NetworkSettings.Networks}}{{$name}} {{end}}", container])
    expect(result.returncode == 0, f"docker inspect {container} failed: {result.stderr.strip()}")
    return result.stdout.split()


def exit_code(container: str) -> int:
    result = run(["docker", "inspect", "-f", "{{.State.ExitCode}}", container])
    expect(result.returncode == 0, f"docker inspect {container} failed: {result.stderr.strip()}")
    return int(result.stdout.strip())


def worker_logs() -> str:
    result = run(["docker", "compose", "--profile", "full", "logs", "--no-color", WORKER_SERVICE], timeout=60)
    expect(result.returncode == 0, f"docker compose logs failed: {result.stderr.strip()}")
    return result.stdout


def results(job: dict[str, Any]) -> list[str]:
    return [a["result"] for a in job.get("attempts") or []]


def check_retry_failed(ctx: Context) -> str:
    job_id = submit(ctx, "exit 1", retry={
        "maxAttempts": RETRY_ATTEMPTS, "retryOn": ["failed"], "backoffSeconds": RETRY_BACKOFF_SECONDS})
    job = wait_for_terminal(ctx.api, job_id, ctx.args.job_timeout + RETRY_ATTEMPTS * RETRY_BACKOFF_SECONDS)

    expect(job["status"] == "failed", f"job {job_id}: expected status failed, got {job['status']}")
    attempts = job["attempts"]
    expect(len(attempts) == RETRY_ATTEMPTS, f"job {job_id}: expected {RETRY_ATTEMPTS} attempts, got {attempts}")
    expect(all(a["result"] == "failed" and a["exitCode"] == 1 for a in attempts),
           f"job {job_id}: expected every attempt failed with exit code 1, got {attempts}")

    gaps = []
    for previous, following in zip(attempts, attempts[1:]):
        gap = parse_time(following["startedAt"]) - parse_time(previous["finishedAt"])
        expect(gap >= timedelta(seconds=RETRY_BACKOFF_SECONDS),
               f"job {job_id}: attempt {following['attempt']} started {gap.total_seconds():.2f} s after "
               f"attempt {previous['attempt']} finished, expected >= {RETRY_BACKOFF_SECONDS} s")
        gaps.append(f"{gap.total_seconds():.2f} s")
    return f"job {job_id}: {RETRY_ATTEMPTS} x failed, gaps {', '.join(gaps)}"


def check_sandbox(ctx: Context) -> str:
    jobs = {
        "only the job's processes are visible": submit(ctx, SANDBOX_PROCESSES_SCRIPT),
        "writes outside the workdir and /tmp fail": submit(ctx, SANDBOX_WRITES_SCRIPT),
        "curl to the coordinator works": submit(ctx, SANDBOX_NETWORK_SCRIPT),
    }
    problems = []
    for name, job_id in jobs.items():
        job = wait_for_terminal(ctx.api, job_id, ctx.args.job_timeout)
        if job["status"] != "succeeded":
            code = (current_attempt(job) or {}).get("exitCode")
            reason = SANDBOX_WRITE_FAILURES.get(code, f"exit code {code}")
            problems.append(f"{name}: job {job_id} {job['status']} ({reason})")
    expect(not problems, "\n      ".join(problems))
    return "ps shows only the job, writes outside the workdir and /tmp are denied, curl works"


def kill_running_worker(ctx: Context, command: str, max_attempts: int) -> tuple[str, dict[str, Any], str]:
    job_id = submit(ctx, command, retry={"maxAttempts": max_attempts, "retryOn": ["lost"], "backoffSeconds": 0})
    attempt = wait_running(ctx, job_id)
    container = worker_container(attempt["workerId"])
    killed = run(["docker", "kill", container])
    expect(killed.returncode == 0, f"docker kill {container} failed: {killed.stderr.strip()}")
    job = wait_for_terminal(ctx.api, job_id, ctx.args.job_timeout + 60)
    return job_id, job, attempt["workerId"]


def check_kill_retried(ctx: Context) -> str:
    with restoring_workers(ctx):
        job_id, job, killed = kill_running_worker(ctx, "sleep 30", max_attempts=2)
        expect(job["status"] == "succeeded", f"job {job_id}: expected succeeded, got {job['status']}: {job['attempts']}")
        expect(results(job) == ["lost", "succeeded"],
               f"job {job_id}: expected attempts [lost, succeeded], got {results(job)}")
        return f"job {job_id}: worker {killed} killed, attempt 1 lost, attempt 2 succeeded"


def check_kill_not_retried(ctx: Context) -> str:
    with restoring_workers(ctx):
        job_id, job, killed = kill_running_worker(ctx, "sleep 30", max_attempts=1)
        expect(job["status"] == "lost", f"job {job_id}: expected lost, got {job['status']}: {job['attempts']}")
        expect(results(job) == ["lost"], f"job {job_id}: expected one lost attempt, got {results(job)}")
        starts = worker_logs().count(f"Job {job_id} attempt 1 started")
        expect(starts == 1, f"job {job_id}: the command started {starts} times in worker logs, expected exactly 1")
        return f"job {job_id}: worker {killed} killed, job lost, command started once"


def check_network_loss(ctx: Context) -> str:
    with restoring_workers(ctx):
        job_id = submit(ctx, "sleep 300", timeout_seconds=600)
        attempt = wait_running(ctx, job_id)
        container = worker_container(attempt["workerId"])
        for network in container_networks(container):
            disconnected = run(["docker", "network", "disconnect", network, container])
            expect(disconnected.returncode == 0, f"docker network disconnect failed: {disconnected.stderr.strip()}")
            ctx.disconnected.append((network, container))
        cut_at = time.monotonic()

        wait_for(f"job {job_id}: attempt processes and cgroup gone in {attempt['workerId']}",
                 lambda: attempt_leftovers(job_id, attempt), lambda leftovers: not leftovers,
                 ctx.args.job_timeout, interval=1)
        fenced_after = time.monotonic() - cut_at

        job = wait_for_terminal(ctx.api, job_id, ctx.args.job_timeout + 60)
        expect(job["status"] == "lost", f"job {job_id}: expected lost, got {job['status']}: {job['attempts']}")
        return (f"job {job_id}: worker {attempt['workerId']} cut off, attempt killed after {fenced_after:.0f} s, "
                f"job lost after {time.monotonic() - cut_at:.0f} s")


def stop_worker_during(ctx: Context, command: str) -> tuple[str, dict[str, Any], float, datetime, int]:
    job_id = submit(ctx, command, timeout_seconds=600)
    attempt = wait_running(ctx, job_id)
    container = worker_container(attempt["workerId"])
    stop_started_at = datetime.now(timezone.utc)
    started = time.monotonic()
    stopped = run(["docker", "stop", container], timeout=120)
    took = time.monotonic() - started
    expect(stopped.returncode == 0, f"docker stop {container} failed: {stopped.stderr.strip()}")
    job = wait_for_terminal(ctx.api, job_id, ctx.args.job_timeout)
    return job_id, job, took, stop_started_at, exit_code(container)


def check_stop_short_job(ctx: Context) -> str:
    with restoring_workers(ctx):
        job_id, job, took, _, code = stop_worker_during(ctx, "sleep 5")
        expect(job["status"] == "succeeded", f"job {job_id}: expected succeeded, got {job['status']}: {job['attempts']}")
        expect(code == 0, f"job {job_id}: worker container exited with {code}, expected 0")
        return f"job {job_id}: succeeded, docker stop took {took:.1f} s, exit code 0"


def check_stop_long_job(ctx: Context) -> str:
    with restoring_workers(ctx):
        job_id, job, took, stop_started_at, code = stop_worker_during(ctx, "sleep 300")
        expect(job["status"] == "failed", f"job {job_id}: expected failed, got {job['status']}: {job['attempts']}")
        attempt = current_attempt(job) or {}
        expect(attempt.get("error") == "worker_shutdown",
               f"job {job_id}: expected error worker_shutdown, got {attempt.get('error')}")
        finished_after = parse_time(job["finishedAt"]) - stop_started_at
        expect(finished_after <= SHUTDOWN_DEADLINE,
               f"job {job_id}: failed {finished_after.total_seconds():.1f} s after docker stop, "
               f"expected <= {SHUTDOWN_DEADLINE.total_seconds():.0f} s")
        expect(code == 0, f"job {job_id}: worker container exited with {code}, expected 0 (137 = SIGKILL)")
        return (f"job {job_id}: failed/worker_shutdown {finished_after.total_seconds():.1f} s after docker stop, "
                f"docker stop took {took:.1f} s, exit code 0")


CHECKS: list[tuple[str, Callable[[Context], str]]] = [
    ("1. exit 1, maxAttempts 3, retryOn [failed], backoff 2 s -> 3 failed attempts >= 2 s apart", check_retry_failed),
    ("2. kill -9 worker during sleep 30, maxAttempts 2 -> attempt 1 lost, attempt 2 succeeded", check_kill_retried),
    ("3. kill -9 worker during sleep 30, maxAttempts 1 -> lost, command started once", check_kill_not_retried),
    ("4. worker cut off from the network -> attempt killed, job lost", check_network_loss),
    ("5a. docker stop worker during sleep 5 -> succeeded, exit code 0", check_stop_short_job),
    ("5b. docker stop worker during sleep 300 -> failed/worker_shutdown within 40 s, exit code 0", check_stop_long_job),
    ("6. sandbox: only the job's processes, writes confined to workdir and /tmp, curl works", check_sandbox),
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
