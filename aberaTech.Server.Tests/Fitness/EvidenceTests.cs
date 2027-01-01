using aberaTech.Fitness.Api;
using aberaTech.Fitness.Data;
using aberaTech.Fitness.Domain;
using NodaTime;
using Xunit;
using Activity = aberaTech.Fitness.Data.Activity;

namespace aberaTech.Server.Tests.Fitness;

/// <summary>
/// One rule decides which history is evidence of how he responds to training:
/// the first race or named time trial after the last break of 14 days or more
/// without a run, and everything after it (Neb, 2026-12-14).
/// </summary>
public sealed class EvidenceTests
{
    private const double Mile = 1609.344;

    private static readonly LocalDate FiveMileDay = new(2026, 12, 5);

    private static Effort Race(LocalDate date, string name = "5 mile time trial", double meters = 5 * Mile, double seconds = 2250, double altitude = 15) =>
        new(EffortKind.Entered, date, name, meters, seconds, altitude, meters);

    private static Effort Aft(LocalDate date) =>
        new(EffortKind.Aft2Mile, date, "AFT 2-mile", 2 * Mile, 990, 1200, 2 * Mile);

    private static LocalDate[] Days(params string[] dates) => dates.Select(d => LocalDate.FromDateTime(DateTime.Parse(d))).ToArray();

    /// <summary>Invented run days: sporadic, a 23-day gap, then more regular running.</summary>
    private static readonly LocalDate[] RunDays = Days(
        "2026-03-02", "2026-03-05", "2026-03-21", "2026-04-11", "2026-04-14", "2026-05-09", "2026-06-06",
        "2026-06-27", "2026-07-18", "2026-08-01", "2026-08-04", "2026-08-08", "2026-08-11", "2026-08-15",
        "2026-08-18", "2026-08-22", "2026-09-14", "2026-09-17", "2026-09-21", "2026-09-24", "2026-09-28",
        "2026-10-01", "2026-10-05", "2026-10-08", "2026-10-12", "2026-10-15", "2026-10-19", "2026-10-22",
        "2026-10-26", "2026-10-29", "2026-11-02", "2026-11-05", "2026-11-09", "2026-11-12", "2026-11-16",
        "2026-11-19", "2026-11-23", "2026-11-26", "2026-11-30", "2026-12-01", "2026-12-05", "2026-12-08",
        "2026-12-12");

    [Fact]
    public void With_no_race_or_time_trial_nothing_is_evidence()
    {
        var window = Evidence.For([], RunDays);

        Assert.Null(window.Since);
        Assert.Empty(window.Tests);
        Assert.All(window.Months, m => Assert.False(m.Counts));
        Assert.Contains("No race or named time trial is recorded", window.Why);
    }

    [Fact]
    public void The_five_mile_starts_the_evidence_and_the_sporadic_months_before_it_do_not_count()
    {
        var window = Evidence.For([Aft(new LocalDate(2026, 4, 18)), Race(FiveMileDay)], RunDays);

        Assert.Equal(FiveMileDay, window.Since);
        Assert.Equal("5 mile time trial", window.StartTest!.Name);
        Assert.Single(window.Tests);
        Assert.Equal(new TrainingBreak(new LocalDate(2026, 8, 22), new LocalDate(2026, 9, 14)), window.LastBreak);
        Assert.Equal(23, window.LastBreak!.Days);

        Assert.All(window.Months.Where(m => m.Month < 12), m => Assert.False(m.Counts));
        var december = Assert.Single(window.Months, m => m.Month == 12);
        Assert.True(december.Counts);
        Assert.Equal("3 of 4 days with a run are on or after the start test", december.Why);
        Assert.Contains("23 days without a run (2026-08-22 to 2026-09-14)", window.Why);
    }

    [Fact]
    public void An_aft_two_mile_never_starts_the_evidence()
    {
        var window = Evidence.For([Aft(new LocalDate(2026, 12, 7))], RunDays);

        Assert.Null(window.Since);
        Assert.Empty(window.Tests);
    }

    [Fact]
    public void A_later_race_without_a_break_adds_to_the_evidence_and_keeps_its_start()
    {
        var february = new LocalDate(2027, 2, 6);
        var runs = RunDays.Concat(Days("2026-12-20", "2027-01-02", "2027-01-12", "2027-01-24", "2027-02-06")).ToArray();

        var window = Evidence.For([Race(FiveMileDay), Race(february, "10K race", 10_000, 2400)], runs);

        Assert.Equal(FiveMileDay, window.Since);
        Assert.Equal(2, window.Tests.Count);
    }

    [Fact]
    public void A_break_after_the_start_ends_the_block_and_the_next_test_starts_a_new_one()
    {
        var runs = RunDays.Concat(Days("2027-01-09", "2027-01-20")).ToArray();

        // 28 days off after 2026-12-12, and no test since: nothing counts.
        var stalled = Evidence.For([Race(FiveMileDay)], runs);
        Assert.Null(stalled.Since);
        Assert.Contains("since your last break of 28 days", stalled.Why);

        var restarted = Evidence.For([Race(FiveMileDay), Race(new LocalDate(2027, 1, 20), "5K race", 5000, 1500)], runs);
        Assert.Equal(new LocalDate(2027, 1, 20), restarted.Since);
        Assert.Single(restarted.Tests);
    }

    [Fact]
    public void A_race_entered_on_a_day_with_no_recorded_run_is_a_day_of_running()
    {
        var window = Evidence.For([Race(FiveMileDay)], Days("2026-09-14", "2026-11-30"));

        Assert.Equal(FiveMileDay, window.Since);
    }

    // Resolve writes the anchor onto the row, so each test gets its own.
    private static AthleteSettings Row => new() { Id = 1, StartVdot = 35, ReferenceHr = 150, LtHr = 175 };

    private static Activity Steady(LocalDate date, double meters = 6000, double seconds = 2700) => new()
    {
        Id = Guid.NewGuid(),
        Source = "intervals.icu",
        StartedAt = date.AtStartOfDayInZone(DateTimeZone.Utc).ToInstant().Plus(Duration.FromHours(12)),
        Sport = "run",
        Name = "Easy run",
        DurationSeconds = seconds,
        DistanceMeters = meters,
        AverageHr = 148,
        Indoor = false,
    };

    private static RaceResult Entered(LocalDate date, double meters, double seconds, double? altitude = null) => new()
    {
        Id = Guid.NewGuid(),
        Date = date,
        Name = "5 mile time trial",
        DistanceMeters = meters,
        Seconds = seconds,
        AltitudeMeters = altitude,
    };

    [Fact]
    public void A_race_enters_the_fit_as_a_time_trial_scored_at_sea_level()
    {
        var runs = RunDays.Select(d => Steady(d)).ToArray();
        var race = Entered(FiveMileDay, 5 * Mile, 2250, altitude: 1200);
        var now = Instant.FromUtc(2026, 12, 14, 12, 0);

        var athlete = FitnessReports.Snapshot(TrainingHistory.Resolve(Row, runs, [race], [], [], now), now, 2026);

        var trial = Assert.Single(athlete.Observations);
        Assert.Equal(ObservationKind.TimeTrial, trial.Kind);
        Assert.Equal(0, trial.Months);
        Assert.Equal(Vdot.FromRace(5 * Mile, Altitude.ToSeaLevel(2250, 1200) / 60.0), trial.ObservedVdot, 6);
        Assert.True(trial.ObservedVdot > Vdot.FromRace(5 * Mile, 2250 / 60.0));
        Assert.Equal(FiveMileDay, athlete.Evidence.Since);
    }

    [Fact]
    public void An_aft_and_a_typed_vdot_never_enter_the_fit()
    {
        var runs = RunDays.Select(d => Steady(d)).ToArray();
        var aft = new AftResult { Id = Guid.NewGuid(), Date = new LocalDate(2026, 12, 7), TwoMileSeconds = 990 };
        var now = Instant.FromUtc(2026, 12, 14, 12, 0);
        var row = new AthleteSettings { Id = 1, StartVdot = 35, ReferenceHr = 150, LtHr = 175, VdotMeasuredOn = new LocalDate(2026, 12, 10) };

        var athlete = FitnessReports.Snapshot(TrainingHistory.Resolve(row, runs, [], [aft], [], now), now, 2026);

        Assert.Empty(athlete.Observations);
        Assert.Null(athlete.Evidence.Since);
    }

    [Fact]
    public void Months_of_steady_running_after_the_start_test_count_once_there_are_four()
    {
        var start = new LocalDate(2027, 1, 2);
        var runs = Enumerable.Range(0, 130)
            .Where(d => d % 3 == 0)
            .Select(d => Steady(start.PlusDays(d), seconds: 2700 - d))
            .ToArray();
        var race = Entered(start, 5 * Mile, 2250);
        var now = Instant.FromUtc(2027, 5, 15, 12, 0);

        var athlete = FitnessReports.Snapshot(TrainingHistory.Resolve(Row, runs, [race], [], [], now), now, 2027);

        Assert.Equal(1, athlete.Observations.Count(o => o.Kind == ObservationKind.TimeTrial));
        Assert.Equal(5, athlete.Observations.Count(o => o.Kind == ObservationKind.NormalizedPace));
        Assert.All(athlete.Observations, o => Assert.InRange(o.Months, 0, 4.5));
    }

    [Fact]
    public void Adding_a_race_changes_the_posterior_cache_key()
    {
        var runs = RunDays.Select(d => Steady(d)).ToArray();
        var now = Instant.FromUtc(2026, 12, 14, 12, 0);

        var without = FitnessReports.Snapshot(TrainingHistory.Resolve(Row, runs, [], [], [], now), now, 2026);
        var with = FitnessReports.Snapshot(TrainingHistory.Resolve(Row, runs, [Entered(FiveMileDay, 5 * Mile, 2250)], [], [], now), now, 2026);

        Assert.NotEqual(PosteriorCache.KeyOf(without.Observations, Priors(without), null), PosteriorCache.KeyOf(with.Observations, Priors(with), null));

        static Posterior.Priors Priors(AthleteSnapshot athlete) => new(athlete.AnchorVdot);
    }
}
