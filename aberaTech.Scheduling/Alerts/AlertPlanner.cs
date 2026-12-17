using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Ical.Net;
using IcalCalendar = Ical.Net.Calendar;
using Ical.Net.CalendarComponents;
using Ical.Net.DataTypes;
using Ical.Net.Evaluation;
using NodaTime;
using Duration = NodaTime.Duration;
using IcalDuration = Ical.Net.DataTypes.Duration;

namespace aberaTech.Scheduling.Alerts;

/// <summary>Where an alert time came from.</summary>
public enum AlertSource
{
    /// <summary>A popup reminder on the event itself (VALARM).</summary>
    Reminder,

    /// <summary>No reminder on the event: <see cref="AlertSettings.DefaultLeadMinutes"/> before the start.</summary>
    DefaultLead
}

/// <summary>One occurrence of one event, and when its one alert goes off.</summary>
/// <param name="Key">The event's UID and this occurrence's start. The dedupe and skip key.</param>
/// <param name="EventId">The event's UID, shared by every occurrence. The key the owner's type choice is kept under.</param>
/// <param name="Critical">
/// The event says <see cref="AlertPlanner.CriticalMark"/> in its title or
/// description, so it is an alarm unless the owner chose otherwise.
/// </param>
/// <param name="EndsAt">The occurrence's end. Null when the feed event has none.</param>
/// <param name="Recurring">
/// The occurrence belongs to a series: the event repeats, or it is one moved
/// or changed occurrence of a series (RECURRENCE-ID).
/// </param>
/// <param name="Routine">
/// One ring of a routine alarm (<see cref="RoutineRings"/>). AlertAt is the
/// ring and StartsAt is when it stops. Always an alarm.
/// </param>
/// <param name="Organizer">The organizer's email address. Null when the feed names none.</param>
public sealed record PlannedAlert(
    string Key,
    string Title,
    string? Location,
    Instant StartsAt,
    Instant AlertAt,
    AlertSource Source,
    string EventId = "",
    bool Critical = false,
    Instant? EndsAt = null,
    bool Recurring = false,
    bool Routine = false,
    string? Organizer = null,
    bool AllDay = false)
{
    /// <summary>
    /// When the alert stops being due: the event's start, or for an alert
    /// at or after the start ("Rings at the start"), <see cref="AlertPlanner.AtStartWindow"/>
    /// after the alert. Until then it is sent and acknowledged.
    /// </summary>
    public Instant Until => AlertAt < StartsAt ? StartsAt : AlertAt + AlertPlanner.AtStartWindow;

    /// <summary>
    /// When the event leaves the list: its end, or <see cref="Until"/> when
    /// that is later or the feed gives no end. A started event stays on the
    /// list and the phone until it is over. Sending still stops at <see cref="Until"/>.
    /// </summary>
    public Instant ListedUntil => EndsAt is { } end && end > Until ? end : Until;

    /// <summary>
    /// Every popup or sound reminder on the occurrence. Empty when it has one
    /// alert only, at <see cref="AlertAt"/>. AlertAt is always the earliest.
    /// See <see cref="AlertNotifications"/>.
    /// </summary>
    public IReadOnlyList<AlertReminder> Reminders { get; init; } = [];

    /// <summary>
    /// The occurrence's key when this is one notification of it, as the
    /// send path expands it (<see cref="AlertNotifications.Expand"/>). Null
    /// for an occurrence and for a routine ring.
    /// </summary>
    public string? NotificationOf { get; init; }

    /// <summary>The location or the description holds a Teams, Zoom, Google Meet or Webex meeting.</summary>
    public bool MeetingLink { get; init; }

    /// <summary>The owner's mode for the event, "inPerson" or "virtual". Null detects it (<see cref="EventModes"/>).</summary>
    public string? Mode { get; init; }

    /// <summary>The owner's choice to ring the time to leave. Null follows the mode.</summary>
    public bool? LeaveBy { get; init; }

    /// <summary>
    /// The owner set the event's reminders. False takes the defaults for its
    /// mode (<see cref="AlertNotifications.Of"/>). True outside the plan's
    /// merge, which reads the choices.
    /// </summary>
    public bool RemindersSet { get; init; } = true;
}

/// <summary>
/// One read of the calendar: the alerts in the window, the calendar's own
/// zone, which the alert text and "06:00 tomorrow" are written in, and the
/// id of every event in the feed, in the window or not.
/// </summary>
/// <param name="CalendarName">The feed's X-WR-CALNAME, the address for a primary calendar. Null when it names none.</param>
public sealed record CalendarPlan(
    IReadOnlyList<PlannedAlert> Alerts, DateTimeZone Zone, IReadOnlySet<string> EventIds, string? CalendarName = null);

/// <summary>The feed could not be read as a calendar. The message is safe to show and to log.</summary>
public sealed class CalendarFeedException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Reads an iCalendar feed and works out every alert in the look-ahead
/// window. Pure: the feed and the time in, the list out.
/// </summary>
/// <remarks>
/// Ical.Net expands the recurrence rules, applies EXDATE and the
/// RECURRENCE-ID overrides Google writes for a moved or canceled instance,
/// and resolves TZID through the time zone database, so a daily 09:00 stays
/// at 09:00 local on both sides of a clock change.
///
/// One alert per occurrence. Of the event's popup and sound reminders the
/// earliest is the alert, and each is a notification of its own
/// (<see cref="PlannedAlert.Reminders"/>). Mail reminders are ignored: they are for the
/// inbox, not the phone. With no usable reminder the alert is the default
/// lead before the start. An event marked #critical is flagged as an alarm.
/// </remarks>
public static partial class AlertPlanner
{
    /// <summary>
    /// The word that makes an event an alarm. Google's iCal feed carries no
    /// tags or colors, so the mark is text, in the title or the
    /// description. It is left off the title the phone shows.
    /// </summary>
    public const string CriticalMark = "#critical";

    /// <summary>
    /// How long an alert at or after its event's start stays due: the
    /// longest backup delay and the minute a backup keeps clear of the end.
    /// Without it an alert at the start was past its start the moment it
    /// came, and the server never sent it.
    /// </summary>
    public static readonly Duration AtStartWindow =
        Duration.FromSeconds(AlertSettings.MaxBackupDelaySeconds) + AlertSettings.LatestBackupBeforeStart;

    /// <summary>The mark as a word of its own: not "#criticality", not "a#critical", any case.</summary>
    [GeneratedRegex(@"(?<![\w#])#critical(?!\w)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Mark();

    /// <summary>The text carries the mark as a word of its own.</summary>
    public static bool IsMarked(string text) => Mark().IsMatch(text);

    /// <summary>The text with every mark replaced by a space.</summary>
    public static string Unmark(string text) => Mark().Replace(text, " ");

    /// <summary>The title the phone shows: the summary without the mark, "(no title)" when nothing is left.</summary>
    public static string DisplayTitle(string? summary)
    {
        var title = string.Join(' ', Unmark(summary ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return title.Length == 0 ? "(no title)" : title;
    }

    /// <summary>The longest key stored. A longer one is replaced by its hash.</summary>
    public const int MaxKeyLength = 200;

    /// <summary>How many occurrences one read may expand. A personal calendar has tens in two days.</summary>
    public const int MaxOccurrences = 5000;

    public static CalendarPlan Plan(string ics, Instant now, AlertSettings settings)
    {
        var calendar = Load(ics);
        var zone = FeedZone(calendar) ?? settings.FallbackZone();
        var owners = OwnerAddresses(calendar, settings);
        var horizon = now + settings.Lookahead;

        var alerts = new List<PlannedAlert>();
        var keys = new HashSet<string>(StringComparer.Ordinal);

        try
        {
            // A day early, and a day past the horizon, so an all-day date read
            // as UTC midnight by the library is never cut at the window's edge.
            // The window itself is applied below, on real instants.
            var from = new CalDateTime((now - Duration.FromDays(1)).ToDateTimeUtc(), "UTC");
            var until = (horizon + Duration.FromDays(1)).ToDateTimeUtc();
            var evaluation = new EvaluationOptions { MaxUnmatchedIncrementsLimit = 1000 };

            var seen = 0;
            foreach (var occurrence in calendar.GetOccurrences<CalendarEvent>(from, evaluation))
            {
                if (occurrence.Period.StartTime.AsUtc > until || ++seen > MaxOccurrences) break;
                if (occurrence.Source is not CalendarEvent calendarEvent) continue;

                var alert = PlanOne(calendarEvent, occurrence, now, horizon, zone, owners, settings);
                if (alert is not null && keys.Add(alert.Key)) alerts.Add(alert);
            }
        }
        catch (Exception exception) when (exception is not CalendarFeedException)
        {
            throw new CalendarFeedException("The feed has an event this server cannot expand.", exception);
        }

        return new CalendarPlan(
            [.. alerts.OrderBy(alert => alert.AlertAt).ThenBy(alert => alert.StartsAt).ThenBy(alert => alert.Key, StringComparer.Ordinal)],
            zone,
            calendar.Events.Select(calendarEvent => EventId(calendarEvent.Uid)).ToHashSet(StringComparer.Ordinal),
            Property(calendar, "X-WR-CALNAME")?.Trim());
    }

    /// <summary>
    /// The calendar's default zone, as Google names it in X-WR-TIMEZONE.
    /// Null when the feed names none or a name the database does not know.
    /// </summary>
    private static DateTimeZone? FeedZone(IcalCalendar calendar)
    {
        var name = Property(calendar, "X-WR-TIMEZONE");
        return string.IsNullOrWhiteSpace(name) ? null : DateTimeZoneProviders.Tzdb.GetZoneOrNull(name.Trim());
    }

    private static string? Property(IcalCalendar calendar, string name) =>
        calendar.Properties.FirstOrDefault(property => property.Name == name)?.Value?.ToString();

    private static IcalCalendar Load(string ics)
    {
        IcalCalendar? calendar;
        try
        {
            calendar = IcalCalendar.Load(ics);
        }
        catch (Exception exception)
        {
            throw new CalendarFeedException("The feed is not a calendar.", exception);
        }

        return calendar ?? throw new CalendarFeedException("The feed is not a calendar.");
    }

    private static PlannedAlert? PlanOne(
        CalendarEvent calendarEvent,
        Occurrence occurrence,
        Instant now,
        Instant horizon,
        DateTimeZone zone,
        IReadOnlySet<string> owners,
        AlertSettings settings)
    {
        if (string.Equals(calendarEvent.Status, "CANCELLED", StringComparison.OrdinalIgnoreCase)) return null;
        if (calendarEvent.IsAllDay && !settings.IncludeAllDay) return null;
        if (Declined(calendarEvent, owners)) return null;

        var startTime = occurrence.Period.StartTime;
        var start = ToInstant(startTime, zone);
        if (start > horizon) return null;

        var end = occurrence.Period.EffectiveEndTime is { } endTime ? ToInstant(endTime, zone) : start;
        // An event with neither DTEND nor DURATION has no end to show.
        Instant? shownEnd = calendarEvent.DtEnd is null && calendarEvent.Duration is null ? null : end;
        // A reminder "one day before" is a day on the event's own clock.
        var eventZone = ZoneOf(startTime) ?? zone;
        var reminders = Reminders(calendarEvent, start, end, eventZone);
        Instant? reminder = reminders.Count == 0 ? null : start - reminders.Max(one => one.Before);

        var summary = calendarEvent.Summary ?? "";
        var critical = Mark().IsMatch(summary) || Mark().IsMatch(calendarEvent.Description ?? "");

        var alert = new PlannedAlert(
            Key(calendarEvent.Uid, start),
            DisplayTitle(summary),
            string.IsNullOrWhiteSpace(calendarEvent.Location) ? null : calendarEvent.Location.Trim(),
            start,
            reminder ?? start - settings.DefaultLead,
            reminder is null ? AlertSource.DefaultLead : AlertSource.Reminder,
            EventId(calendarEvent.Uid),
            critical,
            shownEnd,
            calendarEvent.RecurrenceRule is not null || calendarEvent.RecurrenceIdentifier is not null,
            Organizer: Address(calendarEvent.Organizer?.Value)?.Trim(),
            AllDay: calendarEvent.IsAllDay)
        {
            Reminders = reminders,
            MeetingLink = EventModes.IsMeetingLink(calendarEvent.Location) || EventModes.IsMeetingLink(calendarEvent.Description),
        };
        return alert.ListedUntil <= now ? null : alert;
    }

    /// <summary>
    /// The event's popup and sound reminders, one per lead. A reminder
    /// relative to the start keeps the lead it states, "1 day before" as
    /// 1440 minutes. One relative to the end, or at a fixed time, takes the
    /// whole minutes from it to the start.
    /// </summary>
    private static IReadOnlyList<AlertReminder> Reminders(CalendarEvent calendarEvent, Instant start, Instant end, DateTimeZone zone)
    {
        var reminders = new List<AlertReminder>();
        foreach (var alarm in calendarEvent.Alarms)
        {
            if (!string.Equals(alarm.Action, "DISPLAY", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(alarm.Action, "AUDIO", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var fromEnd = alarm.Trigger is { IsRelative: true, Related: { } related }
                          && string.Equals(related, "END", StringComparison.OrdinalIgnoreCase);
            Instant? at = alarm.Trigger switch
            {
                { IsRelative: true, Duration: { } offset } => Shift(fromEnd ? end : start, offset, zone),
                { DateTime: { } fixedTime } => ToInstant(fixedTime, zone),
                _ => null
            };
            if (at is not { } value) continue;

            var before = start - value;
            var lead = alarm.Trigger is { IsRelative: true, Duration: { } stated } && !fromEnd
                ? -Nominal(stated)
                : (int)Math.Round(before.TotalMinutes);
            reminders.Add(new AlertReminder(lead, before));
        }

        return
        [
            .. reminders
                .GroupBy(reminder => reminder.LeadMinutes)
                .Select(group => group.MaxBy(reminder => reminder.Before)!)
                .OrderByDescending(reminder => reminder.Before)
        ];
    }

    /// <summary>A trigger offset in whole minutes as it is written: a day is 1440, whatever the clocks do.</summary>
    private static int Nominal(IcalDuration offset) =>
        (int)Math.Round(((offset.Weeks ?? 0) * 7 + (offset.Days ?? 0)) * 1440d
                        + (offset.Hours ?? 0) * 60d
                        + (offset.Minutes ?? 0)
                        + (offset.Seconds ?? 0) / 60d);

    /// <summary>
    /// A trigger offset from a start or end. Weeks and days are calendar days
    /// in the zone (RFC 5545 calls them nominal): "one day before" 09:00 is
    /// 09:00 the day before, 23 or 25 hours earlier across a clock change.
    /// Hours, minutes and seconds are exact.
    /// </summary>
    private static Instant Shift(Instant from, IcalDuration offset, DateTimeZone zone)
    {
        var days = (offset.Weeks ?? 0) * 7 + (offset.Days ?? 0);
        var shifted = days == 0
            ? from
            : zone.AtLeniently(from.InZone(zone).LocalDateTime.PlusDays(days)).ToInstant();

        return shifted
               + Duration.FromHours(offset.Hours ?? 0)
               + Duration.FromMinutes(offset.Minutes ?? 0)
               + Duration.FromSeconds(offset.Seconds ?? 0);
    }

    private static DateTimeZone? ZoneOf(CalDateTime value) =>
        value.IsFloating || string.IsNullOrWhiteSpace(value.TzId) ? null : DateTimeZoneProviders.Tzdb.GetZoneOrNull(value.TzId);

    /// <summary>A date, or a time with no zone, is local time in the calendar's zone.</summary>
    private static Instant ToInstant(CalDateTime value, DateTimeZone zone)
    {
        if (!value.HasTime || value.IsFloating)
        {
            var local = new LocalDateTime(value.Year, value.Month, value.Day, value.Hour, value.Minute, value.Second);
            return zone.AtLeniently(local).ToInstant();
        }

        return Instant.FromDateTimeUtc(DateTime.SpecifyKind(value.AsUtc, DateTimeKind.Utc));
    }

    private static bool Declined(CalendarEvent calendarEvent, IReadOnlySet<string> owners) =>
        calendarEvent.Attendees.Any(attendee =>
            string.Equals(attendee.ParticipationStatus, "DECLINED", StringComparison.OrdinalIgnoreCase)
            && Address(attendee.Value) is { } address
            && owners.Contains(address));

    private static IReadOnlySet<string> OwnerAddresses(IcalCalendar calendar, AlertSettings settings)
    {
        var owners = new HashSet<string>(settings.OwnerEmails.Select(email => email.Trim()), StringComparer.OrdinalIgnoreCase);
        var name = Property(calendar, "X-WR-CALNAME");
        if (name is not null && name.Contains('@')) owners.Add(name.Trim());
        return owners;
    }

    private static string? Address(Uri? value)
    {
        if (value is null) return null;
        var text = value.OriginalString;
        return text.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase) ? text["mailto:".Length..] : text;
    }

    /// <summary>
    /// The event's UID and the occurrence's start in UTC. A moved occurrence
    /// gets a new key, so it alerts at its new time. A UID long enough to
    /// push the key past the column is hashed.
    /// </summary>
    private static string Key(string? uid, Instant start) =>
        Shorten($"{uid}|{start.ToDateTimeUtc():yyyyMMdd'T'HHmmss'Z'}");

    /// <summary>The key of one occurrence, as the feed's copy of the event will have it.</summary>
    public static string KeyFor(string uid, Instant start) => Key(uid, start);

    /// <summary>The event id the feed's copy of the event will have.</summary>
    public static string EventIdFor(string uid) => EventId(uid);

    /// <summary>The event's UID, hashed like a key when it is too long for the column.</summary>
    private static string EventId(string? uid) => Shorten(uid ?? "");

    private static string Shorten(string key) =>
        key.Length <= MaxKeyLength
            ? key
            : "sha256:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
}
