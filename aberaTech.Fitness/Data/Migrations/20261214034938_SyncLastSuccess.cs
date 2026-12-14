using Microsoft.EntityFrameworkCore.Migrations;
using NodaTime;

#nullable disable

namespace aberaTech.Fitness.Data.Migrations;

/// <inheritdoc />
public partial class _20261214034938_SyncLastSuccess : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Instant>(
            name: "LastSuccessAt",
            table: "SyncStates",
            type: "timestamp with time zone",
            nullable: true);

        // A run whose outcome is not one of the failure messages finished, so
        // a source that is syncing does not read as stopped after the deploy.
        migrationBuilder.Sql(
            "UPDATE \"SyncStates\" SET \"LastSuccessAt\" = \"LastRunAt\" " +
            "WHERE \"LastOutcome\" IS NOT NULL AND \"LastOutcome\" NOT LIKE '%will try again%';");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "LastSuccessAt",
            table: "SyncStates");
    }
}
