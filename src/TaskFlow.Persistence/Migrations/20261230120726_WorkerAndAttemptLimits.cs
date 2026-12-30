using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TaskFlow.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class WorkerAndAttemptLimits : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "default_cpu_millis",
                table: "workers",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "default_memory_mib",
                table: "workers",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "max_cpu_millis",
                table: "workers",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "max_memory_mib",
                table: "workers",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "cpu_millis",
                table: "job_attempts",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "memory_mib",
                table: "job_attempts",
                type: "integer",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "default_cpu_millis",
                table: "workers");

            migrationBuilder.DropColumn(
                name: "default_memory_mib",
                table: "workers");

            migrationBuilder.DropColumn(
                name: "max_cpu_millis",
                table: "workers");

            migrationBuilder.DropColumn(
                name: "max_memory_mib",
                table: "workers");

            migrationBuilder.DropColumn(
                name: "cpu_millis",
                table: "job_attempts");

            migrationBuilder.DropColumn(
                name: "memory_mib",
                table: "job_attempts");
        }
    }
}
