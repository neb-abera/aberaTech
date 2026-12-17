using System.Net.Mail;
using NodaTime;

namespace aberaTech.Scheduling.Alerts;

/// <summary>
/// The settings the alerts run on: the configuration's values, replaced by
/// the owner's saved row once there is one. The worker reads them at the
/// start of every pass and the send path at every send, so a save takes
/// effect without a deploy, on every replica.
/// </summary>
/// <remarks>
/// RepeatSeconds, StopAfterMinutes and Sound are the alarm's: an event
/// marked #critical, or set to Alarm on the page. An alarm always goes at
/// Pushover's priority 2, so it repeats until acknowledged. The three
/// Notification fields are for an event set to Notification, and
/// DefaultType says what an event with neither sends.
///
/// PhoneSound and PhoneSnoozeMinutes are the paired phone's. The sounds
/// are audio files in the app, and the server only names them. A snooze is
/// the phone's: nothing on the server changes for it.
///
/// The three secrets are not here. They stay container secrets: typed into
/// a web form they would pass through the browser and the database.
/// </remarks>
public sealed record AlertSettings(
    int RepeatSeconds,
    int StopAfterMinutes,
    string Sound,
    int DefaultLeadMinutes,
    int PollMinutes,
    int LookaheadHours,
    bool IncludeAllDay,
    string TimeZone,
    IReadOnlyList<string> OwnerEmails,
    int NotificationPriority = 0,
    string NotificationSound = "",
    string DefaultType = AlertTypes.None,
    int BackupDelaySeconds = 0,
    string PhoneSound = AlertSettings.DefaultPhoneSound,
    int PhoneSnoozeMinutes = AlertSettings.DefaultPhoneSnoozeMinutes)
{
    /// <summary>
    /// How long before the time to leave the morning routine should end. The
    /// phone's day view flags a routine that ends later. Neb chose to keep
    /// this, the travel mode and the home address on abera.tech on 2026-12-15.
    /// </summary>
    public int LeaveBufferMinutes { get; init; } = DefaultLeaveBufferMinutes;

    /// <summary>"driving", "walking" or "transit": how the phone works out the trip to the first event.</summary>
    public string TravelMode { get; init; } = DefaultTravelMode;

    /// <summary>Where the trip starts when the phone may not read its location. Null when none is set.</summary>
    public string? HomeAddress { get; init; }

    /// <summary>
    /// How early the phone plans to arrive at an event in person: the time to
    /// leave is the start, less this, less the trip. Neb set 15 on 2026-12-17.
    /// </summary>
    public int ArrivalBufferMinutes { get; init; } = DefaultArrivalBufferMinutes;

    /// <summary>How long before the time to leave the phone rings its get-ready alarm. Neb set 30 on 2026-12-17.</summary>
    public int GetReadyMinutes { get; init; } = DefaultGetReadyMinutes;

    public const int DefaultLeaveBufferMinutes = 10;
    public const int MaxLeaveBufferMinutes = 240;
    public const int DefaultArrivalBufferMinutes = 15;
    public const int MaxArrivalBufferMinutes = 120;
    public const int DefaultGetReadyMinutes = 30;
    public const int MaxGetReadyMinutes = 240;
    public const string DefaultTravelMode = "driving";
    public static readonly IReadOnlyList<string> TravelModes = ["driving", "walking", "transit"];
    public const int MaxTravelModeLength = 16;
    public const int MaxHomeAddressLength = 200;

    /// <summary>
    /// The travel settings, checked. A null field is left out of the body and
    /// keeps the saved value. A blank home address clears it.
    /// </summary>
    public static Dictionary<string, string[]> ValidateTravel(
        int? leaveBufferMinutes, string? travelMode, string? homeAddress, int? arrivalBufferMinutes = null, int? getReadyMinutes = null)
    {
        var errors = new Dictionary<string, string[]>();
        if (arrivalBufferMinutes is < 0 or > MaxArrivalBufferMinutes)
        {
            errors["arrivalBufferMinutes"] = [$"0 to {MaxArrivalBufferMinutes} minutes."];
        }

        if (getReadyMinutes is < 0 or > MaxGetReadyMinutes) errors["getReadyMinutes"] = [$"0 to {MaxGetReadyMinutes} minutes."];
        if (leaveBufferMinutes is < 0 or > MaxLeaveBufferMinutes)
        {
            errors["leaveBufferMinutes"] = [$"0 to {MaxLeaveBufferMinutes} minutes."];
        }

        if (travelMode is not null && !TravelModes.Contains(travelMode)) errors["travelMode"] = ["driving, walking or transit."];
        if (homeAddress is not null && (homeAddress.Trim().Length > MaxHomeAddressLength || homeAddress.Any(char.IsControl)))
        {
            errors["homeAddress"] = [$"At most {MaxHomeAddressLength} characters, no control characters."];
        }

        return errors;
    }

    public const int MinNotificationPriority = 0;
    public const int MinRepeatSeconds = PushoverClient.MinRetrySeconds;
    public const int MaxRepeatSeconds = PushoverClient.MaxExpireSeconds;
    public const int MinStopAfterMinutes = 1;
    public const int MaxStopAfterMinutes = PushoverClient.MaxExpireSeconds / 60;
    public const int MinDefaultLeadMinutes = 0;
    public const int MaxDefaultLeadMinutes = 24 * 60;
    public const int MinPollMinutes = 1;
    public const int MaxPollMinutes = 60;
    public const int MinLookaheadHours = 1;
    public const int MaxLookaheadHours = 24 * 14;
    public const int MaxOwnerEmails = 10;
    public const int MaxEmailLength = 254;
    public const int MaxTimeZoneLength = 64;
    public const int MaxNotificationPriority = 1;
    public const int MinBackupDelaySeconds = 0;
    public const int MaxBackupDelaySeconds = 900;
    public const string DefaultPhoneSound = "default";
    public const int DefaultPhoneSnoozeMinutes = 9;
    public const int MinPhoneSnoozeMinutes = 1;
    public const int MaxPhoneSnoozeMinutes = 30;
    public const int MaxPhoneSoundLength = 16;

    /// <summary>The sounds the phone app carries, by the value it reads and the name the page shows.</summary>
    public static readonly IReadOnlyList<PhoneSoundChoice> PhoneSounds =
    [
        new(DefaultPhoneSound, "iPhone default"),
        new("pulse", "Pulse"),
        new("chime", "Chime"),
        new("rise", "Rise"),
        new("siren", "Siren"),
        new("beacon", "Beacon")
    ];

    /// <summary>A backup that would land after this point before the start goes at this point instead.</summary>
    public static readonly Duration LatestBackupBeforeStart = Duration.FromMinutes(1);

    /// <summary>The configuration's values, pulled inside the bounds. What runs until the owner saves.</summary>
    public static AlertSettings Defaults(AlertsOptions options) => new(
        Math.Clamp(options.RepeatSeconds, MinRepeatSeconds, MaxRepeatSeconds),
        Math.Clamp(options.StopAfterMinutes, MinStopAfterMinutes, MaxStopAfterMinutes),
        PushoverClient.Sounds.Contains(options.Sound ?? "") ? options.Sound! : "",
        Math.Clamp(options.DefaultLeadMinutes, MinDefaultLeadMinutes, MaxDefaultLeadMinutes),
        Math.Clamp(options.PollMinutes, MinPollMinutes, MaxPollMinutes),
        Math.Clamp(options.LookaheadHours, MinLookaheadHours, MaxLookaheadHours),
        options.IncludeAllDay,
        options.TimeZone?.Trim() ?? "",
        [.. options.OwnerEmails.Select(email => email.Trim()).Where(email => email.Length > 0)],
        Math.Clamp(options.NotificationPriority, MinNotificationPriority, MaxNotificationPriority),
        PushoverClient.Sounds.Contains(options.NotificationSound ?? "") ? options.NotificationSound! : "",
        AlertTypes.Defaults.Contains(options.DefaultType ?? "") ? options.DefaultType! : AlertTypes.None,
        Math.Clamp(options.BackupDelaySeconds, MinBackupDelaySeconds, MaxBackupDelaySeconds));

    /// <summary>The saved row, or the configuration's values when nothing is saved.</summary>
    /// <summary>The saved settings, or the defaults, with the owner's rules in their order.</summary>
    public static async Task<AlertSettings> CurrentAsync(
        IAlertStore store, AlertsOptions options, CancellationToken cancellationToken) =>
        (await store.SettingsAsync(cancellationToken) ?? Defaults(options)) with
        {
            Rules = await store.TypeRulesAsync(cancellationToken),
        };

    /// <summary>
    /// What an event sends when no choice and no #critical mark decide it,
    /// first match wins. Kept in their own table and read with the settings.
    /// </summary>
    public IReadOnlyList<AlertTypeRule> Rules { get; init; } = [];

    public Duration Poll => Duration.FromMinutes(PollMinutes);

    public Duration DefaultLead => Duration.FromMinutes(DefaultLeadMinutes);

    public Duration Lookahead => Duration.FromHours(LookaheadHours);

    /// <summary>
    /// When an unacknowledged alarm stops: the owner's limit or Pushover's
    /// 50 sounds, whichever comes first.
    /// </summary>
    public int EffectiveStopSeconds => Math.Min(StopAfterMinutes * 60, PushoverClient.MaxEmergencySounds * RepeatSeconds);

    /// <summary>
    /// What an alarm asks Pushover for: always priority 2, which repeats every
    /// retry until acknowledged, and gives up at the expiry.
    /// </summary>
    public PushoverDelivery AlarmDelivery => new(
        PushoverClient.EmergencyPriority,
        RepeatSeconds,
        StopAfterMinutes * 60,
        Sound.Length == 0 ? null : Sound);

    /// <summary>What a notification asks Pushover for: one sound, never a retry or an expiry.</summary>
    public PushoverDelivery NotificationDelivery => new(
        NotificationPriority,
        null,
        null,
        NotificationSound.Length == 0 ? null : NotificationSound);

    /// <summary>How an alert of this type is sent. Null for <see cref="AlertTypes.None"/>: nothing goes.</summary>
    public PushoverDelivery? DeliveryFor(string type) => type switch
    {
        AlertTypes.Alarm => AlarmDelivery,
        AlertTypes.Notification => NotificationDelivery,
        _ => null
    };

    /// <summary>
    /// When the Pushover message for an alert goes. An alarm waits
    /// <see cref="BackupDelaySeconds"/> after its time, so a paired phone
    /// rings first and Pushover follows only if nobody acknowledged it. The
    /// wait never runs past one minute before the alert stops being due
    /// (<see cref="PlannedAlert.Until"/>): the plan drops it then, and a
    /// backup after that would never go. A
    /// notification, or a delay of 0, goes at the alert's own time.
    /// </summary>
    /// <remarks>
    /// A phone Snooze never delays or stops this backup. Only Stop, a full
    /// acknowledgment, does. A snooze is a short delay, and the deadline
    /// does not move because of it. Neb decided this on 2026-10-10.
    /// </remarks>
    public Instant PushoverAt(PlannedAlert alert, string type)
    {
        if (type != AlertTypes.Alarm || BackupDelaySeconds <= 0) return alert.AlertAt;

        var backup = alert.AlertAt + Duration.FromSeconds(BackupDelaySeconds);
        var latest = alert.Until - LatestBackupBeforeStart;
        if (backup <= latest) return backup;
        return latest > alert.AlertAt ? latest : alert.AlertAt;
    }

    /// <summary>The zone when the feed and the phone name none. Neb lives in Washington, DC.</summary>
    public const string HomeZone = "America/New_York";

    /// <summary>The zone when the feed names none. Blank is <see cref="HomeZone"/>. A saved name was checked on save.</summary>
    public DateTimeZone FallbackZone() =>
        TimeZone.Length == 0
            ? DateTimeZoneProviders.Tzdb[HomeZone]
            : DateTimeZoneProviders.Tzdb.GetZoneOrNull(TimeZone)
              ?? throw new InvalidOperationException($"Alerts:TimeZone '{TimeZone}' is not a time zone database name.");

    /// <summary>What the calendar read depends on. A change means the plan in memory is stale.</summary>
    public string PlanKey =>
        string.Join('|', DefaultLeadMinutes, LookaheadHours, IncludeAllDay, TimeZone, string.Join(',', OwnerEmails));

    /// <summary>
    /// The owner's form, checked field by field. Empty when every field is
    /// inside its bounds. Keys are the JSON field names. A sound must be one
    /// of <paramref name="sounds"/>, the account's list from Pushover.
    /// </summary>
    public static Dictionary<string, string[]> Validate(
        int? repeatSeconds,
        int? stopAfterMinutes,
        string? sound,
        int? defaultLeadMinutes,
        int? pollMinutes,
        int? lookaheadHours,
        bool? includeAllDay,
        string? timeZone,
        IReadOnlyList<string?>? ownerEmails,
        int? notificationPriority,
        string? notificationSound,
        string? defaultType,
        int? backupDelaySeconds,
        IReadOnlySet<string> sounds)
    {
        var errors = new Dictionary<string, string[]>();

        void Range(string field, int? value, int min, int max, string unit)
        {
            if (value is null) errors[field] = ["Required."];
            else if (value < min || value > max) errors[field] = [$"Between {min} and {max} {unit}."];
        }

        Range("repeatSeconds", repeatSeconds, MinRepeatSeconds, MaxRepeatSeconds, "seconds");
        if (repeatSeconds is < MinRepeatSeconds or > MaxRepeatSeconds)
        {
            // The bounds are Pushover's. A paired phone and the browser ring without a gap.
            errors["repeatSeconds"] =
                [$"Pushover does not repeat faster than every {MinRepeatSeconds} s or slower than every {MaxRepeatSeconds} s."];
        }
        Range("stopAfterMinutes", stopAfterMinutes, MinStopAfterMinutes, MaxStopAfterMinutes, "minutes");
        Range("defaultLeadMinutes", defaultLeadMinutes, MinDefaultLeadMinutes, MaxDefaultLeadMinutes, "minutes");
        Range("pollMinutes", pollMinutes, MinPollMinutes, MaxPollMinutes, "minutes");
        Range("lookaheadHours", lookaheadHours, MinLookaheadHours, MaxLookaheadHours, "hours");
        Range("backupDelaySeconds", backupDelaySeconds, MinBackupDelaySeconds, MaxBackupDelaySeconds, "seconds");

        if (sound is null) errors["sound"] = ["Required."];
        else if (sound.Length > 0 && !sounds.Contains(sound)) errors["sound"] = ["Not a Pushover sound."];

        if (includeAllDay is null) errors["includeAllDay"] = ["Required."];

        if (notificationPriority is null) errors["notificationPriority"] = ["Required."];
        else if (notificationPriority is < MinNotificationPriority or > MaxNotificationPriority) errors["notificationPriority"] = ["0 or 1."];

        if (notificationSound is null) errors["notificationSound"] = ["Required."];
        else if (notificationSound.Length > 0 && !sounds.Contains(notificationSound))
        {
            errors["notificationSound"] = ["Not a Pushover sound."];
        }

        if (defaultType is null) errors["defaultType"] = ["Required."];
        else if (!AlertTypes.Defaults.Contains(defaultType)) errors["defaultType"] = ["\"none\" or \"notification\"."];

        if (timeZone is null) errors["timeZone"] = ["Required."];
        else if (timeZone.Trim() is { Length: > 0 } zone
                 && (zone.Length > MaxTimeZoneLength || DateTimeZoneProviders.Tzdb.GetZoneOrNull(zone) is null))
        {
            errors["timeZone"] = ["Not a time zone database name, such as America/New_York."];
        }

        if (ownerEmails is null) errors["ownerEmails"] = ["Required."];
        else if (ownerEmails.Count > MaxOwnerEmails) errors["ownerEmails"] = [$"At most {MaxOwnerEmails} addresses."];
        else if (ownerEmails.FirstOrDefault(email => !IsAddress(email)) is { } bad)
        {
            errors["ownerEmails"] = [$"Not an email address: {Shorten(bad ?? "")}"];
        }

        return errors;
    }

    /// <summary>
    /// The phone's sound and snooze, checked. Empty when both are inside
    /// their bounds. Keys are the field names of the body that carried them.
    /// </summary>
    public static Dictionary<string, string[]> ValidatePhone(
        string? sound, int? snoozeMinutes, string soundField, string snoozeField)
    {
        var errors = new Dictionary<string, string[]>();
        if (sound is null) errors[soundField] = ["Required."];
        else if (!PhoneSounds.Any(choice => choice.Value == sound))
        {
            errors[soundField] = [$"One of {string.Join(", ", PhoneSounds.Select(choice => $"\"{choice.Value}\""))}."];
        }

        if (snoozeMinutes is null) errors[snoozeField] = ["Required."];
        else if (snoozeMinutes is < MinPhoneSnoozeMinutes or > MaxPhoneSnoozeMinutes)
        {
            errors[snoozeField] = [$"Between {MinPhoneSnoozeMinutes} and {MaxPhoneSnoozeMinutes} minutes."];
        }

        return errors;
    }

    private static bool IsAddress(string? value)
    {
        var text = value?.Trim() ?? "";
        return text.Length is > 0 and <= MaxEmailLength
               && MailAddress.TryCreate(text, out var address)
               && address.Address == text;
    }

    private static string Shorten(string text) => text.Length <= 40 ? text : text[..40] + "…";
}

/// <summary>One sound the phone app carries: the value stored and sent, and the name the page shows.</summary>
public sealed record PhoneSoundChoice(string Value, string Label);
