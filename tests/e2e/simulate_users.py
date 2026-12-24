"""Simulates TaskFlow users against a running stack so every panel of the Grafana dashboard gets data.

Runs only through the public API (by default via the compose gateway). With --chaos-every it also kills a
random worker container now and then, which is the only way to get lost attempts.

    docker compose --profile full up -d --build --scale worker=3
    python3 tests/e2e/simulate_users.py --users 8 --duration 600
"""

import argparse
import random
import subprocess
import threading
import time
import urllib.error
import uuid
from collections import Counter, deque
from datetime import datetime, timedelta, timezone
from typing import Any, Callable

from acceptance import REPO_ROOT, TERMINAL_STATUSES, Api, CheckFailed, Response

Scenario = Callable[["User"], str]


class Stats:
    def __init__(self) -> None:
        self._lock = threading.Lock()
        self._counts: Counter[str] = Counter()

    def add(self, key: str) -> None:
        with self._lock:
            self._counts[key] += 1

    def snapshot(self) -> Counter[str]:
        with self._lock:
            return Counter(self._counts)


class User:
    def __init__(self, index: int, api: Api, stats: Stats, recent: deque[str], stop: threading.Event) -> None:
        self.index = index
        self.api = api
        self.stats = stats
        self.recent = recent
        self.stop = stop
        self.rng = random.Random(index * 7919 + int(time.time()))

    def submit(self, body: dict[str, Any], key: str | None = None) -> Response:
        headers = {"Idempotency-Key": key} if key else None
        response = self.api.request("POST", "/api/jobs", body, headers)
        if response.status == 201:
            self.recent.append(response.body["id"])
        return response

    def job(self, command: str, timeout: int = 10, **extra: Any) -> dict[str, Any]:
        return {"command": command, "timeoutSeconds": timeout, **extra}

    def wait_status(self, job_id: str, wanted: set[str], timeout: float) -> str | None:
        deadline = time.monotonic() + timeout
        while time.monotonic() < deadline and not self.stop.is_set():
            status = self.api.request("GET", f"/api/jobs/{job_id}").body.get("status")
            if status in wanted or status in TERMINAL_STATUSES:
                return status
            time.sleep(0.5)
        return None


def quick(u: User) -> str:
    return f"{u.submit(u.job(f'echo hello from user {u.index}; sleep 0.{u.rng.randint(1, 9)}')).status}"


def busy(u: User) -> str:
    return f"{u.submit(u.job(f'sleep {u.rng.randint(2, 8)}; echo done', timeout=30)).status}"


def chatty(u: User) -> str:
    lines = u.rng.randint(500, 3000)
    command = f'for i in $(seq 1 {lines}); do echo "line $i of {lines}"; done; echo "a warning" >&2'
    return f"{u.submit(u.job(command, timeout=60)).status}"


def flood(u: User) -> str:
    command = "yes 'flooding the log stream' | head -n 400000"
    return f"{u.submit(u.job(command, timeout=60)).status}"


def fail_with_retry(u: User) -> str:
    retry = {"maxAttempts": u.rng.randint(2, 3), "retryOn": ["failed"], "backoffSeconds": u.rng.randint(1, 3)}
    return f"{u.submit(u.job(f'echo failing; exit {u.rng.randint(1, 3)}', retry=retry)).status}"


def time_out(u: User) -> str:
    extra = {"retry": {"maxAttempts": 2, "retryOn": ["timed_out"], "backoffSeconds": 1}} if u.rng.random() < 0.5 else {}
    return f"{u.submit(u.job('echo slow; sleep 30', timeout=2, **extra)).status}"


def scheduled(u: User) -> str:
    start_at = datetime.now(timezone.utc) + timedelta(seconds=u.rng.randint(5, 40))
    return f"{u.submit(u.job('echo scheduled', startAt=start_at.isoformat())).status}"


def cancel_running(u: User) -> str:
    response = u.submit(u.job("echo started; sleep 60", timeout=120))
    if response.status != 201:
        return f"submit {response.status}"
    status = u.wait_status(response.body["id"], {"running"}, timeout=30)
    if status != "running":
        return f"not running ({status})"
    time.sleep(u.rng.uniform(1, 4))
    return f"cancel {u.api.cancel(response.body['id']).status}"


def cancel_scheduled(u: User) -> str:
    start_at = datetime.now(timezone.utc) + timedelta(minutes=2)
    response = u.submit(u.job("echo never", startAt=start_at.isoformat()))
    if response.status != 201:
        return f"submit {response.status}"
    time.sleep(u.rng.uniform(1, 3))
    return f"cancel {u.api.cancel(response.body['id']).status}"


def replay(u: User) -> str:
    key = str(uuid.uuid4())
    body = u.job(f"echo idempotent {key[:8]}")
    return f"{u.submit(body, key).status}+{u.submit(body, key).status}"


def mismatch(u: User) -> str:
    key = str(uuid.uuid4())
    first = u.submit(u.job("echo first"), key).status
    return f"{first}+{u.submit(u.job('echo second'), key).status}"


def browse(u: User) -> str:
    u.api.request("GET", "/api/jobs?limit=50")
    u.api.request("GET", "/api/workers")
    if u.recent:
        job_id = u.rng.choice(list(u.recent))
        u.api.request("GET", f"/api/jobs/{job_id}")
        return f"{u.api.request('GET', f'/api/jobs/{job_id}/logs?limit=200').status}"
    return "no jobs yet"


SCENARIOS: list[tuple[str, int, Scenario]] = [
    ("quick", 30, quick),
    ("busy", 12, busy),
    ("chatty", 8, chatty),
    ("flood", 2, flood),
    ("fail_with_retry", 8, fail_with_retry),
    ("time_out", 5, time_out),
    ("scheduled", 6, scheduled),
    ("cancel_running", 3, cancel_running),
    ("cancel_scheduled", 3, cancel_scheduled),
    ("replay", 4, replay),
    ("mismatch", 2, mismatch),
    ("browse", 17, browse),
]


def run_user(user: User, think: float) -> None:
    names = [name for name, _, _ in SCENARIOS]
    weights = [weight for _, weight, _ in SCENARIOS]
    actions = {name: action for name, _, action in SCENARIOS}
    while not user.stop.is_set():
        name = user.rng.choices(names, weights)[0]
        try:
            outcome = actions[name](user)
        except (urllib.error.URLError, ConnectionError, TimeoutError, CheckFailed) as error:
            outcome = f"error {type(error).__name__}"
        user.stats.add(f"{name}: {outcome}")
        user.stop.wait(user.rng.uniform(0.3, think))


def read_sse(api: Api, path: str, seconds: float, stop: threading.Event) -> int:
    events = 0
    deadline = time.monotonic() + seconds
    with api.open_sse(path, read_timeout=20) as stream:
        try:
            for _ in stream.events(timeout=seconds + 30):
                events += 1
                if stop.is_set() or time.monotonic() > deadline:
                    break
        except CheckFailed:
            pass
    return events


def run_viewer(index: int, api: Api, stats: Stats, recent: deque[str], stop: threading.Event) -> None:
    rng = random.Random(index * 104729 + int(time.time()))
    while not stop.is_set():
        try:
            if index % 2 == 0 or not recent:
                events = read_sse(api, "/api/events/stream", rng.uniform(30, 90), stop)
                stats.add(f"viewer events stream: {'events' if events else 'quiet'}")
            else:
                job_id = rng.choice(list(recent))
                events = read_sse(api, f"/api/jobs/{job_id}/logs/stream", rng.uniform(10, 40), stop)
                stats.add(f"viewer logs stream: {'events' if events else 'quiet'}")
        except (urllib.error.URLError, ConnectionError, TimeoutError, CheckFailed) as error:
            stats.add(f"viewer error {type(error).__name__}")
            stop.wait(2)


def run_chaos(every: float, stats: Stats, stop: threading.Event) -> None:
    rng = random.Random()
    while not stop.wait(every):
        listed = subprocess.run(["docker", "compose", "ps", "-q", "worker"], capture_output=True, text=True, cwd=REPO_ROOT)
        containers = listed.stdout.split()
        if len(containers) < 2:
            stats.add("chaos: skipped, fewer than 2 workers")
            continue
        victim = rng.choice(containers)
        subprocess.run(["docker", "kill", victim], capture_output=True)
        stats.add("chaos: worker killed")
        stop.wait(10)
        subprocess.run(["docker", "start", victim], capture_output=True)


def print_stats(stats: Stats, started: float, final: bool = False) -> None:
    counts = stats.snapshot()
    elapsed = time.monotonic() - started
    print(f"\n[{elapsed:5.0f} s] {sum(counts.values())} actions" + (" — final" if final else ""), flush=True)
    for key, count in sorted(counts.items()):
        print(f"  {count:6}  {key}", flush=True)


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--base-url", default="http://localhost:8080", help="gateway or coordinator URL")
    parser.add_argument("--users", type=int, default=8, help="users that submit and browse jobs")
    parser.add_argument("--viewers", type=int, default=2, help="users that keep SSE streams open")
    parser.add_argument("--duration", type=float, default=600, help="seconds to run; 0 runs until Ctrl+C")
    parser.add_argument("--think", type=float, default=3, help="max pause between actions of a user, seconds")
    parser.add_argument("--chaos-every", type=float, default=0,
                        help="kill a random worker container every N seconds (0: off); needs docker compose")
    parser.add_argument("--request-timeout", type=float, default=10, help="seconds per HTTP request")
    args = parser.parse_args()

    api = Api(args.base_url, args.request_timeout)
    if not api.is_ready():
        print(f"{args.base_url}/healthz/ready is not ready; start the stack first.", flush=True)
        return 1

    stop = threading.Event()
    stats = Stats()
    recent: deque[str] = deque(maxlen=200)
    threads = [threading.Thread(target=run_user, args=(User(i, api, stats, recent, stop), args.think), daemon=True)
               for i in range(args.users)]
    threads += [threading.Thread(target=run_viewer, args=(i, api, stats, recent, stop), daemon=True)
                for i in range(args.viewers)]
    if args.chaos_every > 0:
        threads.append(threading.Thread(target=run_chaos, args=(args.chaos_every, stats, stop), daemon=True))

    started = time.monotonic()
    print(f"Simulating {args.users} users and {args.viewers} viewers against {args.base_url}"
          + (f" for {args.duration:.0f} s" if args.duration else " until Ctrl+C")
          + (f", killing a worker every {args.chaos_every:.0f} s" if args.chaos_every else ""), flush=True)
    for thread in threads:
        thread.start()
    try:
        while not stop.wait(30):
            print_stats(stats, started)
            if args.duration and time.monotonic() - started >= args.duration:
                break
    except KeyboardInterrupt:
        pass
    stop.set()
    for thread in threads:
        thread.join(timeout=15)
    print_stats(stats, started, final=True)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
