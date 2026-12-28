using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TaskFlow.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddManualRetry : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "attempt_limit",
                table: "jobs",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "reopens",
                table: "jobs",
                type: "integer",
                nullable: false,
                defaultValue: 0);
            migrationBuilder.Sql("update jobs set attempt_limit = max_attempts;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "attempt_limit",
                table: "jobs");

            migrationBuilder.DropColumn(
                name: "reopens",
                table: "jobs");
        }
    }
}
