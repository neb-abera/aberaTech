using aberaTech.Scheduling.Api;
using aberaTech.Scheduling.Data;
using aberaTech.Scheduling.Domain;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace aberaTech.Scheduling.Outbox;

/// <summary>
/// Whether a text is still true at the moment it is about to go.
/// </summary>
/// <remarks>
/// A text can wait: for a provider that is down, or for the next attempt
/// after a receipt that never came. By then the booking may be canceled or
/// moved, and the person may have left the line. "Booked for Friday" sent
/// after "Friday has been canceled" is worse than no text.
/// </remarks>
internal static class MessageRelevance
{
    /// <summary>
    /// Null when the text should go, with its body brought up to date. Otherwise
    /// why it should not.
    /// </summary>
    public static async Task<string?> ObsoleteBecauseAsync(
        SchedulingDbContext database,
        OutboxMessage message,
        SchedulingOptions options,
        Instant now,
        CancellationToken cancellationToken)
    {
        if (message.AppointmentId is { } appointmentId)
        {
            var appointment = await database.Appointments
                .FirstOrDefaultAsync(candidate => candidate.Id == appointmentId, cancellationToken);

            return appointment is null
                ? null
                : await ForBookingAsync(database, message, appointment, options, now, cancellationToken);
        }

        if (message.QueueEntryId is { } entryId)
        {
            var entry = await database.QueueEntries
                .Include(candidate => candidate.Session)
                .FirstOrDefaultAsync(candidate => candidate.Id == entryId, cancellationToken);

            return entry is null
                ? null
                : await ForQueueAsync(database, message, entry, options, now, cancellationToken);
        }

        return null;
    }

    private static async Task<string?> ForBookingAsync(
        SchedulingDbContext database,
        OutboxMessage message,
        Appointment appointment,
        SchedulingOptions options,
        Instant now,
        CancellationToken cancellationToken)
    {
        if (message.Kind is NotificationKind.Cancelled or NotificationKind.HostCancelled)
        {
            return null;
        }

        if (appointment.Cancelled)
        {
            return "The booking was canceled first.";
        }

        switch (message.Kind)
        {
            case NotificationKind.Booked:
                // The first text carries the way to opt out, so it still goes
                // after a move, with the time the booking has now.
                message.Body = MessageComposer.Compose(
                    message.Kind,
                    options.HostName,
                    appointment.StartsAt,
                    DateTimeZoneProviders.Tzdb.GetZoneOrNull(appointment.BookedZoneId) ?? options.HostZone,
                    options.BrandName);
                return null;

            case NotificationKind.HostBooked:
                message.Body = MessageComposer.Compose(
                    message.Kind,
                    options.HostName,
                    appointment.StartsAt,
                    await HostZones.CurrentAsync(database, options, cancellationToken),
                    options.BrandName);
                return null;

            case NotificationKind.Moved:
            case NotificationKind.HostMoved:
                return await MovedSinceAsync(database, message, message.Kind, cancellationToken)
                    ? "The booking moved again first."
                    : null;

            case NotificationKind.Reminder:
            case NotificationKind.ReminderDayBefore:
                if (appointment.StartsAt <= now)
                {
                    return "The booking had already started.";
                }

                return await MovedSinceAsync(database, message, NotificationKind.Moved, cancellationToken)
                    ? "The booking moved first."
                    : null;

            default:
                return null;
        }
    }

    /// <summary>Whether a later move wrote a text of this kind.</summary>
    private static Task<bool> MovedSinceAsync(
        SchedulingDbContext database,
        OutboxMessage message,
        NotificationKind kind,
        CancellationToken cancellationToken) =>
        database.Outbox.AnyAsync(
            later => later.AppointmentId == message.AppointmentId
                     && later.Kind == kind
                     && later.CreatedAt > message.CreatedAt,
            cancellationToken);

    private static async Task<string?> ForQueueAsync(
        SchedulingDbContext database,
        OutboxMessage message,
        QueueEntryRecord entry,
        SchedulingOptions options,
        Instant now,
        CancellationToken cancellationToken)
    {
        switch (message.Kind)
        {
            case NotificationKind.YourTurn:
                return entry.State == QueueEntryState.Serving ? null : "The host had already finished with them.";

            case NotificationKind.Joined:
            case NotificationKind.TimeChanged:
            case NotificationKind.Imminent:
                if (entry.State != QueueEntryState.Waiting)
                {
                    return "They were no longer waiting.";
                }

                if (entry.Session is not { Open: true } session || session.ClosesAt <= now)
                {
                    return "The queue had closed.";
                }

                if (message.Kind == NotificationKind.TimeChanged
                    && await database.Outbox.AnyAsync(
                        later => later.QueueEntryId == entry.Id
                                 && later.Kind == NotificationKind.TimeChanged
                                 && later.CreatedAt > message.CreatedAt,
                        cancellationToken))
                {
                    return "A newer estimate was sent.";
                }

                // The welcome can be overtaken by a new estimate. It then
                // carries that estimate, so the two never disagree.
                if (message.Kind == NotificationKind.Joined && entry.LastAnnouncedStart is { } announced)
                {
                    message.Body = MessageComposer.Compose(
                        message.Kind,
                        options.HostName,
                        announced,
                        DateTimeZoneProviders.Tzdb.GetZoneOrNull(entry.ZoneId) ?? options.HostZone,
                        options.BrandName);
                }

                return null;

            default:
                return null;
        }
    }
}
