#!/usr/bin/env bash
set -euo pipefail

root="${SANDBOX_ROOT:-/var/lib/taskflow/jobs}"
w="$(mktemp -d -p "$root")"
trap 'rm -rf "$w"' EXIT

check() {
  local name="$1" dir="$w/$1"
  mkdir "$dir"
  if env -i PATH=/usr/local/sbin:/usr/local/bin:/usr/sbin:/usr/bin:/sbin:/bin HOME="$dir" \
    bwrap --ro-bind / / --bind "$dir" "$dir" --tmpfs /tmp --dev /dev --proc /proc \
    --unshare-pid --chdir "$dir" /bin/bash -euo pipefail -c "$2" > "$w/$name.log" 2>&1; then
    echo "ok   $name"
  else
    echo "FAIL $name"
    sed 's/^/     /' "$w/$name.log"
    return 1
  fi
}

pids=()

check commands '
  missing=0
  for tool in git ssh wget rsync file less tree bc envsubst zip unzip xz zstd bzip2 7z pigz \
    jq rg fd gawk mlr xmlstarlet xmllint dig ping nc socat strace lsof time vim.tiny nano \
    python3 pip3 uv psql sqlite3 redis-cli duckdb rclone gcc g++ make cmake ninja pkg-config \
    ccache clang clang++ gdb scrapy; do
    type -P "$tool" > /dev/null || { echo "missing: $tool"; missing=1; }
  done
  exit "$missing"' & pids+=("$!")

check python '
  python3 - <<PY
import bs4, httpx, lxml.etree, matplotlib, numpy, requests, scrapy, sklearn
import duckdb, pandas, polars, pyarrow.parquet
matplotlib.use("Agg")
import matplotlib.pyplot as plt
pandas.DataFrame({"x": [1, 2, 3]}).to_parquet("x.parquet")
assert polars.read_parquet("x.parquet")["x"].sum() == 6
assert duckdb.sql("select sum(x) from \"x.parquet\"").fetchall()[0][0] == 6
plt.plot([1, 2, 3])
plt.savefig("x.png")
PY
  scrapy version' & pids+=("$!")

check venv 'python3 -m venv v && v/bin/python -c "import sys; assert sys.prefix != sys.base_prefix" && uv venv u' & pids+=("$!")

check duckdb '[ "$(duckdb -noheader -list -c "select 40 + 2")" = 42 ]' & pids+=("$!")

check cpp '
  printf "#include <iostream>\nint main() { std::cout << 42; }\n" > main.cpp
  printf "cmake_minimum_required(VERSION 3.20)\nproject(smoke CXX)\nadd_executable(smoke main.cpp)\n" > CMakeLists.txt
  for compiler in g++ clang++; do
    cmake -G Ninja -B "$compiler" -DCMAKE_CXX_COMPILER="$compiler" -DCMAKE_BUILD_TYPE=Debug
    cmake --build "$compiler"
    [ "$("$compiler/smoke")" = 42 ]
  done
  gdb -batch -ex run g++/smoke | grep -q "exited normally"' & pids+=("$!")

failed=0
for pid in "${pids[@]}"; do
  wait "$pid" || failed=1
done
exit "$failed"
