using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace aberaTech.Fitness.Data.Migrations;

/// <inheritdoc />
public partial class _20261215011130_RemoveNaturalAbility : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Natural beast mode is removed. Neb, 2026-12-14: genetic
        // trainability already covers how people differ, with a study
        // behind it. Its id leaves the switches, and new rows start with
        // every factor on.
        migrationBuilder.Sql(
            """UPDATE "Settings" SET "DisabledFactors" = array_remove("DisabledFactors", 'natural-ability');""");
        migrationBuilder.Sql(
            """ALTER TABLE "Settings" ALTER COLUMN "DisabledFactors" SET DEFAULT '{}'::text[];""");

        migrationBuilder.DropColumn(
            name: "NaturalAbilityShare",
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

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """ALTER TABLE "Settings" ALTER COLUMN "DisabledFactors" SET DEFAULT '{natural-ability}'::text[];""");

        migrationBuilder.AddColumn<double>(
            name: "NaturalAbilityShare",
            table: "Settings",
            type: "double precision",
            nullable: false,
            defaultValue: 1.0);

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
}
