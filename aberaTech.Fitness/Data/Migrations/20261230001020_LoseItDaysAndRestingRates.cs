using System;
using Microsoft.EntityFrameworkCore.Migrations;
using NodaTime;

#nullable disable

namespace aberaTech.Fitness.Data.Migrations;

/// <inheritdoc />
public partial class _20261230001020_LoseItDaysAndRestingRates : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "LoseItDays",
            columns: table => new
            {
                Date = table.Column<LocalDate>(type: "date", nullable: false),
                FoodKcal = table.Column<double>(type: "double precision", nullable: false),
                ExerciseKcal = table.Column<double>(type: "double precision", nullable: false),
                BudgetKcal = table.Column<double>(type: "double precision", nullable: false),
                EerKcal = table.Column<double>(type: "double precision", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_LoseItDays", x => x.Date);
            });

        migrationBuilder.CreateTable(
            name: "RestingRates",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Date = table.Column<LocalDate>(type: "date", nullable: false),
                KcalPerDay = table.Column<double>(type: "double precision", nullable: false),
                RecordedAt = table.Column<Instant>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_RestingRates", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_RestingRates_Date",
            table: "RestingRates",
            column: "Date",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "LoseItDays");

        migrationBuilder.DropTable(
            name: "RestingRates");
    }
}
