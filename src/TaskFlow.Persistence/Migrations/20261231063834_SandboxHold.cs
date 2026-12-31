using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TaskFlow.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SandboxHold : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "hold_minutes",
                table: "jobs",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "sandbox_held_until",
                table: "job_attempts",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "sandbox_hold_refused",
                table: "job_attempts",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "sandbox_released_at",
                table: "job_attempts",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "hold_minutes",
                table: "jobs");

            migrationBuilder.DropColumn(
                name: "sandbox_held_until",
                table: "job_attempts");

            migrationBuilder.DropColumn(
                name: "sandbox_hold_refused",
                table: "job_attempts");

            migrationBuilder.DropColumn(
                name: "sandbox_released_at",
                table: "job_attempts");
        }
    }
}
