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
}
