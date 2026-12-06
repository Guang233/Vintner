using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vintner.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261205112036_AddPrefixTemplates : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "FontReplacements",
            table: "Prefixes",
            type: "TEXT",
            nullable: false,
            defaultValue: "{}");

        migrationBuilder.AddColumn<string>(
            name: "InstalledFonts",
            table: "Prefixes",
            type: "TEXT",
            nullable: false,
            defaultValue: "[]");

        migrationBuilder.AddColumn<string>(
            name: "TemplateId",
            table: "Prefixes",
            type: "TEXT",
            maxLength: 32,
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "FontReplacements",
            table: "Prefixes");

        migrationBuilder.DropColumn(
            name: "InstalledFonts",
            table: "Prefixes");

        migrationBuilder.DropColumn(
            name: "TemplateId",
            table: "Prefixes");
    }
}
