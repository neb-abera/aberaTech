using Microsoft.EntityFrameworkCore;
using aberaTech.Scheduling.Data;
using NodaTime;

namespace aberaTech.Scheduling.Asks;

/// <summary>
/// One thing a Claude session needs the owner to do: approve a card on the
/// MacBook, take a step on his iPhone, answer yes or no. Every session on
/// every machine posts here, so the owner reads every open ask in one place
/// (/asks) and hears one alert per ask.
/// </summary>
/// <remarks>
/// An ask closes when the session stops waiting (it clears it, or the owner
/// answers it in the session), when the owner marks it done on the page, or
/// at its expiry. A closed or expired ask is never shown. On 2026-12-19 the
/// owner was sent a "click Allow" for a card that no longer existed.
/// </remarks>
public class NebAskRecord
{
    public Guid Id { get; set; }

    /// <summary>The session's title, as the owner sees it in the Claude app.</summary>
    public string Session { get; set; } = "";

    /// <summary>The session's own id, so one call clears all its asks. Null when the caller gave none.</summary>
    public string? SessionId { get; set; }

    /// <summary>MacBook, Black_Knight, or dev box.</summary>
    public string Machine { get; set; } = "";

    /// <summary>The one action, in the owner's words: "Approve full-screen control on the MacBook".</summary>
    public string Action { get; set; } = "";

    /// <summary>Opens the session. Checked by <see cref="NebAsk.IsLink"/> before it is stored.</summary>
    public string? Link { get; set; }

    public Instant CreatedAt { get; set; }

    public Instant ExpiresAt { get; set; }

    /// <summary>Null while open.</summary>
    public Instant? ClearedAt { get; set; }

    /// <summary>"session", "owner" (Done), or "skipped" (the owner will not do it).</summary>
    public string? ClearedBy { get; set; }

    /// <summary>When the owner marked it Seen: it stays listed and sends no more alerts. Null otherwise.</summary>
    public Instant? SeenAt { get; set; }

    /// <summary>When a delayed ask alerts again. Null when not delayed.</summary>
    public Instant? DelayedUntil { get; set; }

    /// <summary>When the delayed alert went. Null until it goes.</summary>
    public Instant? DelayAlertedAt { get; set; }

    /// <summary>The owner's optional reason for Skip, for the session to read.</summary>
    public string? SkipReason { get; set; }

    /// <summary>Pushover's receipt for the alert, which stops its repeats when the ask clears. Null when no alert went.</summary>
    public string? Receipt { get; set; }
}

/// <summary>An open ask, as the page and the sessions read it.</summary>
public sealed record NebAsk(
    Guid Id,
    string Session,
    string? SessionId,
    string Machine,
    string Action,
    string? Link,
    Instant CreatedAt,
    Instant ExpiresAt,
    Instant? SeenAt = null,
    Instant? DelayedUntil = null)
{
    public const int MaxSession = 120;
    public const int MaxSessionId = 80;
    public const int MaxMachine = 40;
    public const int MaxAction = 300;
    public const int MaxLink = 500;

    /// <summary>The longest an ask stays open: 3 hours, Pushover's longest message life.</summary>
    public const int MaxMinutes = 180;

    public const int DefaultMinutes = 30;

    public const int MaxSkipReason = 200;

    /// <summary>A Seen ask stays listed this long, so he can do it when he is home.</summary>
    public static readonly Duration SeenLife = Duration.FromHours(24);

    /// <summary>The longest Delay: to tomorrow morning at the latest.</summary>
    public static readonly Duration MaxDelay = Duration.FromHours(24);

    /// <summary>A delayed ask stays listed this long after its alert.</summary>
    public static readonly Duration AfterDelay = Duration.FromHours(3);

    /// <summary>"delayed", "seen", or "open", as the page and sessions show it.</summary>
    public string State => DelayedUntil is not null ? "delayed" : SeenAt is not null ? "seen" : "open";

    private static readonly string[] WebHosts =
    [
        "claude.ai", "claude.com", "abera.tech", "github.com", "mail.google.com", "app.notion.com", "www.notion.so"
    ];

    /// <summary>
    /// A link the page may show and the phone may open: https on a host the
    /// owner uses for this work, or the Claude desktop app's own claude://
    /// link to a session. Anything else is refused, since the page renders it.
    /// </summary>
    public static bool IsLink(string? link)
    {
        if (string.IsNullOrEmpty(link)) return true;
        if (link.Length > MaxLink || !Uri.TryCreate(link, UriKind.Absolute, out var parsed)) return false;
        if (parsed.UserInfo.Length > 0) return false;
        return parsed.Scheme switch
        {
            "https" => parsed.IsDefaultPort && WebHosts.Contains(parsed.Host),
            "claude" => parsed.Host == "claude.ai",
            _ => false
        };
    }

    internal static NebAsk From(NebAskRecord record) => new(
        record.Id, record.Session, record.SessionId, record.Machine, record.Action, record.Link,
        record.CreatedAt, record.ExpiresAt, record.SeenAt, record.DelayedUntil);
}

/// <summary>An ask the owner closed in the last day, so the session that asked learns Done or Skip.</summary>
public sealed record ClosedNebAsk(Guid Id, string? SessionId, string Action, string Outcome, string? Reason, Instant ClosedAt);

/// <summary>What a session posts.</summary>
public sealed record NewNebAsk(string Session, string? SessionId, string Machine, string Action, string? Link, Duration Life);

public interface INebAskStore
{
    /// <summary>Every ask not cleared and not expired at <paramref name="now"/>, oldest first.</summary>
    Task<IReadOnlyList<NebAsk>> OpenAsync(Instant now, CancellationToken cancellationToken);

    /// <summary>
    /// Opens the ask, or finds the same open ask from the same session (same
    /// action), so a session that posts twice raises one alert. Created is
    /// false when it was found.
    /// </summary>
    Task<(NebAsk Ask, bool Created)> OpenAsync(NewNebAsk ask, Instant now, CancellationToken cancellationToken);

    /// <summary>Keeps the alert's receipt, so clearing the ask stops the alert.</summary>
    Task SetReceiptAsync(Guid id, string receipt, CancellationToken cancellationToken);

    /// <summary>Cleared is false when no open ask has the id. Receipt is the alert to stop, if one went.</summary>
    Task<(bool Cleared, string? Receipt)> ClearAsync(Guid id, string by, Instant now, CancellationToken cancellationToken);

    /// <summary>Clears every open ask of the session. One entry per ask cleared: its alert's receipt, or null.</summary>
    Task<IReadOnlyList<string?>> ClearSessionAsync(string sessionId, string by, Instant now, CancellationToken cancellationToken);

    /// <summary>Seen: listed for <see cref="NebAsk.SeenLife"/>, no more alerts. False when no open ask has the id.</summary>
    Task<bool> SeeAsync(Guid id, Instant now, CancellationToken cancellationToken);

    /// <summary>Delay: one alert at <paramref name="until"/>. False when no open ask has the id.</summary>
    Task<bool> DelayAsync(Guid id, Instant until, Instant now, CancellationToken cancellationToken);

    /// <summary>
    /// Skip: closes it as "skipped" with his reason. On an ask he already
    /// skipped, a reason is added. Cleared is false when neither applies.
    /// </summary>
    Task<(bool Cleared, string? Receipt)> SkipAsync(Guid id, string? reason, Instant now, CancellationToken cancellationToken);

    /// <summary>Open delayed asks whose time has come and whose alert has not gone.</summary>
    Task<IReadOnlyList<NebAsk>> DueAsync(Instant now, CancellationToken cancellationToken);

    /// <summary>Marks the delayed alert sent, once. False when another call marked it first.</summary>
    Task<bool> MarkDelayAlertedAsync(Guid id, Instant now, CancellationToken cancellationToken);

    /// <summary>Asks the owner closed (Done or Skip) since <paramref name="since"/>, newest first.</summary>
    Task<IReadOnlyList<ClosedNebAsk>> ClosedByOwnerAsync(Instant since, CancellationToken cancellationToken);
}

public sealed class DatabaseNebAskStore(SchedulingDbContext database) : INebAskStore
{
    public async Task<IReadOnlyList<NebAsk>> OpenAsync(Instant now, CancellationToken cancellationToken)
    {
        var rows = await database.NebAsks.AsNoTracking()
            .Where(ask => ask.ClearedAt == null && ask.ExpiresAt > now)
            .OrderBy(ask => ask.CreatedAt)
            .ToListAsync(cancellationToken);
        return [.. rows.Select(NebAsk.From)];
    }

    public async Task<(NebAsk Ask, bool Created)> OpenAsync(NewNebAsk ask, Instant now, CancellationToken cancellationToken)
    {
        var same = await database.NebAsks
            .Where(row => row.ClearedAt == null && row.ExpiresAt > now
                          && row.Action == ask.Action
                          && (ask.SessionId != null ? row.SessionId == ask.SessionId : row.Session == ask.Session))
            .FirstOrDefaultAsync(cancellationToken);
        if (same is not null) return (NebAsk.From(same), false);

        var record = new NebAskRecord
        {
            Id = Guid.NewGuid(),
            Session = ask.Session,
            SessionId = ask.SessionId,
            Machine = ask.Machine,
            Action = ask.Action,
            Link = ask.Link,
            CreatedAt = now,
            ExpiresAt = now + ask.Life
        };
        database.NebAsks.Add(record);
        await database.SaveChangesAsync(cancellationToken);
        return (NebAsk.From(record), true);
    }

    public async Task SetReceiptAsync(Guid id, string receipt, CancellationToken cancellationToken) =>
        await database.NebAsks
            .Where(ask => ask.Id == id)
            .ExecuteUpdateAsync(set => set.SetProperty(ask => ask.Receipt, receipt), cancellationToken);

    public async Task<(bool Cleared, string? Receipt)> ClearAsync(Guid id, string by, Instant now, CancellationToken cancellationToken)
    {
        var cleared = await ClearWhereAsync(ask => ask.Id == id, by, now, cancellationToken);
        return cleared.Count > 0 ? (true, cleared[0]) : (false, null);
    }

    public Task<IReadOnlyList<string?>> ClearSessionAsync(string sessionId, string by, Instant now, CancellationToken cancellationToken) =>
        ClearWhereAsync(ask => ask.SessionId == sessionId, by, now, cancellationToken);

    public async Task<bool> SeeAsync(Guid id, Instant now, CancellationToken cancellationToken)
    {
        var row = await database.NebAsks.FirstOrDefaultAsync(ask => ask.Id == id && ask.ClearedAt == null && ask.ExpiresAt > now, cancellationToken);
        if (row is null) return false;
        row.SeenAt = now;
        row.DelayedUntil = null;
        row.DelayAlertedAt = null;
        if (row.ExpiresAt < now + NebAsk.SeenLife) row.ExpiresAt = now + NebAsk.SeenLife;
        await database.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<bool> DelayAsync(Guid id, Instant until, Instant now, CancellationToken cancellationToken)
    {
        var row = await database.NebAsks.FirstOrDefaultAsync(ask => ask.Id == id && ask.ClearedAt == null && ask.ExpiresAt > now, cancellationToken);
        if (row is null) return false;
        row.DelayedUntil = until;
        row.DelayAlertedAt = null;
        row.SeenAt = null;
        if (row.ExpiresAt < until + NebAsk.AfterDelay) row.ExpiresAt = until + NebAsk.AfterDelay;
        await database.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<(bool Cleared, string? Receipt)> SkipAsync(Guid id, string? reason, Instant now, CancellationToken cancellationToken)
    {
        var receipt = await database.NebAsks.AsNoTracking()
            .Where(ask => ask.Id == id && ask.ClearedAt == null && ask.ExpiresAt > now)
            .Select(ask => new { ask.Receipt })
            .FirstOrDefaultAsync(cancellationToken);
        if (receipt is null)
        {
            // A reason he adds after the one-tap Skip.
            if (reason is null) return (false, null);
            var added = await database.NebAsks
                .Where(row => row.Id == id && row.ClearedBy == "skipped")
                .ExecuteUpdateAsync(set => set.SetProperty(row => row.SkipReason, reason), cancellationToken);
            return (added > 0, null);
        }

        var updated = await database.NebAsks
            .Where(row => row.Id == id && row.ClearedAt == null)
            .ExecuteUpdateAsync(set => set
                .SetProperty(row => row.ClearedAt, now)
                .SetProperty(row => row.ClearedBy, "skipped")
                .SetProperty(row => row.SkipReason, reason), cancellationToken);
        return updated > 0 ? (true, receipt.Receipt) : (false, null);
    }

    public async Task<IReadOnlyList<NebAsk>> DueAsync(Instant now, CancellationToken cancellationToken)
    {
        var rows = await database.NebAsks.AsNoTracking()
            .Where(ask => ask.ClearedAt == null && ask.ExpiresAt > now
                          && ask.DelayedUntil != null && ask.DelayedUntil <= now && ask.DelayAlertedAt == null)
            .OrderBy(ask => ask.DelayedUntil)
            .ToListAsync(cancellationToken);
        return [.. rows.Select(NebAsk.From)];
    }

    public async Task<bool> MarkDelayAlertedAsync(Guid id, Instant now, CancellationToken cancellationToken) =>
        await database.NebAsks
            .Where(ask => ask.Id == id && ask.DelayAlertedAt == null)
            .ExecuteUpdateAsync(set => set.SetProperty(ask => ask.DelayAlertedAt, now), cancellationToken) > 0;

    public async Task<IReadOnlyList<ClosedNebAsk>> ClosedByOwnerAsync(Instant since, CancellationToken cancellationToken)
    {
        var rows = await database.NebAsks.AsNoTracking()
            .Where(ask => ask.ClearedAt != null && ask.ClearedAt >= since && (ask.ClearedBy == "owner" || ask.ClearedBy == "skipped"))
            .OrderByDescending(ask => ask.ClearedAt)
            .ToListAsync(cancellationToken);
        return [.. rows.Select(row => new ClosedNebAsk(
            row.Id, row.SessionId, row.Action, row.ClearedBy == "skipped" ? "skipped" : "done", row.SkipReason, row.ClearedAt!.Value))];
    }

    /// <summary>
    /// Clears the open asks that match and returns their receipts. Each row
    /// is cleared by its own guarded update, so an ask cleared twice at once
    /// is counted, and its alert stopped, once.
    /// </summary>
    private async Task<IReadOnlyList<string?>> ClearWhereAsync(
        System.Linq.Expressions.Expression<Func<NebAskRecord, bool>> match, string by, Instant now, CancellationToken cancellationToken)
    {
        var open = await database.NebAsks.AsNoTracking()
            .Where(match)
            .Where(ask => ask.ClearedAt == null && ask.ExpiresAt > now)
            .Select(ask => new { ask.Id, ask.Receipt })
            .ToListAsync(cancellationToken);

        var receipts = new List<string?>();
        foreach (var ask in open)
        {
            var updated = await database.NebAsks
                .Where(row => row.Id == ask.Id && row.ClearedAt == null)
                .ExecuteUpdateAsync(set => set.SetProperty(row => row.ClearedAt, now).SetProperty(row => row.ClearedBy, by), cancellationToken);
            if (updated > 0) receipts.Add(ask.Receipt);
        }

        return receipts;
    }
}
