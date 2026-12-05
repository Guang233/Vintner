using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vintner.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261205101220_AddMetadata : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "Cover",
            table: "Games",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "Developers",
            table: "Games",
            type: "TEXT",
            nullable: false,
            defaultValue: "[]");

        migrationBuilder.AddColumn<string>(
            name: "Hero",
            table: "Games",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "LockedFields",
            table: "Games",
            type: "TEXT",
            nullable: false,
            defaultValue: "[]");

        migrationBuilder.AddColumn<string>(
            name: "Logo",
            table: "Games",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "MetadataStatus",
            table: "Games",
            type: "TEXT",
            maxLength: 16,
            nullable: false,
            defaultValue: "None");

        migrationBuilder.AddColumn<string>(
            name: "Publishers",
            table: "Games",
            type: "TEXT",
            nullable: false,
            defaultValue: "[]");

        migrationBuilder.AddColumn<string>(
            name: "ReleaseDate",
            table: "Games",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "Screenshots",
            table: "Games",
            type: "TEXT",
            nullable: false,
            defaultValue: "[]");

        migrationBuilder.AddColumn<string>(
            name: "Tags",
            table: "Games",
            type: "TEXT",
            nullable: false,
            defaultValue: "[]");

        migrationBuilder.CreateTable(
            name: "MetadataLinks",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                GameId = table.Column<Guid>(type: "TEXT", nullable: false),
                Provider = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                ExternalId = table.Column<string>(type: "TEXT", nullable: false),
                Confidence = table.Column<double>(type: "REAL", nullable: false),
                MatchedAt = table.Column<long>(type: "INTEGER", nullable: false),
                LastFetchedAt = table.Column<long>(type: "INTEGER", nullable: false),
                RawSnapshot = table.Column<string>(type: "TEXT", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_MetadataLinks", x => x.Id);
                table.ForeignKey(
                    name: "FK_MetadataLinks_Games_GameId",
                    column: x => x.GameId,
                    principalTable: "Games",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_MetadataLinks_GameId_Provider",
            table: "MetadataLinks",
            columns: new[] { "GameId", "Provider" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "MetadataLinks");

        migrationBuilder.DropColumn(
            name: "Cover",
            table: "Games");

        migrationBuilder.DropColumn(
            name: "Developers",
            table: "Games");

        migrationBuilder.DropColumn(
            name: "Hero",
            table: "Games");

        migrationBuilder.DropColumn(
            name: "LockedFields",
            table: "Games");

        migrationBuilder.DropColumn(
            name: "Logo",
            table: "Games");

        migrationBuilder.DropColumn(
            name: "MetadataStatus",
            table: "Games");

        migrationBuilder.DropColumn(
            name: "Publishers",
            table: "Games");

        migrationBuilder.DropColumn(
            name: "ReleaseDate",
            table: "Games");

        migrationBuilder.DropColumn(
            name: "Screenshots",
            table: "Games");

        migrationBuilder.DropColumn(
            name: "Tags",
            table: "Games");
    }
}
