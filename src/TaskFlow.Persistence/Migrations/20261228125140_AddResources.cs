using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TaskFlow.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddResources : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "resources",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    size = table.Column<long>(type: "bigint", nullable: true),
                    sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    created_by_kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    created_by_job_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_by_attempt = table.Column<int>(type: "integer", nullable: true),
                    output_name = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_resources", x => x.id);
                    table.CheckConstraint("ck_resources_created_by", "(created_by_kind = 'user' and created_by_job_id is null and created_by_attempt is null and output_name is null) or (created_by_kind = 'job' and created_by_job_id is not null and created_by_attempt is not null and output_name is not null)");
                    table.CheckConstraint("ck_resources_kind", "kind in ('file', 'directory')");
                    table.CheckConstraint("ck_resources_status", "status in ('pending', 'ready', 'failed')");
                });

            migrationBuilder.CreateIndex(
                name: "ix_resources_created_by_job_id_created_by_attempt",
                table: "resources",
                columns: new[] { "created_by_job_id", "created_by_attempt" });

            migrationBuilder.CreateIndex(
                name: "ix_resources_expires_at",
                table: "resources",
                column: "expires_at");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "resources");
        }
    }
}
