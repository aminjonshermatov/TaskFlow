#!/usr/bin/env python3
"""M1 acceptance scenario (spec §12, issue #35) against the compose stack of this repository.

The coordinator URL is taken from `docker compose port coordinator 8080` unless --base-url is given.
Checks 3 and 5 always inspect the local compose stack (psql, worker containers), so --base-url must
point to the same stack.
"""

import argparse
import json
import subprocess
import sys
import threading
import time
import uuid
import urllib.error
import urllib.request
from concurrent.futures import ThreadPoolExecutor
from dataclasses import dataclass
from datetime import datetime, timedelta, timezone
from pathlib import Path
from typing import Any, Callable

TERMINAL_STATUSES = frozenset({"succeeded", "failed", "timed_out", "canceled", "lost"})
DELAYED_START = timedelta(seconds=10)
START_TOLERANCE = timedelta(seconds=1)
PARALLEL_SUBMITS = 10
TIMEOUT_SECONDS = 5
MAX_TIMED_OUT_DURATION = timedelta(seconds=16)

LEFTOVERS_SCRIPT = r"""
set -eu
job_id="$1"
attempt_dir="$2"
worker_cgroup=$(sed -n 's/^0:://p' /proc/1/cgroup)
jobs_dir="/sys/fs/cgroup${worker_cgroup%/worker}/jobs"
if [ ! -d "$jobs_dir" ]; then
  echo "no attempt cgroup directory $jobs_dir" >&2
  exit 2
fi
if [ -e "$jobs_dir/$attempt_dir" ]; then
  echo "cgroup $jobs_dir/$attempt_dir"
fi
for environ in /proc/[0-9]*/environ; do
  if grep -qzx "TASKFLOW_JOB_ID=$job_id" "$environ" 2>/dev/null; then
    pid_dir="${environ%/environ}"
    echo "process ${pid_dir#/proc/}: $(sed 's/\x0/ /g' "$pid_dir/cmdline" 2>/dev/null)"
  fi
done
"""
REPO_ROOT = Path(__file__).resolve().parents[2]
COORDINATOR_SERVICE = "coordinator"
COORDINATOR_CONTAINER_PORT = 8080


class CheckFailed(Exception):
    pass


def expect(condition: bool, message: str) -> None:
    if not condition:
        raise CheckFailed(message)


@dataclass(frozen=True)
class Response:
    status: int
    headers: dict[str, str]
    body: Any


class Api:
    def __init__(self, base_url: str, request_timeout: float) -> None:
        self._base_url = base_url.rstrip("/")
        self._request_timeout = request_timeout

    def request(self, method: str, path: str, body: Any = None, headers: dict[str, str] | None = None) -> Response:
        data = None if body is None else json.dumps(body).encode()
        request = urllib.request.Request(
            self._base_url + path,
            data=data,
            method=method,
            headers={"Content-Type": "application/json", "Accept": "application/json", **(headers or {})},
        )
        try:
            with urllib.request.urlopen(request, timeout=self._request_timeout) as response:
                return Response(response.status, _lower_keys(response.headers), _parse_body(response.read()))
        except urllib.error.HTTPError as error:
            with error:
                return Response(error.code, _lower_keys(error.headers), _parse_body(error.read()))

    def submit_job(self, body: dict[str, Any]) -> dict[str, Any]:
        response = self.request("POST", "/api/jobs", body)
        expect(response.status == 201, f"POST /api/jobs: expected 201, got {response.status}: {response.body}")
        return response.body

    def get_job(self, job_id: str) -> dict[str, Any]:
        response = self.request("GET", f"/api/jobs/{job_id}")
        expect(response.status == 200, f"GET /api/jobs/{job_id}: expected 200, got {response.status}: {response.body}")
        return response.body

    def is_ready(self) -> bool:
        try:
            return self.request("GET", "/healthz/ready").status == 200
        except (urllib.error.URLError, ConnectionError, TimeoutError):
            return False


def _lower_keys(headers: Any) -> dict[str, str]:
    return {name.lower(): value for name, value in headers.items()}


def _parse_body(raw: bytes) -> Any:
    if not raw:
        return None
    try:
        return json.loads(raw)
    except json.JSONDecodeError:
        return raw.decode(errors="replace")


def wait_for[T](description: str, fetch: Callable[[], T], predicate: Callable[[T], bool],
                timeout: float, interval: float = 0.2) -> T:
    deadline = time.monotonic() + timeout
    while True:
        value = fetch()
        if predicate(value):
            return value
        if time.monotonic() >= deadline:
            raise CheckFailed(f"timed out after {timeout:.0f} s waiting for {description}; last value: {value}")
        time.sleep(interval)


def wait_for_terminal(api: Api, job_id: str, timeout: float) -> dict[str, Any]:
    return wait_for(
        f"job {job_id} to reach a terminal status",
        lambda: api.get_job(job_id),
        is_terminal,
        timeout,
    )


def run(command: list[str], stdin: str | None = None) -> subprocess.CompletedProcess[str]:
    return subprocess.run(command, input=stdin, cwd=REPO_ROOT, capture_output=True, text=True, timeout=30)


def published_coordinator_url() -> str | None:
    result = run(["docker", "compose", "port", COORDINATOR_SERVICE, str(COORDINATOR_CONTAINER_PORT)])
    address = result.stdout.strip()
    if result.returncode != 0 or ":" not in address:
        return None
    port = address.rsplit(":", 1)[1]
    return f"http://localhost:{port}" if port.isdigit() and port != "0" else None


def psql_scalar(sql: str, **variables: str) -> str:
    command = ["docker", "compose", "exec", "-T", "postgres",
               "psql", "-U", "taskflow", "-d", "taskflow", "-tA", "-v", "ON_ERROR_STOP=1"]
    for name, value in variables.items():
        command += ["-v", f"{name}={value}"]
    result = run(command + ["-f", "-"], stdin=sql)
    expect(result.returncode == 0, f"psql failed ({result.returncode}): {result.stderr.strip()}")
    return result.stdout.strip()


def worker_container(worker_id: str) -> str:
    listed = run(["docker", "compose", "ps", "-q", "worker"])
    expect(listed.returncode == 0, f"docker compose ps failed: {listed.stderr.strip()}")
    container_ids = listed.stdout.split()
    expect(bool(container_ids), "no running worker containers")

    inspected = run(["docker", "inspect", "-f", "{{.Id}} {{.Config.Hostname}}", *container_ids])
    expect(inspected.returncode == 0, f"docker inspect failed: {inspected.stderr.strip()}")
    for line in inspected.stdout.splitlines():
        container_id, hostname = line.split()
        if hostname == worker_id:
            return container_id
    raise CheckFailed(f"no worker container with hostname {worker_id} (restarted or scaled down?)")


def attempt_leftovers(job_id: str, attempt: dict[str, Any]) -> list[str]:
    expect(bool(attempt["workerId"]), f"job {job_id}: attempt has no workerId")
    container = worker_container(attempt["workerId"])
    result = run(["docker", "exec", container, "sh", "-c", LEFTOVERS_SCRIPT, "sh",
                  job_id, f"{job_id}-{attempt['attempt']}"])
    expect(result.returncode == 0,
           f"job {job_id}: leftover scan in {attempt['workerId']} failed ({result.returncode}): {result.stderr.strip()}")
    return result.stdout.splitlines()


def parse_time(value: str) -> datetime:
    return datetime.fromisoformat(value)


def has_started_attempt(job: dict[str, Any]) -> bool:
    attempts = job.get("attempts") or []
    return bool(attempts) and attempts[0]["startedAt"] is not None


def is_terminal(job: dict[str, Any]) -> bool:
    return job["status"] in TERMINAL_STATUSES


def single_attempt(job: dict[str, Any]) -> dict[str, Any]:
    attempts = job.get("attempts") or []
    expect(len(attempts) == 1, f"job {job['id']}: expected exactly one attempt, got {attempts}")
    return attempts[0]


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


def parse_args() -> argparse.Namespace:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--base-url",
                        help="coordinator URL, e.g. http://localhost:8081 "
                             f"(default: published port of the {COORDINATOR_SERVICE} service in docker compose)")
    parser.add_argument("--ready-timeout", type=float, default=120, help="seconds to wait for /healthz/ready")
    parser.add_argument("--job-timeout", type=float, default=60, help="seconds to wait for a job to finish")
    parser.add_argument("--request-timeout", type=float, default=5, help="seconds per HTTP request")
    return parser.parse_args()


def main() -> int:
    args = parse_args()
    try:
        base_url = args.base_url or wait_for(
            f"docker compose to publish port {COORDINATOR_CONTAINER_PORT} of {COORDINATOR_SERVICE}",
            published_coordinator_url, bool, args.ready_timeout, interval=1)
    except CheckFailed as error:
        print(f"FAIL  {error}", flush=True)
        return 1
    api = Api(base_url, args.request_timeout)
    ctx = Context(api, args)

    print(f"Waiting for {base_url}/healthz/ready ...", flush=True)
    try:
        wait_for("coordinator readiness", api.is_ready, bool, args.ready_timeout, interval=1)
    except CheckFailed as error:
        print(f"FAIL  {error}", flush=True)
        return 1

    failed = 0
    for name, check in CHECKS:
        started = time.monotonic()
        try:
            detail = check(ctx)
        except CheckFailed as error:
            failed += 1
            print(f"FAIL  {name} ({time.monotonic() - started:.1f} s)\n      {error}", flush=True)
        except Exception as error:
            failed += 1
            print(f"ERROR {name} ({time.monotonic() - started:.1f} s)\n      {error!r}", flush=True)
        else:
            print(f"PASS  {name} ({time.monotonic() - started:.1f} s)\n      {detail}", flush=True)

    print(f"\n{len(CHECKS) - failed}/{len(CHECKS)} checks passed")
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())
