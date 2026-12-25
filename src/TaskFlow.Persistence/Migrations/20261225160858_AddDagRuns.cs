using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TaskFlow.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddDagRuns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "run_id",
                table: "jobs",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "task_key",
                table: "jobs",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "trigger_rule",
                table: "jobs",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "runs",
                columns: table => new
                {
                    correlation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    current_state = table.Column<string>(type: "text", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    idempotency_key = table.Column<string>(type: "text", nullable: true),
                    request_hash = table.Column<byte[]>(type: "bytea", nullable: true),
                    trace_parent = table.Column<string>(type: "text", nullable: true),
                    cancel_requested_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    finished_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_runs", x => x.correlation_id);
                });

            migrationBuilder.CreateTable(
                name: "job_edges",
                columns: table => new
                {
                    parent_id = table.Column<Guid>(type: "uuid", nullable: false),
                    child_id = table.Column<Guid>(type: "uuid", nullable: false),
                    run_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_job_edges", x => new { x.parent_id, x.child_id });
                    table.CheckConstraint("ck_job_edges_not_a_loop", "parent_id <> child_id");
                    table.ForeignKey(
                        name: "fk_job_edges_jobs_child_id",
                        column: x => x.child_id,
                        principalTable: "jobs",
                        principalColumn: "correlation_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_job_edges_jobs_parent_id",
                        column: x => x.parent_id,
                        principalTable: "jobs",
                        principalColumn: "correlation_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_job_edges_runs_run_id",
                        column: x => x.run_id,
                        principalTable: "runs",
                        principalColumn: "correlation_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "run_tasks",
                columns: table => new
                {
                    run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    job_id = table.Column<Guid>(type: "uuid", nullable: false),
                    task_key = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    trigger_rule = table.Column<int>(type: "integer", nullable: false),
                    status = table.Column<string>(type: "text", nullable: true),
                    released = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_run_tasks", x => new { x.run_id, x.job_id });
                    table.ForeignKey(
                        name: "fk_run_tasks_jobs_job_id",
                        column: x => x.job_id,
                        principalTable: "jobs",
                        principalColumn: "correlation_id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_run_tasks_runs_run_id",
                        column: x => x.run_id,
                        principalTable: "runs",
                        principalColumn: "correlation_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_jobs_run_id_task_key",
                table: "jobs",
                columns: new[] { "run_id", "task_key" },
                unique: true,
                filter: "run_id is not null");

            migrationBuilder.CreateIndex(
                name: "ix_jobs_standalone",
                table: "jobs",
                column: "correlation_id",
                descending: new bool[0],
                filter: "run_id is null");

            migrationBuilder.CreateIndex(
                name: "ix_job_edges_child_id",
                table: "job_edges",
                column: "child_id");

            migrationBuilder.CreateIndex(
                name: "ix_job_edges_run_id",
                table: "job_edges",
                column: "run_id");

            migrationBuilder.CreateIndex(
                name: "ix_run_tasks_job_id",
                table: "run_tasks",
                column: "job_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_run_tasks_run_id_task_key",
                table: "run_tasks",
                columns: new[] { "run_id", "task_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_runs_current_state_correlation_id",
                table: "runs",
                columns: new[] { "current_state", "correlation_id" },
                descending: new[] { false, true });

            migrationBuilder.CreateIndex(
                name: "ix_runs_idempotency_key",
                table: "runs",
                column: "idempotency_key",
                unique: true,
                filter: "idempotency_key is not null");

            migrationBuilder.AddForeignKey(
                name: "fk_jobs_runs_run_id",
                table: "jobs",
                column: "run_id",
                principalTable: "runs",
                principalColumn: "correlation_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_jobs_runs_run_id",
                table: "jobs");

            migrationBuilder.DropTable(
                name: "job_edges");

            migrationBuilder.DropTable(
                name: "run_tasks");

            migrationBuilder.DropTable(
                name: "runs");

            migrationBuilder.DropIndex(
                name: "ix_jobs_run_id_task_key",
                table: "jobs");

            migrationBuilder.DropIndex(
                name: "ix_jobs_standalone",
                table: "jobs");

            migrationBuilder.DropColumn(
                name: "run_id",
                table: "jobs");

            migrationBuilder.DropColumn(
                name: "task_key",
                table: "jobs");

            migrationBuilder.DropColumn(
                name: "trigger_rule",
                table: "jobs");
        }
    }
}
