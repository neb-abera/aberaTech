using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace aberaTech.Fitness.Data.Migrations;

/// <inheritdoc />
public partial class _20261214210042_ModelFactors : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<List<string>>(
            name: "DisabledFactors",
            table: "Settings",
            type: "text[]",
            nullable: false,
            // Natural beast mode starts off: it is this site's assumption,
            // not a finding. Neb, 2026-12-14.
            defaultValueSql: "'{natural-ability}'::text[]");

        migrationBuilder.AddColumn<double>(
            name: "UntrainedDistanceMeters",
            table: "Settings",
            type: "double precision",
            nullable: true);

        migrationBuilder.AddColumn<double>(
            name: "UntrainedSeconds",
            table: "Settings",
            type: "double precision",
            nullable: true);

        migrationBuilder.AddColumn<double>(
            name: "UntrainedWeeklyHours",
            table: "Settings",
            type: "double precision",
            nullable: false,
            defaultValue: 0.0);

        migrationBuilder.AddColumn<double>(
            name: "UntrainedWeightKg",
            table: "Settings",
            type: "double precision",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "UntrainedYear",
            table: "Settings",
            type: "integer",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "DisabledFactors",
            table: "Settings");

        migrationBuilder.DropColumn(
            name: "UntrainedDistanceMeters",
            table: "Settings");

        migrationBuilder.DropColumn(
            name: "UntrainedSeconds",
            table: "Settings");

        migrationBuilder.DropColumn(
            name: "UntrainedWeeklyHours",
            table: "Settings");

        migrationBuilder.DropColumn(
            name: "UntrainedWeightKg",
            table: "Settings");

        migrationBuilder.DropColumn(
            name: "UntrainedYear",
            table: "Settings");
    }
}
