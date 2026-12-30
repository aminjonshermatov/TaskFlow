#!/usr/bin/env python3
"""M9 acceptance scenario (spec §12, §18, issue #286): run templates against the compose stack of this repository
started with `--profile full --scale worker=3 --scale coordinator=2`.

A run built with the mouse in the editor is covered by the UI e2e test `ui/taskflow-ui/e2e/17-templates.e2e.ts`,
run against the same stack. This script checks the API side: parameters reaching the tasks, versions, the cron
trigger of a template with two coordinators and archiving. The base URL is the gateway. The cron check takes about
five minutes; every template it creates is archived at the end.
"""

import secrets
import time
from dataclasses import dataclass, field
from datetime import datetime, timedelta, timezone
from typing import Any, Callable

from acceptance import (Api, CheckFailed, base_parser, connect, expect, parse_time, psql_scalar, run, run_checks,
                        wait_for)

COORDINATORS = 2
WORKERS = 3
GATEWAY_URL = "http://localhost:8080"
TASK_TIMEOUT_SECONDS = 30
CRON_MINUTES = 3
TERMINAL_RUN_STATUSES = frozenset({"succeeded", "failed", "canceled"})


@dataclass
class Context:
    api: Api
    args: Any
    templates: list[str] = field(default_factory=list)


def running(service: str) -> int:
    listed = run(["docker", "compose", "ps", "-q", "--status", "running", service])
    expect(listed.returncode == 0, f"docker compose ps {service} failed: {listed.stderr.strip()}")
    return len(listed.stdout.split())


def task(key: str, command: str, depends_on: list[str] | None = None,
         params: dict[str, str] | None = None) -> dict[str, Any]:
    body: dict[str, Any] = {"key": key, "command": command, "timeoutSeconds": TASK_TIMEOUT_SECONDS}
    if depends_on:
        body["dependsOn"] = depends_on
    if params:
        body["params"] = params
    return body


def create_template(ctx: Context, name: str, tasks: list[dict[str, Any]],
                    params: list[dict[str, Any]] | None = None) -> dict[str, Any]:
    response = ctx.api.request("POST", "/api/templates", {
        "name": f"{name}-{secrets.token_hex(4)}", "definition": {"tasks": tasks}, "params": params or [],
    })
    expect(response.status == 201, f"POST /api/templates: expected 201, got {response.status}: {response.body}")
    ctx.templates.append(response.body["id"])
    return response.body


def run_template(ctx: Context, template_id: str, params: dict[str, str] | None = None,
                 version: int | None = None) -> dict[str, Any]:
    body: dict[str, Any] = {"params": params or {}}
    if version is not None:
        body["version"] = version
    response = ctx.api.request("POST", f"/api/templates/{template_id}/runs", body,
                               headers={"Idempotency-Key": secrets.token_hex(16)})
    expect(response.status == 201, f"run of {template_id}: expected 201, got {response.status}: {response.body}")
    return response.body


def finished_run(ctx: Context, run_id: str) -> dict[str, Any]:
    return wait_for(f"run {run_id} to finish", lambda: ctx.api.request("GET", f"/api/runs/{run_id}").body,
                    lambda body: body["status"] in TERMINAL_RUN_STATUSES, ctx.args.job_timeout * 2, interval=0.5)


def stdout_of(ctx: Context, job_id: str) -> list[str]:
    lines, _ = ctx.api.log_history(job_id)
    return [line["text"] for line in lines if line["stream"] == "stdout"]


def wait_for_stdout(ctx: Context, job_id: str, predicate: Callable[[list[str]], bool], description: str) -> list[str]:
    return wait_for(f"job {job_id}: {description}", lambda: stdout_of(ctx, job_id), predicate,
                    ctx.args.job_timeout, interval=1)


def check_stack(ctx: Context) -> str:
    coordinators, workers = running("coordinator"), running("worker")
    expect((coordinators, workers) == (COORDINATORS, WORKERS),
           f"expected {COORDINATORS} coordinators and {WORKERS} workers, got {coordinators} and {workers}")
    return f"{coordinators} coordinators, {workers} workers"


def check_params_reach_tasks(ctx: Context) -> str:
    template = create_template(ctx, "m9-params", [
        task("build", 'echo "build env=[$TASKFLOW_PARAM_env] branch=[$TASKFLOW_PARAM_branch]"'),
        task("ship", 'echo "ship env=[$TASKFLOW_PARAM_env] region=[$TASKFLOW_PARAM_region]"', ["build"],
             params={"env": "staging", "region": "eu"}),
    ], params=[{"name": "env", "required": True}, {"name": "branch", "default": "main"}])

    missing = ctx.api.request("POST", f"/api/templates/{template['id']}/runs", {"params": {}})
    expect(missing.status == 400 and "Params.env" in missing.body.get("errors", {}),
           f"a run without the required env: expected 400 Params.env, got {missing.status}: {missing.body}")

    value = 'prod; echo pwned "$HOME"'
    started = run_template(ctx, template["id"], {"env": value})
    done = finished_run(ctx, started["id"])
    expect(done["status"] == "succeeded", f"run {started['id']}: {done['status']}")
    jobs = {t["key"]: t["jobId"] for t in done["tasks"]}
    build = wait_for_stdout(ctx, jobs["build"], lambda out: len(out) == 1, "one stdout line")
    ship = wait_for_stdout(ctx, jobs["ship"], lambda out: len(out) == 1, "one stdout line")
    expect(build == [f"build env=[{value}] branch=[main]"], f"build printed {build}")
    expect(ship == ["ship env=[staging] region=[eu]"], f"ship printed {ship}")
    return (f"run {started['id']}: the template value with ; quotes and $HOME reached build as data, "
            "the default filled branch, ship's own values won in ship only")


def check_versions(ctx: Context) -> str:
    template = create_template(ctx, "m9-versions", [task("old", "echo v1")])
    second = ctx.api.request("POST", f"/api/templates/{template['id']}/versions",
                             {"baseVersion": 1, "definition": {"tasks": [task("new", "echo v2")]}})
    expect(second.status == 201, f"version 2: expected 201, got {second.status}: {second.body}")
    stale = ctx.api.request("POST", f"/api/templates/{template['id']}/versions",
                            {"baseVersion": 1, "definition": {"tasks": [task("lost", "echo lost")]}})
    expect(stale.status == 409 and str(stale.body.get("latestVersion")) == "2",
           f"a stale base: expected 409 with latestVersion 2, got {stale.status}: {stale.body}")

    old = finished_run(ctx, run_template(ctx, template["id"], version=1)["id"])
    latest = finished_run(ctx, run_template(ctx, template["id"])["id"])
    expect(([t["key"] for t in old["tasks"]], old["templateVersion"]) == (["old"], 1), f"v1 run: {old}")
    expect(([t["key"] for t in latest["tasks"]], latest["templateVersion"]) == (["new"], 2), f"latest run: {latest}")
    expect(wait_for_stdout(ctx, old["tasks"][0]["jobId"], lambda out: out == ["v1"], "v1 output") == ["v1"], "v1")
    return "stale base → 409 (latestVersion 2); version 1 still runs its own task, the latest runs version 2"


def sleep_until(instant: datetime) -> None:
    while (left := (instant - datetime.now(timezone.utc)).total_seconds()) > 0:
        time.sleep(min(left, 10))


def check_cron_latest_version(ctx: Context) -> str:
    template = create_template(ctx, "m9-cron", [task("tick", "echo v1")])
    created = ctx.api.request("POST", "/api/triggers", {
        "name": f"m9-cron-{secrets.token_hex(3)}", "cron": "* * * * *", "overlap": "allow",
        "template": {"templateId": template["id"]},
    })
    expect(created.status == 201, f"template trigger: expected 201, got {created.status}: {created.body}")
    trigger_id = created.body["id"]
    try:
        first = parse_time(created.body["nextFireAt"])
        switch_at = first + timedelta(minutes=1, seconds=20)
        sleep_until(switch_at)
        second = ctx.api.request("POST", f"/api/templates/{template['id']}/versions",
                                 {"baseVersion": 1, "definition": {"tasks": [task("tock", "echo v2")]}})
        expect(second.status == 201, f"version 2: expected 201, got {second.status}: {second.body}")
        end = first + timedelta(minutes=CRON_MINUTES)
        sleep_until(end + timedelta(seconds=25))

        fires = ctx.api.request("GET", f"/api/triggers/{trigger_id}/fires?limit=50").body["items"]
        window = sorted((f for f in fires if first <= parse_time(f["scheduledAt"]) < end),
                        key=lambda f: f["scheduledAt"])
        scheduled = [parse_time(f["scheduledAt"]) for f in window]
        expect(scheduled == [first + timedelta(minutes=i) for i in range(CRON_MINUTES)],
               f"fires in {CRON_MINUTES} minutes: {[s.isoformat() for s in scheduled]}")
        expect(all(f["outcome"] == "created" and f["runId"] for f in window), f"not every fire created a run: {window}")
        versions = [ctx.api.request("GET", f"/api/runs/{f['runId']}").body["templateVersion"] for f in window]
        expect(versions == [1, 1, 2], f"template versions of the runs: {versions}")
        keys = psql_scalar("select count(*) || ' ' || count(distinct idempotency_key) from runs where trigger_id = :'id'",
                           id=trigger_id)
        total, distinct = keys.split()
        expect(total == distinct, f"duplicate runs of the trigger: {keys}")
    finally:
        ctx.api.request("DELETE", f"/api/triggers/{trigger_id}")
    return (f"{CRON_MINUTES} fires in {CRON_MINUTES} minutes with {COORDINATORS} coordinators, one run each "
            f"({total} runs, {distinct} keys); the fire after the new version ran version 2")


def check_archive(ctx: Context) -> str:
    template = create_template(ctx, "m9-archive", [task("a", "echo archived")])
    started = finished_run(ctx, run_template(ctx, template["id"])["id"])
    archived = ctx.api.request("DELETE", f"/api/templates/{template['id']}")
    expect(archived.status == 204, f"archive: expected 204, got {archived.status}: {archived.body}")

    page = ctx.api.request("GET", f"/api/templates/{template['id']}")
    version = ctx.api.request("GET", f"/api/templates/{template['id']}/versions/{started['templateVersion']}")
    expect(page.status == 200 and page.body["archivedAt"] is not None, f"archived template: {page.status} {page.body}")
    expect(version.status == 200, f"the run's version: {version.status}")
    refused = ctx.api.request("POST", f"/api/templates/{template['id']}/runs", {})
    expect(refused.status == 409, f"a run of an archived template: expected 409, got {refused.status}")
    namesake = ctx.api.request("POST", "/api/templates",
                               {"name": page.body["name"], "definition": {"tasks": [task("b", "true")]}})
    expect(namesake.status == 201, f"a new template with the archived name: {namesake.status} {namesake.body}")
    ctx.templates.append(namesake.body["id"])
    return "archived template and the run's version stay readable, a run is refused, its name is free"


def archive_created(ctx: Context) -> None:
    for template_id in ctx.templates:
        ctx.api.request("DELETE", f"/api/templates/{template_id}")


CHECKS: list[tuple[str, Callable[[Context], str]]] = [
    ("0. stack: 2 coordinators, 3 workers", check_stack),
    ("1. template params reach the tasks as TASKFLOW_PARAM_*, as data; a task value wins in that task", check_params_reach_tasks),
    ("2. a stale base is 409; an old version runs its own definition", check_versions),
    ("3. a template's cron trigger with 2 coordinators runs once a minute and picks up the latest version",
     check_cron_latest_version),
    ("4. an archived template stays readable, cannot run and frees its name", check_archive),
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
        archive_created(ctx)


if __name__ == "__main__":
    raise SystemExit(main())
