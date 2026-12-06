using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MyTodoApp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAssistantUsage : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AssistantAppUsage",
                columns: table => new
                {
                    Month = table.Column<DateOnly>(type: "date", nullable: false),
                    CostNanoUsd = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AssistantAppUsage", x => x.Month);
                });

            migrationBuilder.CreateTable(
                name: "AssistantUsage",
                columns: table => new
                {
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Month = table.Column<DateOnly>(type: "date", nullable: false),
                    CostNanoUsd = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AssistantUsage", x => new { x.UserId, x.Month });
                    table.ForeignKey(
                        name: "FK_AssistantUsage_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AssistantAppUsage");

            migrationBuilder.DropTable(
                name: "AssistantUsage");
        }
    }
}
