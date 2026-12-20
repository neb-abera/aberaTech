using Microsoft.EntityFrameworkCore.Migrations;
using NodaTime;

#nullable disable

namespace aberaTech.Scheduling.Data.Migrations;

/// <inheritdoc />
public partial class _20261220202720_NebAskActions : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Instant>(
            name: "DelayAlertedAt",
            table: "NebAsks",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<Instant>(
            name: "DelayedUntil",
            table: "NebAsks",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<Instant>(
            name: "SeenAt",
            table: "NebAsks",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "SkipReason",
            table: "NebAsks",
            type: "character varying(200)",
            maxLength: 200,
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "DelayAlertedAt",
            table: "NebAsks");

        migrationBuilder.DropColumn(
            name: "DelayedUntil",
            table: "NebAsks");

        migrationBuilder.DropColumn(
            name: "SeenAt",
            table: "NebAsks");

        migrationBuilder.DropColumn(
            name: "SkipReason",
            table: "NebAsks");
    }
}
