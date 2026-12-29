using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TaskFlow.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddTriggers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "trigger_id",
                table: "runs",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "trigger_id",
                table: "jobs",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "triggers",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    cron = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    time_zone = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    overlap = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    kind = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    body = table.Column<string>(type: "jsonb", nullable: false),
                    paused = table.Column<bool>(type: "boolean", nullable: false),
                    next_fire_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_job_id = table.Column<Guid>(type: "uuid", nullable: true),
                    last_run_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_triggers", x => x.id);
                    table.CheckConstraint("ck_triggers_kind", "kind in ('job', 'run')");
                    table.CheckConstraint("ck_triggers_overlap", "overlap in ('skip', 'allow')");
                });

            migrationBuilder.CreateTable(
                name: "trigger_fires",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    trigger_id = table.Column<Guid>(type: "uuid", nullable: false),
                    scheduled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    fired_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    outcome = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    job_id = table.Column<Guid>(type: "uuid", nullable: true),
                    run_id = table.Column<Guid>(type: "uuid", nullable: true),
                    missed = table.Column<int>(type: "integer", nullable: false),
                    error = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_trigger_fires", x => x.id);
                    table.CheckConstraint("ck_trigger_fires_outcome", "outcome in ('created', 'skipped_overlap', 'failed')");
                    table.ForeignKey(
                        name: "fk_trigger_fires_triggers_trigger_id",
                        column: x => x.trigger_id,
                        principalTable: "triggers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_runs_trigger_id",
                table: "runs",
                column: "trigger_id");

            migrationBuilder.CreateIndex(
                name: "ix_jobs_trigger_id",
                table: "jobs",
                column: "trigger_id");

            migrationBuilder.CreateIndex(
                name: "ix_trigger_fires_trigger_id_id",
                table: "trigger_fires",
                columns: new[] { "trigger_id", "id" },
                descending: new[] { false, true });

            migrationBuilder.CreateIndex(
                name: "ix_triggers_next_fire_at",
                table: "triggers",
                column: "next_fire_at",
                filter: "not paused");

            migrationBuilder.AddForeignKey(
                name: "fk_jobs_triggers_trigger_id",
                table: "jobs",
                column: "trigger_id",
                principalTable: "triggers",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "fk_runs_triggers_trigger_id",
                table: "runs",
                column: "trigger_id",
                principalTable: "triggers",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_jobs_triggers_trigger_id",
                table: "jobs");

            migrationBuilder.DropForeignKey(
                name: "fk_runs_triggers_trigger_id",
                table: "runs");

            migrationBuilder.DropTable(
                name: "trigger_fires");

            migrationBuilder.DropTable(
                name: "triggers");

            migrationBuilder.DropIndex(
                name: "ix_runs_trigger_id",
                table: "runs");

            migrationBuilder.DropIndex(
                name: "ix_jobs_trigger_id",
                table: "jobs");

            migrationBuilder.DropColumn(
                name: "trigger_id",
                table: "runs");

            migrationBuilder.DropColumn(
                name: "trigger_id",
                table: "jobs");
        }
    }
}
