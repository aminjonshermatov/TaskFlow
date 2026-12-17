#!/usr/bin/env bash
# bwrap sandbox smoke test (spec §6.3): run where the worker runs commands.
# SANDBOX_ROOT must not be under /tmp: the sandbox mounts its own tmpfs there.
set -euo pipefail

root="${SANDBOX_ROOT:-/var/lib/taskflow/jobs}"
w="$(mktemp -d -p "$root")"
trap 'rm -rf "$w"' EXIT

run() {
  bwrap --ro-bind / / --bind "$w" "$w" --tmpfs /tmp --dev /dev --proc /proc \
    --unshare-pid --die-with-parent --chdir "$w" /bin/bash -c "$1"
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

echo "OK: only sandbox processes are visible, / is read-only, workdir and /tmp are writable, cgroup kept"
