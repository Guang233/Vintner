using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vintner.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261205052811_AddGamesAndSessions : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Games",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                Kind = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                Title = table.Column<string>(type: "TEXT", nullable: false),
                SortTitle = table.Column<string>(type: "TEXT", nullable: true),
                OriginalTitle = table.Column<string>(type: "TEXT", nullable: true),
                Description = table.Column<string>(type: "TEXT", nullable: true),
                Notes = table.Column<string>(type: "TEXT", nullable: true),
                InstallDirectory = table.Column<string>(type: "TEXT", nullable: false),
                Status = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                Rating = table.Column<int>(type: "INTEGER", nullable: true),
                IsFavorite = table.Column<bool>(type: "INTEGER", nullable: false),
                IsHidden = table.Column<bool>(type: "INTEGER", nullable: false),
                AddedAt = table.Column<long>(type: "INTEGER", nullable: false),
                LastPlayedAt = table.Column<long>(type: "INTEGER", nullable: true),
                PlaytimeSeconds = table.Column<long>(type: "INTEGER", nullable: false),
                Settings = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Games", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "LaunchProfiles",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                GameId = table.Column<Guid>(type: "TEXT", nullable: false),
                Name = table.Column<string>(type: "TEXT", nullable: false),
                IsDefault = table.Column<bool>(type: "INTEGER", nullable: false),
                SortOrder = table.Column<int>(type: "INTEGER", nullable: false),
                Executable = table.Column<string>(type: "TEXT", nullable: false),
                Arguments = table.Column<string>(type: "TEXT", nullable: true),
                Settings = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_LaunchProfiles", x => x.Id);
                table.ForeignKey(
                    name: "FK_LaunchProfiles_Games_GameId",
                    column: x => x.GameId,
                    principalTable: "Games",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "PlaySessions",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                GameId = table.Column<Guid>(type: "TEXT", nullable: false),
                LaunchProfileId = table.Column<Guid>(type: "TEXT", nullable: true),
                StartedAt = table.Column<long>(type: "INTEGER", nullable: false),
                EndedAt = table.Column<long>(type: "INTEGER", nullable: true),
                DurationSeconds = table.Column<long>(type: "INTEGER", nullable: false),
                Source = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                State = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                LastHeartbeatAt = table.Column<long>(type: "INTEGER", nullable: false),
                ExitCode = table.Column<int>(type: "INTEGER", nullable: true),
                TrackingMethod = table.Column<string>(type: "TEXT", maxLength: 32, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PlaySessions", x => x.Id);
                table.ForeignKey(
                    name: "FK_PlaySessions_Games_GameId",
                    column: x => x.GameId,
                    principalTable: "Games",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_LaunchProfiles_GameId",
            table: "LaunchProfiles",
            column: "GameId");

        migrationBuilder.CreateIndex(
            name: "IX_PlaySessions_GameId_StartedAt",
            table: "PlaySessions",
            columns: new[] { "GameId", "StartedAt" });

        migrationBuilder.CreateIndex(
            name: "IX_PlaySessions_State",
            table: "PlaySessions",
            column: "State");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "LaunchProfiles");

        migrationBuilder.DropTable(
            name: "PlaySessions");

        migrationBuilder.DropTable(
            name: "Games");
    }
}
