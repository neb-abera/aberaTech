using aberaTech.Scheduling.Alerts;
using aberaTech.Scheduling.Data;
using aberaTech.Server.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using NodaTime;
using Xunit;

namespace aberaTech.Server.Tests.Alerts;

/// <summary>
/// The StepCompletionStatus migration gives every check-off a status. A row
/// written by the release before it reads as done, and a skipped one is
/// stored and read back as skipped.
/// </summary>
public sealed class StepCompletionStatusMigrationTests : IDisposable
{
    private static readonly Instant Now = Instant.FromUtc(2026, 12, 22, 12, 0);
    private readonly TestDatabase? _database;

    public StepCompletionStatusMigrationTests()
    {
        if (TestPostgres.AdminConnectionString is null && !TestPostgres.Required) return;
        _database = new TestDatabase("step_status_migration");
    }

    public void Dispose() => _database?.Dispose();

    private SchedulingDbContext Context() =>
        new(new DbContextOptionsBuilder<SchedulingDbContext>()
            .UseNpgsql(_database!.ConnectionString, npgsql => npgsql.UseNodaTime())
            .Options);

    [PostgresFact]
    public async Task A_check_off_from_before_the_migration_reads_as_done_and_a_skip_is_stored_as_skipped()
    {
        var routine = Guid.NewGuid();
        var wash = Guid.NewGuid();
        var meds = Guid.NewGuid();
        await using (var context = Context())
        {
            context.GetService<IMigrator>().Migrate("20261221152558_CountdownSoftDelete");
            await context.Database.ExecuteSqlAsync(
                $"""
                 INSERT INTO "AlertRoutineCompletions" ("Id", "RoutineId", "StepId", "Cycle", "RoutineLabel", "StepLabel", "CycleAt", "StepAt", "CompletedAt", "Note", "Photo")
                 VALUES ({Guid.NewGuid()}, {routine}, {wash}, '2026-12-21T07:00', 'Morning', 'Wash face', {Now}, {Now}, {Now}, 'before', NULL)
                 """);
        }

        await using (var context = Context())
        {
            await context.Database.MigrateAsync();
            var store = new DatabaseAlertStore(context);
            var old = Assert.Single(await store.CompletionsAsync(Instant.MinValue, CancellationToken.None));
            Assert.Equal("done", old.Status);
            Assert.Equal("before", old.Note);

            await store.SaveCompletionAsync(
                new RoutineCompletion(Guid.NewGuid(), routine, meds, "2026-12-21T07:00", "Morning", "Take medication", Now, Now, Now, "Out of pills", false, "skipped"),
                null,
                false,
                CancellationToken.None);
            // A PUT on a stored check-off replaces its status.
            await store.SaveCompletionAsync(
                old with { Status = "skipped", Note = null },
                null,
                false,
                CancellationToken.None);
        }

        await using (var context = Context())
        {
            var read = (await new DatabaseAlertStore(context).CompletionsAsync(Instant.MinValue, CancellationToken.None))
                .ToDictionary(completion => completion.StepId);
            Assert.Equal("skipped", read[meds].Status);
            Assert.Equal("Out of pills", read[meds].Note);
            Assert.Equal("skipped", read[wash].Status);
        }
    }
}
