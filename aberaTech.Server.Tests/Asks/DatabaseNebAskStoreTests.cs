using aberaTech.Scheduling.Asks;
using aberaTech.Scheduling.Data;
using aberaTech.Server.Tests.Support;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using Xunit;

namespace aberaTech.Server.Tests.Asks;

/// <summary>
/// The asks in Postgres, held to the rules the in-memory store keeps: the
/// same ask from the same session is one row, and cleared or expired asks
/// are never read as open.
/// </summary>
public sealed class DatabaseNebAskStoreTests : IDisposable
{
    private static readonly Instant Now = Instant.FromUtc(2026, 12, 19, 21, 0);

    private readonly TestDatabase? _database;

    public DatabaseNebAskStoreTests()
    {
        if (TestPostgres.AdminConnectionString is null && !TestPostgres.Required) return;

        _database = new TestDatabase("nebasks");
        using var context = Context();
        context.Database.Migrate();
    }

    public void Dispose() => _database?.Dispose();

    private SchedulingDbContext Context() =>
        new(new DbContextOptionsBuilder<SchedulingDbContext>()
            .UseNpgsql(_database!.ConnectionString, npgsql => npgsql.UseNodaTime())
            .Options);

    private static NewNebAsk Ask(string action, string? sessionId = "s1", int minutes = 30) =>
        new("Tracker", sessionId, "Black_Knight", action, "https://claude.ai/code/session_1", Duration.FromMinutes(minutes));

    [PostgresFact]
    public async Task The_same_ask_from_the_same_session_is_one_row()
    {
        await using var context = Context();
        var store = new DatabaseNebAskStore(context);

        var (first, created) = await store.OpenAsync(Ask("Approve"), Now, CancellationToken.None);
        var (again, createdAgain) = await store.OpenAsync(Ask("Approve"), Now + Duration.FromMinutes(1), CancellationToken.None);
        var (other, _) = await store.OpenAsync(Ask("Approve", sessionId: "s2"), Now, CancellationToken.None);

        Assert.True(created);
        Assert.False(createdAgain);
        Assert.Equal(first.Id, again.Id);
        Assert.NotEqual(first.Id, other.Id);
        Assert.Equal(2, await context.NebAsks.CountAsync());
    }

    [PostgresFact]
    public async Task Cleared_and_expired_asks_are_never_open()
    {
        await using var context = Context();
        var store = new DatabaseNebAskStore(context);
        var (cleared, _) = await store.OpenAsync(Ask("Cleared"), Now, CancellationToken.None);
        await store.OpenAsync(Ask("Expires", minutes: 1), Now, CancellationToken.None);
        await store.OpenAsync(Ask("Open"), Now, CancellationToken.None);
        await store.OpenAsync(Ask("Session ends", sessionId: "gone"), Now, CancellationToken.None);

        await store.SetReceiptAsync(cleared.Id, "rcpt0123456789abcdefghijklmnop", CancellationToken.None);

        Assert.Equal((true, "rcpt0123456789abcdefghijklmnop"), await store.ClearAsync(cleared.Id, "owner", Now, CancellationToken.None));
        Assert.Equal((false, (string?)null), await store.ClearAsync(cleared.Id, "owner", Now, CancellationToken.None));
        Assert.Equal([null], await store.ClearSessionAsync("gone", "session", Now, CancellationToken.None));

        var open = await store.OpenAsync(Now + Duration.FromMinutes(2), CancellationToken.None);

        Assert.Equal(["Open"], open.Select(ask => ask.Action));
        var row = await context.NebAsks.AsNoTracking().SingleAsync(ask => ask.Id == cleared.Id);
        Assert.Equal("owner", row.ClearedBy);
    }

    [PostgresFact]
    public async Task Seen_delay_and_skip_hold_in_postgres()
    {
        await using var context = Context();
        var store = new DatabaseNebAskStore(context);
        var (seen, _) = await store.OpenAsync(Ask("Seen"), Now, CancellationToken.None);
        var (delayed, _) = await store.OpenAsync(Ask("Delayed"), Now, CancellationToken.None);
        var (skipped, _) = await store.OpenAsync(Ask("Skipped"), Now, CancellationToken.None);

        Assert.True(await store.SeeAsync(seen.Id, Now, CancellationToken.None));
        Assert.True(await store.DelayAsync(delayed.Id, Now + Duration.FromHours(2), Now, CancellationToken.None));
        Assert.Equal((true, (string?)null), await store.SkipAsync(skipped.Id, "Use the simulator", Now, CancellationToken.None));
        Assert.False(await store.SeeAsync(skipped.Id, Now, CancellationToken.None));

        Assert.Empty(await store.DueAsync(Now + Duration.FromMinutes(119), CancellationToken.None));
        var due = Assert.Single(await store.DueAsync(Now + Duration.FromHours(2), CancellationToken.None));
        Assert.Equal(delayed.Id, due.Id);
        Assert.True(await store.MarkDelayAlertedAsync(due.Id, Now + Duration.FromHours(2), CancellationToken.None));
        Assert.False(await store.MarkDelayAlertedAsync(due.Id, Now + Duration.FromHours(2), CancellationToken.None));
        Assert.Empty(await store.DueAsync(Now + Duration.FromHours(2), CancellationToken.None));

        var open = await store.OpenAsync(Now + Duration.FromHours(4), CancellationToken.None);
        Assert.Equal("seen", Assert.Single(open, ask => ask.Id == seen.Id).State);
        Assert.Equal("delayed", Assert.Single(open, ask => ask.Id == delayed.Id).State);
        Assert.Equal(2, open.Count);
        var closed = Assert.Single(await store.ClosedByOwnerAsync(Now - Duration.FromMinutes(1), CancellationToken.None));
        Assert.Equal(("skipped", "Use the simulator"), (closed.Outcome, closed.Reason));
    }
}
