#!/usr/bin/env python3
"""M10 acceptance scenario (spec §12, §19, issue #306): the worker against the compose stack of this repository
started with `--profile full --scale worker=3 --scale coordinator=2`. The stack must be idle.

The window of the terminal, the kept sandbox and the pause in the browser are covered by the UI e2e tests
`18-terminal`, `19-kept-sandbox` and `20-pause`, run against the same stack. To see old logs move to the storage
the script moves `archived_at` of its own job eight days back in Postgres and restarts one coordinator: the cleanup
runs at the start and then once an hour. Every job still running at the end is canceled.
"""

import hashlib
import io
import re
import secrets
import tarfile
import time
import urllib.request
from collections.abc import Callable
from dataclasses import dataclass, field
from typing import Any

from acceptance import (Api, attempt_leftovers, base_parser, connect, expect, has_started_attempt, is_terminal,
                        psql_scalar, run, run_checks, single_attempt, wait_for, wait_for_terminal, worker_container)
from terminal_client import open_terminal, request_terminal

COORDINATORS = 2
WORKERS = 3
GATEWAY_URL = "http://localhost:8080"
TASK_TIMEOUT_SECONDS = 120
CANCEL_BUDGET_SECONDS = 2
OLD_LINES = 2500
JOBS_CGROUP = "/sys/fs/cgroup/jobs"
CACHE_DIR = "/var/lib/taskflow/cache"


@dataclass
class Context:
    api: Api
    args: Any
    jobs: list[str] = field(default_factory=list)


def submit(ctx: Context, command: str, **fields: Any) -> str:
    job = ctx.api.submit_job({"command": command, "timeoutSeconds": TASK_TIMEOUT_SECONDS, **fields})
    ctx.jobs.append(job["id"])
    return job["id"]


def running_job(ctx: Context, command: str, **fields: Any) -> str:
    job_id = submit(ctx, f"echo up; {command}", **fields)
    wait_for(f"job {job_id} to start its command", lambda: stdout_of(ctx, job_id), bool, ctx.args.job_timeout)
    return job_id


def finished(ctx: Context, job_id: str, status: str) -> dict[str, Any]:
    job = wait_for_terminal(ctx.api, job_id, ctx.args.job_timeout)
    expect(job["status"] == status, f"job {job_id}: expected {status}, got {job['status']}: {job['attempts']}")
    return job


def stdout_of(ctx: Context, job_id: str) -> list[str]:
    lines, _ = ctx.api.log_history(job_id)
    return [line["text"] for line in lines if line["stream"] == "stdout"]


def cancel_all(ctx: Context, job_ids: list[str]) -> None:
    for job_id in job_ids:
        ctx.api.cancel(job_id)
    for job_id in job_ids:
        wait_for_terminal(ctx.api, job_id, ctx.args.job_timeout)


def cancel_within_budget(ctx: Context, job_id: str) -> float:
    started = time.monotonic()
    response = ctx.api.cancel(job_id)
    expect(response.status == 202, f"cancel of {job_id}: expected 202, got {response.status}: {response.body}")
    job = wait_for(f"job {job_id} to be canceled", lambda: ctx.api.get_job(job_id), is_terminal,
                   ctx.args.job_timeout, interval=0.05)
    took = time.monotonic() - started
    expect(job["status"] == "canceled", f"job {job_id}: expected canceled, got {job['status']}")
    expect(took <= CANCEL_BUDGET_SECONDS, f"cancel took {took:.2f} s, the budget is {CANCEL_BUDGET_SECONDS} s")
    leftovers = attempt_leftovers(job_id, single_attempt(job))
    expect(not leftovers, f"left after the cancel: {leftovers}")
    return took


def in_container(container: str, *command: str) -> str:
    result = run(["docker", "exec", container, *command])
    expect(result.returncode == 0, f"{' '.join(command)} in {container[:12]} failed: {result.stderr.strip()}")
    return result.stdout


def running_containers(service: str) -> list[str]:
    listed = run(["docker", "compose", "ps", "-q", "--status", "running", service])
    expect(listed.returncode == 0, f"docker compose ps {service} failed: {listed.stderr.strip()}")
    return listed.stdout.split()


def check_stack(ctx: Context) -> str:
    coordinators, workers = len(running_containers("coordinator")), len(running_containers("worker"))
    expect((coordinators, workers) == (COORDINATORS, WORKERS),
           f"expected {COORDINATORS} coordinators and {WORKERS} workers, got {coordinators} and {workers}")
    live = wait_for(f"{WORKERS} live workers without jobs", ctx.api.workers,
                    lambda w: len(w) == WORKERS and not any(worker["runningJobIds"] for worker in w), 30, interval=1)
    return f"{coordinators} coordinators, {workers} workers, slots: {[worker['slots'] for worker in live]}"


def check_slots(ctx: Context) -> str:
    slots = {worker["id"]: worker["slots"] for worker in ctx.api.workers()}
    capacity = sum(slots.values())
    expect(min(slots.values()) > 1, f"a worker with one slot shows nothing: {slots}")
    jobs = [submit(ctx, "cat /proc/self/cgroup; exec sleep 100", memoryMiB=64) for _ in range(capacity)]
    live = wait_for(f"all {capacity} slots to be busy", ctx.api.workers,
                    lambda ws: all(len(w["runningJobIds"]) == w["slots"] for w in ws), ctx.args.job_timeout, interval=0.5)
    extra = submit(ctx, "true")

    for worker in live:
        ids = set(worker["runningJobIds"])
        expect(ids <= set(jobs), f"worker {worker['id']} runs jobs of somebody else: {ids - set(jobs)}")
        listing = in_container(worker_container(worker["id"]), "sh", "-c",
                               f"for d in {JOBS_CGROUP}/*/; do for p in $(cat $d/command/cgroup.procs); do echo $d $p; done; done")
        owners = [(line.split()[0].rstrip("/").rsplit("/", 1)[1], line.split()[1]) for line in listing.splitlines()]
        expect({owner for owner, _ in owners} == {f"{job_id}-1" for job_id in ids},
               f"attempt cgroups on {worker['id']}: {owners}, running: {ids}")
        expect(len({pid for _, pid in owners}) == len(owners), f"a process is in two cgroups: {owners}")
    for job_id in jobs:
        paths = wait_for(f"cgroup path of {job_id}", lambda: stdout_of(ctx, job_id), bool, ctx.args.job_timeout)
        expect(paths[0].endswith(f"/{job_id}-1/command"), f"job {job_id} sees its cgroup as {paths[0]}")

    waiting = ctx.api.get_job(extra)
    expect(waiting["status"] == "queued" and not has_started_attempt(waiting),
           f"job {extra} beyond the slots: {waiting['status']}")
    cancel_all(ctx, jobs[:1])
    finished(ctx, extra, "succeeded")
    cancel_all(ctx, jobs[1:])
    return (f"{capacity} jobs at once on {len(slots)} workers ({'/'.join(map(str, slots.values()))} slots), "
            "a cgroup for each; one more job waited in the queue for a free slot")


def check_out_of_memory(ctx: Context) -> str:
    workers = ctx.api.workers()
    enough_for_every_worker = sum(w["slots"] for w in workers) - min(w["slots"] for w in workers) + 1
    neighbours = [submit(ctx, "for i in $(seq 100); do echo $i; sleep 0.1; done", memoryMiB=64)
                  for _ in range(enough_for_every_worker)]
    wait_for("the neighbours to run", lambda: [ctx.api.get_job(job_id)["status"] for job_id in neighbours],
             lambda statuses: all(status == "running" for status in statuses), ctx.args.job_timeout)
    greedy = submit(ctx, "head -c 200M /dev/zero | tail -c 200M | wc -c; echo survived", memoryMiB=64,
                    retry={"maxAttempts": 3, "retryOn": ["failed", "timed_out", "lost"], "backoffSeconds": 0})

    attempt = single_attempt(finished(ctx, greedy, "out_of_memory"))
    expect(attempt["result"] == "out_of_memory", f"attempt of {greedy}: {attempt}")
    expect("survived" not in stdout_of(ctx, greedy), "a part of the attempt outlived the memory limit")
    expect(not attempt_leftovers(greedy, attempt), f"job {greedy} left something behind")
    done = [finished(ctx, job_id, "succeeded") for job_id in neighbours]
    beside = [job["id"] for job in done if single_attempt(job)["workerId"] == attempt["workerId"]]
    expect(bool(beside), f"no neighbour on worker {attempt['workerId']}")
    for job_id in neighbours:
        output = wait_for(f"output of {job_id}", lambda: stdout_of(ctx, job_id), lambda out: len(out) == 100,
                          ctx.args.job_timeout)
        expect(output == [str(i) for i in range(1, 101)], f"output of the neighbour {job_id}: {output}")
    return (f"job {greedy}: out_of_memory at 64 MiB, one attempt out of 3; {len(beside)} neighbours on the same worker "
            "succeeded with all their output")


def check_old_logs(ctx: Context) -> str:
    job_id = submit(ctx, f"for i in $(seq {OLD_LINES}); do echo \"$TASKFLOW_ATTEMPT-$i\"; done; exit 1",
                    retry={"maxAttempts": 2, "retryOn": ["failed"], "backoffSeconds": 0})
    finished(ctx, job_id, "failed")
    before, pages = wait_for("the whole log in Postgres", lambda: ctx.api.log_history(job_id),
                             lambda history: len(history[0]) == 2 * OLD_LINES, ctx.args.job_timeout, interval=0.5)
    wait_for("the end marks of both attempts",
             lambda: psql_scalar("select count(*) from job_log_batches where job_id = :'id' and is_last", id=job_id),
             lambda count: count == "2", ctx.args.job_timeout, interval=0.5)

    psql_scalar("update job_log_batches set archived_at = archived_at - interval '8 days' "
                "where job_id = :'id' and attempt = 1", id=job_id)
    coordinator = running_containers("coordinator")[0]
    restarted = run(["docker", "restart", coordinator], timeout=90)
    expect(restarted.returncode == 0, f"docker restart {coordinator} failed: {restarted.stderr.strip()}")
    where = wait_for(
        "attempt 1 to move to the storage",
        lambda: psql_scalar("select (select count(*) from job_log_batches where job_id = :'id' and attempt = 1) || ' ' "
                            "|| (select count(*) from job_log_batches where job_id = :'id' and attempt = 2) || ' ' "
                            "|| (select count(*) from job_log_segments where job_id = :'id' and attempt = 1 and size > 0)",
                            id=job_id).split(),
        lambda counts: counts[0] == "0" and counts[2] == "1", 60, interval=1)
    expect(where[1] != "0", f"attempt 2 is fresh and must stay in Postgres: {where}")
    wait_for("API readiness", ctx.api.is_ready, bool, ctx.args.ready_timeout, interval=1)

    after, pages_after = ctx.api.log_history(job_id)
    expect(after == before, f"the history changed: {len(before)} lines before, {len(after)} after")
    expect(pages_after == pages and pages > 1, f"pages before {pages}, after {pages_after}")
    return (f"job {job_id}: attempt 1 is read from the storage and attempt 2 from Postgres, "
            f"the same {len(after)} lines in {pages_after} pages as before")


def upload(ctx: Context, name: str, files: dict[str, bytes]) -> tuple[str, str]:
    buffer = io.BytesIO()
    with tarfile.open(fileobj=buffer, mode="w", format=tarfile.PAX_FORMAT) as archive:
        for path, content in files.items():
            info = tarfile.TarInfo(path)
            info.size = len(content)
            archive.addfile(info, io.BytesIO(content))
    data = buffer.getvalue()
    digest = hashlib.sha256(data).hexdigest()
    created = ctx.api.request("POST", "/api/resources",
                              {"name": name, "files": list(files), "size": len(data), "sha256": digest, "ttlDays": 1})
    expect(created.status == 201, f"POST /api/resources: expected 201, got {created.status}: {created.body}")
    target = created.body["upload"]
    with urllib.request.urlopen(urllib.request.Request(
            target["url"], data=data, method=target["method"], headers=target["headers"]), timeout=60) as response:
        expect(response.status in (200, 201), f"upload PUT: {response.status}")
    resource_id = created.body["resource"]["id"]
    ready = ctx.api.request("POST", f"/api/resources/{resource_id}/complete")
    expect(ready.status == 200, f"complete of {resource_id}: {ready.status}: {ready.body}")
    return resource_id, digest


def check_cache(ctx: Context) -> str:
    content = secrets.token_bytes(1024 * 1024)
    resource_id, digest = upload(ctx, f"m10-cache-{secrets.token_hex(4)}", {"blob.bin": content})
    archives: dict[str, tuple[str, str]] = {}
    try:
        for number in range(1, WORKERS + 2):
            job_id = submit(ctx, "sha256sum inputs/blob.bin", inputs=[{"resourceId": resource_id}])
            worker_id = single_attempt(finished(ctx, job_id, "succeeded"))["workerId"]
            output = wait_for(f"output of {job_id}", lambda: stdout_of(ctx, job_id), bool, ctx.args.job_timeout)
            expect(output[0].startswith(hashlib.sha256(content).hexdigest()), f"job {job_id} read {output}")
            inode, used_at = in_container(worker_container(worker_id), "stat", "-c", "%i|%y",
                                          f"{CACHE_DIR}/{digest}.tar").strip().split("|")
            if worker_id in archives:
                first_inode, first_used_at = archives[worker_id]
                expect(inode == first_inode, f"worker {worker_id} stored the archive again: {first_inode} -> {inode}")
                expect(used_at > first_used_at, f"worker {worker_id} did not use the archive of the cache: {used_at}")
                return (f"job {number} came to worker {worker_id} again and used the same archive of its cache "
                        f"({digest[:12]}…), not a new download")
            archives[worker_id] = (inode, used_at)
    finally:
        ctx.api.request("DELETE", f"/api/resources/{resource_id}")
    raise AssertionError("unreachable: more jobs than workers")


def check_terminal(ctx: Context) -> str:
    job_id = running_job(ctx, "echo from-the-job > note.txt; echo in-tmp > /tmp/probe; exec sleep 100")
    with open_terminal(ctx.args.base_url, job_id) as terminal:
        terminal.type("PS1=; stty -echo; echo re''ady\r")
        terminal.until("ready\r\n")
        terminal.type("ps -e -o args=; cat note.txt /tmp/probe; echo do''ne\r")
        seen = terminal.until("done\r\n")
        for expected in ("sleep 100", "from-the-job", "in-tmp"):
            expect(expected in seen, f"no {expected!r} in the terminal: {seen!r}")

        terminal.type("sh -c 'echo wait\"\"ing; exec sleep 99'\r")
        terminal.until("waiting\r\n")
        terminal.type("\x03")
        terminal.type("echo code=$?\r")
        interrupted = re.search(r"code=(\d+)", terminal.until("code=") + terminal.until("\r\n"))
        expect(interrupted is not None and interrupted[1] == "130", f"Ctrl+C: {interrupted}")

        sizes = []
        for columns, rows in ((100, 30), (77, 22)):
            terminal.resize(columns, rows)
            terminal.type("echo si''ze $(stty size)\r")
            terminal.until("size ")
            sizes.append(terminal.until("\r\n").strip())
        expect(sizes == ["30 100", "22 77"], f"window sizes in the shell: {sizes}")
        opened_at = single_attempt(ctx.api.get_job(job_id))["terminalOpenedAt"]
        expect(opened_at is not None, "the attempt has no terminalOpenedAt")
    cancel_all(ctx, [job_id])
    return "the shell sees the processes, the workdir and /tmp of the job; Ctrl+C → 130; resize 30x100 → 22x77"


def check_cancel_with_terminal(ctx: Context) -> str:
    job_id = running_job(ctx, "exec sleep 60")
    with open_terminal(ctx.args.base_url, job_id) as terminal:
        terminal.type("echo re''ady\r")
        terminal.until("ready\r\n")
        took = cancel_within_budget(ctx, job_id)
        closed = terminal.until_closed()
    expect((closed.code, closed.reason) == (1000, "attempt-finished"), f"the terminal closed with {closed}")
    return f"canceled in {took:.2f} s, the terminal closed with attempt-finished, nothing is left on the worker"


def check_origin(ctx: Context) -> str:
    job_id = running_job(ctx, "exec sleep 60")
    answers = {}
    for origin in ("http://evil.example", "null", None):
        status, terminal = request_terminal(ctx.args.base_url, job_id, origin)
        if terminal is not None:
            with terminal:
                pass
        answers[origin] = status
    expect(set(answers.values()) == {403}, f"answers by Origin: {answers}")
    expect(single_attempt(ctx.api.get_job(job_id))["terminalOpenedAt"] is None, "a refused request opened a shell")
    cancel_all(ctx, [job_id])
    return "another site, `null` and no Origin at all → 403, no shell was opened"


def check_kept_sandbox(ctx: Context) -> str:
    job_id = submit(ctx, "echo evidence > note.txt; exit 7", holdMinutes=5)
    attempt = single_attempt(finished(ctx, job_id, "failed"))
    expect(attempt["exitCode"] == 7 and attempt["sandboxHeldUntil"] is not None, f"attempt: {attempt}")
    with open_terminal(ctx.args.base_url, job_id) as terminal:
        terminal.type("cat note.txt; echo re''ady\r")
        expect("evidence" in terminal.until("ready\r\n"), "no file of the failed command in the terminal")
        released = ctx.api.request("POST", f"/api/jobs/{job_id}/release-sandbox")
        expect(released.status == 202, f"release: expected 202, got {released.status}: {released.body}")
        terminal.until_closed()
    attempt = wait_for("the release of the sandbox", lambda: single_attempt(ctx.api.get_job(job_id)),
                       lambda a: a["sandboxReleasedAt"] is not None, 10)
    leftovers = attempt_leftovers(job_id, attempt)
    expect(not leftovers, f"left after the release: {leftovers}")
    return f"job {job_id}: failed at once, its files were read in the terminal, nothing is left after the release"


def pause(ctx: Context, job_id: str) -> None:
    response = ctx.api.request("POST", f"/api/jobs/{job_id}/pause")
    expect(response.status == 202, f"pause: expected 202, got {response.status}: {response.body}")
    wait_for(f"job {job_id} to be paused", lambda: single_attempt(ctx.api.get_job(job_id)),
             lambda attempt: attempt["pausedUntil"] is not None, 10)


def check_pause(ctx: Context) -> str:
    count = 60
    job_id = running_job(ctx, f"for i in $(seq {count}); do echo $i | tee n; sleep 0.1; done")
    wait_for("the first numbers", lambda: stdout_of(ctx, job_id), lambda out: len(out) > 5, ctx.args.job_timeout)
    pause(ctx, job_id)
    with open_terminal(ctx.args.base_url, job_id) as terminal:
        terminal.type("PS1=; stty -echo; echo re''ady\r")
        terminal.until("ready\r\n")
        terminal.type("a=$(cat n); sleep 3; echo at $a $(cat n) e''nd\r")
        first, second = terminal.until(" end\r\n").split("at ")[-1].split()[:2]
    job = ctx.api.get_job(job_id)
    expect(first == second and int(first) < count, f"the paused command went from {first} to {second}")
    expect(job["status"] == "running", f"status of the paused job: {job['status']}")
    resumed = ctx.api.request("POST", f"/api/jobs/{job_id}/resume")
    expect(resumed.status == 202, f"resume: expected 202, got {resumed.status}: {resumed.body}")
    finished(ctx, job_id, "succeeded")
    output = wait_for(f"output of {job_id}", lambda: stdout_of(ctx, job_id), lambda out: len(out) == count + 1,
                      ctx.args.job_timeout)
    expect(output == ["up", *map(str, range(1, count + 1))], f"output after the pause: {output}")

    sleeping = running_job(ctx, "exec sleep 60")
    pause(ctx, sleeping)
    took = cancel_within_budget(ctx, sleeping)
    return (f"the command stood at {first} for 3 s while the terminal worked, then went on to {count}; "
            f"cancel of a paused sleep 60 took {took:.2f} s")


CHECKS: list[tuple[str, Callable[[Context], str]]] = [
    ("0. stack: 2 coordinators, 3 idle workers", check_stack),
    ("1. a worker with N slots runs N jobs at once, each in its own cgroup", check_slots),
    ("2. too much memory is a result of its own and does not touch the neighbours", check_out_of_memory),
    ("3. logs older than 7 days are read from the storage as the same paged history", check_old_logs),
    ("4. a repeated input comes from the cache of the worker", check_cache),
    ("5. the terminal shows processes, the workdir and /tmp; Ctrl+C and resize work", check_terminal),
    ("6. cancel of sleep 60 with an open terminal takes 2 s at most", check_cancel_with_terminal),
    ("7. a WebSocket with a foreign Origin gets 403", check_origin),
    ("8. the sandbox of a failed attempt opens in the terminal until it is released", check_kept_sandbox),
    ("9. a paused command stands still, goes on from the same place and is canceled within 2 s", check_pause),
]


def main() -> int:
    parser = base_parser(__doc__)
    parser.set_defaults(base_url=GATEWAY_URL)
    parser.add_argument("--only", help="comma-separated numbers of the checks to run, e.g. 0,1,2")
    args = parser.parse_args()
    api = connect(args)
    if api is None:
        return 1
    ctx = Context(api, args)
    selected = CHECKS if args.only is None else [
        check for check in CHECKS if check[0].split(".", 1)[0] in args.only.split(",")]
    try:
        return run_checks(selected, ctx)
    finally:
        for job_id in ctx.jobs:
            if not is_terminal(api.get_job(job_id)):
                api.cancel(job_id)


if __name__ == "__main__":
    raise SystemExit(main())
