using Microsoft.EntityFrameworkCore.Migrations;
using NodaTime;

#nullable disable

namespace aberaTech.Fitness.Data.Migrations;

/// <inheritdoc />
public partial class _20261215031250_GoalsDueOn : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<LocalDate>(
            name: "GoalsDueOn",
            table: "Settings",
            type: "date",
            nullable: true);

        // Neb, 2026-12-14: every goal but the lifetime goal is due at the end
        // of 2028. An empty database has no settings row, and nothing changes.
        migrationBuilder.UpdateData(
            table: "Settings",
            keyColumn: "Id",
            keyValue: 1,
            column: "GoalsDueOn",
            value: new LocalDate(2028, 12, 31));
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "GoalsDueOn",
            table: "Settings");
    }
}
