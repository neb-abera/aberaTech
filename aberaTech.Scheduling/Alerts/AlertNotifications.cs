using NodaTime;

namespace aberaTech.Scheduling.Alerts;

/// <summary>
/// One reminder on an event: <paramref name="LeadMinutes"/> before its start,
/// as the event states it, and <paramref name="Before"/>, the time from the
/// reminder to the start. A reminder "1 day before" is 1440 minutes and, across
/// a clock change, 23 or 25 hours.
/// </summary>
public sealed record AlertReminder(int LeadMinutes, Duration Before);

/// <summary>
/// The owner's choices for one event that only the phone and abera.tech
/// hold, kept under the event id like its type. LeaveBy and Mode null follow
/// the default. RemindersSet is true once the owner set the event's reminders.
/// </summary>
public sealed record AlertEventChoice(bool? LeaveBy, string? Mode, bool RemindersSet);

/// <summary>A change to an event's choices. A null field, or ModeGiven false, keeps what is stored. RemindersSet true is kept for good.</summary>
public sealed record AlertEventChoiceChange(bool? LeaveBy = null, bool ModeGiven = false, string? Mode = null, bool RemindersSet = false);

/// <summary>
/// Whether an event needs Neb there or a screen, which sets its default
/// reminders. Neb set the rules on 2026-12-17. The words and the rule are
/// the phone's (AlarmCore EventMode).
/// </summary>
public static class EventModes
{
    public const string InPerson = "inPerson";

    public const string Virtual = "virtual";

    /// <summary>What PUT events takes to drop the choice.</summary>
    public const string Auto = "auto";

    public const int MaxLength = 16;

    /// <summary>Words that mark a video meeting, matched without case.</summary>
    public static readonly IReadOnlyList<string> LinkWords =
    [
        "teams.microsoft.com", "microsoft teams", "zoom.us", "zoom meeting", "meet.google.com", "google meet", "webex.com", "webex",
    ];

    /// <summary>True when the text names or links a Teams, Zoom, Google Meet or Webex meeting.</summary>
    public static bool IsMeetingLink(string? text) =>
        !string.IsNullOrEmpty(text) && LinkWords.Any(word => text.Contains(word, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The mode by the event itself: virtual when its location or
    /// description holds a meeting link, or it names no place. In person otherwise.
    /// </summary>
    public static string Detected(PlannedAlert alert) =>
        alert.MeetingLink || IsMeetingLink(alert.Location) || string.IsNullOrWhiteSpace(alert.Location) ? Virtual : InPerson;

    /// <summary>The owner's choice, else the detected mode.</summary>
    public static string Effective(PlannedAlert alert) => alert.Mode ?? Detected(alert);

    /// <summary>The phone rings the time to leave: the owner's choice, else for an event in person.</summary>
    public static bool RingsLeaveBy(PlannedAlert alert) => alert.LeaveBy ?? Effective(alert) == InPerson;
}

/// <summary>One notification of one occurrence: its key, its lead, and when it is planned.</summary>
/// <param name="Key">The occurrence's key, "#", and the lead in minutes.</param>
public sealed record AlertNotification(string Key, string EventKey, int LeadMinutes, Instant AlertAt);

/// <summary>
/// Several reminders on one event occurrence. Each popup or sound reminder
/// (VALARM) is a notification with its own key, and each is sent, done,
/// skipped and delayed on its own. An event with none has one at the default
/// lead. The occurrence's AlertAt stays the earliest. Neb asked for this on
/// 2026-12-17: a 60 minute and a 15 minute reminder on one event. The rules
/// are the phone's (AlarmCore EventNotifications.swift).
/// </summary>
public static class AlertNotifications
{
    /// <summary>A notification a set time before the start, as the status names its kind.</summary>
    public const string Before = "before";

    /// <summary>The phone's own notification of when to leave. abera.tech lists none of these.</summary>
    public const string LeaveBy = "leaveBy";

    /// <summary>At most this many reminders on one event: Google Calendar's limit.</summary>
    public const int MaxLeads = 5;

    /// <summary>The longest lead Google Calendar takes: four weeks.</summary>
    public const int MaxLeadMinutes = 40320;

    /// <summary>The phone's get-ready alarm for an event in person.</summary>
    public const string GetReady = "getReady";

    /// <summary>The suffix of the get-ready alarm's key.</summary>
    public const string ReadySuffix = "ready";

    /// <summary>The suffix of the time-to-leave key.</summary>
    public const string LeaveSuffix = "leave";

    /// <summary>The reminders a virtual event gets until the owner sets its own. Neb's rule, 2026-12-17.</summary>
    public static readonly IReadOnlyList<int> VirtualLeads = [10, 2];

    /// <summary>Between the occurrence's key and the lead.</summary>
    public const char Separator = '#';

    /// <summary>The longest notification key: an occurrence key and "#-40320".</summary>
    public const int MaxKeyLength = AlertPlanner.MaxKeyLength + 7;

    /// <summary>"uid|20261217T150000Z#15".</summary>
    public static string Key(string eventKey, int leadMinutes) =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{eventKey}{Separator}{leadMinutes}");

    /// <summary>
    /// The occurrence's notifications, soonest first. A routine ring has
    /// none. With no reminders of its own the occurrence has one, at its
    /// alert time, with the lead that time is from its start.
    /// </summary>
    /// <remarks>
    /// Until the owner sets the event's reminders, a virtual event has two,
    /// 10 and 2 minutes before, in place of its own. An event in person keeps
    /// its own, and the phone rings get ready and the time to leave on top of
    /// them. Until 2026-12-17 an event in person had none from the server,
    /// and with no phone build that rings get ready, it rang nothing.
    /// </remarks>
    public static IReadOnlyList<AlertNotification> Of(PlannedAlert alert)
    {
        if (alert.Routine) return [];
        if (!alert.RemindersSet && EventModes.Effective(alert) == EventModes.Virtual)
        {
            return [.. VirtualLeads.Select(lead => new AlertNotification(
                Key(alert.Key, lead), alert.Key, lead, alert.StartsAt - Duration.FromMinutes(lead)))];
        }

        if (alert.Reminders.Count == 0)
        {
            var lead = (int)Math.Round((alert.StartsAt - alert.AlertAt).TotalMinutes);
            return [new AlertNotification(Key(alert.Key, lead), alert.Key, lead, alert.AlertAt)];
        }

        return
        [
            .. alert.Reminders
                .GroupBy(reminder => reminder.LeadMinutes)
                .Select(group => group.MaxBy(reminder => reminder.Before)!)
                .Select(reminder => new AlertNotification(
                    Key(alert.Key, reminder.LeadMinutes), alert.Key, reminder.LeadMinutes, alert.StartsAt - reminder.Before))
                .OrderBy(notification => notification.AlertAt)
                .ThenByDescending(notification => notification.LeadMinutes)
        ];
    }

    /// <summary>The occurrence with these reminders, each that many minutes before its start, and its alert time the earliest.</summary>
    public static PlannedAlert WithLeads(PlannedAlert alert, IReadOnlyList<int> leads)
    {
        if (leads.Count == 0) return alert;
        var reminders = leads.Distinct().Select(lead => new AlertReminder(lead, Duration.FromMinutes(lead))).ToList();
        return alert with
        {
            Reminders = reminders,
            AlertAt = alert.StartsAt - reminders.Max(reminder => reminder.Before),
            Source = AlertSource.Reminder,
        };
    }

    /// <summary>
    /// The plan with each event's choices: its mode, its time to leave, and
    /// whether its reminders are its own. An event with a lead kept here has
    /// its own. A virtual event on the defaults alerts at its earliest
    /// default, 10 minutes before.
    /// </summary>
    public static IReadOnlyList<PlannedAlert> WithChoices(
        IEnumerable<PlannedAlert> plan,
        IReadOnlyDictionary<string, AlertEventChoice> choices,
        IReadOnlyDictionary<string, IReadOnlyList<int>>? leads = null) =>
    [
        .. plan.Select(alert =>
        {
            if (alert.Routine) return alert;
            var choice = choices.GetValueOrDefault(alert.EventId);
            var chosen = alert with
            {
                Mode = choice?.Mode,
                LeaveBy = choice?.LeaveBy,
                RemindersSet = choice?.RemindersSet == true
                               || (leads is not null && (leads.ContainsKey(alert.Key) || leads.ContainsKey(alert.EventId))),
            };
            return !chosen.RemindersSet && EventModes.Effective(chosen) == EventModes.Virtual
                ? chosen with { AlertAt = chosen.StartsAt - Duration.FromMinutes(VirtualLeads.Max()) }
                : chosen;
        })
    ];

    /// <summary>The occurrence a get-ready or time-to-leave key names, and which one, or null.</summary>
    public static (PlannedAlert Alert, string Kind)? FindPhone(IEnumerable<PlannedAlert> plan, string key)
    {
        var at = key.LastIndexOf(Separator);
        if (at <= 0) return null;
        var kind = key[(at + 1)..] switch
        {
            ReadySuffix => GetReady,
            LeaveSuffix => LeaveBy,
            _ => null,
        };
        if (kind is null) return null;
        var eventKey = key[..at];
        return plan.FirstOrDefault(alert => !alert.Routine && alert.Key == eventKey) is { } found ? (found, kind) : null;
    }

    /// <summary>
    /// The occurrence's get-ready and time-to-leave keys: when the phone
    /// rings them (get ready only in person), and any the phone marked Done,
    /// skipped or delayed, which <paramref name="stored"/> says.
    /// </summary>
    public static IReadOnlyList<(string Key, string Kind)> PhoneKeys(PlannedAlert alert, Func<string, bool> stored)
    {
        if (alert.Routine) return [];
        var ready = (string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{alert.Key}{Separator}{ReadySuffix}"), GetReady);
        var leave = (string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{alert.Key}{Separator}{LeaveSuffix}"), LeaveBy);
        var rung = PhoneKeys(alert);
        return [.. new[] { ready, leave }.Where(phone => rung.Contains(phone) || stored(phone.Item1))];
    }

    /// <summary>The occurrence's get-ready and time-to-leave keys, when the phone rings them: get ready only in person.</summary>
    public static IReadOnlyList<(string Key, string Kind)> PhoneKeys(PlannedAlert alert)
    {
        if (alert.Routine || !EventModes.RingsLeaveBy(alert)) return [];
        var leave = (string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{alert.Key}{Separator}{LeaveSuffix}"), LeaveBy);
        return EventModes.Effective(alert) == EventModes.InPerson
            ? [(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{alert.Key}{Separator}{ReadySuffix}"), GetReady), leave]
            : [leave];
    }

    /// <summary>The leads of the occurrence's notifications, earliest first.</summary>
    public static IReadOnlyList<int> Leads(PlannedAlert alert) => [.. Of(alert).Select(notification => notification.LeadMinutes)];

    /// <summary>
    /// The occurrence key of a notification key: what comes before the
    /// last "#" when a whole number follows it. Null for any other key.
    /// </summary>
    public static string? OccurrenceOf(string key)
    {
        var at = key.LastIndexOf(Separator);
        return at > 0 && int.TryParse(key.AsSpan(at + 1), System.Globalization.NumberStyles.AllowLeadingSign,
            System.Globalization.CultureInfo.InvariantCulture, out _)
            ? key[..at]
            : null;
    }

    /// <summary>
    /// How the occurrence reads as a whole: Done when it was marked Done
    /// itself or every notification of it was, so a page or phone that reads
    /// one alert per occurrence sees a Done from Pushover. The time and the
    /// way are the occurrence's own Done, or the last notification's.
    /// </summary>
    public static AlertAcknowledgement? Acknowledged(
        PlannedAlert alert, IReadOnlyDictionary<string, AlertAcknowledgement> acknowledged)
    {
        if (acknowledged.TryGetValue(alert.Key, out var own)) return own;
        var each = Of(alert).Select(notification => acknowledged.GetValueOrDefault(notification.Key)).ToList();
        return each.Count > 0 && each.All(one => one is not null) ? each.MaxBy(one => one!.At) : null;
    }

    /// <summary>Skipped when it was skipped itself or every notification of it was.</summary>
    public static bool Skipped(PlannedAlert alert, IReadOnlySet<string> skipped)
    {
        if (skipped.Contains(alert.Key)) return true;
        var each = Of(alert);
        return each.Count > 0 && each.All(notification => skipped.Contains(notification.Key));
    }

    /// <summary>The occurrence and the notification a key names, or null when no listed occurrence has it.</summary>
    public static (PlannedAlert Alert, AlertNotification Notification)? Find(IEnumerable<PlannedAlert> plan, string key)
    {
        var at = key.LastIndexOf(Separator);
        if (at <= 0) return null;
        var eventKey = key[..at];
        foreach (var alert in plan)
        {
            if (alert.Key != eventKey) continue;
            if (Of(alert).FirstOrDefault(notification => notification.Key == key) is { } found) return (alert, found);
        }

        return null;
    }

    /// <summary>
    /// What the send path sends: one alert per notification of each event
    /// occurrence, under the notification's key, at its delayed time when
    /// a Delay moved it. A routine ring goes as it is.
    /// </summary>
    public static IReadOnlyList<PlannedAlert> Expand(IEnumerable<PlannedAlert> plan, IReadOnlyDictionary<string, Instant> delays) =>
    [
        .. plan.SelectMany(alert => alert.Routine
            ? [alert]
            : Of(alert).Select(notification => alert with
            {
                Key = notification.Key,
                AlertAt = delays.TryGetValue(notification.Key, out var delayed) ? delayed : notification.AlertAt,
                NotificationOf = alert.Key,
            }))
    ];

    /// <summary>
    /// When a Delay of <paramref name="minutes"/> moves a notification to:
    /// that many minutes after now or after the time it rings now, whichever
    /// is later.
    /// </summary>
    public static Instant DelayedTo(AlertNotification notification, Instant? delayedTo, Instant now, int minutes)
    {
        var from = delayedTo ?? notification.AlertAt;
        return (from > now ? from : now) + Duration.FromMinutes(minutes);
    }

    /// <summary>The fields of a list of leads that are wrong, by Google Calendar's rules.</summary>
    public static string? LeadsProblem(IReadOnlyList<int> leads)
    {
        if (leads.Count > MaxLeads) return $"At most {MaxLeads} reminders.";
        if (leads.Any(lead => lead is < 0 or > MaxLeadMinutes)) return $"Each 0 to {MaxLeadMinutes} minutes before the start.";
        if (leads.Distinct().Count() != leads.Count) return "Each lead once.";
        return null;
    }
}
