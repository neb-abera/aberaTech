using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace aberaTech.Scheduling.Data.Migrations;

/// <inheritdoc />
public partial class _20261216024524_DayViewSettings : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "HomeAddress",
            table: "AlertSettings",
            type: "character varying(200)",
            maxLength: 200,
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "LeaveBufferMinutes",
            table: "AlertSettings",
            type: "integer",
            nullable: false,
            defaultValue: 10);

        migrationBuilder.AddColumn<string>(
            name: "TravelMode",
            table: "AlertSettings",
            type: "character varying(16)",
            maxLength: 16,
            nullable: false,
            defaultValue: "driving");

        migrationBuilder.AddColumn<short[]>(
            name: "Days",
            table: "AlertRoutineExceptions",
            type: "smallint[]",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "HomeAddress",
            table: "AlertSettings");

        migrationBuilder.DropColumn(
            name: "LeaveBufferMinutes",
            table: "AlertSettings");

        migrationBuilder.DropColumn(
            name: "TravelMode",
            table: "AlertSettings");

        migrationBuilder.DropColumn(
            name: "Days",
            table: "AlertRoutineExceptions");
    }
}
