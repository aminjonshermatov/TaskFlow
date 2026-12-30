using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TaskFlow.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class WorkerSlots : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "running_job_id",
                table: "workers");

            migrationBuilder.AddColumn<Guid[]>(
                name: "running_job_ids",
                table: "workers",
                type: "uuid[]",
                nullable: false,
                defaultValueSql: "'{}'");

            migrationBuilder.AddColumn<int>(
                name: "slots",
                table: "workers",
                type: "integer",
                nullable: false,
                defaultValue: 1);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "running_job_ids",
                table: "workers");

            migrationBuilder.DropColumn(
                name: "slots",
                table: "workers");

            migrationBuilder.AddColumn<Guid>(
                name: "running_job_id",
                table: "workers",
                type: "uuid",
                nullable: true);
        }
    }
}
