using aberaTech.Scheduling.Data;
using aberaTech.Scheduling.Outbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using NodaTime;

namespace aberaTech.Scheduling.Domain;

/// <summary>One change to a queue, holding the lock, with the host's busy time as read just before.</summary>
public sealed class QueueChange(IDbContextTransaction transaction, IReadOnlyList<Interval> busy) : IAsyncDisposable
{
    public IReadOnlyList<Interval> Busy { get; } = busy;

    public Task CommitAsync(CancellationToken cancellationToken) => transaction.CommitAsync(cancellationToken);

    public ValueTask DisposeAsync() => transaction.DisposeAsync();
}

/// <summary>
/// Recomputes the queue and queues whatever messages that change has earned.
/// </summary>
/// <remarks>
/// Called after every change to a queue — a join, a cancellation, an
/// appointment starting or finishing — because in a queue those are all the
/// same event: the line moved, and some subset of the people in it now believe
/// something that is no longer true.
///
/// Nothing here talks to a provider. It writes rows to the outbox, and the
/// caller commits them in the same transaction as the change itself. That is
/// what makes "we decided to tell them" exactly as durable as "it happened",
/// and it is why a crash between the two is not a thing that can occur.
/// </remarks>
public sealed class QueueNotifier(SchedulingDbContext database, IClock clock, SchedulingOptions options, Calendar.IBusySource busySource)
{
    /// <summary>The advisory lock every change to a queue holds. Any fixed number no other lock uses.</summary>
    private const long QueueLock = 7_305_001;

    /// <summary>
    /// Opens the transaction a change to a queue is made in. One change runs
    /// at a time.
    /// </summary>
    /// <remarks>
    /// Every change reads the whole line, works out who is owed a text, and
    /// writes both. Two at once each worked from a line without the other:
    /// they took the same position, or wrote the same text, and the unique
    /// index answered one of them with an error. The link goes to a room of
    /// people together, so two at once is the ordinary case.
    ///
    /// Read the line after this returns, never before. The caller saves, then
    /// commits. Disposing without a commit undoes the change.
    ///
    /// The host's calendar is read first, outside the lock, and carried in.
    /// Read inside, the request with the lock waited for the one asking
    /// Google, which waited for a database connection, and the requests queued
    /// for the lock held every connection.
    /// </remarks>
    public async Task<QueueChange> BeginChangeAsync(CancellationToken cancellationToken)
    {
        var closesAt = await database.QueueSessions
            .Where(session => session.Open)
            .Select(session => (Instant?)session.ClosesAt)
            .FirstOrDefaultAsync(cancellationToken);

        // A queue can open between here and the lock, and none runs past a day.
        var now = clock.GetCurrentInstant();
        var busy = await busySource.GetBusyAsync(
            Api.SchedulingEndpoints.FromNowUntil(now, closesAt ?? now + Duration.FromHours(24)), cancellationToken);

        var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await database.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({QueueLock})", cancellationToken);
        return new QueueChange(transaction, busy);
    }

    /// <summary>
    /// Closes a queue, and queues a text to everybody still waiting who asked
    /// for them. The caller saves.
    /// </summary>
    public void Close(QueueSession session, bool tellThoseWaiting = true)
    {
        session.Open = false;

        if (!tellThoseWaiting)
        {
            return;
        }

        var now = clock.GetCurrentInstant();
        foreach (var entry in session.Entries.Where(entry =>
                     entry.State == QueueEntryState.Waiting
                     && entry.SmsConsent
                     && !string.IsNullOrEmpty(entry.PhoneE164)))
        {
            Enqueue(entry, NotificationKind.QueueClosed, now, now);
        }
    }

    /// <summary>
    /// Brings notifications for one session up to date.
    /// </summary>
    /// <param name="onlyUpSoon">
    /// Leaves out a new estimate. The clock's own pass sets it: while a host
    /// runs late every estimate slides, and a text to the whole line each ten
    /// minutes is the chatter the policy exists to prevent. The next change to
    /// the line sends the new estimates.
    /// </param>
    /// <remarks>
    /// The caller is responsible for saving. Returning without saving is
    /// deliberate: the point is that these rows land in the same commit as
    /// whatever caused them.
    /// </remarks>
    public void Reconcile(QueueSession session, QueueChange change, bool onlyUpSoon = false)
    {
        var now = clock.GetCurrentInstant();

        // The same busy time and closing time the page projects with, so a
        // text never names a different time from the one on the page.
        var projection = QueueProjection.Project(
            session.Entries.Select(entry => entry.ToDomain()), now, change.Busy, session.ClosesAt);

        // "You're up now" goes to the person the host marks Serving, and only
        // then. Sent to the front of the line instead, it reached the next
        // person while the host was still with someone, and anybody who joined
        // an empty line while the host was in a meeting.
        foreach (var called in session.Entries.Where(entry =>
                     entry.State == QueueEntryState.Serving
                     && !entry.TurnSent
                     && entry.SmsConsent
                     && !string.IsNullOrEmpty(entry.PhoneE164)))
        {
            Enqueue(called, NotificationKind.YourTurn, called.StartedAt ?? now, now);
        }

        if (projection.Count == 0)
        {
            return;
        }

        var byId = session.Entries.ToDictionary(entry => entry.Id);

        foreach (var projected in projection)
        {
            if (!byId.TryGetValue(projected.Id, out var record))
            {
                continue;
            }

            // Somebody who declined texts still holds their place and still sees
            // it move on the page; they simply are not messaged about it.
            if (!record.SmsConsent || string.IsNullOrEmpty(record.PhoneE164))
            {
                continue;
            }

            var due = NotificationPolicy.Decide(
                record.ToNotificationState(),
                projected.ProjectedStart,
                now,
                isFront: false);

            foreach (var kind in due.Where(kind => !onlyUpSoon || kind == NotificationKind.Imminent))
            {
                Enqueue(record, kind, projected.ProjectedStart, now);
            }
        }
    }

    private void Enqueue(
        QueueEntryRecord record,
        NotificationKind kind,
        Instant projectedStart,
        Instant now)
    {
        var hostZone = options.HostZone;
        // The visitor's own zone, falling back to the host's only if the browser
        // sent something unusable. Never the server's: a container runs in UTC,
        // and a message rendered in UTC is precisely the bug this project exists
        // to avoid.
        var zone = DateTimeZoneProviders.Tzdb.GetZoneOrNull(record.ZoneId) ?? hostZone;

        database.Outbox.Add(new OutboxMessage
        {
            Id = Guid.NewGuid(),
            QueueEntryId = record.Id,
            Kind = kind,
            ToPhoneE164 = record.PhoneE164,
            Body = MessageComposer.Compose(kind, options.HostName, projectedStart, zone, options.BrandName),
            State = DeliveryState.Pending,
            Attempts = 0,
            CreatedAt = now,

            // Due immediately. The dispatcher owns every decision about when a
            // retry happens; the producer only says "this should go out".
            NextAttemptAt = now,

            // Scoped to the entry and the kind, so the same person cannot be
            // told the same kind of thing twice however many times reconcile
            // runs. The unique index on this column is what enforces it.
            IdempotencyKey = IdempotencyKeyFor(record.Id, kind, now)
        });

        // Recording what they were told, so the next reconcile compares against
        // the message rather than against the previous calculation.
        record.LastAnnouncedStart = projectedStart;
        record.ImminentSent |= kind == NotificationKind.Imminent;
        record.TurnSent |= kind == NotificationKind.YourTurn;
    }

    /// <summary>
    /// A key that is stable for one logical notification and different for the
    /// next one.
    /// </summary>
    /// <remarks>
    /// The milestone kinds are keyed on the entry alone: there is only ever one
    /// "you are up now" for one person, and a second is a bug however much the
    /// queue churns. A time change is keyed on when it was announced. Keyed on
    /// the estimate, a host who set a length to 30 minutes, back to 15 and to
    /// 30 again got an error, because the estimate was one already used.
    /// </remarks>
    internal static string IdempotencyKeyFor(Guid entryId, NotificationKind kind, Instant announcedAt) =>
        kind switch
        {
            NotificationKind.TimeChanged => $"{entryId:N}:{(int)kind}:{announcedAt.ToUnixTimeMilliseconds()}",
            _ => $"{entryId}:{kind}"
        };
}
