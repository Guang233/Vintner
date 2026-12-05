using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vintner.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261205104609_AddSteam : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "IsInstalled",
            table: "Games",
            type: "INTEGER",
            nullable: false,
            defaultValue: true);

        migrationBuilder.AddColumn<string>(
            name: "PlaytimeMode",
            table: "Games",
            type: "TEXT",
            maxLength: 16,
            nullable: false,
            defaultValue: "Inherit");

        migrationBuilder.AddColumn<int>(
            name: "SteamAppId",
            table: "Games",
            type: "INTEGER",
            nullable: true);

        migrationBuilder.AddColumn<long>(
            name: "SteamLastPlayedAt",
            table: "Games",
            type: "INTEGER",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "SteamPlaytimeMinutes",
            table: "Games",
            type: "INTEGER",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "SteamPlaytimeSnapshots",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                AccountId = table.Column<long>(type: "INTEGER", nullable: false),
                AppId = table.Column<int>(type: "INTEGER", nullable: false),
                TotalMinutes = table.Column<int>(type: "INTEGER", nullable: false),
                LastPlayed = table.Column<long>(type: "INTEGER", nullable: true),
                CapturedAt = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SteamPlaytimeSnapshots", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_Games_SteamAppId",
            table: "Games",
            column: "SteamAppId");

        migrationBuilder.CreateIndex(
            name: "IX_SteamPlaytimeSnapshots_AccountId_AppId_CapturedAt",
            table: "SteamPlaytimeSnapshots",
            columns: new[] { "AccountId", "AppId", "CapturedAt" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "SteamPlaytimeSnapshots");

        migrationBuilder.DropIndex(
            name: "IX_Games_SteamAppId",
            table: "Games");

        migrationBuilder.DropColumn(
            name: "IsInstalled",
            table: "Games");

        migrationBuilder.DropColumn(
            name: "PlaytimeMode",
            table: "Games");

        migrationBuilder.DropColumn(
            name: "SteamAppId",
            table: "Games");

        migrationBuilder.DropColumn(
            name: "SteamLastPlayedAt",
            table: "Games");

        migrationBuilder.DropColumn(
            name: "SteamPlaytimeMinutes",
            table: "Games");
    }
}
