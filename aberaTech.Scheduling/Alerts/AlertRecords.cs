using NodaTime;

namespace aberaTech.Scheduling.Alerts;

/// <summary>
/// The mute switch. One row, id 1: a second row would make "are alerts
/// muted" a question about which row to believe.
/// </summary>
public class AlertMuteRecord
{
    public const int SingleId = 1;

    public int Id { get; set; } = SingleId;

    /// <summary>Null, or a time already past, is not muted.</summary>
    public Instant? MutedUntil { get; set; }

    public Instant UpdatedAt { get; set; }
}

/// <summary>
/// The owner's saved settings. One row, id 1, like the mute switch. No row
/// means the configuration's values (<see cref="AlertSettings.Defaults"/>).
/// </summary>
public class AlertSettingsRecord
{
    public const int SingleId = 1;

    public int Id { get; set; } = SingleId;

    public int RepeatSeconds { get; set; }

    public int StopAfterMinutes { get; set; }

    /// <summary>Empty is the phone's own Pushover default.</summary>
    public string Sound { get; set; } = string.Empty;

    public int DefaultLeadMinutes { get; set; }

    public int PollMinutes { get; set; }

    public int LookaheadHours { get; set; }

    public bool IncludeAllDay { get; set; }

    /// <summary>Empty is UTC.</summary>
    public string TimeZone { get; set; } = string.Empty;

    public string[] OwnerEmails { get; set; } = [];

    /// <summary>0 or 1. A notification sounds once.</summary>
    public int NotificationPriority { get; set; }

    /// <summary>Empty is the phone's own Pushover default.</summary>
    public string NotificationSound { get; set; } = string.Empty;

    /// <summary>What an unmarked event with no choice sends: "none" or "notification".</summary>
    public string DefaultType { get; set; } = AlertTypes.None;

    /// <summary>How long after an alarm's time Pushover follows, so a paired phone rings first. 0 sends at once.</summary>
    public int BackupDelaySeconds { get; set; }

    /// <summary>The sound the paired phone plays for every alarm it rings. A row saved before the column existed reads "default".</summary>
    public string PhoneSound { get; set; } = AlertSettings.DefaultPhoneSound;

    /// <summary>How long the phone's Snooze delays a calendar alarm. A row saved before the column existed reads 9.</summary>
    public int PhoneSnoozeMinutes { get; set; } = AlertSettings.DefaultPhoneSnoozeMinutes;

    /// <summary>Minutes the morning routine should end before the time to leave. A row saved before the column existed reads 10.</summary>
    public int LeaveBufferMinutes { get; set; } = AlertSettings.DefaultLeaveBufferMinutes;

    /// <summary>Minutes the phone plans to arrive before an event in person. A row saved before the column existed reads 15.</summary>
    public int ArrivalBufferMinutes { get; set; } = AlertSettings.DefaultArrivalBufferMinutes;

    /// <summary>Minutes before the time to leave the phone rings get ready. A row saved before the column existed reads 30.</summary>
    public int GetReadyMinutes { get; set; } = AlertSettings.DefaultGetReadyMinutes;

    /// <summary>"driving", "walking" or "transit". A row saved before the column existed reads "driving".</summary>
    public string TravelMode { get; set; } = AlertSettings.DefaultTravelMode;

    /// <summary>Where the trip to the first event starts when the phone may not read its location.</summary>
    public string? HomeAddress { get; set; }

    public Instant UpdatedAt { get; set; }
}

/// <summary>
/// The owner's choice for one event on /alerts: none, notification or
/// alarm. Keyed by the event's UID, so it holds for every occurrence of a
/// repeating event. No row means the event follows its #critical mark and
/// the default.
/// </summary>
public class AlertEventTypeRecord
{
    /// <summary>The event's UID, or its hash when it is longer than a key: see <see cref="AlertPlanner"/>.</summary>
    public string EventId { get; set; } = string.Empty;

    public string Type { get; set; } = AlertTypes.None;

    public Instant UpdatedAt { get; set; }

    /// <summary>The last calendar read that had the event. A row unseen for 60 days is forgotten.</summary>
    public Instant LastSeenAt { get; set; }
}

/// <summary>
/// How long before the start an event alerts, chosen on /alerts or a phone
/// for an event someone else organized. Google lets only an organizer
/// change an event, and the feed rarely carries an invitee's own reminder,
/// so the lead is kept here. Keyed by the event's UID for every
/// occurrence, or by one occurrence's key.
/// </summary>
/// <summary>One rule for what an event sends, at its place in the owner's order. See <see cref="AlertTypeRule"/>.</summary>
public class AlertTypeRuleRecord
{
    public int Position { get; set; }

    public string Field { get; set; } = AlertTypeRuleFields.Title;

    public string Text { get; set; } = string.Empty;

    public string Type { get; set; } = AlertTypes.None;

    public Instant UpdatedAt { get; set; }
}

public class AlertEventLeadRecord
{
    /// <summary>The event's UID, or one occurrence's key: see <see cref="AlertPlanner"/>.</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>The earliest reminder's lead, which a release before several reminders reads.</summary>
    public int LeadMinutes { get; set; }

    /// <summary>Every reminder's lead, earliest first. Null when one was kept, in LeadMinutes.</summary>
    public int[]? Leads { get; set; }

    public Instant UpdatedAt { get; set; }

    /// <summary>The last calendar read that had the event. A row unseen for 60 days is forgotten.</summary>
    public Instant LastSeenAt { get; set; }
}

/// <summary>One occurrence the owner pressed Skip on.</summary>
public class AlertSkipRecord
{
    /// <summary>The event's UID and the occurrence's start: see <see cref="AlertPlanner"/>.</summary>
    public string OccurrenceKey { get; set; } = string.Empty;

    public Instant StartsAt { get; set; }

    public Instant CreatedAt { get; set; }
}

/// <summary>
/// The claim on one occurrence's alert. The key is the primary key, so a
/// second claim, from a restart or from another replica, is refused by the
/// database rather than by a read that races.
/// </summary>
public class AlertDeliveryRecord
{
    public string OccurrenceKey { get; set; } = string.Empty;

    public Instant StartsAt { get; set; }

    public Instant ClaimedAt { get; set; }

    /// <summary>"claimed" until Pushover answers, then "sent" or "failed: …".</summary>
    public string Outcome { get; set; } = "claimed";

    public Instant? CompletedAt { get; set; }

    /// <summary>
    /// Pushover's receipt for an alarm, which repeats until
    /// acknowledged. An acknowledgment on /alerts or a paired phone cancels
    /// the repeats with it. Null for a notification.
    /// </summary>
    public string? Receipt { get; set; }
}

/// <summary>
/// A phone paired on /alerts. Its token is shown once, when it is made.
/// The server keeps the SHA-256 of the token and never the token.
/// </summary>
public class AlertDeviceRecord
{
    public Guid Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public byte[] TokenHash { get; set; } = [];

    public Instant CreatedAt { get; set; }

    /// <summary>The last request the token made, written at most once a minute.</summary>
    public Instant? LastSeenAt { get; set; }

    /// <summary>The token Apple gave the phone's app for pushes: lowercase hex. Null until the phone registers one.</summary>
    public string? ApnsToken { get; set; }

    /// <summary>"sandbox" or "production": which of Apple's servers the token belongs to.</summary>
    public string? ApnsEnvironment { get; set; }

    /// <summary>The plan version the phone was last pushed, or held when it registered.</summary>
    public long PushedVersion { get; set; }

    /// <summary>When the last push to the phone was claimed. At most one a minute.</summary>
    public Instant? PushedAt { get; set; }

    /// <summary>The IANA zone the phone last reported in X-Time-Zone. Routine alarms ring in it.</summary>
    public string? TimeZone { get; set; }
}

/// <summary>One occurrence the owner acknowledged, on a paired phone or in a browser. The first acknowledgment stands.</summary>
public class AlertAcknowledgementRecord
{
    public string OccurrenceKey { get; set; } = string.Empty;

    public Instant StartsAt { get; set; }

    public Instant AcknowledgedAt { get; set; }

    /// <summary>"phone", "browser" or "pushover" (<see cref="AlertAcknowledgementVia"/>).</summary>
    public string Via { get; set; } = string.Empty;
}

/// <summary>
/// An event created on /alerts, kept until Google's iCal feed carries its
/// UID or it starts. The feed can lag the API by minutes to hours, and the
/// alert must not wait for it.
/// </summary>
public class AlertCreatedEventRecord
{
    /// <summary>Google's iCalUID for the event.</summary>
    public string EventId { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    public string? Location { get; set; }

    public Instant StartsAt { get; set; }

    public Instant EndsAt { get; set; }

    /// <summary>The popup reminder the event was created with.</summary>
    public int LeadMinutes { get; set; }

    /// <summary>Created as an alarm, with #critical in its description.</summary>
    public bool Critical { get; set; }

    public Instant CreatedAt { get; set; }
}

/// <summary>
/// An edit or a deletion made on /alerts, kept until Google's iCal feed
/// shows it or its occurrence has passed. The plan applies it meanwhile,
/// on every replica (<see cref="EventChanges"/>).
/// </summary>
public class AlertEventChangeRecord
{
    public Guid Id { get; set; }

    /// <summary>The event's UID, as the plan carries it.</summary>
    public string EventId { get; set; } = string.Empty;

    /// <summary>Every occurrence of the event. False: the one at OriginalStartsAt.</summary>
    public bool Series { get; set; }

    public Instant OriginalStartsAt { get; set; }

    public bool Deleted { get; set; }

    public string? Title { get; set; }

    public bool LocationSet { get; set; }

    public string? Location { get; set; }

    public Instant? StartsAt { get; set; }

    public Instant? EndsAt { get; set; }

    public int? DurationMinutes { get; set; }

    public int? LeadMinutes { get; set; }

    /// <summary>The series' zone in Google, an IANA name.</summary>
    public string? TimeZone { get; set; }

    public Instant CreatedAt { get; set; }

    /// <summary>The picked occurrence after an edit: its alert time, where that comes from, its mark, whether it repeats, its location.</summary>
    public Instant? AlertAt { get; set; }

    public bool Reminder { get; set; }

    public bool Critical { get; set; }

    public bool Recurring { get; set; }

    public string? PickedLocation { get; set; }

    /// <summary>For the rest of a series: every reminder's lead. Null keeps each one's own.</summary>
    public int[]? Leads { get; set; }

    /// <summary>The picked occurrence's reminders, when it has more than one.</summary>
    public int[]? PickedLeads { get; set; }
}

/// <summary>
/// The plan version phones are pushed. One row, id 1, like the mute switch.
/// Every change a phone must hear about adds one. The alarms' fingerprint
/// is kept with it, so a calendar read that finds the same alarms adds
/// nothing, on whichever replica reads.
/// </summary>
public class AlertPushStateRecord
{
    public const int SingleId = 1;

    public int Id { get; set; } = SingleId;

    public long Version { get; set; }

    /// <summary>The SHA-256 of the alarms at the last change. Null until a replica has read the calendar.</summary>
    public byte[]? AlarmsFingerprint { get; set; }

    public Instant UpdatedAt { get; set; }
}

/// <summary>
/// A routine alarm the paired phone rings as a phone alarm. Its time is
/// wall-clock time, stored as given. Nothing on the server fires it.
/// </summary>
public class AlertRoutineRecord
{
    /// <summary>Made by the server on create.</summary>
    public Guid Id { get; set; }

    /// <summary>1 to 60 characters. "Alarm" when none was given.</summary>
    public string Label { get; set; } = AlertRoutines.DefaultLabel;

    public short Hour { get; set; }

    public short Minute { get; set; }

    /// <summary>ISO weekdays, Monday 1 to Sunday 7, sorted. Empty with Repeat "weekdays" rings once at the next hour:minute.</summary>
    public short[] Days { get; set; } = [];

    public bool Enabled { get; set; } = true;

    public short SnoozeMinutes { get; set; } = AlertRoutines.DefaultSnoozeMinutes;

    /// <summary>"weekdays" or "interval". A row from before the column reads "weekdays".</summary>
    public string Repeat { get; set; } = RoutineRepeats.Weekdays;

    /// <summary>The N of "every N": 1 to 999.</summary>
    public int Every { get; set; } = 1;

    /// <summary>minutes, hours, days, weeks, months or years.</summary>
    public string Unit { get; set; } = RoutineRepeats.Weeks;

    /// <summary>The local date the series counts from. Null for weekdays every week.</summary>
    public LocalDate? StartsOn { get; set; }

    /// <summary>
    /// When it was deleted. A deleted routine rings nowhere and no read sees
    /// it, but its steps, delays, outcomes and check-offs stay, so Undo on
    /// the phone brings it back under its own id within
    /// <see cref="AlertRoutines.RestoreWindow"/>. Retention removes it with
    /// its history. Until 2026-12-19 a delete removed every row, and Undo
    /// made a new routine without that day's delay.
    /// </summary>
    public Instant? DeletedAt { get; set; }

    public Instant CreatedAt { get; set; }

    public Instant UpdatedAt { get; set; }
}

/// <summary>
/// A step of a routine alarm: a sub-alarm OffsetMinutes after the item
/// before it. Its id is unique within its routine. It goes with its routine.
/// </summary>
public class AlertRoutineStepRecord
{
    public Guid RoutineId { get; set; }

    /// <summary>The phone's own id when the phone made it.</summary>
    public Guid Id { get; set; }

    /// <summary>Its place in the routine, from 0.</summary>
    public short Position { get; set; }

    /// <summary>1 to 60 characters. "Step" when none was given.</summary>
    public string Label { get; set; } = AlertRoutines.DefaultStepLabel;

    /// <summary>0 to 1440 minutes after the item before it.</summary>
    public short OffsetMinutes { get; set; }

    /// <summary>When the server first stored it. Kept across edits.</summary>
    public Instant CreatedAt { get; set; }

    /// <summary>1 rings at every ring of the routine. Above 1, every that many days from StartsOn.</summary>
    public short EveryDays { get; set; } = 1;

    /// <summary>The first day it rings when EveryDays is above 1.</summary>
    public LocalDate? StartsOn { get; set; }
}

/// <summary>
/// An exception of a routine alarm: from one date to another, both included,
/// it rings at Hour:Minute, or not at all when Hour is null. It goes with its
/// routine.
/// </summary>
public class AlertRoutineExceptionRecord
{
    public Guid RoutineId { get; set; }

    /// <summary>The phone's own id when the phone made it.</summary>
    public Guid Id { get; set; }

    public LocalDate FromDate { get; set; }

    public LocalDate ToDate { get; set; }

    /// <summary>0 to 23. Null is off: nothing rings on those dates.</summary>
    public short? Hour { get; set; }

    /// <summary>0 to 59. Null when off.</summary>
    public short? Minute { get; set; }

    /// <summary>ISO weekdays it covers, sorted. Null covers the schedule's own dates.</summary>
    public short[]? Days { get; set; }

    /// <summary>The step it changes. Null changes the whole alarm. No foreign key: a save that drops the step drops the change.</summary>
    public Guid? StepId { get; set; }

    /// <summary>The step's offset while the change holds, 0 to 1440. Null with a step is off.</summary>
    public short? OffsetMinutes { get; set; }

    /// <summary>On the last date, only rings planned before this time change. Null covers the whole date.</summary>
    public LocalTime? UntilTime { get; set; }

    /// <summary>"For the next N": N, 1 to 366. Null when the dates were entered as dates.</summary>
    public short? SpanCount { get; set; }

    /// <summary>rings, days or weeks. Null with SpanCount.</summary>
    public string? SpanUnit { get; set; }
}

/// <summary>
/// A step checked off for one cycle, done or skipped, with its note and
/// photo. No foreign key: it outlives its routine and its step until it is
/// 14 days old.
/// </summary>
public class AlertRoutineCompletionRecord
{
    public Guid Id { get; set; }

    public Guid RoutineId { get; set; }

    public Guid StepId { get; set; }

    /// <summary>The cycle's stamp, the routine's scheduled local time: 2026-11-19T06:00.</summary>
    public string Cycle { get; set; } = string.Empty;

    public string RoutineLabel { get; set; } = string.Empty;

    public string StepLabel { get; set; } = string.Empty;

    /// <summary>The routine's ring for that cycle. Retention and the windows read it.</summary>
    public Instant CycleAt { get; set; }

    /// <summary>The step's ring for that cycle.</summary>
    public Instant StepAt { get; set; }

    public Instant CompletedAt { get; set; }

    /// <summary>At most 2,000 characters.</summary>
    public string? Note { get; set; }

    /// <summary>A JPEG of at most 2,000,000 bytes. Never on a skipped step.</summary>
    public byte[]? Photo { get; set; }

    /// <summary>"done" or "skipped". Rows saved before the StepCompletionStatus migration are done.</summary>
    public string Status { get; set; } = RoutineOutcomes.DoneStatus;
}

/// <summary>
/// One ring of a routine marked Done or Skipped. No foreign key: it outlives
/// its routine until it is 14 days old.
/// </summary>
public class AlertRoutineOutcomeRecord
{
    public Guid RoutineId { get; set; }

    /// <summary>The cycle's stamp, the routine's scheduled local time: 2026-11-21T07:00.</summary>
    public string Cycle { get; set; } = string.Empty;

    /// <summary>"done" or "skipped".</summary>
    public string Status { get; set; } = RoutineOutcomes.DoneStatus;

    public string RoutineLabel { get; set; } = string.Empty;

    /// <summary>The routine's ring for that cycle. Retention and the windows read it.</summary>
    public Instant CycleAt { get; set; }

    /// <summary>When it was marked.</summary>
    public Instant At { get; set; }

    /// <summary>At most 2,000 characters.</summary>
    public string? Note { get; set; }
}

/// <summary>
/// One ring of a routine moved later, with its steps. No foreign key: it
/// outlives its routine until it is 14 days old, as an outcome does.
/// </summary>
public class AlertRoutineDelayRecord
{
    public Guid RoutineId { get; set; }

    /// <summary>The cycle's stamp, the routine's scheduled local time: 2026-11-23T07:00.</summary>
    public string Cycle { get; set; } = string.Empty;

    /// <summary>1 to 10080 (7 days), after the planned ring.</summary>
    public int Minutes { get; set; }

    /// <summary>The routine's planned ring for that cycle. Retention and the windows read it.</summary>
    public Instant CycleAt { get; set; }

    /// <summary>When it was saved.</summary>
    public Instant At { get; set; }
}

/// <summary>
/// A ring of a routine alarm that was ringing when the routine was edited.
/// An edit changes later rings only, so this one keeps ringing as it was
/// until it is acknowledged or stops (<see cref="RoutineRings"/>).
/// </summary>
public class AlertHeldRingRecord
{
    public string OccurrenceKey { get; set; } = string.Empty;

    public Guid RoutineId { get; set; }

    public string Label { get; set; } = string.Empty;

    public Instant AlertAt { get; set; }

    public Instant StartsAt { get; set; }
}

/// <summary>
/// A countdown the page and the paired phone show. The target is an
/// instant. The zone is the one the owner set it in, for writing its date.
/// </summary>
public class AlertCountdownRecord
{
    /// <summary>Made by the server on create.</summary>
    public Guid Id { get; set; }

    /// <summary>1 to 60 characters. "Countdown" when none was given.</summary>
    public string Label { get; set; } = AlertCountdowns.DefaultLabel;

    public Instant TargetAt { get; set; }

    /// <summary>An IANA zone id the tz database knows.</summary>
    public string TimeZone { get; set; } = "UTC";

    /// <summary>Its calendar event rings as an alarm at the target.</summary>
    public bool Alarm { get; set; }

    /// <summary>The iCalUID of its event on Google Calendar. Null until one is made.</summary>
    public string? CalendarEventId { get; set; }

    /// <summary>The unit: none, hourly, daily, weekly, monthly or yearly.</summary>
    public string Repeat { get; set; } = CountdownRepeats.None;

    /// <summary>How many units between two dates.</summary>
    public int RepeatEvery { get; set; } = 1;

    /// <summary>
    /// When it was deleted. No read sees a deleted countdown, and Undo on the
    /// phone brings it back under its own id within
    /// <see cref="AlertRoutines.RestoreWindow"/>. Retention removes it after.
    /// Until 2026-12-21 a delete removed the row (abera-alarms #131).
    /// </summary>
    public Instant? DeletedAt { get; set; }

    public Instant CreatedAt { get; set; }

    public Instant UpdatedAt { get; set; }
}

/// <summary>
/// One cloud routine run the site's clock started, or tried to. The key
/// names the routine and its local date and time, and its row is the claim:
/// a second claim, from a restart, another replica, or a phone that moved
/// west into the same local minute, is refused by the database.
/// </summary>
public class CloudRoutineFireRecord
{
    public string Key { get; set; } = string.Empty;

    /// <summary>The zone the run was started in.</summary>
    public string Zone { get; set; } = string.Empty;

    public Instant ClaimedAt { get; set; }

    /// <summary>"claimed" until the API trigger answers, then "fired" or "failed: …".</summary>
    public string Outcome { get; set; } = "claimed";

    public Instant? CompletedAt { get; set; }
}

/// <summary>
/// One notification of an event occurrence moved later by Delay. It rings at
/// DelayedTo. Forgotten with its occurrence, by StartsAt.
/// </summary>
public class AlertNotificationDelayRecord
{
    /// <summary>The occurrence's key, "#", and the lead: see <see cref="AlertNotifications"/>.</summary>
    public string NotificationKey { get; set; } = string.Empty;

    public Instant StartsAt { get; set; }

    public Instant DelayedTo { get; set; }

    public Instant UpdatedAt { get; set; }
}

/// <summary>
/// The owner's choices for one event that the phone and abera.tech hold, for
/// every occurrence: its time to leave, its mode, and whether its reminders
/// are its own. Kept and forgotten as the type chosen for an event is.
/// </summary>
public class AlertEventChoiceRecord
{
    /// <summary>The event's UID, or its hash when it is longer than a key: see <see cref="AlertPlanner"/>.</summary>
    public string EventId { get; set; } = string.Empty;

    /// <summary>Ring the time to leave. Null follows the mode.</summary>
    public bool? LeaveBy { get; set; }

    /// <summary>"inPerson" or "virtual". Null detects it.</summary>
    public string? Mode { get; set; }

    /// <summary>The owner set the event's reminders, so the defaults for its mode no longer apply.</summary>
    public bool RemindersSet { get; set; }

    public Instant UpdatedAt { get; set; }

    /// <summary>The last calendar read that had the event. A row unseen for 60 days is forgotten.</summary>
    public Instant LastSeenAt { get; set; }
}
