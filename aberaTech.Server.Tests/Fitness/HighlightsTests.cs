using aberaTech.Fitness.Domain;
using NodaTime;
using Xunit;

namespace aberaTech.Server.Tests.Fitness;

public sealed class HighlightsTests
{
    [Fact]
    public void Aerobic_improvement_fires_with_its_evidence()
    {
        var trend = new[]
        {
            new MonthlyAerobicPoint(2026, 7, 447, 2),
            new MonthlyAerobicPoint(2026, 8, 410, 11)
        };

        var highlights = Highlights.Build(trend, [], []);

        var gain = Assert.Single(highlights, h => h.Kind == "aerobic-gain");
        Assert.True(gain.Positive);
        Assert.Contains("7:27", gain.Evidence);
        Assert.Contains("6:50", gain.Evidence);
    }

    [Fact]
    public void Regression_is_reported_not_hidden()
    {
        var trend = new[]
        {
            new MonthlyAerobicPoint(2026, 4, 425, 4),
            new MonthlyAerobicPoint(2026, 5, 478, 2)
        };

        var highlights = Highlights.Build(trend, [], []);

        var loss = Assert.Single(highlights, h => h.Kind == "aerobic-loss");
        Assert.False(loss.Positive);
    }

    [Fact]
    public void Small_month_to_month_noise_stays_quiet()
    {
        var trend = new[]
        {
            new MonthlyAerobicPoint(2026, 7, 410, 5),
            new MonthlyAerobicPoint(2026, 8, 407, 6)
        };

        Assert.DoesNotContain(Highlights.Build(trend, [], []),
            h => h.Kind is "aerobic-gain" or "aerobic-loss");
    }

    /// <summary>Daily minutes ending on a Wednesday: a total for each 28-day block, on six days of each.</summary>
    private static DayMinutes[] Blocks(double before, double recent)
    {
        var today = new LocalDate(2026, 9, 9);
        int[] trained = [0, 5, 10, 15, 20, 25];
        return Enumerable.Range(0, 56).Reverse()
            .Select(back => new DayMinutes(today.PlusDays(-back), trained.Contains(back % 28) ? (back < 28 ? recent : before) / 6 : 0))
            .ToArray();
    }

    [Theory]
    [InlineData(400, 444, "volume-up", "Endurance volume up 11%")]
    [InlineData(400, 312, "volume-down", "Endurance volume down 22%")]
    public void Volume_is_compared_with_his_own_month_before(double before, double recent, string kind, string headline)
    {
        var finding = Assert.Single(Highlights.Build([], Blocks(before, recent), []));

        Assert.Equal(kind, finding.Kind);
        Assert.Equal(headline, finding.Headline);
        Assert.Equal(kind == "volume-up", finding.Positive);
        Assert.Contains($"{recent / 4:0} min a week", finding.Evidence);
        Assert.Contains($"{before / 4:0} over the 28 before", finding.Evidence);
        Assert.DoesNotContain("plan", finding.Evidence, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(400, 436)]
    [InlineData(400, 324)]
    public void A_small_change_in_volume_stays_quiet(double before, double recent) =>
        Assert.Empty(Highlights.Build([], Blocks(before, recent), []));

    [Fact]
    public void A_percentage_of_almost_nothing_is_not_reported()
    {
        var days = Blocks(0, 400);
        days[3] = days[3] with { Minutes = 20 };

        Assert.Empty(Highlights.Build([], days, []));
    }

    [Fact]
    public void Two_weeks_without_a_run_or_ruck_is_a_gap_that_names_the_last_one()
    {
        var days = Blocks(400, 400);
        for (var i = days.Length - 14; i < days.Length; i++) days[i] = days[i] with { Minutes = 0 };

        // Back 15 days is the last trained day left: Tuesday 25 August.
        var gap = Assert.Single(Highlights.Build([], days, []));
        Assert.Equal("volume-gap", gap.Kind);
        Assert.Equal("No run or ruck in 15 days", gap.Headline);
        Assert.Contains("Tue 2026-08-25", gap.Evidence);

        Assert.Empty(Highlights.Build([], Blocks(0, 0), []));
    }

    [Fact]
    public void Strength_pr_and_slide_both_fire()
    {
        var history = new[]
        {
            new E1RmPoint(new LocalDate(2026, 6, 15), "Bench Press (Barbell)", 217),
            new E1RmPoint(new LocalDate(2026, 8, 19), "Bench Press (Barbell)", 196),
            new E1RmPoint(new LocalDate(2026, 7, 10), "Deadlift (Barbell)", 260),
            new E1RmPoint(new LocalDate(2026, 8, 20), "Deadlift (Barbell)", 281)
        };

        var highlights = Highlights.Build([], [], history);

        Assert.Single(highlights, h => h.Kind == "strength-slide" && h.Headline.Contains("Bench"));
        Assert.Single(highlights, h => h.Kind == "strength-pr" && h.Headline.Contains("Deadlift"));
    }
}

public sealed class RecentHighlightTests
{
    [Fact]
    public void A_default_anchor_is_a_finding()
    {
        var highlight = Highlights.Anchor(null, new LocalDate(2026, 9, 7));

        Assert.NotNull(highlight);
        Assert.Equal("anchor-missing", highlight!.Kind);
        Assert.False(highlight.Positive);
    }

    [Fact]
    public void A_recent_time_trial_is_quiet_and_an_old_one_is_not()
    {
        var today = new LocalDate(2026, 9, 7);

        Assert.Null(Highlights.Anchor(today.PlusDays(-30), today));

        var stale = Highlights.Anchor(today.PlusDays(-120), today);
        Assert.NotNull(stale);
        Assert.Equal("anchor-stale", stale!.Kind);
        Assert.Contains("120 days", stale.Headline);
    }

    [Fact]
    public void A_lift_not_done_in_two_weeks_is_not_news()
    {
        // April's deadlift beat March's. On 2026-11-04 that is not a new PR.
        var history = new[]
        {
            new E1RmPoint(new LocalDate(2026, 3, 10), "Deadlift (Barbell)", 112),
            new E1RmPoint(new LocalDate(2026, 4, 10), "Deadlift (Barbell)", 127),
        };

        Assert.Contains(Highlights.Build([], [], history), h => h.Kind == "strength-pr");
        Assert.DoesNotContain(Highlights.Build([], [], history, new LocalDate(2026, 11, 4)), h => h.Kind == "strength-pr");
        Assert.Contains(Highlights.Build([], [], history, new LocalDate(2026, 4, 20)), h => h.Kind == "strength-pr");
    }

    /// <summary>
    /// The case that started this rule: a squat that rose in a month read as
    /// "down from peak", because the peak was eight months old.
    /// </summary>
    [Fact]
    public void A_lift_is_compared_with_its_last_twelve_weeks_and_the_best_is_dated()
    {
        var history = new[]
        {
            new E1RmPoint(new LocalDate(2026, 4, 10), "Squat (Barbell)", 140),
            new E1RmPoint(new LocalDate(2026, 11, 12), "Squat (Barbell)", 100),
            new E1RmPoint(new LocalDate(2026, 12, 10), "Squat (Barbell)", 106),
        };

        var gain = Assert.Single(Highlights.Build([], [], history, new LocalDate(2026, 12, 17)));

        Assert.Equal("strength-pr", gain.Kind);
        Assert.Equal("Squat (Barbell): estimated one-rep max up 6%", gain.Headline);
        Assert.Equal("106.0 kg on 2026-12-10. The best of the 12 weeks before was 100.0 kg on 2026-11-12.", gain.Evidence);
    }

    [Theory]
    [InlineData(100.9, false)]
    [InlineData(101.0, true)]
    public void A_gain_under_one_percent_is_rounding(double latest, bool reported)
    {
        E1RmPoint[] history =
        [
            new E1RmPoint(new LocalDate(2026, 11, 12), "Squat (Barbell)", 100),
            new E1RmPoint(new LocalDate(2026, 12, 10), "Squat (Barbell)", latest),
        ];

        var kinds = Highlights.Build([], [], history, new LocalDate(2026, 12, 17)).Select(h => h.Kind);

        Assert.Equal(reported, kinds.Contains("strength-pr"));
    }

    [Fact]
    public void An_aerobic_change_from_months_ago_is_not_reported()
    {
        var trend = new[]
        {
            new MonthlyAerobicPoint(2026, 4, 450, 4),
            new MonthlyAerobicPoint(2026, 5, 420, 4),
        };

        Assert.Contains(Highlights.Build(trend, [], []), h => h.Kind == "aerobic-gain");
        Assert.Empty(Highlights.Build(trend, [], [], new LocalDate(2026, 11, 4)));
    }
}
