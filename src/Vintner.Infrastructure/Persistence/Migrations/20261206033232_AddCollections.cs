using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vintner.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261206033232_AddCollections : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Collections",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                Name = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                Order = table.Column<int>(type: "INTEGER", nullable: false),
                GameIds = table.Column<string>(type: "TEXT", nullable: false),
                Rule = table.Column<string>(type: "TEXT", nullable: true),
                CreatedAt = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Collections", x => x.Id);
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "Collections");
    }
}
