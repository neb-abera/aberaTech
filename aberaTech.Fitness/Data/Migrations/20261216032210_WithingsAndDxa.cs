using System;
using Microsoft.EntityFrameworkCore.Migrations;
using NodaTime;

#nullable disable

namespace aberaTech.Fitness.Data.Migrations;

/// <inheritdoc />
public partial class _20261216032210_WithingsAndDxa : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "BodyFatSource",
            table: "BodyMetrics",
            type: "character varying(16)",
            maxLength: 16,
            nullable: true);

        migrationBuilder.CreateTable(
            name: "DxaScans",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Date = table.Column<LocalDate>(type: "date", nullable: false),
                BodyFatPercent = table.Column<double>(type: "double precision", nullable: false),
                RecordedAt = table.Column<Instant>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DxaScans", x => x.Id);
            });


        migrationBuilder.CreateIndex(
            name: "IX_DxaScans_Date",
            table: "DxaScans",
            column: "Date",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "DxaScans");

        migrationBuilder.DropColumn(
            name: "BodyFatSource",
            table: "BodyMetrics");
    }
}
