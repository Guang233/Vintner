using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vintner.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261205062329_AddPrefixes : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "PrefixId",
            table: "Games",
            type: "TEXT",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "Prefixes",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                Name = table.Column<string>(type: "TEXT", nullable: false),
                Path = table.Column<string>(type: "TEXT", nullable: false),
                RunnerType = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                RunnerRef = table.Column<string>(type: "TEXT", nullable: false),
                LastRunnerId = table.Column<string>(type: "TEXT", nullable: true),
                IsShared = table.Column<bool>(type: "INTEGER", nullable: false),
                OwnerGameId = table.Column<Guid>(type: "TEXT", nullable: true),
                IsExternal = table.Column<bool>(type: "INTEGER", nullable: false),
                CreatedAt = table.Column<long>(type: "INTEGER", nullable: false),
                Settings = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Prefixes", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_Games_PrefixId",
            table: "Games",
            column: "PrefixId");

        migrationBuilder.CreateIndex(
            name: "IX_Prefixes_OwnerGameId",
            table: "Prefixes",
            column: "OwnerGameId");

        migrationBuilder.AddForeignKey(
            name: "FK_Games_Prefixes_PrefixId",
            table: "Games",
            column: "PrefixId",
            principalTable: "Prefixes",
            principalColumn: "Id",
            onDelete: ReferentialAction.SetNull);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_Games_Prefixes_PrefixId",
            table: "Games");

        migrationBuilder.DropTable(
            name: "Prefixes");

        migrationBuilder.DropIndex(
            name: "IX_Games_PrefixId",
            table: "Games");

        migrationBuilder.DropColumn(
            name: "PrefixId",
            table: "Games");
    }
}
