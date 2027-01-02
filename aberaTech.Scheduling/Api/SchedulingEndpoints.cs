using aberaTech.Scheduling.Data;
using aberaTech.Scheduling.Domain;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using NodaTime.Text;
using Npgsql;
using aberaTech.Scheduling.Calendar;
using aberaTech.Scheduling.Outbox;
using aberaTech.Scheduling.Sms;

namespace aberaTech.Scheduling.Api;

/// <summary>Everything the public booking page needs, in one round trip.</summary>
/// <param name="Mode">"queue" when a session is open, otherwise "slots".</param>
public sealed record ScheduleState(
    string Mode,
    string HostName,
    string ViewerZoneId,
    IReadOnlyList<SlotView> Slots,
    QueueView? Queue,
    /// <summary>
    /// Every day in the horizon with something free, as yyyy-MM-dd in the
    /// viewer's own zone.
    /// </summary>
    /// <remarks>
    /// Dates rather than slots, because a month grid needs to know which days
    /// are worth offering and nothing more. Sending the times for all of them
    /// was the old design: five hundred entries to render a calendar that shows
    /// thirty.
    /// </remarks>
    IReadOnlyList<string>? AvailableDates = null,
    string? SelectedDate = null,
    /// <summary>The wording to show beside the opt-in box.</summary>
    string ConsentDisclosure = Sms.ConsentDisclosure.Current);

public sealed record SlotView(string StartsAt, string EndsAt, int Minutes);

/// <summary>
/// The public view of a queue. Deliberately anonymous.
/// </summary>
/// <remarks>
/// Position and length only. The people in this queue are soldiers being seen
/// for counseling, and who is waiting to speak to their commander is nobody
/// else's business — so the public projection never carries a name, a phone
/// number or anything else that identifies who is in front of you.
/// </remarks>
public sealed record QueueView(
    string Name,
    int Waiting,
    string? NextStartsAt,
    string ClosesAt,
    string? EstimatedStartIfYouJoin,
    bool AcceptingJoins);

/// <summary>What one visitor can see about their own place in the line.</summary>
public sealed record MyPlace(
    Guid Id,
    int Position,
    int Ahead,
    string State,
    string? ProjectedStart,
    int? MinutesAway,
    bool BeyondClose = false,
    /// <summary>Whether this person will be texted. The page promises texts only then.</summary>
    bool Texts = false);

public sealed record JoinRequest(string? Name, string? Phone, string? ZoneId, bool SmsConsent = false);

public sealed record BookRequest(
    string? StartsAt,
    string? Name,
    string? Phone,
    string? ZoneId,
    bool SmsConsent = false,
    string? Email = null);

/// <param name="Texted">Whether a confirmation text is queued. False for a number that replied STOP, whatever the box said.</param>
public sealed record BookingConfirmation(Guid Id, string StartsAt, string EndsAt, bool Texted = false);

public static class SchedulingEndpoints
{
    /// <summary>
    /// The rate limiting policy applied to everything that can cause an SMS or
    /// write a row. Named so the intent is visible at the call site.
    /// </summary>
    public const string PublicWritePolicy = "scheduling-public-write";

    /// <summary>
    /// The rate limiting policy on the anonymous read of the schedule.
    /// </summary>
    public const string PublicReadPolicy = "scheduling-public-read";

    /// <summary>
    /// The rate limiting policy on reading one place in line. Its own budget,
    /// so a room that pages through days never costs somebody their place.
    /// </summary>
    public const string PlaceReadPolicy = "scheduling-place-read";

    /// <summary>
    /// The state endpoint alone, for a deployment with no database configured.
    /// </summary>
    /// <remarks>
    /// Without this the route does not exist, so the request falls through to
    /// the SPA fallback and the page receives index.html where it expected
    /// JSON — which surfaces to a visitor as a parse error rather than as an
    /// explanation. Mapping the endpoint and answering "unavailable" lets the
    /// page say something true and offer another way to get in touch.
    /// </remarks>
    public static IEndpointRouteBuilder MapSchedulingUnavailable(
        this IEndpointRouteBuilder routes,
        SchedulingOptions options)
    {
        routes.MapGet("/api/scheduling/state", (string? zone) => Results.Ok(new ScheduleState(
            "unavailable",
            options.HostName,
            ResolveZone(zone, options).Id,
            [],
            null))).AllowAnonymous().RequireRateLimiting(PublicReadPolicy);

        return routes;
    }

    public static IEndpointRouteBuilder MapSchedulingEndpoints(this IEndpointRouteBuilder routes)
    {
        // Public by design: the booking page has no account, and the queue
        // and booking ids are the capabilities (see the cancel handlers). Said
        // explicitly, because every endpoint declares who may call it.
        var group = routes.MapGroup("/api/scheduling").WithTags("Scheduling").AllowAnonymous();

        group.MapGet("/state", GetStateAsync).RequireRateLimiting(PublicReadPolicy);
        group.MapGet("/queue/{entryId:guid}", GetMyPlaceAsync).RequireRateLimiting(PlaceReadPolicy);

        var writes = group
            .MapGroup(string.Empty)
            .RequireRateLimiting(PublicWritePolicy)
            .AddEndpointFilter(Within((limits, http) => limits.TakeBrowser(http)));

        writes.MapPost("/queue", JoinQueueAsync);
        writes.MapPost("/book", BookSlotAsync).AddEndpointFilter(Within((limits, http) => limits.TakeBooking(http)));
        writes.MapDelete("/book/{appointmentId:guid}", CancelBookingAsync);
        writes.MapDelete("/queue/{entryId:guid}", LeaveQueueAsync);

        return routes;
    }

    /// <summary>Refuses a request over the limit before its handler runs, so nothing is saved or sent.</summary>
    private static Func<EndpointFilterInvocationContext, EndpointFilterDelegate, ValueTask<object?>> Within(
        Func<PublicWriteLimits, HttpContext, bool> take) => async (context, next) =>
        take(context.HttpContext.RequestServices.GetRequiredService<PublicWriteLimits>(), context.HttpContext)
            ? await next(context)
            : TooMany();

    /// <summary>The answer the address's own limit gives, so the two read alike.</summary>
    private static IResult TooMany() => Results.StatusCode(StatusCodes.Status429TooManyRequests);

    private static async Task<IResult> GetStateAsync(
        HttpRequest request,
        SchedulingDbContext database,
        SchedulingOptions options,
        IBusySource busySource,
        IClock clock,
        CancellationToken cancellationToken,
        string? zone = null,
        string? date = null)
    {
        var viewerZone = ResolveZone(zone, options);

        var now = clock.GetCurrentInstant();
        var (_, policy) = await BookingLinkResolver.ResolveAsync(request, database, options, cancellationToken);

        // Past its closing time counts as closed, whatever the flag says. The
        // flag records an intention; the clock records what happened. Leaving a
        // session "open" a day after it ended is the normal case rather than an
        // odd one — closing it is a thing a person has to remember at the end of
        // a long afternoon.
        // A link whose audience is not in the queue, such as interviewers while
        // a counseling queue runs, keeps seeing slots.
        var session = !policy.ShowsQueue
            ? null
            : await database.QueueSessions
                .AsNoTracking()
                .Include(candidate => candidate.Entries)
                .FirstOrDefaultAsync(candidate => candidate.Open && candidate.ClosesAt > now, cancellationToken);

        if (session is not null)
        {
            var queueBusy = await busySource.GetBusyAsync(FromNowUntil(now, session.ClosesAt), cancellationToken);

            var projection = QueueProjection.Project(
                session.Entries.Select(entry => entry.ToDomain()),
                now,
                queueBusy,
                session.ClosesAt);

            // What somebody joining right now would be told, worked out before
            // they commit rather than after. A queue that only reveals a
            // hopeless wait once you are standing in it is the thing worth
            // avoiding.
            var wouldStart = ProjectedStartForNewcomer(session, projection, queueBusy, now);

            return Results.Ok(new ScheduleState(
                "queue",
                options.HostName,
                viewerZone.Id,
                [],
                new QueueView(
                    session.Name,
                    projection.Count,
                    projection.Count > 0 ? Format(projection[0].ProjectedStart) : null,
                    Format(session.ClosesAt),
                    Format(wouldStart),
                    wouldStart < session.ClosesAt),
                ConsentDisclosure: Sms.ConsentDisclosure.Queue));
        }

        var all = await OfferedAsync(policy, database, options, busySource, now, cancellationToken);

        // Grouped in the viewer's zone, not the host's. An evening slot in
        // Washington belongs to the next day for somebody reading in Berlin,
        // and filing it under the host's day would put it under a heading that
        // is wrong for the person choosing.
        var byDay = all
            .GroupBy(slot => slot.Start.InZone(viewerZone).Date)
            .OrderBy(group => group.Key)
            .ToList();

        var availableDates = byDay.Select(group => group.Key.ToString("uuuu-MM-dd", null)).ToList();

        // The requested day if it has anything, otherwise the first that does,
        // so the page always opens on a day worth looking at rather than on an
        // empty today.
        var selected = date is not null && availableDates.Contains(date)
            ? date
            : availableDates.FirstOrDefault();

        var chosen = byDay.FirstOrDefault(group => group.Key.ToString("uuuu-MM-dd", null) == selected);

        return Results.Ok(new ScheduleState(
            "slots",
            options.HostName,
            viewerZone.Id,
            chosen is null
                ? []
                : chosen
                    .Select(slot => new SlotView(
                        Format(slot.Start),
                        Format(slot.End),
                        (int)slot.Length.TotalMinutes))
                    .ToList(),
            null,
            availableDates,
            selected));
    }

    /// <summary>
    /// When one more person joining the back of the line would be seen.
    /// </summary>
    /// <remarks>
    /// The same arithmetic the projection does, applied to a hypothetical entry:
    /// everybody currently waiting, then this one. Computed rather than
    /// approximated as "last projected start plus a duration", because the line
    /// has to step over the host's existing commitments and the last person's
    /// slot may already have been pushed past one.
    /// </remarks>
    private static Instant ProjectedStartForNewcomer(
        QueueSession session,
        IReadOnlyList<ProjectedEntry> projection,
        IReadOnlyList<Interval> busy,
        Instant now)
    {
        var hypothetical = session.Entries
            .Select(entry => entry.ToDomain())
            .Append(new QueueEntry(
                Guid.Empty,
                int.MaxValue,
                session.DefaultDuration,
                QueueEntryState.Waiting))
            .ToList();

        var withNewcomer = QueueProjection.Project(hypothetical, now, busy, session.ClosesAt);

        return withNewcomer.Last().ProjectedStart;
    }

    private static async Task<IResult> JoinQueueAsync(
        JoinRequest request,
        HttpContext http,
        PublicWriteLimits limits,
        SchedulingDbContext database,
        QueueNotifier notifier,
        SchedulingOptions options,
        IClock clock,
        CancellationToken cancellationToken)
    {
        PhoneNumber? phone = null;

        if (request.SmsConsent && !PhoneNumber.TryParse(request.Phone, out phone))
        {
            // Deliberately unspecific about why. The distinction between "not a
            // number" and "not a US number" is useful to somebody probing for a
            // way to reach an international destination and useless to a soldier
            // who mistyped.
            return Results.BadRequest(new { error = "Enter a US mobile number, or untick text updates." });
        }

        if (phone is { } sender && !limits.TakeNumber(http, sender))
        {
            return TooMany();
        }

        var name = (request.Name ?? string.Empty).Trim();
        if (name.Length is 0 or > 120)
        {
            return Results.BadRequest(new { error = "Enter your name." });
        }

        if (phone is { } wanted && await IsSuppressedAsync(database, wanted.E164, cancellationToken))
        {
            phone = null;
            request = request with { SmsConsent = false };
        }

        await using var change = await notifier.BeginChangeAsync(cancellationToken);
        var now = clock.GetCurrentInstant();

        var session = await database.QueueSessions
            .Include(candidate => candidate.Entries)
            .FirstOrDefaultAsync(candidate => candidate.Open && candidate.ClosesAt > now, cancellationToken);

        if (session is null)
        {
            return Results.Conflict(new { error = "The queue is not open right now." });
        }

        // A number that is already waiting in this line takes a new place like
        // anybody else, but earns no second stream of texts.
        //
        // This used to find the existing entry and answer with its id, so that
        // joining twice was idempotent. But the id is the capability to read
        // and cancel that place, and a phone number is not a secret: anybody
        // who knew a soldier's number could ask for it, see where they stood
        // and remove them from the line. Any answer that differs for a number
        // already queued — a conflict, a missing id, an id that then reads 404
        // — still tells a stranger that this person is waiting to be seen,
        // which is the thing the public projection exists to keep private.
        //
        // So the match never reaches the response. The request follows the one
        // path, writes the one row and returns the one shape; the only thing
        // the match decides is that this entry holds no number. The first
        // entry keeps its texts and its place, and the browser that made it
        // keeps working from the id it was given. What is given up is
        // recovering a place from a second device: that person now holds two,
        // and the host sees the same name twice. Sending the id to the number
        // by SMS would restore it, but no message kind or link for that exists
        // today, and each one would be another text a stranger can cause.
        if (phone is { } repeated
            && session.Entries.Any(entry =>
                entry.PhoneE164 == repeated.E164 && entry.State == QueueEntryState.Waiting))
        {
            phone = null;
            request = request with { SmsConsent = false };
        }

        var entry = new QueueEntryRecord
        {
            Id = Guid.NewGuid(),
            SessionId = session.Id,
            Position = session.Entries.Count == 0 ? 1 : session.Entries.Max(item => item.Position) + 1,
            DisplayName = name,
            PhoneE164 = phone?.E164 ?? string.Empty,
            SmsConsent = request.SmsConsent,
            ConsentedAt = request.SmsConsent ? now : null,
            ConsentDisclosure = request.SmsConsent ? Sms.ConsentDisclosure.Queue : null,
            ZoneId = ResolveZone(request.ZoneId, options).Id,
            Expected = session.DefaultDuration,
            State = QueueEntryState.Waiting,
            JoinedAt = now
        };

        // Refuse rather than take somebody's number and never call it. Checked
        // against the same projection the page showed, so the answer they were
        // given and the answer they get are the same one.
        var projection = QueueProjection.Project(
            session.Entries.Select(record => record.ToDomain()), now, change.Busy, session.ClosesAt);

        if (ProjectedStartForNewcomer(session, projection, change.Busy, now) >= session.ClosesAt)
        {
            return Results.Conflict(new
            {
                error = "The queue is full for today — you would not be reached before it closes."
            });
        }

        session.Entries.Add(entry);
        database.QueueEntries.Add(entry);

        // The notification rows and the queue entry land in one commit. Either
        // this person is in the queue and we have undertaken to text them, or
        // neither happened.
        notifier.Reconcile(session, change);
        await database.SaveChangesAsync(cancellationToken);
        await change.CommitAsync(cancellationToken);

        return Results.Ok(new { id = entry.Id });
    }

    private static async Task<IResult> GetMyPlaceAsync(
        Guid entryId,
        SchedulingDbContext database,
        IBusySource busySource,
        IClock clock,
        CancellationToken cancellationToken)
    {
        // Read-only, but with identity resolution kept: the includes loop back
        // to the entry they started from, and without it that entry would be
        // materialized twice and stand in the queue twice.
        var entry = await database.QueueEntries
            .AsNoTrackingWithIdentityResolution()
            .Include(record => record.Session)
            .ThenInclude(session => session!.Entries)
            .FirstOrDefaultAsync(record => record.Id == entryId, cancellationToken);

        var now = clock.GetCurrentInstant();

        // A place in a queue that has closed is no place at all. Answered as
        // gone, so the page forgets it, and a visitor back for the next queue
        // sees the form to join rather than yesterday's position.
        if (entry?.Session is null || !entry.Session.Open || entry.Session.ClosesAt <= now)
        {
            return Results.NotFound();
        }

        var busy = await busySource.GetBusyAsync(FromNowUntil(now, entry.Session.ClosesAt), cancellationToken);

        var projection = QueueProjection.Project(
            entry.Session.Entries.Select(record => record.ToDomain()),
            now,
            busy,
            entry.Session.ClosesAt);

        var mine = projection.FirstOrDefault(item => item.Id == entryId);

        if (mine is null)
        {
            return Results.Ok(new MyPlace(
                entry.Id, entry.Position, 0, entry.State.ToString(), null, null, Texts: TextsFor(entry)));
        }

        var ahead = projection.Count(item => item.Position < mine.Position);

        // Counted from the people still here. The stored position is the order
        // of arrival, so by the afternoon the page said "Position 11" beside
        // "You are next".
        return Results.Ok(new MyPlace(
            entry.Id,
            ahead + 1,
            ahead,
            entry.State.ToString(),
            Format(mine.ProjectedStart),
            (int)mine.WaitFrom(now).TotalMinutes,
            mine.BeyondClose,
            TextsFor(entry)));
    }

    private static bool TextsFor(QueueEntryRecord entry) =>
        entry.SmsConsent && !string.IsNullOrEmpty(entry.PhoneE164);

    private static async Task<IResult> LeaveQueueAsync(
        Guid entryId,
        SchedulingDbContext database,
        QueueNotifier notifier,
        CancellationToken cancellationToken)
    {
        await using var change = await notifier.BeginChangeAsync(cancellationToken);

        var entry = await database.QueueEntries
            .Include(record => record.Session)
            .ThenInclude(session => session!.Entries)
            .FirstOrDefaultAsync(record => record.Id == entryId, cancellationToken);

        if (entry is null)
        {
            return Results.NotFound();
        }

        if (entry.State != QueueEntryState.Waiting)
        {
            // Already gone, or already seen. The id outlives the visit in the
            // visitor's browser, and it is a capability to withdraw a place in
            // the line — not to rewrite "done" into "cancelled" afterwards.
            // Answered like a repeat press, as the booking cancel does.
            return Results.NoContent();
        }

        entry.State = QueueEntryState.Cancelled;

        // Leaving moves everybody behind them up, which is a change they may
        // well want to hear about.
        if (entry.Session is not null)
        {
            notifier.Reconcile(entry.Session, change);
        }

        await database.SaveChangesAsync(cancellationToken);
        await change.CommitAsync(cancellationToken);

        return Results.NoContent();
    }


    /// <summary>Books one slot.</summary>
    /// <remarks>
    /// The availability check here is a courtesy, not the guarantee. Between
    /// reading the free slots and inserting a row another visitor can book the
    /// same time, and no amount of checking first closes that window. The
    /// guarantee is the exclusion constraint in the database, which is why the
    /// insert is wrapped rather than the read: 23P01 comes back as a plain "that
    /// time was just taken", which is the truth.
    /// </remarks>
    private static async Task<IResult> BookSlotAsync(
        BookRequest request,
        HttpRequest http,
        PublicWriteLimits limits,
        SchedulingDbContext database,
        SchedulingOptions options,
        IBusySource busySource,
        IClock clock,
        CancellationToken cancellationToken)
    {
        // A number is required only to text them. Somebody who declines is not
        // asked for one, because there would be nothing to do with it and the
        // cleanest way to protect a phone number is not to hold it.
        PhoneNumber? phone = null;

        if (request.SmsConsent && !PhoneNumber.TryParse(request.Phone, out phone))
        {
            return Results.BadRequest(new { error = "Enter a US mobile number, or untick text updates." });
        }

        if (phone is { } sender && !limits.TakeNumber(http.HttpContext, sender))
        {
            return TooMany();
        }

        // Required. Every booking gets a calendar invite, and the invite needs
        // somewhere to go.
        if (string.IsNullOrWhiteSpace(request.Email))
        {
            return Results.BadRequest(new { error = "Enter your email, so the calendar invite has somewhere to go." });
        }

        if (!EmailAddress.TryParse(request.Email, out var email))
        {
            return Results.BadRequest(new { error = "That email address does not look right." });
        }

        var name = (request.Name ?? string.Empty).Trim();
        if (name.Length is 0 or > 120)
        {
            return Results.BadRequest(new { error = "Enter your name." });
        }

        // Somebody who replied STOP has told the carrier not to deliver to them.
        // Taking the booking but not the number keeps the appointment while
        // honoring that, rather than refusing them a time over a texting
        // preference.
        if (phone is { } wanted && await IsSuppressedAsync(database, wanted.E164, cancellationToken))
        {
            phone = null;
            request = request with { SmsConsent = false };
        }

        if (!InstantPattern.ExtendedIso.Parse(request.StartsAt ?? string.Empty).TryGetValue(default, out var startsAt))
        {
            return Results.BadRequest(new { error = "That is not a valid time." });
        }

        var now = clock.GetCurrentInstant();
        var zone = ResolveZone(request.ZoneId, options);
        var (linkId, policy) = await BookingLinkResolver.ResolveAsync(http, database, options, cancellationToken);
        var length = Duration.FromMinutes(policy.AppointmentMinutes);
        var endsAt = startsAt + length;

        // The slot must be one this link was offered. Without this the endpoint
        // would accept any instant at all, including outside working hours, in
        // the past, or before the link's earliest date, simply because nothing
        // overlapped it.
        var offered = await OfferedAsync(policy, database, options, busySource, now, cancellationToken);

        if (!offered.Any(slot => slot.Start == startsAt))
        {
            return Results.Conflict(new { error = "That time is no longer available." });
        }

        var appointment = new Appointment
        {
            Id = Guid.NewGuid(),
            StartsAt = startsAt,
            EndsAt = endsAt,
            BookedZoneId = zone.Id,
            DisplayName = name,
            PhoneE164 = phone?.E164 ?? string.Empty,
            Email = email.GetValueOrDefault().Value,
            SmsConsent = request.SmsConsent,
            ConsentedAt = request.SmsConsent ? now : null,
            ConsentDisclosure = request.SmsConsent ? Sms.ConsentDisclosure.Current : null,
            CreatedAt = now,
            Cancelled = false,
            BookingLinkId = linkId
        };

        database.Appointments.Add(appointment);

        // The invite is an outbox job in the same commit as the booking. Either
        // the booking exists and the invite will be retried until Google takes
        // it, or neither happened.
        database.Outbox.Add(CalendarJob(appointment, NotificationKind.CalendarInvite, now, now));

        // Confirmation now, reminder later. The reminder is not a scheduled job:
        // it is an ordinary outbox row whose NextAttemptAt is in the future, so
        // it inherits the same retry, receipt and dead letter handling as
        // everything else rather than needing a second delivery path.
        // Nothing is queued for somebody who did not ask to be texted. Not
        // queued and suppressed later, but never written: an outbox row is a
        // standing intention to message somebody, and there is no such
        // intention here.
        if (request.SmsConsent)
        {
            database.Outbox.Add(NewMessage(appointment, NotificationKind.Booked, options, zone, now, now));
        }

        // Which reminders, and when, is ReminderPlanner's decision, pinned by
        // its own tests. Each is an ordinary outbox row with a future
        // NextAttemptAt, so it needs no scheduler and inherits the same retry,
        // receipt and dead letter handling as everything else.
        if (request.SmsConsent)
        {
            foreach (var reminder in ReminderPlanner.Plan(
                         now,
                         startsAt,
                         Duration.FromMinutes(options.EarlyReminderLeadMinutes),
                         Duration.FromMinutes(options.ReminderLeadMinutes)))
            {
                database.Outbox.Add(NewMessage(appointment, reminder.Kind, options, zone, now, reminder.DueAt));
            }
        }

        if (PhoneNumber.TryParse(options.HostPhoneE164, out var hostPhone))
        {
            var hostZone = await HostZones.CurrentAsync(database, options, cancellationToken);
            var forHost = NewMessage(appointment, NotificationKind.HostBooked, options, hostZone, now, now);
            forHost.ToPhoneE164 = hostPhone.Value.E164;
            forHost.IdempotencyKey = $"{appointment.Id}:{NotificationKind.HostBooked}";
            database.Outbox.Add(forHost);
        }

        try
        {
            await database.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (IsTaken(exception))
        {
            // Somebody else committed the same time between the read above and
            // this insert. The database caught it; nothing is double booked.
            return Results.Conflict(new { error = "That time was just taken. Please pick another." });
        }

        return Results.Ok(new BookingConfirmation(
            appointment.Id,
            Format(startsAt),
            Format(endsAt),
            appointment.SmsConsent && !string.IsNullOrEmpty(appointment.PhoneE164)));
    }

    /// <summary>
    /// Cancels a booking, tells the host, and stops the reminders.
    /// </summary>
    /// <remarks>
    /// Making cancellation easy is the point rather than a courtesy. Somebody
    /// who cannot cancel does not attend anyway; they simply do not say so, and
    /// the time is lost instead of being freed for somebody else.
    ///
    /// The appointment id is the capability to cancel it. It is a v4 GUID, held
    /// by whoever made the booking, and it is the only thing needed — no
    /// account, no sign-in, no second identifier to lose.
    ///
    /// Pending reminders are removed rather than left to fire. A reminder for an
    /// appointment that is not happening is worse than no reminder at all.
    ///
    /// The work is <see cref="BookingChanges.CancelAsync"/>, which the calendar
    /// sync also calls when a visitor declines the invite or the host deletes
    /// the event.
    /// </remarks>
    private static async Task<IResult> CancelBookingAsync(
        Guid appointmentId,
        SchedulingDbContext database,
        SchedulingOptions options,
        IClock clock,
        CancellationToken cancellationToken)
    {
        var appointment = await database.Appointments
            .FirstOrDefaultAsync(candidate => candidate.Id == appointmentId, cancellationToken);

        if (appointment is null)
        {
            return Results.NotFound();
        }

        if (appointment.Cancelled)
        {
            // Already done. Saying so plainly rather than erroring, because the
            // usual cause is somebody pressing the link twice.
            return Results.NoContent();
        }

        var now = clock.GetCurrentInstant();
        await BookingChanges.CancelAsync(database, appointment, options, now, withdrawInvite: true, cancellationToken);

        await database.SaveChangesAsync(cancellationToken);

        return Results.NoContent();
    }

    internal static OutboxMessage NewMessage(
        Appointment appointment,
        NotificationKind kind,
        SchedulingOptions options,
        DateTimeZone zone,
        Instant now,
        Instant dueAt) =>
        new()
        {
            Id = Guid.NewGuid(),
            AppointmentId = appointment.Id,
            Kind = kind,
            ToPhoneE164 = appointment.PhoneE164,
            Body = MessageComposer.Compose(kind, options.HostName, appointment.StartsAt, zone, options.BrandName),
            State = DeliveryState.Pending,
            Attempts = 0,
            CreatedAt = now,
            NextAttemptAt = dueAt,
            IdempotencyKey = $"{appointment.Id}:{kind}"
        };

    /// <summary>
    /// Every slot <paramref name="policy"/> may book from <paramref name="now"/>.
    /// </summary>
    /// <remarks>
    /// One path for the page and the booking check, so the times shown and the
    /// times accepted are the same list. The host's zone is the zone the weekly
    /// hours are written in, which the host changes on /schedule/admin when he
    /// travels. The setting is only the fallback before any hours are saved.
    /// </remarks>
    private static async Task<IReadOnlyList<Slot>> OfferedAsync(
        BookingPolicy policy,
        SchedulingDbContext database,
        SchedulingOptions options,
        IBusySource busySource,
        Instant now,
        CancellationToken cancellationToken)
    {
        var rules = await database.AvailabilityRules
            .AsNoTracking()
            .Where(rule => rule.Active)
            .ToListAsync(cancellationToken);

        var domain = rules.Select(rule => rule.ToDomain()).ToList();
        var hostZone = domain.FirstOrDefault()?.Zone ?? options.HostZone;

        var window = BookingWindow.For(policy, now, hostZone);
        if (window.IsEmpty)
        {
            return [];
        }

        var until = hostZone.AtStartOfDay(window.To.PlusDays(1)).ToInstant();
        var busy = await busySource.GetBusyAsync(FromNowUntil(now, until), cancellationToken);

        return SlotPlanner.Plan(
            domain,
            window.From,
            window.To,
            Duration.FromMinutes(policy.AppointmentMinutes),
            busy,
            window.NotBefore);
    }

    /// <summary>A calendar job for the outbox: an invite or its withdrawal.</summary>
    /// <remarks>
    /// The body is for the host's Messages card. Google writes the email the
    /// visitor receives.
    /// </remarks>
    internal static OutboxMessage CalendarJob(Appointment appointment, NotificationKind kind, Instant now, Instant dueAt) =>
        new()
        {
            Id = Guid.NewGuid(),
            AppointmentId = appointment.Id,
            Kind = kind,
            ToPhoneE164 = string.Empty,
            Body = kind == NotificationKind.CalendarInvite
                ? $"Calendar invite to {appointment.Email}"
                : $"Withdraw the calendar invite to {appointment.Email}",
            State = DeliveryState.Pending,
            Attempts = 0,
            CreatedAt = now,
            NextAttemptAt = dueAt,
            IdempotencyKey = $"{appointment.Id}:{kind}"
        };

    /// <summary>Whether the time is taken, rather than anything else gone wrong.</summary>
    /// <remarks>
    /// The no-overlap constraint refused it, or ended this booking as a
    /// deadlock: visitors who book one time at once each wait on the other's
    /// row, and Postgres ends all but one of them. Matched on the SQLSTATE
    /// rather than the message text, which is localized and rewordable between
    /// releases.
    /// </remarks>
    private static bool IsTaken(DbUpdateException exception) =>
        exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.ExclusionViolation or PostgresErrorCodes.DeadlockDetected
        };

    /// <summary>Whether this number has asked not to be messaged.</summary>
    private static Task<bool> IsSuppressedAsync(
        SchedulingDbContext database,
        string phoneE164,
        CancellationToken cancellationToken) =>
        database.SmsOptOuts.AnyAsync(optOut => optOut.PhoneE164 == phoneE164, cancellationToken);

    /// <summary>
    /// An interval from now to <paramref name="end"/>, never backwards.
    /// </summary>
    /// <remarks>
    /// NodaTime refuses an interval that ends before it starts, and rightly so.
    /// But the end here comes from stored data — a session's closing time — and
    /// stored data goes stale: a session left open overnight has a closing time
    /// in the past, and constructing the interval threw, which took the whole
    /// scheduling page down with a 500 rather than degrading.
    ///
    /// The queries above should already have excluded such a session. This is
    /// the second line, because a page that shows nothing is a bad afternoon and
    /// a page that returns 500 is a broken site.
    /// </remarks>
    internal static Interval FromNowUntil(Instant now, Instant end) =>
        new(now, end < now ? now : end);

    /// <summary>
    /// Resolves a browser-supplied zone, falling back to the host's.
    /// </summary>
    /// <remarks>
    /// The zone arrives from the client as an untrusted string. Looking it up in
    /// the tzdb rather than trusting it is both a correctness measure and a
    /// small input-validation one: only names the database knows get through.
    /// </remarks>
    private static DateTimeZone ResolveZone(string? zoneId, SchedulingOptions options) =>
        (zoneId is null ? null : DateTimeZoneProviders.Tzdb.GetZoneOrNull(zoneId)) ?? options.HostZone;

    /// <summary>
    /// Instants cross the wire as ISO-8601 UTC, always.
    /// </summary>
    /// <remarks>
    /// The browser converts to the viewer's zone for display. Sending a
    /// preformatted local time instead would bake the server's idea of the
    /// visitor's zone into the payload, and be wrong for anybody traveling.
    /// </remarks>
    private static string Format(Instant instant) => instant.ToString("uuuu-MM-ddTHH:mm:ss'Z'", null);
}
