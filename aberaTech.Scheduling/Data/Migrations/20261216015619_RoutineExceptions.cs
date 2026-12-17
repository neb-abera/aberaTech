using System;
using Microsoft.EntityFrameworkCore.Migrations;
using NodaTime;

#nullable disable

namespace aberaTech.Scheduling.Data.Migrations;

/// <inheritdoc />
public partial class _20261216015619_RoutineExceptions : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "AlertRoutineExceptions",
            columns: table => new
            {
                RoutineId = table.Column<Guid>(type: "uuid", nullable: false),
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                FromDate = table.Column<LocalDate>(type: "date", nullable: false),
                ToDate = table.Column<LocalDate>(type: "date", nullable: false),
                Hour = table.Column<short>(type: "smallint", nullable: true),
                Minute = table.Column<short>(type: "smallint", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AlertRoutineExceptions", x => new { x.RoutineId, x.Id });
                table.ForeignKey(
                    name: "FK_AlertRoutineExceptions_AlertRoutines_RoutineId",
                    column: x => x.RoutineId,
                    principalTable: "AlertRoutines",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        // A routine that keeps clock time has one cycle a date. Records saved
        // before its time changed name the old time: after the wake-up alarm
        // moved from 07:00 to 06:45, history listed each day twice. Rename
        // them to the current time. Where a date holds both, the record under
        // the current time stays, else the latest.
        const string clockTime = """
            r."Id" = t."RoutineId"
            AND NOT (r."Repeat" = 'weekdays' AND cardinality(r."Days") = 0)
            AND NOT (r."Repeat" = 'interval' AND r."Unit" IN ('minutes', 'hours'))
            """;
        const string time = """lpad(r."Hour"::text, 2, '0') || ':' || lpad(r."Minute"::text, 2, '0')""";
        migrationBuilder.Sql($"""
            DELETE FROM "AlertRoutineCompletions" AS old
            USING "AlertRoutines" AS r, "AlertRoutineCompletions" AS t
            WHERE t."Id" = old."Id" AND {clockTime} AND right(old."Cycle", 5) <> {time}
              AND EXISTS (SELECT 1 FROM "AlertRoutineCompletions" AS other
                          WHERE other."RoutineId" = old."RoutineId" AND other."StepId" = old."StepId"
                            AND left(other."Cycle", 10) = left(old."Cycle", 10) AND other."Cycle" <> old."Cycle"
                            AND (right(other."Cycle", 5) = {time} OR (other."CompletedAt", other."Id") > (old."CompletedAt", old."Id")));
            UPDATE "AlertRoutineCompletions" AS t SET "Cycle" = left(t."Cycle", 11) || {time}
            FROM "AlertRoutines" AS r
            WHERE {clockTime} AND right(t."Cycle", 5) <> {time};
            """);
        foreach (var table in new[] { "AlertRoutineOutcomes", "AlertRoutineDelays" })
        {
            migrationBuilder.Sql($"""
                DELETE FROM "{table}" AS old
                USING "AlertRoutines" AS r, "{table}" AS t
                WHERE t."RoutineId" = old."RoutineId" AND t."Cycle" = old."Cycle" AND {clockTime} AND right(old."Cycle", 5) <> {time}
                  AND EXISTS (SELECT 1 FROM "{table}" AS other
                              WHERE other."RoutineId" = old."RoutineId" AND left(other."Cycle", 10) = left(old."Cycle", 10)
                                AND other."Cycle" <> old."Cycle"
                                AND (right(other."Cycle", 5) = {time} OR (other."At", other."Cycle") > (old."At", old."Cycle")));
                UPDATE "{table}" AS t SET "Cycle" = left(t."Cycle", 11) || {time}
                FROM "AlertRoutines" AS r
                WHERE {clockTime} AND right(t."Cycle", 5) <> {time};
                """);
        }
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "AlertRoutineExceptions");
    }
}
