using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MyTodoApp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAssistantTurns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AssistantTurns",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ClientMessageId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserText = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                    AssistantText = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                    ActionsDone = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    ConfirmTaskId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Status = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AssistantTurns", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AssistantTurns_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_AssistantTurns_UserId_ClientMessageId",
                table: "AssistantTurns",
                columns: new[] { "UserId", "ClientMessageId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AssistantTurns_UserId_CreatedAt",
                table: "AssistantTurns",
                columns: new[] { "UserId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_AssistantTurns_UserId_Running",
                table: "AssistantTurns",
                column: "UserId",
                unique: true,
                filter: "[Status] = 1");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AssistantTurns");
        }
    }
}
