using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TaskFlow.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddTemplateArchive : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_templates_normalized_name",
                table: "templates");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "archived_at",
                table: "templates",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_templates_normalized_name",
                table: "templates",
                column: "normalized_name",
                unique: true,
                filter: "archived_at is null");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_templates_normalized_name",
                table: "templates");

            migrationBuilder.DropColumn(
                name: "archived_at",
                table: "templates");

            migrationBuilder.CreateIndex(
                name: "ix_templates_normalized_name",
                table: "templates",
                column: "normalized_name",
                unique: true);
        }
    }
}
