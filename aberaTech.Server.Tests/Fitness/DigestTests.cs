using aberaTech.Fitness;
using aberaTech.Fitness.Api;
using aberaTech.Fitness.Sync;
using NodaTime;
using Xunit;

namespace aberaTech.Server.Tests.Fitness;

/// <summary>
/// The week in one page, and the one key that reads it without a browser.
/// </summary>
public sealed class DigestTests
{
    private static readonly LocalDate Today = new(2026, 9, 9); // a Wednesday

    /// <summary>
    /// 28 days to <see cref="Today"/>: 85 minutes in the last seven, 210 in
    /// the seven before, and 105 in the fortnight before that, 400 in all.
    /// </summary>
    private static DayVolumeDto[] Days()
    {
        var minutes = new Dictionary<int, double> { [0] = 45, [3] = 40, [8] = 70, [10] = 70, [12] = 70, [20] = 105 };
        return Enumerable.Range(0, 28).Reverse()
            .Select(back => new DayVolumeDto(Today.PlusDays(-back).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), minutes.GetValueOrDefault(back)))
            .ToArray();
    }

    private static SummaryDto Summary() =>
        new(
            new SettingsDto(152, 340, 160, 35.4, "2026-04-03", 79.4, 1991, null, 7, null, null, null, null, null, null, 0.1, 15, 168),
            [new AerobicPointDto("2026-07", 447, 2, 0), new AerobicPointDto("2026-08", 410, 11, 4)],
            [new WeekVolumeDto("2026-08-31", 210), new WeekVolumeDto("2026-09-07", 85)],
            Days(),
            [
                new E1RmDto("2026-08-01", "Squat (Barbell)", 104.0),
                new E1RmDto("2026-09-01", "Deadlift (Barbell)", 150.0),
                new E1RmDto("2026-09-08", "Squat (Barbell)", 110.4)
            ],
            [
                new HighlightDto("threshold-suggestion", "A test suggests a new aerobic threshold 150 bpm", "The test held 150 bpm.", false),
                new HighlightDto("ledger-empty", "Nothing locked in the prediction ledger", "Lock the model's 2-mile.", false),
                new HighlightDto("aerobic-gain", "Aerobic base up 8% month over month", "Median pace 7:27/km → 6:50/km.", true)
            ],
            [],
            new DoseDto(3.1, 0.3, 0.1, 1.2, 3.5, 5.9, 0.886, []),
            [],
            0.147,
            25,
            new ReadinessDto(
                new RuckReportDto(20.41, 0.67, [], [], null, null, 0, []),
                new CalisthenicsDto([], []),
                new BodyReportDto([new BodyPointDto("2026-09-07", 80.02, 20.0, null)], null, null, null, null),
                []),
            [],
            new ThresholdSuggestionDto(150, null, null, "The test held 150 bpm.", "uphill-athlete-hr-drift"),
            new DurabilityDto(10.5, 7.9, 1.33, 1.4, 14.7, 4, 1, 60, [], []));

    [Fact]
    public void The_page_leads_with_the_bottom_line_then_actions_then_numbers()
    {
        var digest = DigestReports.Compose(Summary(), Today);

        Assert.Equal("Fix first: heart rate thresholds, then locking a prediction. On track: aerobic base.", digest.BottomLine);
        Assert.Equal(
            """
            abera.tech/fitness: Wednesday 2026-09-09

            BOTTOM LINE
              Fix first: heart rate thresholds, then locking a prediction. On track: aerobic base.

            ACT ON
              - A test suggests a new aerobic threshold 150 bpm. The test held 150 bpm.
              - Nothing locked in the prediction ledger. Lock the model's 2-mile.

            GOING WELL
              - Aerobic base up 8% month over month. Median pace 7:27/km → 6:50/km.

            NUMBERS
              Runs and rucks: 85 min in the last 7 days, 210 the 7 before, 100 a week over 28 days.
              8-week average: 3.5 h a week running (89% easy), 1.2 h strength.
              Load: last 7 days 1.33× the 4-week average, monotony 1.4, days running or rucking in a row 4, rest days in the last 7 1.
              Easy pace at 152 bpm: 6:50/km over 11 runs in 2026-08, 4 on a treadmill.
              VDOT 35.4, measured 2026-04-03. Its 2-mile time is 16:48.
              Easy pace to threshold pace gap: 15%, over the 10% line.
              Estimated one-rep max: Squat (Barbell) 110.4 kg (2026-09-08), Deadlift (Barbell) 150.0 kg (2026-09-01).
              Weight: 80.0 kg, body fat 20.0% on 2026-09-07.
            """.ReplaceLineEndings("\n"),
            digest.Text);

        // The lines and the text are the same page.
        Assert.Equal(string.Join("\n", digest.Lines), digest.Text);
    }

    [Fact]
    public void Without_findings_or_a_trend_the_page_says_so_and_drops_the_empty_headings()
    {
        var summary = Summary() with { AerobicTrend = [], DeficiencySpread = null, StrengthTrend = [], Highlights = [] };

        var text = DigestReports.Compose(summary, Today).Text;

        Assert.Contains("  Nothing to report yet.", text);
        Assert.DoesNotContain("ACT ON", text);
        Assert.DoesNotContain("GOING WELL", text);
        Assert.DoesNotContain("Easy pace at", text);
        Assert.DoesNotContain("one-rep max", text);
    }

    [Fact]
    public void The_digest_key_is_bearer_only_exact_and_at_least_32_characters()
    {
        var key = "0123456789abcdef0123456789abcdef";

        Assert.True(FitnessEndpoints.DigestKeyAllows($"Bearer {key}", key));
        Assert.True(FitnessEndpoints.DigestKeyAllows($"Bearer {key} ", $" {key}"));
        Assert.False(FitnessEndpoints.DigestKeyAllows($"Bearer {key}x", key));
        Assert.False(FitnessEndpoints.DigestKeyAllows($"bearer {key}", key));
        Assert.False(FitnessEndpoints.DigestKeyAllows(key, key));
        Assert.False(FitnessEndpoints.DigestKeyAllows("", key));

        // A short key would be guessable; it is refused however it is sent.
        Assert.False(FitnessEndpoints.DigestKeyAllows("Bearer short", "short"));
        Assert.False(new FitnessOptions { DigestKey = "short" }.HasDigestKey);
        Assert.True(new FitnessOptions { DigestKey = key }.HasDigestKey);
    }

    [Fact]
    public void Nothing_in_the_digest_says_now()
    {
        var text = DigestReports.Compose(Summary(), Today).Text;
        Assert.DoesNotMatch(@"\bnow\b", text);
    }

    [Fact]
    public void A_phone_quiet_for_two_days_is_flagged_and_a_recent_one_is_not()
    {
        var now = Instant.FromUtc(2026, 12, 9, 12, 0);
        var state = new aberaTech.Fitness.Data.SyncState
        {
            Source = HealthWeights.SyncSource,
            LastRunAt = Instant.FromUtc(2026, 11, 21, 13, 0),
            LastOutcome = "1 new, 29 already here. Newest weigh-in 2026-11-21.",
        };

        var finding = SyncSchedule.PhoneQuiet([state], now);
        Assert.Equal("phone-quiet", finding!.Kind);
        Assert.False(finding.Positive);
        Assert.Equal("The iPhone app has sent no weigh-ins for 17 days", finding.Headline);
        Assert.Equal(
            "It last reported on 2026-11-21. Open aberaTech on the iPhone: the Apple Health section of the Me tab says what it last did. Last report: 1 new, 29 already here. Newest weigh-in 2026-11-21.",
            finding.Evidence);

        state.LastRunAt = now - Duration.FromHours(47);
        Assert.Null(SyncSchedule.PhoneQuiet([state], now));
        Assert.Null(SyncSchedule.PhoneQuiet([], now));
    }

    /// <summary>A read that keeps failing hides weigh-ins, so the page may not say there were none.</summary>
    [Fact]
    public void A_scale_the_box_cannot_read_is_flagged_and_a_parked_box_is_not()
    {
        var read = Instant.FromUtc(2026, 12, 21, 15, 6);
        var now = Instant.FromUtc(2026, 12, 29, 18, 0);
        var state = new aberaTech.Fitness.Data.SyncState
        {
            Source = aberaTech.Fitness.Sync.WithingsScaleImport.SyncSource,
            LastSuccessAt = read,
            LastRunAt = now - Duration.FromHours(1),
            LastOutcome = "The box could not read Withings: the read did not run",
        };

        var finding = SyncSchedule.ScaleUnread([state], now);
        Assert.Equal("scale-unread", finding!.Kind);
        Assert.False(finding.Positive);
        Assert.Equal("The Withings scale has not been read for 8 days", finding.Headline);
        Assert.Equal(
            "The last good read was on Mon 2026-12-21. A weigh-in since then is not on this page. Last report: The box could not read Withings: the read did not run",
            finding.Evidence);

        // Two days of failures is a finding, less is one bad read.
        Assert.Null(SyncSchedule.ScaleUnread([state], read + Duration.FromHours(48)));

        // A parked box has not tried. The site starts it inside the week.
        state.LastRunAt = read;
        Assert.Null(SyncSchedule.ScaleUnread([state], now));
        Assert.Null(SyncSchedule.ScaleUnread([], now));
    }
}

public sealed class DailyVolumeTests
{
    [Fact]
    public void The_series_is_182_days_ending_today_with_empty_days_at_zero()
    {
        var zone = NodaTime.DateTimeZone.Utc;
        var today = new LocalDate(2026, 9, 9);
        aberaTech.Fitness.Data.Activity Run(LocalDate day, double minutes) => new()
        {
            Id = Guid.NewGuid(),
            Source = "test",
            Sport = "run",
            Name = "Run",
            StartedAt = day.AtMidnight().InUtc().ToInstant().Plus(Duration.FromHours(7)),
            DurationSeconds = minutes * 60
        };

        var days = aberaTech.Fitness.Api.FitnessReports.DailyVolumes(
            [Run(today, 30), Run(today, 15), Run(today.PlusDays(-6), 40), Run(today.PlusDays(-200), 99)], zone, today);

        Assert.Equal(182, days.Count);
        Assert.Equal("2026-09-09", days[^1].Date);
        Assert.Equal(45, days[^1].Minutes);
        Assert.Equal(40, days[^7].Minutes);
        Assert.Equal(85, aberaTech.Fitness.Api.Rolling.Of(days).Last7);
        Assert.Equal(0, aberaTech.Fitness.Api.Rolling.Of(days).Previous7);
        Assert.DoesNotContain(days, d => d.Minutes == 99);
    }

}
