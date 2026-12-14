using aberaTech.Fitness.Api;
using aberaTech.Fitness.Data;
using aberaTech.Fitness.Domain;
using aberaTech.Fitness.Ingest;
using Dynastream.Fit;
using NodaTime;
using Xunit;
using Activity = aberaTech.Fitness.Data.Activity;
using File = Dynastream.Fit.File;
using Lap = aberaTech.Fitness.Data.Lap;

namespace aberaTech.Server.Tests.Fitness;

/// <summary>
/// A test run from a Garmin workout is one recording: warm-up, the test, then
/// cool-down. The watch marks each lap with its step, and abera.tech reads the
/// test from the laps between the warm-up and the cool-down (Neb, 2026-12-14).
/// </summary>
public sealed class LapIntensityTests
{
    private const double Mile = 1609.344;

    private static LoggedLap Lap(string? intensity, double seconds, double meters, int hr) =>
        new(meters, seconds, hr, intensity);

    [Fact]
    public void Laps_with_no_warm_up_or_cool_down_have_no_test_span()
    {
        Assert.Null(TestSpans.Of([Lap(null, 600, 1600, 140), Lap(null, 600, 1600, 150)]));
        Assert.Null(TestSpans.Of([Lap("active", 600, 1600, 140), Lap("active", 600, 1600, 150)]));
        Assert.Null(TestSpans.Of([]));
    }

    [Fact]
    public void The_test_span_is_the_laps_between_the_warm_up_and_the_cool_down()
    {
        var span = TestSpans.Of([
            Lap("warmup", 600, 1500, 130),
            Lap("warmup", 300, 800, 140),
            Lap("active", 1200, 4000, 170),
            Lap("active", 1300, 4100, 174),
            Lap("cooldown", 600, 1400, 135)
        ]);

        Assert.NotNull(span);
        Assert.Equal(2, span!.First);
        Assert.Equal(3, span.Last);
        Assert.Equal(2500, span.Seconds);
        Assert.Equal(8100, span.Meters);
        // Weighted by time: (170 × 1200 + 174 × 1300) / 2500.
        Assert.Equal(172, span.AverageHr);
    }

    [Fact]
    public void A_recording_of_warm_up_alone_has_no_test()
    {
        Assert.Null(TestSpans.Of([Lap("warmup", 600, 1500, 130), Lap("cooldown", 600, 1400, 120)]));
    }

    [Fact]
    public void A_plain_time_trial_takes_the_listed_distance_the_watch_measured()
    {
        Assert.Equal(2 * Mile, Efforts.TestDistance("Time trial, any distance", 3240)!.Value.Meters, 3);
        Assert.Equal(5000, Efforts.TestDistance("Time trial", 4950)!.Value.Meters, 3);
        Assert.Equal(10 * Mile, Efforts.TestDistance("Time trial", 16_000)!.Value.Meters, 3);

        // Nothing listed within 3%, no test word, or race pace: no test.
        Assert.Null(Efforts.TestDistance("Time trial", 6000));
        Assert.Null(Efforts.TestDistance("Easy run", 3219));
        Assert.Null(Efforts.TestDistance("Tempo at race pace", 3219));
        Assert.Null(Efforts.TestDistance("Time trial", null));

        // A distance in the name wins over the measurement.
        Assert.Equal(5 * Mile, Efforts.TestDistance("5 mile time trial", 7900)!.Value.Meters, 3);
    }

    [Fact]
    public void The_test_step_keeps_the_watch_time_on_a_measured_course()
    {
        // Hains Point, 2026-12-03: the certified 5 miles read 4.91 on GPS
        // in 41:31. The time stands as the watch kept it.
        var step = new TestSpan(1, 1, 2491, 4.91 * Mile, 170);

        var (seconds, reason) = Efforts.TimeForStep(5 * Mile, step);

        Assert.Equal(2491, seconds);
        Assert.Contains("between the warm-up and the cool-down", reason);
    }

    [Fact]
    public void A_test_step_far_from_its_distance_says_to_press_lap_at_the_finish()
    {
        var (seconds, reason) = Efforts.TimeForStep(5 * Mile, new TestSpan(1, 1, 3000, 9000, 165));

        Assert.Null(seconds);
        Assert.Contains("press lap at the finish", reason);
    }

    private static readonly AthleteSettings Row = new() { Id = 1, StartVdot = 38, ReferenceHr = 158, LtHr = 174 };

    private static Activity Run(string name, double seconds, double meters, params (string? Intensity, double Seconds, double Meters)[] laps)
    {
        var activity = new Activity
        {
            Id = Guid.NewGuid(),
            Source = "intervals.icu",
            StartedAt = Instant.FromUtc(2026, 12, 20, 12, 0),
            Sport = "run",
            Name = name,
            DurationSeconds = seconds,
            DistanceMeters = meters,
            AverageHr = 160,
            Indoor = false
        };
        var index = 0;
        foreach (var (intensity, lapSeconds, lapMeters) in laps)
        {
            activity.Laps.Add(new Lap
            {
                Id = Guid.NewGuid(),
                ActivityId = activity.Id,
                Index = index++,
                Seconds = lapSeconds,
                DistanceMeters = lapMeters,
                AverageHr = 160,
                Intensity = intensity
            });
        }

        return activity;
    }

    private static TrainingHistory Resolve(params Activity[] activities) =>
        TrainingHistory.Resolve(Row, activities, [], [], [], Instant.FromUtc(2026, 12, 21, 0, 0));

    [Fact]
    public void A_time_trial_workout_is_read_from_its_test_step_without_a_second_save()
    {
        // 15 min warm-up, the 5 miles in 41:31 at 4.91 by GPS, 10 min cool-down:
        // 7.5 miles in one recording. Before, this run was skipped with "save
        // the warm-up as its own run".
        var run = Run("5 mile time trial", 900 + 2491 + 600, 12_100,
            ("warmup", 900, 2400), ("active", 2491, 4.91 * Mile), ("cooldown", 600, 1800));

        var history = Resolve(run);

        var effort = Assert.Single(history.Efforts!, e => e.Kind == EffortKind.Recording);
        Assert.Equal(5 * Mile, effort.DistanceMeters, 3);
        Assert.Equal(2491, effort.Seconds);
        Assert.Empty(history.Skipped!);
    }

    [Fact]
    public void A_time_trial_with_no_distance_in_its_name_is_read_at_the_distance_run()
    {
        var run = Run("Time trial, any distance", 900 + 960 + 600, 2400 + 3230 + 1800,
            ("warmup", 900, 2400), ("active", 960, 3230), ("cooldown", 600, 1800));

        var effort = Assert.Single(Resolve(run).Efforts!, e => e.Kind == EffortKind.Recording);

        Assert.Equal(2 * Mile, effort.DistanceMeters, 3);
        Assert.Equal(960, effort.Seconds);
    }

    [Fact]
    public void A_time_trial_with_no_marked_laps_is_read_as_before()
    {
        var run = Run("2 mile time trial", 960, 2 * Mile, (null, 960, 2 * Mile));

        var effort = Assert.Single(Resolve(run).Efforts!, e => e.Kind == EffortKind.Recording);

        Assert.Equal(960, effort.Seconds, 1);
    }

    [Fact]
    public void A_drift_test_with_a_warm_up_is_read_from_the_test_laps_alone()
    {
        // 15 min of warm-up at 130 bpm, then four 15-minute laps at 158 to
        // 160 bpm. Read whole, the warm-up drags the average down and its
        // slow pace reads as drift the other way.
        var laps = new[]
        {
            new LoggedLap(2000, 900, 130, "warmup"),
            new LoggedLap(2250, 900, 158, "active"),
            new LoggedLap(2250, 900, 158, "active"),
            new LoggedLap(2240, 900, 160, "active"),
            new LoggedLap(2235, 900, 160, "active")
        };
        var run = new FieldTestRun(Guid.NewGuid(), new LocalDate(2026, 12, 20), "AeT drift test, outdoors, Evoke",
            10_975, 4500, 153, false, laps);

        var part = FieldTests.TestPart(run);
        Assert.Equal(3600, part.Seconds);
        Assert.Equal(8975, part.DistanceMeters);
        Assert.Equal(159, part.AverageHr);
        Assert.Equal(4, part.Laps.Count);

        var test = Assert.Single(FieldTests.Detect([run], new HeartRateBands(AetHr: 158, LtHr: 174), 38));
        Assert.Equal(FieldTests.AetKind, test.Kind);
        Assert.Equal(159, test.AverageHr);
    }

    /// <summary>
    /// A whole activity file as a Garmin workout writes it: records each
    /// second, and laps that carry their step's intensity and clock times.
    /// </summary>
    private static MemoryStream WorkoutFile(params (Intensity Intensity, int Seconds, Func<int, byte> Hr)[] steps)
    {
        var stream = new MemoryStream();
        var encode = new Encode(ProtocolVersion.V20);
        encode.Open(stream);

        var start = new System.DateTime(2026, 12, 20, 12, 0, 0, DateTimeKind.Utc);
        var fileId = new FileIdMesg();
        fileId.SetType(File.Activity);
        fileId.SetManufacturer(Manufacturer.Garmin);
        fileId.SetTimeCreated(new Dynastream.Fit.DateTime(start));
        encode.Write(fileId);

        var at = 0;
        var meters = 0.0;
        var laps = new List<LapMesg>();
        foreach (var (intensity, seconds, hr) in steps)
        {
            var lapStart = at;
            var lapMeters = meters;
            for (var s = 0; s < seconds; s++, at++)
            {
                var record = new RecordMesg();
                record.SetTimestamp(new Dynastream.Fit.DateTime(start.AddSeconds(at)));
                record.SetHeartRate(hr(s));
                record.SetDistance((float)meters);
                encode.Write(record);
                meters += 2.5;
            }

            var lap = new LapMesg();
            lap.SetStartTime(new Dynastream.Fit.DateTime(start.AddSeconds(lapStart)));
            lap.SetTimestamp(new Dynastream.Fit.DateTime(start.AddSeconds(at - 1)));
            lap.SetTotalTimerTime(seconds);
            lap.SetTotalElapsedTime(seconds);
            lap.SetTotalDistance((float)(meters - lapMeters));
            lap.SetIntensity(intensity);
            laps.Add(lap);
        }

        foreach (var lap in laps) encode.Write(lap);

        var session = new SessionMesg();
        session.SetStartTime(new Dynastream.Fit.DateTime(start));
        session.SetSport(Sport.Running);
        session.SetSubSport(SubSport.Generic);
        session.SetTotalTimerTime(at);
        session.SetTotalElapsedTime(at);
        session.SetTotalDistance((float)meters);
        session.SetAvgHeartRate(150);
        encode.Write(session);

        encode.Close();
        stream.Position = 0;
        return stream;
    }

    [Fact]
    public void The_import_keeps_each_laps_step_and_reads_the_halves_between_warm_up_and_cool_down()
    {
        // 15 min warm-up at 130 bpm, an hour's drift test at 150 then 155
        // bpm, 10 min cool-down at 120 bpm. Read whole, the cool-down pulls
        // the second half down and the warm-up's climb is in the first.
        using var stream = WorkoutFile(
            (Intensity.Warmup, 900, _ => 130),
            (Intensity.Active, 3600, s => (byte)(s < 1800 ? 150 : 155)),
            (Intensity.Cooldown, 600, _ => 120));

        var activity = FitImport.Parse(stream);

        Assert.NotNull(activity);
        Assert.Equal(["warmup", "active", "cooldown"], activity!.Laps.Select(l => l.Intensity));
        Assert.Equal(150, activity.FirstHalfHr!.Value, precision: 0);
        Assert.Equal(155, activity.SecondHalfHr!.Value, precision: 0);
        Assert.InRange(activity.HalvesSeconds!.Value, 3500, 3600);

        // Best efforts still read the whole recording.
        Assert.NotNull(activity.Best2MileSeconds);
    }

    [Theory]
    [InlineData(Intensity.Active, "active")]
    [InlineData(Intensity.Rest, "rest")]
    [InlineData(Intensity.Warmup, "warmup")]
    [InlineData(Intensity.Cooldown, "cooldown")]
    [InlineData(Intensity.Recovery, "recovery")]
    [InlineData(Intensity.Interval, "interval")]
    [InlineData(Intensity.Other, "other")]
    [InlineData(null, null)]
    public void Each_step_kind_is_stored_by_name(Intensity? intensity, string? expected)
    {
        Assert.Equal(expected, FitImport.IntensityName(intensity));
    }
}
