using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vintner.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261206050608_AddPrefixComponents : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "Components",
            table: "Prefixes",
            type: "TEXT",
            nullable: false,
            defaultValue: "[]");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "Components",
            table: "Prefixes");
    }
}
