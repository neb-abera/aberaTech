using aberaTech.Fitness.Domain;
using Xunit;

namespace aberaTech.Server.Tests.Fitness;

/// <summary>
/// The race paces table against values worked from the same published
/// equations: the time, the share of VO2max, the treadmill speed, the nearest
/// training pace, and the heart rate at each race distance. Every athlete
/// here is invented.
/// </summary>
public sealed class RacePacesTests
{
    private const double Vdot50 = 50;
    private const int Max = 190;

    /// <summary>Invented bands with a gap, an overlap, and a point, so each wording has a case.</summary>
    private static readonly TrainingPace[] Zones =
    [
        new("E", "Easy", "", 360, 430),
        new("M", "Marathon", "", 325, 355),
        new("T", "Threshold", "", 305, 327),
        new("I", "Interval", "", 280, 292),
        new("R", "Repetition", "", 258, 268),
    ];

    private const double Lt = 303;

    [Fact]
    public void The_rows_are_the_ten_race_distances_shortest_first()
    {
        var table = RacePaces.For(Vdot50, 1);

        Assert.Equal(
            ["1,500 m", "1 mile", "3,200 m", "2 mile", "5 km", "5 mile", "10 km", "10 mile", "Half marathon", "Marathon"],
            table.Rows.Select(r => r.Label));
        Assert.Equal([1500, 1609.344, 3200, 3218.688, 5000, 8046.72, 10_000, 16_093.44, 21_097.5, 42_195], table.Rows.Select(r => r.Meters));
        Assert.Equal(["Marathon"], table.Rows.Where(r => r.Marathon).Select(r => r.Label));
    }

    [Fact]
    public void Each_time_is_the_pace_calculators_time_for_that_distance()
    {
        var table = RacePaces.For(Vdot50, 1);
        var calculator = PaceCalculator.FromVdot(Vdot50).Races.ToDictionary(r => r.Label);

        Assert.All(table.Rows, row =>
        {
            Assert.Equal(calculator[row.Label].DanielsSeconds, row.Seconds, 6);
            Assert.Equal(row.Seconds / (row.Meters / 1000), row.SecPerKm, 6);
        });
        // 5 km at VDOT 50 is 19:57 in Daniels' table.
        Assert.InRange(Row(table, "5 km").Seconds, 1195, 1199);
    }

    [Fact]
    public void The_share_of_vo2max_is_the_one_held_for_the_race_time()
    {
        var table = RacePaces.For(Vdot50, 1);

        Assert.All(table.Rows, row =>
            Assert.Equal(Vdot.SustainableFraction(row.Seconds / 60) * 100, row.PercentVo2Max, 6));
        Assert.InRange(Row(table, "1,500 m").PercentVo2Max, 105, 112);
        Assert.InRange(Row(table, "5 km").PercentVo2Max, 94, 97);
        Assert.InRange(Row(table, "Marathon").PercentVo2Max, 80, 84);
        // A longer race is held at a smaller share.
        Assert.Equal(table.Rows.Select(r => r.PercentVo2Max).OrderDescending(), table.Rows.Select(r => r.PercentVo2Max));
    }

    [Theory]
    [InlineData(0, 1.0)]
    [InlineData(1, 1.045)]
    [InlineData(2, 1.09)]
    public void The_treadmill_speed_is_the_belt_speed_that_costs_the_flat_pace(double incline, double cost)
    {
        var table = RacePaces.For(Vdot50, incline);

        Assert.Equal(incline, table.InclinePercent);
        Assert.All(table.Rows, row => Assert.Equal(3600 / row.SecPerKm / cost, row.BeltKmh, 6));
    }

    [Theory]
    [InlineData(286, "I", "inside 4:40 to 4:52")]
    [InlineData(268, "R", "slow edge of 4:18 to 4:28")]
    [InlineData(258, "R", "fast edge of 4:18 to 4:28")]
    [InlineData(270, "R", "2 s per km slower")]
    [InlineData(250, "R", "8 s per km faster")]
    [InlineData(296, "I", "4 s per km slower")]
    [InlineData(299, "LT", "4 s per km faster")]
    [InlineData(303, "LT", "same pace")]
    [InlineData(324, "T", "slow end, 1 s from M")]
    [InlineData(328, "M", "fast end, 1 s from T")]
    [InlineData(326, "M", "inside 5:25 to 5:55 and inside T")]
    [InlineData(340, "M", "inside 5:25 to 5:55")]
    [InlineData(358, "E", "2 s per km faster")]
    public void The_nearest_training_pace_is_worded_from_whole_seconds(int pace, string zone, string gap)
    {
        var nearest = RacePaces.Nearest(pace, Zones, Lt);

        Assert.Equal(zone, nearest.Zone);
        Assert.Equal(gap, nearest.Gap);
    }

    [Fact]
    public void With_no_lactate_threshold_logged_the_bands_alone_are_compared()
    {
        var nearest = RacePaces.Nearest(299, Zones, null);

        Assert.Equal("T", nearest.Zone);
        Assert.Equal("6 s per km faster", nearest.Gap);
    }

    [Fact]
    public void Two_paces_equally_near_go_to_the_zone_listed_first()
    {
        TrainingPace[] zones = [new("T", "Threshold", "", 305, 327), new("I", "Interval", "", 280, 293)];

        var nearest = RacePaces.Nearest(299, zones, null);

        Assert.Equal("T", nearest.Zone);
        Assert.Equal("6 s per km faster", nearest.Gap);
    }

    [Fact]
    public void The_table_words_each_row_against_the_plans_own_paces()
    {
        var table = RacePaces.For(Vdot50, 1);
        var plan = TrainingPaces.ForPlan(Vdot50);

        Assert.All(table.Rows, row =>
        {
            var pace = (int)Math.Round(row.SecPerKm, MidpointRounding.AwayFromZero);
            Assert.Equal(RacePaces.Nearest(pace, plan, null), row.Nearest);
        });
        // Daniels sets Interval pace at 95 to 100% of VO2max, which a 5 km sits inside.
        Assert.Equal("I", Row(table, "5 km").Nearest.Zone);
        Assert.Equal("M", Row(table, "Marathon").Nearest.Zone);
        Assert.Equal("R", Row(table, "1,500 m").Nearest.Zone);
    }

    [Fact]
    public void A_logged_lactate_threshold_joins_the_paces_compared()
    {
        var bare = Row(RacePaces.For(Vdot50, 1), "10 km");
        var pace = Math.Round(bare.SecPerKm, MidpointRounding.AwayFromZero);

        var row = Row(RacePaces.For(Vdot50, 1, ltSecPerKm: pace), "10 km");

        Assert.Equal(new NearestPace("LT", "same pace"), row.Nearest);
    }

    [Fact]
    public void The_average_heart_rate_falls_with_race_time_along_the_published_line()
    {
        Assert.Equal(93.819, RacePaces.AveragePercentOfMax(0), 6);
        Assert.Equal(93.819 - 50.250 / 24, RacePaces.AveragePercentOfMax(3600), 6);
        Assert.Equal(93.819 - 50.250, RacePaces.AveragePercentOfMax(86_400), 6);
    }

    [Fact]
    public void A_race_of_ten_minutes_or_more_gets_an_average_and_a_peak_from_the_max()
    {
        var table = RacePaces.For(Vdot50, 1, maxHr: Max);

        foreach (var row in table.Rows.Where(r => r.Seconds >= 600))
        {
            var heartRate = Assert.IsType<RaceHeartRate>(row.HeartRate);
            Assert.Equal(RaceHeartRate.Estimated, heartRate.Kind);
            Assert.Equal(Whole(Max * (93.819 - 50.250 * row.Seconds / 86_400) / 100), heartRate.Average);
        }

        // The peak at the finish: the whole max to 2 mile, 98% to 5 km, 97% to the half, 94% beyond.
        Assert.Equal(190, Row(table, "3,200 m").HeartRate!.Peak);
        Assert.Equal(190, Row(table, "2 mile").HeartRate!.Peak);
        Assert.Equal(186, Row(table, "5 km").HeartRate!.Peak);
        Assert.Equal(184, Row(table, "5 mile").HeartRate!.Peak);
        Assert.Equal(184, Row(table, "10 km").HeartRate!.Peak);
        Assert.Equal(184, Row(table, "10 mile").HeartRate!.Peak);
        Assert.Equal(184, Row(table, "Half marathon").HeartRate!.Peak);
        Assert.Equal(179, Row(table, "Marathon").HeartRate!.Peak);
        // 19:57 is 0.01385 of a day: 190 × (93.819 − 0.696)% = 176.9.
        Assert.Equal(177, Row(table, "5 km").HeartRate!.Average);
    }

    [Fact]
    public void A_race_under_ten_minutes_reads_above_the_shortest_average_and_near_the_max()
    {
        var table = RacePaces.For(Vdot50, 1, maxHr: Max);
        var shortestSettled = table.Rows.First(r => r.Seconds >= 600);

        Assert.Equal("3,200 m", shortestSettled.Label);
        foreach (var label in new[] { "1,500 m", "1 mile" })
        {
            var heartRate = Row(table, label).HeartRate!;
            Assert.True(Row(table, label).Seconds < 600);
            Assert.Equal(RaceHeartRate.Above, heartRate.Kind);
            Assert.Equal(shortestSettled.HeartRate!.Average, heartRate.Average);
            Assert.Equal(Max, heartRate.Peak);
        }
    }

    [Fact]
    public void A_faster_runner_has_more_rows_under_ten_minutes()
    {
        // At VDOT 70 the 3,200 m and the 2 mile take under 10 minutes too.
        var table = RacePaces.For(70, 1, maxHr: Max);

        Assert.Equal(
            ["1,500 m", "1 mile", "3,200 m", "2 mile"],
            table.Rows.Where(r => r.HeartRate!.Kind == RaceHeartRate.Above).Select(r => r.Label));
        Assert.Equal(Row(table, "5 km").HeartRate!.Average, Row(table, "1,500 m").HeartRate!.Average);
    }

    [Fact]
    public void The_anchor_race_shows_the_heart_rate_the_watch_recorded()
    {
        var measured = new MeasuredRace(8046.72, 171, 183);

        var withMax = RacePaces.For(Vdot50, 1, maxHr: Max, measured: measured);
        var noMax = RacePaces.For(Vdot50, 1, measured: measured);

        Assert.Equal(new RaceHeartRate(RaceHeartRate.Measured, 171, 183), Row(withMax, "5 mile").HeartRate);
        Assert.Equal(RaceHeartRate.Estimated, Row(withMax, "10 km").HeartRate!.Kind);
        // With no max logged the measured row still shows, and no other row guesses.
        Assert.Equal(new RaceHeartRate(RaceHeartRate.Measured, 171, 183), Row(noMax, "5 mile").HeartRate);
        Assert.All(noMax.Rows.Where(r => r.Label != "5 mile"), row => Assert.Null(row.HeartRate));
    }

    [Fact]
    public void A_measured_race_at_no_listed_distance_marks_no_row()
    {
        var table = RacePaces.For(Vdot50, 1, maxHr: Max, measured: new MeasuredRace(12_000, 171, 183));

        Assert.DoesNotContain(table.Rows, r => r.HeartRate!.Kind == RaceHeartRate.Measured);
    }

    [Fact]
    public void With_no_max_logged_no_heart_rate_is_estimated()
    {
        var table = RacePaces.For(Vdot50, 1);

        Assert.All(table.Rows, row => Assert.Null(row.HeartRate));
        Assert.DoesNotContain(table.Steps, s => s.CitationId == Citations.EsteveLanaoRaceHeartRate.Id);
    }

    [Fact]
    public void The_heart_rate_arithmetic_names_the_race_by_its_own_time()
    {
        var table = RacePaces.For(Vdot50, 1, Lt, Max);

        var race = Row(table, "3,200 m");
        var step = table.Steps.Single(s => s.Label == "3,200 m: average heart rate");
        var clock = TimeSpan.FromSeconds(Math.Round(race.Seconds)).ToString(@"m\:ss", System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal($"190 × (93.819 - 50.250 × {clock} ÷ 24 h) ÷ 100", step.Expression);
        Assert.DoesNotContain(table.Steps, s => s.Expression.Contains("days", StringComparison.Ordinal));
    }

    [Fact]
    public void Every_step_cites_a_source_on_file_or_says_whose_it_is()
    {
        var table = RacePaces.For(Vdot50, 1, Lt, Max, new MeasuredRace(8046.72, 171, 183));

        Assert.NotEmpty(table.Steps);
        Assert.All(table.Steps, step => Assert.True(
            step.CitationId is null
                ? step.Value.Contains("the site's", StringComparison.Ordinal) || step.Value.Contains("the watch", StringComparison.Ordinal)
                : Citations.All.Any(c => c.Id == step.CitationId),
            step.Label));
        Assert.Contains(table.Steps, s => s.CitationId == Citations.DanielsVdot.Id);
        Assert.Contains(table.Steps, s => s.CitationId == Citations.AcsmRunningEquation.Id);
        Assert.Contains(table.Steps, s => s.CitationId == Citations.EsteveLanaoRaceHeartRate.Id);
        Assert.Contains(Citations.EsteveLanaoRaceHeartRate, Citations.All);
        Assert.Equal("https://doi.org/10.1371/journal.pone.0002943", Citations.EsteveLanaoRaceHeartRate.Url);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(-5, 1)]
    [InlineData(50, -1)]
    [InlineData(50, 16)]
    public void A_vdot_or_an_incline_outside_its_range_is_refused(double vdot, double incline) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => RacePaces.For(vdot, incline));

    private static RacePaceRow Row(RacePaceTable table, string label) => table.Rows.Single(r => r.Label == label);

    private static int Whole(double value) => (int)Math.Round(value, MidpointRounding.AwayFromZero);
}
