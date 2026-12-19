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

    /// <summary>"session" or "owner".</summary>
    public string? ClearedBy { get; set; }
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
    Instant ExpiresAt)
{
    public const int MaxSession = 120;
    public const int MaxSessionId = 80;
    public const int MaxMachine = 40;
    public const int MaxAction = 300;
    public const int MaxLink = 500;

    /// <summary>The longest an ask stays open: 3 hours, Pushover's longest message life.</summary>
    public const int MaxMinutes = 180;

    public const int DefaultMinutes = 30;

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
        record.CreatedAt, record.ExpiresAt);
}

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

    /// <summary>False when no open ask has the id.</summary>
    Task<bool> ClearAsync(Guid id, string by, Instant now, CancellationToken cancellationToken);

    /// <summary>Clears every open ask of the session. Returns how many.</summary>
    Task<int> ClearSessionAsync(string sessionId, string by, Instant now, CancellationToken cancellationToken);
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

    public async Task<bool> ClearAsync(Guid id, string by, Instant now, CancellationToken cancellationToken) =>
        await database.NebAsks
            .Where(ask => ask.Id == id && ask.ClearedAt == null && ask.ExpiresAt > now)
            .ExecuteUpdateAsync(set => set.SetProperty(ask => ask.ClearedAt, now).SetProperty(ask => ask.ClearedBy, by), cancellationToken) > 0;

    public async Task<int> ClearSessionAsync(string sessionId, string by, Instant now, CancellationToken cancellationToken) =>
        await database.NebAsks
            .Where(ask => ask.SessionId == sessionId && ask.ClearedAt == null && ask.ExpiresAt > now)
            .ExecuteUpdateAsync(set => set.SetProperty(ask => ask.ClearedAt, now).SetProperty(ask => ask.ClearedBy, by), cancellationToken);
}
