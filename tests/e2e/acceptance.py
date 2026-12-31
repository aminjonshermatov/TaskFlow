"""Shared helpers for the acceptance scenarios in tests/e2e (HTTP client, waiting, docker compose)."""

import argparse
import json
import subprocess
import time
import urllib.error
import urllib.parse
import urllib.request
from collections.abc import Iterator
from dataclasses import dataclass
from datetime import datetime, timezone
from http.client import HTTPResponse
from pathlib import Path
from typing import Any, Callable

TERMINAL_STATUSES = frozenset({"succeeded", "failed", "timed_out", "out_of_memory", "canceled", "lost"})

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

    def cancel(self, job_id: str) -> Response:
        return self.request("POST", f"/api/jobs/{job_id}/cancel")

    def log_history(self, job_id: str, limit: int = 1000) -> tuple[list[dict[str, Any]], int]:
        lines: list[dict[str, Any]] = []
        query: dict[str, Any] = {"limit": limit}
        pages = 0
        while True:
            response = self.request("GET", f"/api/jobs/{job_id}/logs?{urllib.parse.urlencode(query)}")
            expect(response.status == 200, f"GET logs of {job_id}: expected 200, got {response.status}: {response.body}")
            pages += 1
            lines = response.body["lines"] + lines
            cursor = response.body["nextBefore"]
            if cursor is None:
                return lines, pages
            query = {"limit": limit, "beforeAttempt": cursor["attempt"], "beforeSeq": cursor["seq"]}

    def workers(self) -> list[dict[str, Any]]:
        response = self.request("GET", "/api/workers")
        expect(response.status == 200, f"GET /api/workers: expected 200, got {response.status}: {response.body}")
        return response.body

    def open_sse(self, path: str, read_timeout: float = 30) -> "SseStream":
        request = urllib.request.Request(self._base_url + path, headers={"Accept": "text/event-stream"})
        try:
            response = urllib.request.urlopen(request, timeout=read_timeout)
        except urllib.error.HTTPError as error:
            with error:
                raise CheckFailed(f"GET {path}: expected 200, got {error.code}: {_parse_body(error.read())}") from None
        return SseStream(path, response)

    def is_ready(self) -> bool:
        try:
            return self.request("GET", "/healthz/ready").status == 200
        except (urllib.error.URLError, ConnectionError, TimeoutError):
            return False


@dataclass(frozen=True)
class SseEvent:
    type: str
    data: Any
    received_at: datetime


class SseStream:
    def __init__(self, path: str, response: HTTPResponse) -> None:
        self._path = path
        self._response = response
        content_type = response.headers.get("Content-Type", "")
        expect(content_type.startswith("text/event-stream"), f"GET {path}: expected text/event-stream, got {content_type}")

    def __enter__(self) -> "SseStream":
        return self

    def __exit__(self, *_: object) -> None:
        self._response.close()

    def events(self, timeout: float) -> Iterator[SseEvent]:
        deadline = time.monotonic() + timeout
        event_type: str | None = None
        data: list[str] = []
        while True:
            if time.monotonic() > deadline:
                raise CheckFailed(f"{self._path}: stream still open after {timeout:.0f} s")
            try:
                raw = self._response.readline()
            except TimeoutError:
                raise CheckFailed(f"{self._path}: nothing received for the socket read timeout") from None
            if not raw:
                return
            line = raw.decode().rstrip("\r\n")
            if line.startswith(":"):
                continue
            if line.startswith("event:"):
                event_type = line[len("event:"):].strip()
            elif line.startswith("data:"):
                data.append(line[len("data:"):].lstrip())
            elif not line and (event_type is not None or data):
                yield SseEvent(event_type or "message", json.loads("\n".join(data)) if data else None,
                               datetime.now(timezone.utc))
                event_type, data = None, []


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


def run(command: list[str], stdin: str | None = None, timeout: float = 30) -> subprocess.CompletedProcess[str]:
    return subprocess.run(command, input=stdin, cwd=REPO_ROOT, capture_output=True, text=True, timeout=timeout)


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


def base_parser(description: str | None) -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(description=description)
    parser.add_argument("--base-url",
                        help="coordinator URL, e.g. http://localhost:8081 "
                             f"(default: published port of the {COORDINATOR_SERVICE} service in docker compose)")
    parser.add_argument("--ready-timeout", type=float, default=120, help="seconds to wait for /healthz/ready")
    parser.add_argument("--job-timeout", type=float, default=60, help="seconds to wait for a job to finish")
    parser.add_argument("--request-timeout", type=float, default=5, help="seconds per HTTP request")
    return parser


def connect(args: argparse.Namespace) -> Api | None:
    try:
        base_url = args.base_url or wait_for(
            f"docker compose to publish port {COORDINATOR_CONTAINER_PORT} of {COORDINATOR_SERVICE}",
            published_coordinator_url, bool, args.ready_timeout, interval=1)
        api = Api(base_url, args.request_timeout)
        print(f"Waiting for {base_url}/healthz/ready ...", flush=True)
        wait_for("coordinator readiness", api.is_ready, bool, args.ready_timeout, interval=1)
        return api
    except CheckFailed as error:
        print(f"FAIL  {error}", flush=True)
        return None


def run_checks[C](checks: list[tuple[str, Callable[[C], str]]], ctx: C) -> int:
    failed = 0
    for name, check in checks:
        started = time.monotonic()
        try:
            detail = check(ctx)
        except CheckFailed as error:
            failed += 1
            details = "\n      ".join([str(error), *getattr(error, "__notes__", [])])
            print(f"FAIL  {name} ({time.monotonic() - started:.1f} s)\n      {details}", flush=True)
        except Exception as error:
            failed += 1
            details = "\n      ".join([repr(error), *getattr(error, "__notes__", [])])
            print(f"ERROR {name} ({time.monotonic() - started:.1f} s)\n      {details}", flush=True)
        else:
            print(f"PASS  {name} ({time.monotonic() - started:.1f} s)\n      {detail}", flush=True)

    print(f"\n{len(checks) - failed}/{len(checks)} checks passed")
    return 1 if failed else 0
