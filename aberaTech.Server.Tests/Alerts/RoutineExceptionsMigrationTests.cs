using aberaTech.Scheduling.Data;
using aberaTech.Server.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using NodaTime;
using Xunit;

namespace aberaTech.Server.Tests.Alerts;

/// <summary>
/// The RoutineExceptions migration renames the cycles of records saved
/// before a routine's time changed, so history lists each day once. Run on
/// rows written by the release before it.
/// </summary>
public sealed class RoutineExceptionsMigrationTests : IDisposable
{
    private static readonly Instant Now = Instant.FromUtc(2026, 12, 15, 12, 0);
    private readonly TestDatabase? _database;

    public RoutineExceptionsMigrationTests()
    {
        if (TestPostgres.AdminConnectionString is null && !TestPostgres.Required) return;
        _database = new TestDatabase("exceptions_migration");
    }

    public void Dispose() => _database?.Dispose();

    private SchedulingDbContext Context() =>
        new(new DbContextOptionsBuilder<SchedulingDbContext>()
            .UseNpgsql(_database!.ConnectionString, npgsql => npgsql.UseNodaTime())
            .Options);

    [PostgresFact]
    public async Task Records_under_an_old_time_take_the_routines_current_time_and_a_date_keeps_one()
    {
        var wake = Guid.NewGuid();
        var hourly = Guid.NewGuid();
        var meds = Guid.NewGuid();
        short[] Every = [1, 2, 3, 4, 5, 6, 7];
        short[] None = [];
        await using (var context = Context())
        {
            context.GetService<IMigrator>().Migrate("20261130035601_CloudRoutineFires");
            await context.Database.ExecuteSqlAsync(
                $"""
                 INSERT INTO "AlertRoutines" ("Id", "Label", "Hour", "Minute", "Days", "Enabled", "SnoozeMinutes", "CreatedAt", "UpdatedAt", "Repeat", "Every", "Unit", "StartsOn")
                 VALUES ({wake}, 'Wake up', 6, 45, {Every}, true, 9, {Now}, {Now}, 'weekdays', 1, 'weeks', NULL),
                        ({hourly}, 'Water', 7, 0, {None}, true, 9, {Now}, {Now}, 'interval', 2, 'hours', '2026-12-01');
                 INSERT INTO "AlertRoutineCompletions" ("Id", "RoutineId", "StepId", "Cycle", "RoutineLabel", "StepLabel", "CycleAt", "StepAt", "CompletedAt", "Note", "Photo")
                 VALUES ({Guid.NewGuid()}, {wake}, {meds}, '2026-12-10T07:00', 'Wake up', 'Meds', {Now}, {Now}, {Now}, 'old only', NULL),
                        ({Guid.NewGuid()}, {wake}, {meds}, '2026-12-12T07:00', 'Wake up', 'Meds', {Now}, {Now}, {Now}, 'old twin', NULL),
                        ({Guid.NewGuid()}, {wake}, {meds}, '2026-12-12T06:45', 'Wake up', 'Meds', {Now}, {Now}, {Now}, 'current twin', NULL),
                        ({Guid.NewGuid()}, {hourly}, {meds}, '2026-12-12T09:00', 'Water', 'Drink', {Now}, {Now}, {Now}, 'elapsed', NULL);
                 INSERT INTO "AlertRoutineOutcomes" ("RoutineId", "Cycle", "Status", "RoutineLabel", "CycleAt", "At", "Note")
                 VALUES ({wake}, '2026-12-11T07:00', 'done', 'Wake up', {Now}, {Now}, NULL);
                 INSERT INTO "AlertRoutineDelays" ("RoutineId", "Cycle", "Minutes", "CycleAt", "At")
                 VALUES ({wake}, '2026-12-11T07:00', 15, {Now}, {Now});
                 """);
        }

        await using (var context = Context())
        {
            await context.Database.MigrateAsync();
            var completions = await context.AlertRoutineCompletions.AsNoTracking().OrderBy(row => row.Cycle).Select(row => new { row.Cycle, row.Note }).ToListAsync();
            Assert.Equal(
                [("2026-12-10T06:45", "old only"), ("2026-12-12T06:45", "current twin"), ("2026-12-12T09:00", "elapsed")],
                completions.Select(row => (row.Cycle, row.Note)));
            Assert.Equal(["2026-12-11T06:45"], await context.AlertRoutineOutcomes.AsNoTracking().Select(row => row.Cycle).ToListAsync());
            Assert.Equal(["2026-12-11T06:45"], await context.AlertRoutineDelays.AsNoTracking().Select(row => row.Cycle).ToListAsync());
        }
    }
}
