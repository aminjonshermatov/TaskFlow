#!/usr/bin/env python3
"""M8 acceptance scenario (spec §12, §17, issue #258): resources and cron triggers against the compose stack of this
repository started with `--profile full --scale worker=3 --scale coordinator=2`.

Nothing else may use the stack while the script runs. The checks stop and start the
workers and the coordinators (restored in `finally`), move `expires_at` of a resource back in Postgres and upload
1 GiB through the gateway. The base URL is the gateway, because upload URLs are signed for the host the client uses.
The cron checks take about 20 minutes.
"""

import hashlib
import secrets
import tarfile
import tempfile
import time
import urllib.error
import urllib.request
from dataclasses import dataclass, field
from datetime import datetime, timedelta, timezone
from io import BytesIO
from pathlib import Path
from typing import Any, Callable

from acceptance import (Api, CheckFailed, base_parser, connect, expect, parse_time, psql_scalar, run, run_checks,
                        wait_for, wait_for_terminal)

COORDINATORS = 2
WORKERS = 3
COORDINATOR_SERVICE = "coordinator"
WORKER_SERVICE = "worker"
GATEWAY_URL = "http://localhost:8080"
TASK_TIMEOUT_SECONDS = 60
GIB = 1 << 30
TAR_BLOCK = 512
CHUNK = 1 << 20
UNANSWERED_WITH_RESOURCES = "the job uses resources, so there are no urls"
CRON_WINDOW_MINUTES = 10
COORDINATOR_DOWNTIME = timedelta(minutes=5)
OVERLAP_JOB_SECONDS = 150


@dataclass
class Context:
    api: Api
    args: Any
    notes: list[str] = field(default_factory=list)


def sha256_hex(data: bytes) -> str:
    return hashlib.sha256(data).hexdigest()


def tar_of(files: dict[str, bytes]) -> bytes:
    buffer = BytesIO()
    with tarfile.open(fileobj=buffer, mode="w", format=tarfile.PAX_FORMAT) as archive:
        for name, content in files.items():
            info = tarfile.TarInfo(name)
            info.size = len(content)
            info.mode = 0o644
            archive.addfile(info, BytesIO(content))
    return buffer.getvalue()


def create_resource(ctx: Context, name: str, files: list[str], size: int, sha256: str,
                    ttl_days: int | None = None) -> dict[str, Any]:
    body: dict[str, Any] = {"name": name, "files": files, "size": size, "sha256": sha256}
    if ttl_days is not None:
        body["ttlDays"] = ttl_days
    response = ctx.api.request("POST", "/api/resources", body)
    expect(response.status == 201, f"POST /api/resources {name}: expected 201, got {response.status}: {response.body}")
    return response.body


def put_upload(upload: dict[str, Any], data: Any, size: int) -> None:
    request = urllib.request.Request(upload["url"], data=data, method=upload["method"],
                                     headers={**upload["headers"], "Content-Length": str(size)})
    try:
        with urllib.request.urlopen(request, timeout=600) as response:
            expect(response.status in (200, 201), f"upload PUT: expected 200, got {response.status}")
    except urllib.error.HTTPError as error:
        with error:
            raise CheckFailed(f"upload PUT: {error.code} {error.read()[:300]!r}") from None


def complete(ctx: Context, resource_id: str) -> dict[str, Any]:
    response = ctx.api.request("POST", f"/api/resources/{resource_id}/complete")
    expect(response.status == 200,
           f"complete of {resource_id}: expected 200, got {response.status}: {response.body}")
    expect(response.body["status"] == "ready", f"resource {resource_id} is not ready: {response.body}")
    return response.body


def upload_small(ctx: Context, name: str, files: dict[str, bytes], ttl_days: int | None = None) -> dict[str, Any]:
    archive = tar_of(files)
    created = create_resource(ctx, name, list(files), len(archive), sha256_hex(archive), ttl_days)
    put_upload(created["upload"], archive, len(archive))
    return complete(ctx, created["resource"]["id"])


class NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, *_: Any) -> None:
        return None


def content_location(ctx: Context, resource_id: str) -> str:
    opener = urllib.request.build_opener(NoRedirect)
    try:
        opener.open(f"{ctx.args.base_url}/api/resources/{resource_id}/content", timeout=ctx.args.request_timeout)
    except urllib.error.HTTPError as error:
        with error:
            expect(error.code == 302, f"content of {resource_id}: expected 302, got {error.code}")
            return error.headers["Location"]
    raise CheckFailed(f"content of {resource_id}: expected 302, got 200")


def job_body(command: str, retry: dict[str, Any] | None = None, inputs: list[dict[str, Any]] | None = None,
             timeout_seconds: int = TASK_TIMEOUT_SECONDS) -> dict[str, Any]:
    body: dict[str, Any] = {"command": command, "timeoutSeconds": timeout_seconds}
    if retry is not None:
        body["retry"] = retry
    if inputs is not None:
        body["inputs"] = inputs
    return body


def stdout_by_attempt(ctx: Context, job_id: str) -> dict[int, list[str]]:
    lines, _ = ctx.api.log_history(job_id)
    by_attempt: dict[int, list[str]] = {}
    for line in lines:
        if line["stream"] == "stdout":
            by_attempt.setdefault(line["attempt"], []).append(line["text"])
    return by_attempt


def wait_for_output(ctx: Context, job_id: str, predicate: Callable[[dict[int, list[str]]], bool],
                    description: str) -> dict[int, list[str]]:
    return wait_for(f"job {job_id}: {description}", lambda: stdout_by_attempt(ctx, job_id), predicate,
                    ctx.args.job_timeout, interval=1)


def compose(*args: str, timeout: float = 240) -> None:
    result = run(["docker", "compose", "--profile", "full", *args], timeout=timeout)
    expect(result.returncode == 0, f"docker compose {' '.join(args)} failed: {result.stderr.strip()}")


def running_containers(service: str) -> int:
    listed = run(["docker", "compose", "ps", "-q", "--status", "running", service])
    expect(listed.returncode == 0, f"docker compose ps {service} failed: {listed.stderr.strip()}")
    return len(listed.stdout.split())


def wait_ready(ctx: Context) -> None:
    wait_for("API readiness through the gateway", ctx.api.is_ready, bool, ctx.args.ready_timeout, interval=1)


def restore_stack(ctx: Context) -> None:
    compose("up", "-d", "--no-recreate", "--scale", f"{COORDINATOR_SERVICE}={COORDINATORS}",
            "--scale", f"{WORKER_SERVICE}={WORKERS}", COORDINATOR_SERVICE, WORKER_SERVICE)
    wait_ready(ctx)
    wait_for(f"{WORKERS} live workers", ctx.api.workers, lambda w: len(w) == WORKERS, 90, interval=1)


def check_stack(ctx: Context) -> str:
    coordinators = running_containers(COORDINATOR_SERVICE)
    workers = running_containers(WORKER_SERVICE)
    expect(coordinators == COORDINATORS, f"expected {COORDINATORS} running coordinators, got {coordinators}")
    expect(workers == WORKERS, f"expected {WORKERS} running workers, got {workers}")
    triggers = ctx.api.request("GET", "/api/triggers")
    expect(triggers.status == 200, f"GET /api/triggers: expected 200, got {triggers.status}: {triggers.body}")
    if triggers.body:
        ctx.notes.append(f"{len(triggers.body)} other trigger(s) on the stack; the cron checks count only their own")
    return f"{coordinators} coordinators, {workers} workers"


def check_parent_outputs(ctx: Context) -> str:
    nonce = secrets.token_hex(6)
    no_inputs = 'test ! -e inputs && { [ -z "${TASKFLOW_INPUTS:-}" ] || ! grep -q resourceId "$TASKFLOW_INPUTS"; }'
    tasks = [
        {"key": "build", "command": f"mkdir -p dist && echo built-{nonce} > dist/app.txt",
         "timeoutSeconds": TASK_TIMEOUT_SECONDS, "outputs": [{"name": "dist", "path": "dist"}]},
        {"key": "test", "command": f"mkdir -p out && echo report-{nonce} > out/report.txt && exit 1",
         "timeoutSeconds": TASK_TIMEOUT_SECONDS, "outputs": [{"name": "report", "path": "out/report.txt"}]},
        {"key": "report", "dependsOn": ["build", "test"], "triggerRule": "all_done",
         "command": (f"grep -qx report-{nonce} inputs/test/report.txt && grep -qx built-{nonce} inputs/build/dist/app.txt"
                     ' && grep -q \'"parentStatus": *"failed"\' "$TASKFLOW_INPUTS" && find inputs -type f | sort'),
         "timeoutSeconds": TASK_TIMEOUT_SECONDS},
        {"key": "quiet", "dependsOn": ["build", "test"], "triggerRule": "all_done", "parentOutputs": "none",
         "command": no_inputs, "timeoutSeconds": TASK_TIMEOUT_SECONDS},
    ]
    response = ctx.api.request("POST", "/api/runs", {"name": f"m8-outputs-{nonce}", "tasks": tasks})
    expect(response.status == 201, f"POST /api/runs: expected 201, got {response.status}: {response.body}")
    run_id = response.body["id"]
    finished = wait_for(f"run {run_id} to finish", lambda: ctx.api.request("GET", f"/api/runs/{run_id}").body,
                        lambda r: r["status"] in ("succeeded", "failed", "canceled"), ctx.args.job_timeout * 2,
                        interval=0.5)
    statuses = {t["key"]: t["status"] for t in finished["tasks"]}
    expect(statuses == {"build": "succeeded", "test": "failed", "report": "succeeded", "quiet": "succeeded"},
           f"run {run_id}: unexpected task statuses {statuses}")
    report_job = next(t["jobId"] for t in finished["tasks"] if t["key"] == "report")
    wait_for_output(ctx, report_job,
                    lambda out: out.get(1) == ["inputs/build/dist/app.txt", "inputs/test/report.txt"],
                    "logs list the inputs of both parents")
    return f"run {run_id}: report (all_done) read the failed test's report and build's dist; quiet got no inputs"


def check_retry_same_bytes(ctx: Context) -> str:
    blob = secrets.token_bytes(4 * CHUNK)
    resource = upload_small(ctx, f"m8-blob-{secrets.token_hex(4)}", {"blob.bin": blob})
    job = ctx.api.submit_job(job_body(
        'sha256sum inputs/blob.bin | cut -d" " -f1; test "$TASKFLOW_ATTEMPT" -gt 1',
        retry={"maxAttempts": 2, "retryOn": ["failed"], "backoffSeconds": 0},
        inputs=[{"resourceId": resource["id"]}]))
    final = wait_for_terminal(ctx.api, job["id"], ctx.args.job_timeout * 2)
    expect(final["status"] == "succeeded", f"job {job['id']}: expected succeeded, got {final['status']}")
    expected = sha256_hex(blob)
    wait_for_output(ctx, job["id"], lambda out: out == {1: [expected], 2: [expected]},
                    f"both attempts print sha256 {expected}")
    workers = [attempt["workerId"] for attempt in final["attempts"]]
    return f"job {job['id']}: both attempts ({', '.join(workers)}) read sha256 {expected[:12]}… of the uploaded file"


def check_no_start_without_saga(ctx: Context) -> str:
    resource = upload_small(ctx, f"m8-gate-{secrets.token_hex(4)}", {"gate.txt": b"gate\n"})
    marker = f"RAN-{secrets.token_hex(6)}"
    job_id = ""
    try:
        compose("stop", WORKER_SERVICE)
        job_id = ctx.api.submit_job(job_body(
            f"echo {marker}", retry={"maxAttempts": 2, "retryOn": ["lost"], "backoffSeconds": 0},
            inputs=[{"resourceId": resource["id"]}]))["id"]
        wait_for(f"job {job_id} queued", lambda: ctx.api.get_job(job_id), lambda j: j["status"] == "queued",
                 ctx.args.job_timeout)
        compose("stop", COORDINATOR_SERVICE)
        started = datetime.now(timezone.utc)
        compose("up", "-d", "--no-recreate", "--scale", f"{WORKER_SERVICE}=1", WORKER_SERVICE)

        def worker_logs() -> str:
            logs = run(["docker", "compose", "logs", "--since", started.isoformat(), WORKER_SERVICE])
            return logs.stdout + logs.stderr

        logs = wait_for("the worker to give up waiting for the saga", worker_logs,
                        lambda text: UNANSWERED_WITH_RESOURCES in text.lower(), 90, interval=2)
        expect(marker not in logs, f"job {job_id}: the command ran without an answer of the saga")
    finally:
        restore_stack(ctx)
    final = wait_for_terminal(ctx.api, job_id, ctx.args.job_timeout * 2)
    attempts = [(a["attempt"], a["result"]) for a in final["attempts"]]
    expect(final["status"] == "succeeded" and attempts[0] == (1, "lost"),
           f"job {job_id}: expected attempt 1 lost and a successful retry, got {final['status']} {attempts}")
    output = wait_for_output(ctx, job_id, lambda out: marker in out.get(2, []), "the retry prints the marker")
    expect(output.get(1) is None, f"job {job_id}: attempt 1 printed {output.get(1)}")
    return f"job {job_id}: without coordinators the worker did not run it (attempt 1 lost), the retry ran"


def check_big_resource(ctx: Context) -> str:
    payload = GIB - 3 * TAR_BLOCK
    with tempfile.TemporaryDirectory() as directory:
        path = Path(directory) / "big.tar"
        digest = hashlib.sha256()
        with path.open("wb") as file:
            info = tarfile.TarInfo("big.bin")
            info.size = payload
            info.mode = 0o644
            header = info.tobuf(format=tarfile.USTAR_FORMAT)
            file.write(header)
            digest.update(header)
            remaining = payload
            while remaining > 0:
                chunk = secrets.token_bytes(min(CHUNK, remaining))
                file.write(chunk)
                digest.update(chunk)
                remaining -= len(chunk)
            tail = b"\0" * (2 * TAR_BLOCK)
            file.write(tail)
            digest.update(tail)
        size = path.stat().st_size
        expect(size == GIB, f"archive is {size} bytes, expected {GIB}")
        sha256 = digest.hexdigest()
        created = create_resource(ctx, f"m8-big-{secrets.token_hex(4)}", ["big.bin"], size, sha256)
        resource_id = created["resource"]["id"]
        started = time.monotonic()
        with path.open("rb") as file:
            put_upload(created["upload"], file, size)
        uploaded = time.monotonic() - started
    ready = complete(ctx, resource_id)
    expect((ready["size"], ready["sha256"]) == (GIB, sha256), f"resource {resource_id}: {ready}")

    started = time.monotonic()
    download = hashlib.sha256()
    received = 0
    with urllib.request.urlopen(content_location(ctx, resource_id), timeout=600) as response:
        while chunk := response.read(CHUNK):
            download.update(chunk)
            received += len(chunk)
    downloaded = time.monotonic() - started
    expect((received, download.hexdigest()) == (GIB, sha256), f"resource {resource_id}: downloaded other bytes")
    deleted = ctx.api.request("DELETE", f"/api/resources/{resource_id}")
    expect(deleted.status == 204, f"DELETE of {resource_id}: expected 204, got {deleted.status}: {deleted.body}")
    return f"1 GiB up in {uploaded:.0f} s and down in {downloaded:.0f} s, sha256 matches"


def check_expired_resource_swept(ctx: Context) -> str:
    resource = upload_small(ctx, f"m8-expired-{secrets.token_hex(4)}", {"old.txt": b"old\n"}, ttl_days=1)
    location = content_location(ctx, resource["id"])
    psql_scalar("update resources set expires_at = now() - interval '1 minute' where id = :'id'", id=resource["id"])
    wait_for(f"resource {resource['id']} to be swept",
             lambda: ctx.api.request("GET", f"/api/resources/{resource['id']}").status, lambda s: s == 404,
             ctx.args.sweep_timeout, interval=2)

    def object_status() -> int:
        try:
            with urllib.request.urlopen(location, timeout=ctx.args.request_timeout) as response:
                return response.status
        except urllib.error.HTTPError as error:
            with error:
                return error.code

    status = wait_for("the object to leave the bucket", object_status, lambda s: s == 404, 30, interval=1)
    return f"resource {resource['id']}: row gone, object answers {status}"


def trigger(ctx: Context, name: str, overlap: str, command: str, timeout_seconds: int) -> dict[str, Any]:
    response = ctx.api.request("POST", "/api/triggers", {
        "name": name, "cron": "* * * * *", "overlap": overlap,
        "job": {"command": command, "timeoutSeconds": timeout_seconds},
    })
    expect(response.status == 201, f"POST /api/triggers: expected 201, got {response.status}: {response.body}")
    return response.body


def fires(ctx: Context, trigger_id: str) -> list[dict[str, Any]]:
    response = ctx.api.request("GET", f"/api/triggers/{trigger_id}/fires?limit=200")
    expect(response.status == 200, f"fires of {trigger_id}: expected 200, got {response.status}: {response.body}")
    return list(reversed(response.body["items"]))


def trigger_jobs(trigger_id: str) -> list[tuple[str, str]]:
    rows = psql_scalar("select correlation_id || ' ' || idempotency_key from jobs where trigger_id = :'id' "
                       "order by created_at", id=trigger_id)
    return [tuple(row.split(" ", 1)) for row in rows.splitlines() if row]  # type: ignore[misc]


def minute_floor(instant: datetime) -> datetime:
    return instant.replace(second=0, microsecond=0)


def sleep_until(instant: datetime) -> None:
    while (left := (instant - datetime.now(timezone.utc)).total_seconds()) > 0:
        time.sleep(min(left, 10))


def delete_trigger(ctx: Context, trigger_id: str) -> None:
    ctx.api.request("DELETE", f"/api/triggers/{trigger_id}")


def check_cron_exactly_once(ctx: Context) -> str:
    created = trigger(ctx, f"m8-every-minute-{secrets.token_hex(4)}", "allow", "true", 30)
    trigger_id = created["id"]
    try:
        window_start = parse_time(created["nextFireAt"])
        window_end = window_start + timedelta(minutes=CRON_WINDOW_MINUTES)
        sleep_until(window_end + timedelta(seconds=20))
        in_window = [f for f in fires(ctx, trigger_id) if window_start <= parse_time(f["scheduledAt"]) < window_end]
        scheduled = [parse_time(f["scheduledAt"]) for f in in_window]
        expect(scheduled == [window_start + timedelta(minutes=i) for i in range(CRON_WINDOW_MINUTES)],
               f"trigger {trigger_id}: fires in the window {[s.isoformat() for s in scheduled]}")
        expect(all(f["outcome"] == "created" and f["missed"] == 0 for f in in_window),
               f"trigger {trigger_id}: not every fire created a job: {in_window}")
        late = max((parse_time(f["firedAt"]) - parse_time(f["scheduledAt"])).total_seconds() for f in in_window)
        jobs = trigger_jobs(trigger_id)
        keys = {key for _, key in jobs}
        expect(len(keys) == len(jobs), f"trigger {trigger_id}: duplicate idempotency keys {jobs}")
        expect(len([f for f in fires(ctx, trigger_id) if f["outcome"] == "created"]) == len(jobs),
               f"trigger {trigger_id}: {len(jobs)} jobs for the created fires")

        compose("stop", COORDINATOR_SERVICE)
        stopped_at = datetime.now(timezone.utc)
        try:
            sleep_until(stopped_at + COORDINATOR_DOWNTIME)
        finally:
            restore_stack(ctx)
        restarted_at = datetime.now(timezone.utc)
        next_regular = minute_floor(restarted_at) + timedelta(minutes=1)
        sleep_until(next_regular + timedelta(seconds=20))
        after = [f for f in fires(ctx, trigger_id) if parse_time(f["firedAt"]) > stopped_at]
        expect(len(after) >= 2, f"trigger {trigger_id}: fires after the restart {after}")
        catch_up, regular = after[0], after[1]
        expect(parse_time(catch_up["scheduledAt"]) <= restarted_at and catch_up["missed"] >= 4,
               f"trigger {trigger_id}: expected one catch-up fire for the downtime, got {catch_up}")
        expect(parse_time(regular["scheduledAt"]) > restarted_at - timedelta(minutes=1) and regular["missed"] == 0,
               f"trigger {trigger_id}: the next fire is not on schedule: {regular}")
        expect(len({key for _, key in trigger_jobs(trigger_id)}) == len(trigger_jobs(trigger_id)),
               f"trigger {trigger_id}: duplicate jobs after the restart")
    finally:
        delete_trigger(ctx, trigger_id)
    return (f"{CRON_WINDOW_MINUTES} fires in {CRON_WINDOW_MINUTES} minutes with {COORDINATORS} coordinators "
            f"(at most {late:.1f} s late), no duplicate jobs; after {COORDINATOR_DOWNTIME.seconds // 60} min down: "
            f"one catch-up for {catch_up['scheduledAt']} with missed={catch_up['missed']}, then {regular['scheduledAt']}")


def check_overlap_skip(ctx: Context) -> str:
    created = trigger(ctx, f"m8-overlap-{secrets.token_hex(4)}", "skip", f"sleep {OVERLAP_JOB_SECONDS}",
                      OVERLAP_JOB_SECONDS + 60)
    trigger_id = created["id"]
    try:
        first_fire = parse_time(created["nextFireAt"])
        sleep_until(first_fire + timedelta(seconds=OVERLAP_JOB_SECONDS + 80))
        history = fires(ctx, trigger_id)
        outcomes = [f["outcome"] for f in history]
        expect(outcomes[:3] == ["created", "skipped_overlap", "skipped_overlap"] and "created" in outcomes[3:],
               f"trigger {trigger_id}: unexpected outcomes {outcomes}")
        jobs = [ctx.api.get_job(job_id) for job_id, _ in trigger_jobs(trigger_id)]
        for earlier, later in zip(jobs, jobs[1:]):
            finished = parse_time(earlier["finishedAt"]) if earlier.get("finishedAt") else None
            expect(finished is not None and parse_time(later["createdAt"]) >= finished,
                   f"trigger {trigger_id}: job {later['id']} was created while {earlier['id']} was running")
    finally:
        delete_trigger(ctx, trigger_id)
        for job_id, _ in trigger_jobs(trigger_id):
            ctx.api.cancel(job_id)
    return f"trigger {trigger_id}: {' → '.join(outcomes)}; no job started while the previous one ran"


CHECKS: list[tuple[str, Callable[[Context], str]]] = [
    ("0. stack: 2 coordinators, 3 workers", check_stack),
    ("1. all_done child gets the failed parent's report and the successful parent's output; parentOutputs none — nothing",
     check_parent_outputs),
    ("2. a retried attempt downloads the same bytes (sha256)", check_retry_same_bytes),
    ("3. a job with inputs does not start without an answer of the saga", check_no_start_without_saga),
    ("4. a 1 GiB resource is uploaded and downloaded through the API", check_big_resource),
    ("5. an expired resource is removed by the sweep", check_expired_resource_swept),
    ("6. every-minute trigger with 2 coordinators: exactly 10 runs in 10 minutes; 5 minutes down — one catch-up",
     check_cron_exactly_once),
    ("7. overlap: skip does not start a second job while the first runs", check_overlap_skip),
]


def main() -> int:
    parser = base_parser(__doc__)
    parser.set_defaults(base_url=GATEWAY_URL)
    parser.add_argument("--only", help="comma-separated numbers of the checks to run, e.g. 0,1,2")
    parser.add_argument("--sweep-timeout", type=float, default=150, help="seconds to wait for the resource sweep")
    args = parser.parse_args()
    api = connect(args)
    if api is None:
        return 1
    ctx = Context(api, args)
    selected = CHECKS if args.only is None else [
        check for check in CHECKS if check[0].split(".", 1)[0] in args.only.split(",")]
    result = run_checks(selected, ctx)
    for note in ctx.notes:
        print(f"NOTE  {note}")
    return result


if __name__ == "__main__":
    raise SystemExit(main())
