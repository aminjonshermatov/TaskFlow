using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TaskFlow.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddTemplates : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_triggers_kind",
                table: "triggers");

            migrationBuilder.AddColumn<Guid>(
                name: "template_id",
                table: "triggers",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "params",
                table: "runs",
                type: "jsonb",
                nullable: false,
                defaultValueSql: "'{}'::jsonb");

            migrationBuilder.AddColumn<Guid>(
                name: "template_id",
                table: "runs",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "template_version",
                table: "runs",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "params",
                table: "jobs",
                type: "jsonb",
                nullable: false,
                defaultValueSql: "'{}'::jsonb");

            migrationBuilder.CreateTable(
                name: "templates",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    normalized_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    description = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    latest_version = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_templates", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "template_versions",
                columns: table => new
                {
                    template_id = table.Column<Guid>(type: "uuid", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    definition = table.Column<string>(type: "jsonb", nullable: false),
                    @params = table.Column<string>(name: "params", type: "jsonb", nullable: false),
                    layout = table.Column<string>(type: "jsonb", nullable: false),
                    task_count = table.Column<int>(type: "integer", nullable: false),
                    note = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_template_versions", x => new { x.template_id, x.version });
                    table.ForeignKey(
                        name: "fk_template_versions_templates_template_id",
                        column: x => x.template_id,
                        principalTable: "templates",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_triggers_template_id",
                table: "triggers",
                column: "template_id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_triggers_kind",
                table: "triggers",
                sql: "kind in ('job', 'run', 'template')");

            migrationBuilder.CreateIndex(
                name: "ix_runs_template_id_correlation_id",
                table: "runs",
                columns: new[] { "template_id", "correlation_id" },
                descending: new[] { false, true },
                filter: "template_id is not null");

            migrationBuilder.CreateIndex(
                name: "ix_templates_normalized_name",
                table: "templates",
                column: "normalized_name",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "fk_triggers_templates_template_id",
                table: "triggers",
                column: "template_id",
                principalTable: "templates",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_triggers_templates_template_id",
                table: "triggers");

            migrationBuilder.DropTable(
                name: "template_versions");

            migrationBuilder.DropTable(
                name: "templates");

            migrationBuilder.DropIndex(
                name: "ix_triggers_template_id",
                table: "triggers");

            migrationBuilder.DropCheckConstraint(
                name: "ck_triggers_kind",
                table: "triggers");

            migrationBuilder.DropIndex(
                name: "ix_runs_template_id_correlation_id",
                table: "runs");

            migrationBuilder.DropColumn(
                name: "template_id",
                table: "triggers");

            migrationBuilder.DropColumn(
                name: "params",
                table: "runs");

            migrationBuilder.DropColumn(
                name: "template_id",
                table: "runs");

            migrationBuilder.DropColumn(
                name: "template_version",
                table: "runs");

            migrationBuilder.DropColumn(
                name: "params",
                table: "jobs");

            migrationBuilder.AddCheckConstraint(
                name: "ck_triggers_kind",
                table: "triggers",
                sql: "kind in ('job', 'run')");
        }
    }
}
