#!/usr/bin/env bash
# bwrap sandbox smoke test (spec §6.3): run where the worker runs commands.
# SANDBOX_ROOT must not be under /tmp: the sandbox mounts its own tmpfs there.
set -euo pipefail

root="${SANDBOX_ROOT:-/var/lib/taskflow/jobs}"
w="$(mktemp -d -p "$root")"
neighbour="$(mktemp -d -p "$root")"
trap 'kill "${neighbour_pid:-}" 2>/dev/null || true; rm -rf "$w" "$neighbour"' EXIT

run() {
  bwrap --ro-bind / / --bind "$w" "$w" --tmpfs /tmp --dev /dev --proc /proc \
    --unshare-pid --chdir "$w" /bin/bash -c "$1"
}

echo "== ps aux inside the sandbox"
run 'ps aux'

procs="$(run 'ps -e --no-headers -o comm')"
if [ "$(wc -l <<< "$procs")" -gt 3 ] || grep -q dotnet <<< "$procs"; then
  echo "FAIL: the sandbox sees processes outside of it:" >&2
  echo "$procs" >&2
  exit 1
fi

if run 'touch /etc/taskflow-sandbox-probe' 2>/dev/null; then
  echo "FAIL: / is writable inside the sandbox" >&2
  exit 1
fi
run 'touch ./probe && touch /tmp/probe'

outside="$(cat /proc/self/cgroup)"
inside="$(run 'cat /proc/self/cgroup')"
if [ "$outside" != "$inside" ]; then
  echo "FAIL: the sandbox left the cgroup ($outside -> $inside)" >&2
  exit 1
fi

echo "== joining namespaces (attempt terminal, spec §19.2)"
bwrap --ro-bind / / --bind "$neighbour" "$neighbour" --tmpfs /tmp --dev /dev --proc /proc \
  --unshare-pid --chdir "$neighbour" /bin/bash -c 'touch /tmp/neighbour; echo ready > ready; sleep 60' &
neighbour_pid=$!
for _ in $(seq 100); do [ -s "$neighbour/ready" ] && break; sleep 0.1; done

SANDBOX_WORKDIR="$w" NEIGHBOUR_WORKDIR="$neighbour" python3 -I - <<'PY'
import fcntl, os, subprocess, sys

NS_GET_USERNS = 0xB701
workdir, neighbour = os.environ["SANDBOX_WORKDIR"], os.environ["NEIGHBOUR_WORKDIR"]

def command_pid():
    for pid in filter(str.isdigit, os.listdir("/proc")):
        try:
            status = open(f"/proc/{pid}/status").read()
            if os.readlink(f"/proc/{pid}/cwd") != neighbour:
                continue
        except OSError:
            continue
        nspid = next(line for line in status.splitlines() if line.startswith("NSpid:")).split()[1:]
        if len(nspid) == 2 and nspid[1] == "2":
            return pid
    sys.exit("FAIL: the neighbour sandbox has no command process")

pid = command_pid()
pid_ns = os.open(f"/proc/{pid}/ns/pid", os.O_RDONLY)
mnt_ns = os.open(f"/proc/{pid}/ns/mnt", os.O_RDONLY)
inner = os.open(f"/proc/{pid}/ns/user", os.O_RDONLY)
outer = fcntl.ioctl(pid_ns, NS_GET_USERNS)
worker = [os.open(f"/proc/self/ns/{name}", os.O_RDONLY) for name in ("user", "mnt", "pid")]
fds = [pid_ns, mnt_ns, inner, outer, *worker]
for fd in fds:
    os.set_inheritable(fd, True)

def join(user, mnt, pid):
    options = [f"--user=/proc/self/fd/{user}"] if user is not None else []
    return ["nsenter", *options, f"--mount=/proc/self/fd/{mnt}", f"--pid=/proc/self/fd/{pid}",
            "--preserve-credentials", "test", "-e", "/tmp/neighbour"]

entered = subprocess.run(join(outer, mnt_ns, pid_ns), pass_fds=fds)
if entered.returncode != 0:
    sys.exit("FAIL: the worker cannot join a sandbox")

def inside(argv):
    sandbox = ["bwrap", "--ro-bind", "/", "/", "--bind", workdir, workdir, "--tmpfs", "/tmp", "--dev", "/dev",
               "--proc", "/proc", "--unshare-pid", "--chdir", workdir]
    return subprocess.run([*sandbox, *argv], pass_fds=fds, capture_output=True, text=True)

for fd in fds:
    if inside(["test", "-e", f"/proc/self/fd/{fd}"]).returncode != 0:
        sys.exit("FAIL: the check is void, the sandbox did not inherit the namespace descriptors")

user, mnt, own_pid = worker
attempts = {
    "the worker's user namespace": ["nsenter", f"--user=/proc/self/fd/{user}", "--preserve-credentials", "true"],
    "the worker's mount namespace": ["nsenter", f"--mount=/proc/self/fd/{mnt}", "true"],
    "the worker's PID namespace": ["nsenter", f"--pid=/proc/self/fd/{own_pid}", "true"],
    "the neighbour's outer user namespace": ["nsenter", f"--user=/proc/self/fd/{outer}", "--preserve-credentials", "true"],
    "the neighbour's inner user namespace": ["nsenter", f"--user=/proc/self/fd/{inner}", "--preserve-credentials", "true"],
    "the neighbour's mount namespace": ["nsenter", f"--mount=/proc/self/fd/{mnt_ns}", "true"],
    "the neighbour's PID namespace": ["nsenter", f"--pid=/proc/self/fd/{pid_ns}", "true"],
}
for target, argv in attempts.items():
    result = inside(argv)
    if result.returncode == 0:
        sys.exit(f"FAIL: a job joined {target}")
    if "not permitted" not in result.stderr:
        sys.exit(f"FAIL: joining {target} failed for another reason: {result.stderr.strip()}")
print("the worker joins a sandbox; a job joins neither the worker nor its neighbour")
PY

echo "OK: only sandbox processes are visible, / is read-only, workdir and /tmp are writable, cgroup kept, other namespaces closed"
