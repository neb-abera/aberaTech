using System;
using Microsoft.EntityFrameworkCore.Migrations;
using NodaTime;

#nullable disable

namespace aberaTech.Scheduling.Data.Migrations;

/// <inheritdoc />
public partial class _20261217195401_NotificationsAndStepChanges : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterColumn<string>(
            name: "OccurrenceKey",
            table: "AlertSkips",
            type: "character varying(207)",
            maxLength: 207,
            nullable: false,
            oldClrType: typeof(string),
            oldType: "character varying(200)",
            oldMaxLength: 200);

        migrationBuilder.AddColumn<int>(
            name: "ArrivalBufferMinutes",
            table: "AlertSettings",
            type: "integer",
            nullable: false,
            defaultValue: 15);

        migrationBuilder.AddColumn<int>(
            name: "GetReadyMinutes",
            table: "AlertSettings",
            type: "integer",
            nullable: false,
            defaultValue: 30);

        migrationBuilder.AddColumn<short>(
            name: "OffsetMinutes",
            table: "AlertRoutineExceptions",
            type: "smallint",
            nullable: true);

        migrationBuilder.AddColumn<short>(
            name: "SpanCount",
            table: "AlertRoutineExceptions",
            type: "smallint",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "SpanUnit",
            table: "AlertRoutineExceptions",
            type: "character varying(8)",
            maxLength: 8,
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "StepId",
            table: "AlertRoutineExceptions",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<LocalTime>(
            name: "UntilTime",
            table: "AlertRoutineExceptions",
            type: "time",
            nullable: true);

        migrationBuilder.AddColumn<int[]>(
            name: "Leads",
            table: "AlertEventLeads",
            type: "integer[]",
            nullable: true);

        migrationBuilder.AddColumn<int[]>(
            name: "Leads",
            table: "AlertEventChanges",
            type: "integer[]",
            nullable: true);

        migrationBuilder.AddColumn<int[]>(
            name: "PickedLeads",
            table: "AlertEventChanges",
            type: "integer[]",
            nullable: true);

        migrationBuilder.AlterColumn<string>(
            name: "OccurrenceKey",
            table: "AlertDeliveries",
            type: "character varying(207)",
            maxLength: 207,
            nullable: false,
            oldClrType: typeof(string),
            oldType: "character varying(200)",
            oldMaxLength: 200);

        migrationBuilder.AlterColumn<string>(
            name: "OccurrenceKey",
            table: "AlertAcknowledgements",
            type: "character varying(207)",
            maxLength: 207,
            nullable: false,
            oldClrType: typeof(string),
            oldType: "character varying(200)",
            oldMaxLength: 200);

        migrationBuilder.CreateTable(
            name: "AlertEventChoices",
            columns: table => new
            {
                EventId = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                LeaveBy = table.Column<bool>(type: "boolean", nullable: true),
                Mode = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                RemindersSet = table.Column<bool>(type: "boolean", nullable: false),
                UpdatedAt = table.Column<Instant>(type: "timestamp with time zone", nullable: false),
                LastSeenAt = table.Column<Instant>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AlertEventChoices", x => x.EventId);
            });

        migrationBuilder.CreateTable(
            name: "AlertNotificationDelays",
            columns: table => new
            {
                NotificationKey = table.Column<string>(type: "character varying(207)", maxLength: 207, nullable: false),
                StartsAt = table.Column<Instant>(type: "timestamp with time zone", nullable: false),
                DelayedTo = table.Column<Instant>(type: "timestamp with time zone", nullable: false),
                UpdatedAt = table.Column<Instant>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AlertNotificationDelays", x => x.NotificationKey);
            });

        migrationBuilder.CreateIndex(
            name: "IX_AlertEventChoices_LastSeenAt",
            table: "AlertEventChoices",
            column: "LastSeenAt");

        migrationBuilder.CreateIndex(
            name: "IX_AlertNotificationDelays_StartsAt",
            table: "AlertNotificationDelays",
            column: "StartsAt");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "AlertEventChoices");

        migrationBuilder.DropTable(
            name: "AlertNotificationDelays");

        migrationBuilder.DropColumn(
            name: "ArrivalBufferMinutes",
            table: "AlertSettings");

        migrationBuilder.DropColumn(
            name: "GetReadyMinutes",
            table: "AlertSettings");

        migrationBuilder.DropColumn(
            name: "OffsetMinutes",
            table: "AlertRoutineExceptions");

        migrationBuilder.DropColumn(
            name: "SpanCount",
            table: "AlertRoutineExceptions");

        migrationBuilder.DropColumn(
            name: "SpanUnit",
            table: "AlertRoutineExceptions");

        migrationBuilder.DropColumn(
            name: "StepId",
            table: "AlertRoutineExceptions");

        migrationBuilder.DropColumn(
            name: "UntilTime",
            table: "AlertRoutineExceptions");

        migrationBuilder.DropColumn(
            name: "Leads",
            table: "AlertEventLeads");

        migrationBuilder.DropColumn(
            name: "Leads",
            table: "AlertEventChanges");

        migrationBuilder.DropColumn(
            name: "PickedLeads",
            table: "AlertEventChanges");

        migrationBuilder.AlterColumn<string>(
            name: "OccurrenceKey",
            table: "AlertSkips",
            type: "character varying(200)",
            maxLength: 200,
            nullable: false,
            oldClrType: typeof(string),
            oldType: "character varying(207)",
            oldMaxLength: 207);

        migrationBuilder.AlterColumn<string>(
            name: "OccurrenceKey",
            table: "AlertDeliveries",
            type: "character varying(200)",
            maxLength: 200,
            nullable: false,
            oldClrType: typeof(string),
            oldType: "character varying(207)",
            oldMaxLength: 207);

        migrationBuilder.AlterColumn<string>(
            name: "OccurrenceKey",
            table: "AlertAcknowledgements",
            type: "character varying(200)",
            maxLength: 200,
            nullable: false,
            oldClrType: typeof(string),
            oldType: "character varying(207)",
            oldMaxLength: 207);
    }
}
