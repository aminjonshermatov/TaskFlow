"""Generates deploy/grafana/taskflow-overview.json. Edit this file, not the JSON:

    python3 deploy/grafana/taskflow_overview.py deploy/grafana/taskflow-overview.json
"""

import json
import sys

PROM = {"type": "prometheus", "uid": "prometheus"}
LOKI = {"type": "loki", "uid": "loki"}
ENV = 'deployment_environment_name=~"$env"'
SVC = 'deployment_environment_name=~"$env", service_name=~"$service"'
RI = "$__rate_interval"
TEMP_QUEUES = '"(coordinator-ui-|worker-control-).*"'

rows = []  # (row panel, [panels])
next_id = 1


def nid():
    global next_id
    next_id += 1
    return next_id - 1


def t(expr, legend="", exemplar=False, instant=False, fmt=None, ds=PROM):
    target = {"datasource": ds, "expr": expr, "legendFormat": legend or "__auto", "range": not instant, "instant": instant}
    if exemplar:
        target["exemplar"] = True
    if fmt:
        target["format"] = fmt
    return target


def with_instance(expr, label="instance", into="inst"):
    return f'label_replace({expr}, "{into}", "$1", "{label}", "(.*)")'


def temp_queues(expr, label):
    copied = f'label_replace({expr}, "q", "$1", "{label}", "(.*)")'
    return f'label_replace({copied}, "q", "$1*", "{label}", {TEMP_QUEUES})'


def row(title, collapsed=False):
    rows.append(({"id": nid(), "type": "row", "title": title, "collapsed": collapsed, "panels": []}, []))


def panel(kind, title, w, h, targets, unit=None, desc=None, options=None, field=None, overrides=None, transformations=None, ds=PROM):
    defaults = dict(field or {})
    if unit:
        defaults["unit"] = unit
    p = {
        "id": nid(), "type": kind, "title": title, "datasource": ds,
        "gridPos": {"x": 0, "y": 0, "w": w, "h": h},
        "targets": [dict(x, refId=chr(ord("A") + i)) for i, x in enumerate(targets)],
        "fieldConfig": {"defaults": defaults, "overrides": overrides or []},
        "options": options or {},
    }
    if desc:
        p["description"] = desc
    if transformations:
        p["transformations"] = transformations
    rows[-1][1].append(p)


def thresholds(*steps):
    return {"thresholds": {"mode": "absolute", "steps": [{"color": c, "value": v} for c, v in steps]}, "color": {"mode": "thresholds"}}


def unit_override(name, unit):
    return {"matcher": {"id": "byName", "options": name}, "properties": [{"id": "unit", "value": unit}]}


def hide(*names):
    return [{"matcher": {"id": "byName", "options": n}, "properties": [{"id": "custom.hidden", "value": True}]} for n in names]


def table_tx(renames):
    return [{"id": "merge", "options": {}},
            {"id": "organize", "options": {"excludeByName": {"Time": True}, "renameByName": renames}}]


STAT = {"reduceOptions": {"calcs": ["lastNotNull"], "fields": "", "values": False}, "colorMode": "background", "graphMode": "area", "textMode": "value"}
TS = {"legend": {"displayMode": "list", "placement": "bottom", "showLegend": True}, "tooltip": {"mode": "multi", "sort": "desc"}}
TS_TABLE = {"legend": {"displayMode": "table", "placement": "right", "showLegend": True, "calcs": ["mean", "max", "lastNotNull"]}, "tooltip": {"mode": "multi", "sort": "desc"}}
TABLE = {"showHeader": True, "cellHeight": "sm", "footer": {"show": False}}

# --- Health -------------------------------------------------------------------------------------
row("Health")
panel("stat", "Live workers", 3, 4, [t(f"max(taskflow_workers_alive{{{ENV}}})")], options=STAT,
      field=thresholds(("red", None), ("green", 1)), desc="Heartbeat inside the alive window. Missing: the gauges from Postgres are stale.")
panel("stat", "Oldest queued job", 3, 4, [t(f"max(taskflow_jobs_oldest_queued_age_seconds{{{ENV}}})")], unit="s", options=STAT,
      field=thresholds(("green", None), ("orange", 60), ("red", 120)))
panel("stat", "Stuck running", 3, 4, [t(f"max(taskflow_jobs_stuck_running{{{ENV}}})")], options=STAT, field=thresholds(("green", None), ("red", 1)))
panel("stat", "Job failure ratio", 3, 4,
      [t(f'sum(rate(taskflow_jobs_finished_total{{{ENV}, result=~"failed|timed_out|out_of_memory|lost"}}[$__range])) / sum(rate(taskflow_jobs_finished_total{{{ENV}}}[$__range]))')],
      unit="percentunit", options=STAT, field=thresholds(("green", None), ("orange", 0.1), ("red", 0.25)),
      desc="failed + timed_out + out_of_memory + lost among finished jobs over the selected range.")
panel("stat", "API 5xx ratio", 3, 4,
      [t(f'(sum(rate(http_server_request_duration_seconds_count{{{ENV}, http_response_status_code=~"5.."}}[$__range])) or vector(0)) / sum(rate(http_server_request_duration_seconds_count{{{ENV}}}[$__range]))')],
      unit="percentunit", options=STAT, field=thresholds(("green", None), ("orange", 0.01), ("red", 0.05)))
panel("stat", "Error queues", 3, 4, [t('sum(max by (queue) (rabbitmq_detailed_queue_messages{queue=~".+_error"})) or vector(0)')],
      options=STAT, field=thresholds(("green", None), ("red", 1)))
panel("table", "Firing alerts", 6, 4, [t('count by (alertname, severity) (ALERTS{alertstate="firing"})', instant=True, fmt="table")],
      options=TABLE, field={"noValue": "No firing alerts"}, overrides=hide("Time", "Value"), desc="Rules in deploy/prometheus/rules (ADR-38).")

# --- Jobs ---------------------------------------------------------------------------------------
row("Jobs")
panel("timeseries", "Throughput", 8, 8, [
    t(f"sum(rate(taskflow_jobs_submitted_total{{{ENV}}}[{RI}]))", "submitted"),
    t(f"sum(rate(taskflow_jobs_dispatched_total{{{ENV}}}[{RI}]))", "dispatched"),
    t(f"sum by (result) (rate(taskflow_jobs_finished_total{{{ENV}}}[{RI}]))", "finished {{result}}"),
], unit="ops", options=TS, desc="dispatched includes every retry; finished is counted once per job (ADR-37).")
panel("timeseries", "Schedule lag", 8, 8, [
    t(f"histogram_quantile(0.5, sum by (le) (rate(taskflow_job_schedule_lag_seconds_bucket{{{ENV}}}[{RI}])))", "p50"),
    t(f"histogram_quantile(0.95, sum by (le) (rate(taskflow_job_schedule_lag_seconds_bucket{{{ENV}}}[{RI}])))", "p95", exemplar=True),
    t(f"histogram_quantile(0.99, sum by (le) (rate(taskflow_job_schedule_lag_seconds_bucket{{{ENV}}}[{RI}])))", "p99"),
], unit="s", options=TS, desc="start_at to the start of the first attempt. Exemplars on p95 open the trace of the attempt.")
panel("timeseries", "Attempt duration p95 by result", 8, 8, [
    t(f"histogram_quantile(0.95, sum by (le, result) (rate(taskflow_job_duration_seconds_bucket{{{ENV}}}[{RI}])))", "{{result}}", exemplar=True),
], unit="s", options=TS)
panel("timeseries", "Idempotent replays and lost attempts", 8, 7, [
    t(f"sum by (result) (rate(taskflow_jobs_idempotent_replays_total{{{ENV}}}[{RI}]))", "replay {{result}}"),
    t(f"sum(rate(taskflow_job_attempts_lost_total{{{ENV}}}[{RI}])) or vector(0)", "attempts lost"),
    t(f"sum(rate(taskflow_job_attempts_overdue_total{{{ENV}}}[{RI}])) or vector(0)", "attempts overdue"),
    t(f"sum(rate(taskflow_worker_start_checks_total{{{ENV}, verdict=\"canceled\"}}[{RI}])) or vector(0)", "canceled before start"),
    t(f"sum(rate(taskflow_worker_start_checks_total{{{ENV}, verdict=\"timeout\"}}[{RI}])) or vector(0)", "start checks unanswered"),
], unit="ops", options=TS)
panel("timeseries", "Workers", 8, 7, [
    t(f"max(taskflow_workers_alive{{{ENV}}})", "alive"),
    t(f"sum(taskflow_worker_busy{{{ENV}}} unless on(job, instance) (time() - timestamp(taskflow_worker_busy{{{ENV}}}) > 90))", "busy"),
], options=TS, field={"decimals": 0}, desc="busy counts only workers that exported within the last 90 s.")
panel("timeseries", "Log pipeline", 8, 7, [
    t(f"sum by (reason) (rate(taskflow_job_log_lines_dropped_total{{{ENV}}}[{RI}])) or vector(0)", "dropped {{reason}}"),
    t(f"sum(rate(taskflow_logs_archived_batches_total{{{ENV}}}[{RI}]))", "archived batches"),
    t(f"max(taskflow_logs_archive_lag_seconds{{{ENV}}})", "archive lag"),
    t(f"sum(increase(taskflow_sse_slow_disconnects_total{{{ENV}}}[{RI}])) or vector(0)", "SSE slow disconnects"),
], options=TS, overrides=[unit_override("archive lag", "s")])

# --- Runs (DAG) ---------------------------------------------------------------------------------
row("Runs")
panel("timeseries", "Run throughput", 12, 8, [
    t(f"sum(rate(taskflow_runs_submitted_total{{{ENV}}}[{RI}])) or vector(0)", "submitted"),
    t(f"sum by (status) (rate(taskflow_runs_finished_total{{{ENV}}}[{RI}]))", "finished {{status}}"),
], unit="ops", options=TS, desc="A run is failed when any of its tasks did not succeed, even if an all_done task ran (spec §15.6).")
panel("timeseries", "Run duration", 12, 8, [
    t(f"histogram_quantile(0.5, sum by (le) (rate(taskflow_run_duration_seconds_bucket{{{ENV}}}[{RI}])))", "p50"),
    t(f"histogram_quantile(0.95, sum by (le) (rate(taskflow_run_duration_seconds_bucket{{{ENV}}}[{RI}])))", "p95"),
], unit="s", options=TS, desc="From the creation of a run to its last task.")

# --- HTTP API -----------------------------------------------------------------------------------
row("HTTP API (per handler)")
HTTP = f"{SVC}"
STREAMS = 'http_route!~".*/stream"'
panel("table", "Handlers over the selected range", 24, 7, [
    t(f"sum by (http_request_method, http_route) (rate(http_server_request_duration_seconds_count{{{HTTP}}}[$__range]))", instant=True, fmt="table"),
    t(f"histogram_quantile(0.5, sum by (le, http_request_method, http_route) (rate(http_server_request_duration_seconds_bucket{{{HTTP}}}[$__range])))", instant=True, fmt="table"),
    t(f"histogram_quantile(0.95, sum by (le, http_request_method, http_route) (rate(http_server_request_duration_seconds_bucket{{{HTTP}}}[$__range])))", instant=True, fmt="table"),
    t(f"histogram_quantile(0.99, sum by (le, http_request_method, http_route) (rate(http_server_request_duration_seconds_bucket{{{HTTP}}}[$__range])))", instant=True, fmt="table"),
    t(f'(sum by (http_request_method, http_route) (rate(http_server_request_duration_seconds_count{{{HTTP}, http_response_status_code=~"5.."}}[$__range])) or (0 * sum by (http_request_method, http_route) (rate(http_server_request_duration_seconds_count{{{HTTP}}}[$__range])))) / sum by (http_request_method, http_route) (rate(http_server_request_duration_seconds_count{{{HTTP}}}[$__range]))', instant=True, fmt="table"),
    t(f'(sum by (http_request_method, http_route) (rate(http_server_request_duration_seconds_count{{{HTTP}, http_response_status_code=~"4.."}}[$__range])) or (0 * sum by (http_request_method, http_route) (rate(http_server_request_duration_seconds_count{{{HTTP}}}[$__range])))) / sum by (http_request_method, http_route) (rate(http_server_request_duration_seconds_count{{{HTTP}}}[$__range]))', instant=True, fmt="table"),
], options=dict(TABLE, sortBy=[{"displayName": "req/s", "desc": True}]),
    transformations=table_tx({"http_request_method": "method", "http_route": "route", "Value #A": "req/s", "Value #B": "p50",
                              "Value #C": "p95", "Value #D": "p99", "Value #E": "5xx", "Value #F": "4xx"}),
    overrides=[unit_override("req/s", "reqps"), unit_override("p50", "s"), unit_override("p95", "s"), unit_override("p99", "s"),
               unit_override("5xx", "percentunit"), unit_override("4xx", "percentunit")],
    desc="Streams (/stream) live as long as the client: their latency is the connection lifetime, not a response time.")
panel("timeseries", "Requests by handler", 12, 8, [
    t(f"sum by (http_request_method, http_route) (rate(http_server_request_duration_seconds_count{{{HTTP}}}[{RI}]))", "{{http_request_method}} {{http_route}}"),
], unit="reqps", options=TS_TABLE)
panel("timeseries", "Latency p95 by handler (without streams)", 12, 8, [
    t(f"histogram_quantile(0.95, sum by (le, http_request_method, http_route) (rate(http_server_request_duration_seconds_bucket{{{HTTP}, {STREAMS}}}[{RI}])))", "{{http_request_method}} {{http_route}}", exemplar=True),
], unit="s", options=TS_TABLE)
panel("timeseries", "Responses by status", 8, 7, [
    t(f"sum by (http_response_status_code) (rate(http_server_request_duration_seconds_count{{{HTTP}}}[{RI}]))", "{{http_response_status_code}}"),
], unit="reqps", options=TS)
panel("timeseries", "In flight", 8, 7, [
    t(f"sum by (service_name) (http_server_active_requests{{{HTTP}}})", "active requests {{service_name}}"),
    t(f"sum by (service_name) (kestrel_active_connections{{{HTTP}}})", "connections {{service_name}}"),
    t(f"sum by (service_name) (kestrel_queued_connections{{{HTTP}}})", "queued connections {{service_name}}"),
], options=TS, field={"decimals": 0}, desc="Open SSE streams count as active requests and connections.")
panel("timeseries", "Unhandled exceptions", 8, 7, [
    t(f"sum by (error_type, aspnetcore_diagnostics_exception_result) (rate(aspnetcore_diagnostics_exceptions_total{{{HTTP}}}[{RI}])) or vector(0)", "{{error_type}} ({{aspnetcore_diagnostics_exception_result}})"),
], unit="ops", options=TS, desc="Exceptions that reached the ASP.NET Core exception handler; aborted = the client went away.")

# --- Messaging ----------------------------------------------------------------------------------
row("Messaging (MassTransit, per message type)")
MT = f"{SVC}"
panel("table", "Consumers over the selected range", 24, 7, [
    t(f"sum by (messaging_masstransit_message_type, messaging_masstransit_consumer_type) (rate(messaging_masstransit_consume_ea_total{{{MT}}}[$__range]))", instant=True, fmt="table"),
    t(f"histogram_quantile(0.5, sum by (le, messaging_masstransit_message_type, messaging_masstransit_consumer_type) (rate(messaging_masstransit_consume_duration_milliseconds_bucket{{{MT}}}[$__range])))", instant=True, fmt="table"),
    t(f"histogram_quantile(0.95, sum by (le, messaging_masstransit_message_type, messaging_masstransit_consumer_type) (rate(messaging_masstransit_consume_duration_milliseconds_bucket{{{MT}}}[$__range])))", instant=True, fmt="table"),
    t(f"histogram_quantile(0.99, sum by (le, messaging_masstransit_message_type, messaging_masstransit_consumer_type) (rate(messaging_masstransit_consume_duration_milliseconds_bucket{{{MT}}}[$__range])))", instant=True, fmt="table"),
    t(f"sum by (messaging_masstransit_message_type, messaging_masstransit_consumer_type) (increase(messaging_masstransit_consume_errors_ea_total{{{MT}}}[$__range]))", instant=True, fmt="table"),
], options=dict(TABLE, sortBy=[{"displayName": "msg/s", "desc": True}]),
    transformations=table_tx({"messaging_masstransit_message_type": "message", "messaging_masstransit_consumer_type": "consumer",
                              "Value #A": "msg/s", "Value #B": "p50", "Value #C": "p95", "Value #D": "p99", "Value #E": "errors"}),
    overrides=[unit_override("p50", "ms"), unit_override("p95", "ms"), unit_override("p99", "ms"), unit_override("msg/s", "ops")],
    desc="Consumers only; the saga is in the Saga panel. Empty errors: no consumer has failed in the range.")
panel("timeseries", "Consumed by message type", 8, 8, [
    t(f"sum by (messaging_masstransit_message_type) (rate(messaging_masstransit_consume_ea_total{{{MT}}}[{RI}]))", "{{messaging_masstransit_message_type}}"),
], unit="ops", options=TS)
panel("timeseries", "Consume p95 by message type", 8, 8, [
    t(f"histogram_quantile(0.95, sum by (le, messaging_masstransit_message_type) (rate(messaging_masstransit_consume_duration_milliseconds_bucket{{{MT}}}[{RI}])))", "{{messaging_masstransit_message_type}}"),
], unit="ms", options=TS, desc="RunJob is the whole job run on the worker.")
panel("timeseries", "Saga (job-state)", 8, 8, [
    t(f"sum(rate(messaging_masstransit_saga_ea_total{{{MT}}}[{RI}]))", "saga msg/s"),
    t(f"histogram_quantile(0.95, sum by (le) (rate(messaging_masstransit_saga_duration_milliseconds_bucket{{{MT}}}[{RI}])))", "saga p95"),
    t(f"histogram_quantile(0.99, sum by (le) (rate(messaging_masstransit_saga_duration_milliseconds_bucket{{{MT}}}[{RI}])))", "saga p99"),
], options=TS, overrides=[unit_override("saga p95", "ms"), unit_override("saga p99", "ms"), unit_override("saga msg/s", "ops")])
panel("timeseries", "Received by queue", 8, 8, [
    t(f'sum by (q) ({temp_queues(f"rate(messaging_masstransit_receive_ea_total{{{MT}}}[{RI}])", "messaging_masstransit_destination")})', "{{q}}"),
], unit="ops", options=TS, desc="Per-instance queues (coordinator-ui-*, worker-control-*) are summed.")
panel("timeseries", "Sent by exchange", 8, 8, [
    t(f'sum by (messaging_masstransit_destination) (rate(messaging_masstransit_send_ea_total{{{MT}}}[{RI}]))', "{{messaging_masstransit_destination}}"),
    t(f'sum(rate(messaging_masstransit_outbox_delivery_ea_total{{{MT}}}[{RI}]))', "outbox delivered"),
], unit="ops", options=TS)
panel("timeseries", "Errors", 8, 8, [
    t(f"sum by (messaging_masstransit_message_type) (rate(messaging_masstransit_consume_errors_ea_total{{{MT}}}[{RI}])) or vector(0)", "consume {{messaging_masstransit_message_type}}"),
    t(f'sum by (q) ({temp_queues(f"rate(messaging_masstransit_receive_errors_ea_total{{{MT}}}[{RI}])", "messaging_masstransit_destination")})', "receive {{q}}"),
    t(f"sum by (messaging_masstransit_destination) (rate(messaging_masstransit_send_errors_ea_total{{{MT}}}[{RI}]))", "send {{messaging_masstransit_destination}}"),
], unit="ops", options=TS)

# --- RabbitMQ -----------------------------------------------------------------------------------
row("RabbitMQ (per queue / exchange)")
panel("timeseries", "Queue depth", 8, 8, [
    t(f'sum by (q) ({temp_queues("rabbitmq_detailed_queue_messages_ready", "queue")})', "{{q}} ready"),
    t(f'sum by (q) ({temp_queues("rabbitmq_detailed_queue_messages_unacked", "queue")})', "{{q}} unacked"),
], options=TS_TABLE, field={"decimals": 0})
panel("timeseries", "Delivered / acked / redelivered", 8, 8, [
    t(f'sum by (q) ({temp_queues(f"rate(rabbitmq_detailed_queue_messages_delivered_ack_total[{RI}])", "queue")})', "{{q}} delivered"),
    t(f'sum by (q) ({temp_queues(f"rate(rabbitmq_detailed_queue_messages_acked_total[{RI}])", "queue")})', "{{q}} acked"),
    t(f'sum by (q) ({temp_queues(f"rate(rabbitmq_detailed_queue_messages_redelivered_total[{RI}])", "queue")}) > 0', "{{q}} redelivered"),
], unit="ops", options=TS_TABLE, desc="Redelivered RunJob means a lost attempt (spec ADR-10).")
panel("timeseries", "Published by exchange", 8, 8, [
    t(f"sum by (exchange) (rate(rabbitmq_detailed_exchange_messages_published_total[{RI}]))", "{{exchange}}"),
    t(f"sum(rate(rabbitmq_detailed_exchange_messages_unroutable_dropped_total[{RI}])) or vector(0)", "unroutable dropped"),
], unit="ops", options=TS_TABLE)
panel("timeseries", "Consumer utilisation", 8, 7, [
    t(f'avg by (q) ({temp_queues("rabbitmq_detailed_queue_consumer_utilisation", "queue")})', "{{q}}"),
], unit="percentunit", options=TS, desc="Share of time the queue could deliver to consumers immediately; low with a backlog = consumers are the bottleneck.")
panel("timeseries", "Connections and channels", 8, 7, [
    t("sum(rabbitmq_connections)", "connections"),
    t("sum(rabbitmq_channels)", "channels"),
], options=TS, field={"decimals": 0})
panel("timeseries", "Node memory and disk", 8, 7, [
    t("sum(rabbitmq_process_resident_memory_bytes)", "memory used"),
    t("sum(rabbitmq_resident_memory_limit_bytes)", "memory watermark"),
    t("sum(rabbitmq_disk_space_available_bytes)", "disk free"),
    t("sum(rabbitmq_disk_space_available_limit_bytes)", "disk free limit"),
], unit="bytes", options=TS, desc="Crossing a watermark raises a RabbitMQ alarm and blocks all publishers.")

# --- Storage (SeaweedFS) ------------------------------------------------------------------------
row("Storage (SeaweedFS)")
DISK = "SeaweedFS_volumeServer_resource"
SW_COUNTER = '{{__name__=~"SeaweedFS_volumeServer_{0}(_total)?"}}'
panel("stat", "Free disk", 4, 7, [t(f'min by (name) ({DISK}{{type="avail"}} / ignoring(type) {DISK}{{type="all"}})', "{{name}}")],
      unit="percentunit", options=STAT, field=thresholds(("red", None), ("orange", 0.1), ("green", 0.2)),
      desc="Available to SeaweedFS / disk size. Alerts: StorageSpaceLow below 20 %, StorageSpaceCritical at 10 % or less.")
panel("timeseries", "Disk", 8, 7, [
    t(f'max by (name) ({DISK}{{type="all"}})', "{{name}} size"),
    t(f'max by (name) ({DISK}{{type="all"}}) - max by (name) ({DISK}{{type="avail"}})', "{{name}} used"),
    t(f'max by (name) ({DISK}{{type="avail"}})', "{{name}} available"),
], unit="bytes", options=TS, desc="The disk under the data directory, as the volume server sees it.")
panel("timeseries", "Uploads in flight", 6, 7, [
    t("sum(SeaweedFS_s3_in_flight_upload_count)", "uploads"),
    t("sum(SeaweedFS_s3_in_flight_upload_bytes)", "bytes"),
], options=TS, overrides=[unit_override("bytes", "bytes")])
panel("timeseries", "Disk errors", 6, 7, [
    t("max by (name) (SeaweedFS_volumeServer_disk_error_status)", "{{name}} error status"),
    t(f'sum(rate({SW_COUNTER.format("file_write_failures")}[{RI}])) or vector(0)', "write failures"),
    t(f'sum(rate({SW_COUNTER.format("file_read_failures")}[{RI}])) or vector(0)', "read failures"),
    t(f'sum(rate({SW_COUNTER.format("storage_io_error")}[{RI}])) or vector(0)', "I/O errors"),
], options=TS, desc="StorageDiskError fires when the error status stays non-zero for a minute.")
panel("timeseries", "Resources by status", 8, 7, [
    t(f"max by (status, created_by) (taskflow_resources{{{ENV}}})", "{{created_by}} {{status}}"),
], options=TS, field={"decimals": 0}, desc="From Postgres (max over coordinators). pending: no content yet; failed: the upload did not match.")
panel("timeseries", "Resource size", 8, 7, [
    t(f'max by (created_by) (taskflow_resources_size_bytes{{{ENV}, status="ready"}})', "{{created_by}} ready"),
    t(f'max by (created_by) (taskflow_resources_size_bytes{{{ENV}, status="pending"}})', "{{created_by}} pending"),
], unit="bytes", options=TS, desc="Pending user uploads count with their declared size.")
panel("timeseries", "Resource cleanup lag", 8, 7, [
    t(f"max(taskflow_resources_cleanup_lag_seconds{{{ENV}}})", "oldest expired waiting"),
], unit="s", options=TS, desc="ResourceCleanupLagging fires above an hour for 10 minutes.")

# --- Database client ----------------------------------------------------------------------------
row("Database (Npgsql client, per service)")
DB = f"{SVC}"
panel("timeseries", "Commands per second", 8, 8, [
    t(f"sum by (service_name) (rate(db_client_operation_duration_seconds_count{{{DB}}}[{RI}]))", "{{service_name}}"),
    t(f"sum by (service_name) (rate(db_client_operation_failed_total{{{DB}}}[{RI}])) or vector(0)", "failed {{service_name}}"),
], unit="ops", options=TS)
panel("timeseries", "Command duration", 8, 8, [
    t(f"histogram_quantile(0.5, sum by (le) (rate(db_client_operation_duration_seconds_bucket{{{DB}}}[{RI}])))", "p50"),
    t(f"histogram_quantile(0.95, sum by (le) (rate(db_client_operation_duration_seconds_bucket{{{DB}}}[{RI}])))", "p95", exemplar=True),
    t(f"histogram_quantile(0.99, sum by (le) (rate(db_client_operation_duration_seconds_bucket{{{DB}}}[{RI}])))", "p99"),
], unit="s", options=TS, desc="Npgsql reports duration per pool, not per query; per-query statistics come from Postgres (pg_stat_statements).")
panel("timeseries", "Connection pool", 8, 8, [
    t(f'sum by (service_name, db_client_connection_state) (db_client_connection_count{{{DB}, db_client_connection_pool_name!~".*Pooling=False.*"}})', "{{service_name}} {{db_client_connection_state}}"),
    t(f'max by (service_name) (db_client_connection_max{{{DB}, db_client_connection_pool_name!~".*Pooling=False.*"}})', "{{service_name}} max"),
    t(f"sum by (service_name) (db_client_operation_npgsql_executing{{{DB}}})", "{{service_name}} executing"),
], options=TS, field={"decimals": 0}, desc="Used close to max means requests wait for a connection.")
panel("timeseries", "New physical connections p95", 12, 7, [
    t(f"histogram_quantile(0.95, sum by (le, service_name) (rate(db_client_connection_npgsql_create_time_seconds_bucket{{{DB}}}[{RI}])))", "{{service_name}}"),
], unit="s", options=TS)
panel("timeseries", "Bytes to / from Postgres", 12, 7, [
    t(f"sum by (service_name) (rate(db_client_operation_npgsql_bytes_written_total{{{DB}}}[{RI}]))", "written {{service_name}}"),
    t(f"sum by (service_name) (rate(db_client_operation_npgsql_bytes_read_total{{{DB}}}[{RI}]))", "read {{service_name}}"),
], unit="Bps", options=TS)

# --- Database server ----------------------------------------------------------------------------
row("Database (Postgres server, per table)", collapsed=True)
PG = 'postgresql_database_name="taskflow"'
panel("stat", "Cache hit ratio", 4, 4,
      [t(f"sum(rate(postgresql_blks_hit_total{{{PG}}}[$__range])) / (sum(rate(postgresql_blks_hit_total{{{PG}}}[$__range])) + sum(rate(postgresql_blks_read_total{{{PG}}}[$__range])))")],
      unit="percentunit", options=STAT, field=thresholds(("red", None), ("orange", 0.9), ("green", 0.99)))
panel("stat", "Backends / max", 4, 4, [t(f"sum(postgresql_backends{{{PG}}}) / max(postgresql_connection_max)")], unit="percentunit",
      options=STAT, field=thresholds(("green", None), ("orange", 0.7), ("red", 0.9)))
panel("stat", "Deadlocks", 4, 4, [t(f"sum(increase(postgresql_deadlocks_total{{{PG}}}[$__range])) or vector(0)")], options=STAT,
      field=thresholds(("green", None), ("red", 1)))
panel("stat", "Rollback ratio", 4, 4,
      [t(f"sum(rate(postgresql_rollbacks_total{{{PG}}}[$__range])) / (sum(rate(postgresql_commits_total{{{PG}}}[$__range])) + sum(rate(postgresql_rollbacks_total{{{PG}}}[$__range])))")],
      unit="percentunit", options=STAT, field=thresholds(("green", None), ("orange", 0.05), ("red", 0.2)))
panel("stat", "Database size", 4, 4, [t(f"sum(postgresql_db_size_bytes{{{PG}}})")], unit="bytes", options=STAT, field=thresholds(("blue", None)))
panel("stat", "Temp files", 4, 4, [t(f"sum(increase(postgresql_temp_files_total{{{PG}}}[$__range])) or vector(0)")], options=STAT,
      field=thresholds(("green", None), ("orange", 1)), desc="Queries that spilled to disk (work_mem too small).")
panel("timeseries", "Transactions", 8, 8, [
    t(f"sum(rate(postgresql_commits_total{{{PG}}}[{RI}]))", "commits"),
    t(f"sum(rate(postgresql_rollbacks_total{{{PG}}}[{RI}]))", "rollbacks"),
], unit="ops", options=TS)
panel("timeseries", "Rows", 8, 8, [
    t(f"sum(rate(postgresql_tup_returned_total{{{PG}}}[{RI}]))", "returned"),
    t(f"sum(rate(postgresql_tup_fetched_total{{{PG}}}[{RI}]))", "fetched"),
    t(f"sum(rate(postgresql_tup_inserted_total{{{PG}}}[{RI}]))", "inserted"),
    t(f"sum(rate(postgresql_tup_updated_total{{{PG}}}[{RI}]))", "updated"),
    t(f"sum(rate(postgresql_tup_deleted_total{{{PG}}}[{RI}]))", "deleted"),
], unit="ops", options=TS, desc="returned much larger than fetched = sequential scans read rows they throw away.")
panel("timeseries", "Backends and locks", 8, 8, [
    t(f"sum(postgresql_backends{{{PG}}})", "backends"),
    t("max(postgresql_connection_max)", "max_connections"),
    t(f"sum by (mode) (postgresql_database_locks{{{PG}}})", "locks {{mode}}"),
], options=TS, field={"decimals": 0})
panel("table", "Tables over the selected range", 24, 7, [
    t(f'sum by (postgresql_table_name) (rate(postgresql_operations_total{{{PG}, operation="ins"}}[$__range]))', instant=True, fmt="table"),
    t(f'sum by (postgresql_table_name) (rate(postgresql_operations_total{{{PG}, operation=~"upd|hot_upd"}}[$__range]))', instant=True, fmt="table"),
    t(f'sum by (postgresql_table_name) (rate(postgresql_operations_total{{{PG}, operation="del"}}[$__range]))', instant=True, fmt="table"),
    t(f'sum by (postgresql_table_name) (postgresql_rows{{{PG}, state="live"}})', instant=True, fmt="table"),
    t(f'sum by (postgresql_table_name) (postgresql_rows{{{PG}, state="dead"}})', instant=True, fmt="table"),
    t(f'sum by (postgresql_table_name) (increase(postgresql_sequential_scans_total{{{PG}}}[$__range]))', instant=True, fmt="table"),
    t(f'sum by (postgresql_table_name) (increase(postgresql_index_scans_total{{{PG}}}[$__range]))', instant=True, fmt="table"),
    t(f'sum by (postgresql_table_name) (postgresql_table_size_bytes{{{PG}}})', instant=True, fmt="table"),
], options=dict(TABLE, sortBy=[{"displayName": "size", "desc": True}]),
    transformations=table_tx({"postgresql_table_name": "table", "Value #A": "ins/s", "Value #B": "upd/s", "Value #C": "del/s",
                              "Value #D": "live rows", "Value #E": "dead rows", "Value #F": "seq scans", "Value #G": "index scans",
                              "Value #H": "size"}),
    overrides=[unit_override("ins/s", "ops"), unit_override("upd/s", "ops"), unit_override("del/s", "ops"), unit_override("size", "bytes"),
               unit_override("live rows", "short"), unit_override("dead rows", "short")],
    desc="Many dead rows = vacuum lags behind; seq scans on a big table = a missing index.")
panel("timeseries", "Writes by table", 12, 8, [
    t(f'sum by (postgresql_table_name, operation) (rate(postgresql_operations_total{{{PG}}}[{RI}])) > 0', "{{postgresql_table_name}} {{operation}}"),
], unit="ops", options=TS_TABLE)
panel("timeseries", "Table size", 12, 8, [
    t(f"sum by (postgresql_table_name) (postgresql_table_size_bytes{{{PG}}})", "{{postgresql_table_name}}"),
], unit="bytes", options=TS_TABLE)

# --- Runtime per instance -----------------------------------------------------------------------
row("Runtime (.NET, per instance)", collapsed=True)
RT = f"{SVC}"
INST = "{{service_name}} {{inst}}"
panel("timeseries", "CPU", 8, 8, [
    t(with_instance(f"sum by (service_name, instance) (rate(dotnet_process_cpu_time_seconds_total{{{RT}}}[{RI}]))"), INST),
], unit="short", options=TS_TABLE, desc="CPU cores used by the process (user + system).")
panel("timeseries", "Working set", 8, 8, [
    t(with_instance(f"sum by (service_name, instance) (dotnet_process_memory_working_set_bytes{{{RT}}})"), INST),
], unit="bytes", options=TS_TABLE)
panel("timeseries", "GC heap after last collection", 8, 8, [
    t(with_instance(f"sum by (service_name, instance) (dotnet_gc_last_collection_heap_size_bytes{{{RT}}})"), INST),
], unit="bytes", options=TS_TABLE)
panel("timeseries", "GC collections", 8, 8, [
    t(f"sum by (service_name, gc_heap_generation) (rate(dotnet_gc_collections_total{{{RT}}}[{RI}]))", "{{service_name}} {{gc_heap_generation}}"),
], unit="ops", options=TS)
panel("timeseries", "GC pause (share of time)", 8, 8, [
    t(with_instance(f"sum by (service_name, instance) (rate(dotnet_gc_pause_time_seconds_total{{{RT}}}[{RI}]))"), INST),
], unit="percentunit", options=TS)
panel("timeseries", "Thread pool", 8, 8, [
    t(with_instance(f"sum by (service_name, instance) (dotnet_thread_pool_thread_count{{{RT}}})"), "threads " + INST),
    t(with_instance(f"sum by (service_name, instance) (dotnet_thread_pool_queue_length{{{RT}}})"), "queued " + INST),
], options=TS, desc="A growing queue with few threads = thread pool starvation (sync-over-async).")
panel("timeseries", "Exceptions by type", 12, 8, [
    t(f"sum by (service_name, error_type) (rate(dotnet_exceptions_total{{{RT}}}[{RI}]))", "{{service_name}} {{error_type}}"),
], unit="ops", options=TS_TABLE, desc="First-chance exceptions, handled ones included.")
panel("timeseries", "Lock contention", 12, 8, [
    t(f"sum by (service_name) (rate(dotnet_monitor_lock_contentions_total{{{RT}}}[{RI}]))", "{{service_name}}"),
], unit="ops", options=TS)
LIVE = f"on(service_name, instance) (time() - timestamp(dotnet_process_cpu_count{{{RT}}}) < 90)"
panel("table", "Instances", 24, 6, [
    t(f"max by (service_name, instance) (resets(dotnet_process_cpu_time_seconds_total{{{RT}}}[$__range])) and {LIVE}", instant=True, fmt="table"),
    t(f"sum by (service_name, instance) (rate(dotnet_process_cpu_time_seconds_total{{{RT}}}[5m])) and {LIVE}", instant=True, fmt="table"),
    t(f"max by (service_name, instance) (dotnet_process_memory_working_set_bytes{{{RT}}}) and {LIVE}", instant=True, fmt="table"),
], options=dict(TABLE, sortBy=[{"displayName": "restarts", "desc": True}]),
    transformations=table_tx({"service_name": "service", "Value #A": "restarts", "Value #B": "CPU cores", "Value #C": "working set"}),
    overrides=[unit_override("working set", "bytes"), unit_override("restarts", "short")],
    desc="Live instances (exported within 90 s); the instance is the host name. Restarts over the selected range are counter resets of the process CPU time: a restarted container keeps its host name, so the instance stays the same.")

# --- Logs ---------------------------------------------------------------------------------------
row("Service logs (Loki)", collapsed=True)
panel("timeseries", "Warnings and errors by service", 24, 7, [
    t('sum by (service_name, severity_text) (count_over_time({service_name=~"$service"} | severity_text=~"Warning|Error|Critical" [$__interval]))',
      "{{service_name}} {{severity_text}}", ds=LOKI),
], options=TS, ds=LOKI, field={"custom": {"drawStyle": "bars", "fillOpacity": 60}})
panel("logs", "Errors", 24, 10, [
    t('{service_name=~"$service"} | severity_text=~"Error|Critical"', ds=LOKI),
], options={"showTime": True, "wrapLogMessage": True, "sortOrder": "Descending", "enableLogDetails": True}, ds=LOKI)

# --- layout -------------------------------------------------------------------------------------
panels = []
y = 0
for row_panel, children in rows:
    row_panel["gridPos"] = {"x": 0, "y": y, "w": 24, "h": 1}
    y += 1
    x = 0
    line_h = 0
    for p in children:
        w, h = p["gridPos"]["w"], p["gridPos"]["h"]
        if x + w > 24:
            y += line_h
            x, line_h = 0, 0
        p["gridPos"].update({"x": x, "y": y})
        x += w
        line_h = max(line_h, h)
    y += line_h
    if row_panel["collapsed"]:
        row_panel["panels"] = children
        panels.append(row_panel)
    else:
        panels.append(row_panel)
        panels.extend(children)


def var(name, label, query, all_value=".*"):
    return {"name": name, "label": label, "type": "query", "datasource": PROM, "query": {"query": query, "refId": name},
            "definition": query, "includeAll": True, "allValue": all_value, "multi": True,
            "current": {"text": ["All"], "value": ["$__all"]}, "refresh": 2, "sort": 1}


dashboard = {
    "uid": "taskflow-overview",
    "title": "TaskFlow Overview",
    "description": "On-call view of TaskFlow: jobs, API, messaging, RabbitMQ, storage, Postgres, runtime, logs (spec §9).",
    "tags": ["taskflow"],
    "timezone": "browser",
    "editable": False,
    "graphTooltip": 1,
    "refresh": "30s",
    "time": {"from": "now-1h", "to": "now"},
    "schemaVersion": 41,
    "version": 1,
    "templating": {"list": [
        var("env", "Environment", "label_values(taskflow_jobs_submitted_total, deployment_environment_name)"),
        var("service", "Service", 'label_values(dotnet_process_cpu_count{deployment_environment_name=~"$env"}, service_name)', all_value=".+"),
    ]},
    "annotations": {"list": []},
    "links": [],
    "panels": panels,
}

json.dump(dashboard, open(sys.argv[1], "w", encoding="utf-8"), indent=2, ensure_ascii=False)
open(sys.argv[1], "a", encoding="utf-8").write("\n")
count = sum(1 + len(c) for _, c in rows)
print(count, "panels including", len(rows), "rows")
