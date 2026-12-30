using Microsoft.EntityFrameworkCore.Migrations;
using NodaTime;

#nullable disable

namespace aberaTech.Fitness.Data.Migrations;

/// <inheritdoc />
public partial class _20261230215329_HealthCaloriesAndWorkoutEnergy : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterColumn<double>(
            name: "ExerciseKcal",
            table: "LoseItDays",
            type: "double precision",
            nullable: true,
            oldClrType: typeof(double),
            oldType: "double precision");

        migrationBuilder.AlterColumn<double>(
            name: "EerKcal",
            table: "LoseItDays",
            type: "double precision",
            nullable: true,
            oldClrType: typeof(double),
            oldType: "double precision");

        migrationBuilder.AlterColumn<double>(
            name: "BudgetKcal",
            table: "LoseItDays",
            type: "double precision",
            nullable: true,
            oldClrType: typeof(double),
            oldType: "double precision");

        migrationBuilder.AddColumn<double>(
            name: "Kcal",
            table: "Activities",
            type: "double precision",
            nullable: true);

        migrationBuilder.AddColumn<LocalDate>(
            name: "LocalDay",
            table: "Activities",
            type: "date",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "Kcal",
            table: "Activities");

        migrationBuilder.DropColumn(
            name: "LocalDay",
            table: "Activities");

        migrationBuilder.AlterColumn<double>(
            name: "ExerciseKcal",
            table: "LoseItDays",
            type: "double precision",
            nullable: false,
            defaultValue: 0.0,
            oldClrType: typeof(double),
            oldType: "double precision",
            oldNullable: true);

        migrationBuilder.AlterColumn<double>(
            name: "EerKcal",
            table: "LoseItDays",
            type: "double precision",
            nullable: false,
            defaultValue: 0.0,
            oldClrType: typeof(double),
            oldType: "double precision",
            oldNullable: true);

        migrationBuilder.AlterColumn<double>(
            name: "BudgetKcal",
            table: "LoseItDays",
            type: "double precision",
            nullable: false,
            defaultValue: 0.0,
            oldClrType: typeof(double),
            oldType: "double precision",
            oldNullable: true);
    }
}
