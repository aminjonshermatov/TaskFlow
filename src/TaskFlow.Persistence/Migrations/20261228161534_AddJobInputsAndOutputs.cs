using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TaskFlow.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddJobInputsAndOutputs : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_resources_created_by_job_id_created_by_attempt",
                table: "resources");

            migrationBuilder.AddColumn<string>(
                name: "outputs",
                table: "jobs",
                type: "jsonb",
                nullable: false,
                defaultValueSql: "'[]'::jsonb");

            migrationBuilder.CreateTable(
                name: "job_inputs",
                columns: table => new
                {
                    job_id = table.Column<Guid>(type: "uuid", nullable: false),
                    path = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    resource_id = table.Column<Guid>(type: "uuid", nullable: false),
                    parent_key = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    output_name = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_job_inputs", x => new { x.job_id, x.path });
                    table.ForeignKey(
                        name: "fk_job_inputs_jobs_job_id",
                        column: x => x.job_id,
                        principalTable: "jobs",
                        principalColumn: "correlation_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_resources_job_output",
                table: "resources",
                columns: new[] { "created_by_job_id", "created_by_attempt", "output_name" },
                unique: true,
                filter: "created_by_kind = 'job'");

            migrationBuilder.CreateIndex(
                name: "ix_job_inputs_resource_id",
                table: "job_inputs",
                column: "resource_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "job_inputs");

            migrationBuilder.DropIndex(
                name: "ix_resources_job_output",
                table: "resources");

            migrationBuilder.DropColumn(
                name: "outputs",
                table: "jobs");

            migrationBuilder.CreateIndex(
                name: "ix_resources_created_by_job_id_created_by_attempt",
                table: "resources",
                columns: new[] { "created_by_job_id", "created_by_attempt" });
        }
    }
}
