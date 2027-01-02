using System.Globalization;
using aberaTech.Fitness.Api;
using aberaTech.Fitness.Data;
using aberaTech.Fitness.Domain;
using NodaTime;

namespace aberaTech.Fitness.Sync;

/// <summary>
/// When each source is due, as a pure decision the worker asks every tick.
/// </summary>
/// <remarks>
/// Written out rather than configured because the two cadences have reasons.
/// Hevy is a lifting log that changes a few times a week and whose API walks
/// the whole history every call, so once a day is plenty. intervals.icu is the
/// watch's outlet and the readiness gates want yesterday's run today, and its
/// rate limit prices an hourly check at a few dozen requests a day of the
/// thousand allowed. A failed run retries after 15 minutes for its first hour,
/// then hourly: a wait of a full day would cost a lift two days, and retrying
/// a dead token every tick is how a rate limit gets spent on errors.
/// </remarks>
public static class SyncSchedule
{
    public const string HevySource = "hevy-api";
    public const string IntervalsIcuSource = "intervals-icu";

    /// <summary>The write of the plan's speeds to the intervals.icu calendar (PlanCalendarWrite).</summary>
    public const string PlanWriteSource = "intervals-icu-plan";

    public static readonly Duration HevyInterval = Duration.FromHours(24);
    public static readonly Duration IntervalsIcuInterval = Duration.FromHours(1);

    /// <summary>A pass with no new VDOT. It brings a run added or typed over by hand into line.</summary>
    public static readonly Duration PlanWriteInterval = Duration.FromHours(24);

    public static readonly Duration QuickRetry = Duration.FromMinutes(15);
    public static readonly Duration SlowRetry = Duration.FromHours(1);

    /// <summary>A missed run or two past each cadence, so one failure does not raise a finding.</summary>
    public static readonly Duration HevyStaleAfter = Duration.FromHours(26);
    public static readonly Duration IntervalsIcuStaleAfter = Duration.FromHours(3);

    /// <summary>Whether a source last tried at <paramref name="lastRunAt"/> and last finished at <paramref name="lastSuccessAt"/> should run now.</summary>
    public static bool IsDue(string source, Instant? lastRunAt, Instant? lastSuccessAt, Instant now)
    {
        var interval = source switch
        {
            HevySource => HevyInterval,
            IntervalsIcuSource => IntervalsIcuInterval,
            PlanWriteSource => PlanWriteInterval,
            _ => throw new ArgumentOutOfRangeException(nameof(source), source, "Not a synced source.")
        };

        if (lastRunAt is not { } last) return true;
        if (lastSuccessAt == last) return now - last >= interval;

        var failingSince = lastSuccessAt is { } success ? now - success : Duration.MaxValue;
        var retry = failingSince < SlowRetry + interval ? QuickRetry : SlowRetry;
        return now - last >= Duration.Min(retry, interval);
    }

    /// <summary>A finding for each source that has gone quiet.</summary>
    public static IReadOnlyList<Highlight> StaleFindings(IEnumerable<SyncState> states, Instant now)
    {
        var findings = new List<Highlight>();
        // Only the two pulled sources. The phone's row records runs and no
        // success time, and PhoneQuiet below checks it on its own 48 h rule.
        foreach (var state in states.Where(s => s.LastRunAt is not null))
        {
            (string Label, Duration Limit)? source = state.Source switch
            {
                HevySource => ("Hevy", HevyStaleAfter),
                IntervalsIcuSource => ("intervals.icu", IntervalsIcuStaleAfter),
                _ => null
            };
            if (source is not { } known) continue;
            var (label, limit) = known;
            if (state.LastSuccessAt is { } success && now - success < limit) continue;

            var since = state.LastSuccessAt is { } at
                ? $"since {at.InUtc().Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}"
                : "yet";
            findings.Add(new Highlight("sync-stale", $"{label} has not synced {since}", state.LastOutcome ?? "No outcome recorded.", false));
        }

        return findings;
    }

    /// <summary>The iPhone app reports at least once a day. Two days of silence means its sync stopped.</summary>
    public static readonly Duration PhoneQuietAfter = Duration.FromHours(48);

    /// <summary>The finding for a phone that stopped sending weigh-ins, or null.</summary>
    public static Highlight? PhoneQuiet(IEnumerable<SyncState> states, Instant now)
    {
        var phone = states.SingleOrDefault(s => s.Source == HealthWeights.SyncSource);
        if (phone?.LastRunAt is not { } last || now - last <= PhoneQuietAfter) return null;

        var days = (int)(now - last).TotalDays;
        var on = last.InUtc().Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return new Highlight("phone-quiet",
            $"The iPhone app has sent no weigh-ins for {days} days",
            $"It last reported on {on}. Open aberaTech on the iPhone: the Apple Health section of the Me tab says what it last did. Last report: {phone.LastOutcome}",
            Positive: false);
    }

    /// <summary>A scale read that has failed for two days is broken. The box tries again every 4 hours.</summary>
    public static readonly Duration ScaleUnreadAfter = Duration.FromHours(48);

    /// <summary>
    /// The finding for a scale the box tries to read and cannot, or null. A
    /// parked box has not tried since its last good read, and
    /// <c>BoxReadStarter</c> starts it inside the week.
    /// </summary>
    public static Highlight? ScaleUnread(IEnumerable<SyncState> states, Instant now)
    {
        var scale = states.SingleOrDefault(s => s.Source == WithingsScaleImport.SyncSource);
        if (scale?.LastSuccessAt is not { } read || scale.LastRunAt is not { } tried) return null;
        if (tried <= read || now - read <= ScaleUnreadAfter) return null;

        return new Highlight("scale-unread",
            string.Create(CultureInfo.InvariantCulture, $"The Withings scale has not been read for {(int)(now - read).TotalDays} days"),
            string.Create(CultureInfo.InvariantCulture, $"The last good read was on {read.InUtc().Date:ddd yyyy-MM-dd}. A weigh-in since then is not on this page. Last report: {scale.LastOutcome}"),
            Positive: false);
    }

    /// <summary>
    /// The instant an intervals.icu listing should start from: a little before the
    /// last activity seen, so a late-arriving upload that started earlier than
    /// the last one seen is not skipped for ever.
    /// </summary>
    public static Instant ListFrom(Instant? lastActivityStartedAt) =>
        lastActivityStartedAt is { } last ? last - Duration.FromDays(2) : Instant.FromUtc(2015, 1, 1, 0, 0);
}
