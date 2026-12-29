using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TaskFlow.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ResourcesAsTar : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_resources_kind",
                table: "resources");

            migrationBuilder.DropPrimaryKey(
                name: "pk_job_inputs",
                table: "job_inputs");

            migrationBuilder.DropColumn(
                name: "kind",
                table: "resources");

            migrationBuilder.AddColumn<List<string>>(
                name: "files",
                table: "resources",
                type: "text[]",
                nullable: false,
                defaultValueSql: "'{}'::text[]");

            migrationBuilder.Sql("update resources set expires_at = now() where expires_at > now();");

            migrationBuilder.AddColumn<int>(
                name: "ordinal",
                table: "job_inputs",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.Sql("""
                update job_inputs i
                set ordinal = numbered.ordinal
                from (
                    select job_id, path, (row_number() over (partition by job_id order by parent_key nulls first, path) - 1)::int as ordinal
                    from job_inputs) numbered
                where i.job_id = numbered.job_id and i.path = numbered.path;
                """);

            migrationBuilder.AddPrimaryKey(
                name: "pk_job_inputs",
                table: "job_inputs",
                columns: new[] { "job_id", "ordinal" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropPrimaryKey(
                name: "pk_job_inputs",
                table: "job_inputs");

            migrationBuilder.DropColumn(
                name: "files",
                table: "resources");

            migrationBuilder.DropColumn(
                name: "ordinal",
                table: "job_inputs");

            migrationBuilder.AddColumn<string>(
                name: "kind",
                table: "resources",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddPrimaryKey(
                name: "pk_job_inputs",
                table: "job_inputs",
                columns: new[] { "job_id", "path" });

            migrationBuilder.AddCheckConstraint(
                name: "ck_resources_kind",
                table: "resources",
                sql: "kind in ('file', 'directory')");
        }
    }
}
