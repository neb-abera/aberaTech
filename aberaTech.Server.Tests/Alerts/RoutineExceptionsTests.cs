using aberaTech.Scheduling.Alerts;
using NodaTime;
using Xunit;

namespace aberaTech.Server.Tests.Alerts;

/// <summary>
/// Exceptions of a routine alarm: a range of dates that rings at another
/// time or not at all, steps that move with the ring, the stamp that stays,
/// the normal time after the range, and the checks on a save. Also the
/// cycles matched by date after the alarm's time changes, which history
/// listed twice before 2026-12-15. Neb asked for exceptions that day: an
/// earlier wake-up for a day or a couple of weeks that returns to normal.
/// </summary>
public sealed class RoutineExceptionsTests
{
    private static readonly DateTimeZone NewYork = DateTimeZoneProviders.Tzdb["America/New_York"];
    private static readonly Duration ThreeHours = Duration.FromHours(3);
    private static readonly Guid Id = Guid.Parse("0D8C6F1E-3F6E-4A53-9D53-8F1B2A7C4D10");
    private static readonly Guid Meds = Guid.Parse("5a1e0000-0000-4000-8000-000000000001");
    private static readonly Guid Beauty = Guid.Parse("5a1e0000-0000-4000-8000-000000000002");
    private static readonly Guid Early = Guid.Parse("e1e10000-0000-4000-8000-000000000001");
    private static readonly Instant LongAgo = Instant.FromUtc(2026, 1, 1, 0, 0);

    /// <summary>Wake up at 06:45 every day, Take medication 5 minutes after, Beauty care 10 after that.</summary>
    private static AlertRoutine WakeUp(params RoutineException[] exceptions) =>
        new(Id, "Wake up", 6, 45, [1, 2, 3, 4, 5, 6, 7], true, 9, LongAgo)
        {
            CreatedAt = LongAgo,
            Steps =
            [
                new AlertRoutineStep(Meds, "Take medication", 5, LongAgo),
                new AlertRoutineStep(Beauty, "Beauty care", 10, LongAgo),
            ],
            Exceptions = exceptions,
        };

    private static RoutineException At(int fromDay, int toDay, int hour, int minute) =>
        new(Early, new LocalDate(2026, 12, fromDay), new LocalDate(2026, 12, toDay), hour, minute);

    private static RoutineException Off(int fromDay, int toDay) =>
        new(Early, new LocalDate(2026, 12, fromDay), new LocalDate(2026, 12, toDay), null, null);

    /// <summary>Local 00:00 on a December 2026 day in New York.</summary>
    private static Instant Midnight(int day) => new LocalDate(2026, 12, day).AtStartOfDayInZone(NewYork).ToInstant();

    private static Instant Local(int day, int hour, int minute) =>
        new LocalDateTime(2026, 12, day, hour, minute).InZoneLeniently(NewYork).ToInstant();

    private static IReadOnlyList<RoutineRing> Plan(AlertRoutine routine, int fromDay, int toDay) =>
        RoutineRings.Plan([routine], NewYork, Midnight(fromDay), Midnight(toDay + 1) - Duration.Epsilon, ThreeHours);

    // ------------------------------------------------------------------ rings

    [Fact]
    public void A_range_rings_at_its_own_time_and_the_day_after_it_ends_rings_at_the_normal_time()
    {
        var rings = Plan(WakeUp(At(16, 17, 5, 30)), 15, 18).Where(ring => ring.StepId is null).ToList();

        Assert.Equal([Local(15, 6, 45), Local(16, 5, 30), Local(17, 5, 30), Local(18, 6, 45)], rings.Select(ring => ring.AlertAt));
    }

    [Fact]
    public void The_steps_keep_their_offsets_and_move_with_the_ring()
    {
        var rings = Plan(WakeUp(At(16, 16, 5, 30)), 16, 16);

        Assert.Equal(
            [(Local(16, 5, 30), (Guid?)null), (Local(16, 5, 35), Meds), (Local(16, 5, 45), Beauty)],
            rings.Select(ring => (ring.AlertAt, ring.StepId)));
    }

    [Fact]
    public void The_key_keeps_the_date_with_the_routines_own_time_so_records_still_find_the_cycle()
    {
        var rings = Plan(WakeUp(At(16, 16, 5, 30)), 16, 16);

        Assert.Equal(
            [
                "routine:0d8c6f1e-3f6e-4a53-9d53-8f1b2a7c4d10:2026-12-16T06:45",
                $"routine:0d8c6f1e-3f6e-4a53-9d53-8f1b2a7c4d10:2026-12-16T06:45:step:{Meds:D}",
                $"routine:0d8c6f1e-3f6e-4a53-9d53-8f1b2a7c4d10:2026-12-16T06:45:step:{Beauty:D}",
            ],
            rings.Select(ring => ring.Key));
    }

    [Fact]
    public void Off_rings_nothing_on_its_dates_the_routine_and_its_steps_alike()
    {
        var rings = Plan(WakeUp(Off(16, 17)), 15, 18);

        Assert.Equal(["2026-12-15", "2026-12-18"], rings.Select(ring => RoutineRings.ParseKey(ring.Key)!.Value.Cycle[..10]).Distinct());
        Assert.Equal(6, rings.Count);
    }

    [Fact]
    public void A_later_time_inside_the_range_is_kept_too()
    {
        var rings = Plan(WakeUp(At(19, 20, 9, 0)), 19, 20).Where(ring => ring.StepId is null);

        Assert.Equal([Local(19, 9, 0), Local(20, 9, 0)], rings.Select(ring => ring.AlertAt));
    }

    [Fact]
    public void An_interval_of_days_takes_the_exception_on_the_dates_it_rings()
    {
        var routine = WakeUp(At(16, 20, 5, 0)) with
        {
            Days = [],
            Repeat = RoutineRepeats.Interval,
            Every = 2,
            Unit = RoutineRepeats.Days,
            StartsOn = new LocalDate(2026, 12, 15),
            Steps = [],
        };

        Assert.Equal(
            [Local(15, 6, 45), Local(17, 5, 0), Local(19, 5, 0), Local(21, 6, 45)],
            Plan(routine, 15, 22).Select(ring => ring.AlertAt));
    }

    [Fact]
    public void An_alarm_every_few_hours_is_off_on_the_dates_of_an_exception_and_rings_around_them()
    {
        var routine = WakeUp(Off(16, 16)) with
        {
            Days = [],
            Repeat = RoutineRepeats.Interval,
            Every = 6,
            Unit = RoutineRepeats.Hours,
            StartsOn = new LocalDate(2026, 12, 1),
            Hour = 0,
            Minute = 0,
            Steps = [],
        };

        var days = Plan(routine, 15, 17).Select(ring => ring.AlertAt.InZone(NewYork).Day).ToList();

        Assert.Equal([15, 15, 15, 15, 17, 17, 17, 17], days);
    }

    [Fact]
    public void A_skipped_wall_clock_time_inside_a_range_rings_at_the_first_time_after_the_gap()
    {
        // Sunday 8 March 2026, New York: 02:00 becomes 03:00.
        var routine = WakeUp(new RoutineException(Early, new LocalDate(2026, 3, 8), new LocalDate(2026, 3, 8), 2, 30)) with { Steps = [] };
        var from = new LocalDate(2026, 3, 8).AtStartOfDayInZone(NewYork).ToInstant();

        var ring = Assert.Single(RoutineRings.Plan([routine], NewYork, from, from + Duration.FromHours(5), ThreeHours));

        Assert.Equal(Instant.FromUtc(2026, 3, 8, 7, 0), ring.AlertAt);
        Assert.EndsWith(":2026-03-08T06:45", ring.Key, StringComparison.Ordinal);
    }

    [Fact]
    public void A_cycle_stamp_finds_the_exception_time_so_Done_Skip_Delay_and_check_offs_land_on_it()
    {
        var routine = WakeUp(At(16, 16, 5, 30));

        Assert.Equal(Local(16, 5, 30), RoutineCompletions.CycleAt(routine, "2026-12-16T06:45", NewYork, Local(15, 12, 0)));
        Assert.Null(RoutineCompletions.CycleAt(routine, "2026-12-16T05:30", NewYork, Local(15, 12, 0)));
        Assert.Null(RoutineCompletions.CycleAt(WakeUp(Off(16, 16)), "2026-12-16T06:45", NewYork, Local(15, 12, 0)));
    }

    [Fact]
    public void A_delay_moves_the_exception_time_and_its_steps_together()
    {
        var routine = WakeUp(At(16, 16, 5, 30));
        var delays = RoutineDelays.ByCycle([new RoutineDelay(Id, "2026-12-16T06:45", 20, Local(16, 5, 30), Local(15, 22, 0))]);

        var rings = RoutineRings.Plan([routine], NewYork, Midnight(16), Midnight(17), ThreeHours, delays: delays);

        Assert.Equal([Local(16, 5, 50), Local(16, 5, 55), Local(16, 6, 5)], rings.Select(ring => ring.AlertAt));
    }

    [Fact]
    public void Done_and_a_check_off_on_an_exception_day_keep_their_rings_from_ringing()
    {
        var routine = WakeUp(At(16, 16, 5, 30));
        var outcomes = RoutineOutcomes.ByCycle(
            [new RoutineOutcome(Id, "2026-12-16T06:45", RoutineOutcomes.DoneStatus, "Wake up", Local(16, 5, 30), Local(16, 5, 20), null)]);
        var completed = new HashSet<string>(StringComparer.Ordinal) { RoutineRings.StepKey(Id, "2026-12-16T06:45", Meds) };

        // The check-off alone keys on the exception day's stamp: the ring and
        // the open step still ring.
        var checkedOff = RoutineRings.Plan([routine], NewYork, Midnight(16), Midnight(17), ThreeHours, completed, null);
        Assert.Equal([null, Beauty], checkedOff.Select(ring => ring.StepId));

        // Done on that stamp silences the ring and its open step too (Neb,
        // 2026-12-23: done with it as is).
        var rings = RoutineRings.Plan([routine], NewYork, Midnight(16), Midnight(17), ThreeHours, completed, outcomes);
        Assert.Empty(rings);
    }

    // ------------------------------------------------------------------ cycles matched by date

    /// <summary>The 14 days before 15 December, 07:00 then from the 12th 06:45.</summary>
    private static (AlertRoutine Routine, List<RoutineCompletion> Completions, Instant Now) MovedFromSevenToSixFortyFive()
    {
        var routine = WakeUp() with { CreatedAt = Midnight(1) };
        var now = Local(15, 6, 0);
        var completions = new List<RoutineCompletion>();
        for (var day = 1; day <= 14; day++)
        {
            var (hour, minute) = day < 12 ? (7, 0) : (6, 45);
            var cycle = $"2026-12-{day:00}T{hour:00}:{minute:00}";
            var ring = Local(day, hour, minute);
            // Medication every day, beauty care on even days.
            completions.Add(new RoutineCompletion(Guid.NewGuid(), Id, Meds, cycle, "Wake up", "Take medication", ring, ring + Duration.FromMinutes(5), ring + Duration.FromMinutes(6), null, false));
            if (day % 2 == 0)
            {
                completions.Add(new RoutineCompletion(Guid.NewGuid(), Id, Beauty, cycle, "Wake up", "Beauty care", ring, ring + Duration.FromMinutes(15), ring + Duration.FromMinutes(16), null, false));
            }
        }

        return (routine, completions, now);
    }

    [Fact]
    public void History_lists_each_day_once_after_the_alarm_moved_from_7_to_6_45_with_every_check_off_on_its_day()
    {
        var (routine, completions, now) = MovedFromSevenToSixFortyFive();

        var history = RoutineCompletions.History([routine], completions, new Dictionary<string, AlertAcknowledgement>(), NewYork, now);

        Assert.Equal(14, history.Cycles.Count);
        Assert.Equal(14, history.Cycles.Select(cycle => cycle.At.Date).Distinct().Count());
        Assert.All(history.Cycles, cycle => Assert.EndsWith("T06:45", cycle.Cycle, StringComparison.Ordinal));
        var steps = history.Cycles.SelectMany(cycle => cycle.Steps).ToList();
        Assert.Equal(28, steps.Count);
        Assert.Equal(21, steps.Count(step => step.Completion is not null));
    }

    [Fact]
    public void History_shows_a_past_cycle_at_the_time_it_rang_not_the_current_time()
    {
        var (routine, completions, now) = MovedFromSevenToSixFortyFive();

        var history = RoutineCompletions.History([routine], completions, new Dictionary<string, AlertAcknowledgement>(), NewYork, now);

        var first = history.Cycles.Single(cycle => cycle.Cycle == "2026-12-01T06:45");
        Assert.Equal(Local(1, 7, 0), Instant.FromDateTimeOffset(first.At));
        Assert.Equal(Local(1, 7, 5), Instant.FromDateTimeOffset(first.Steps[0].At));
        var moved = history.Cycles.Single(cycle => cycle.Cycle == "2026-12-13T06:45");
        Assert.Equal(Local(13, 6, 45), Instant.FromDateTimeOffset(moved.At));
    }

    [Fact]
    public void History_keeps_the_stop_of_a_ring_saved_under_the_old_time()
    {
        var (routine, completions, now) = MovedFromSevenToSixFortyFive();
        var key = RoutineRings.Key(Id, new LocalDateTime(2026, 12, 3, 7, 0));
        var stops = new Dictionary<string, AlertAcknowledgement> { [key] = new(Local(3, 7, 1), "phone") };

        var history = RoutineCompletions.History([routine], completions, stops, NewYork, now);

        Assert.Equal(Local(3, 7, 1), Instant.FromDateTimeOffset(history.Cycles.Single(cycle => cycle.Cycle == "2026-12-03T06:45").AcknowledgedAt!.Value));
    }

    [Fact]
    public void History_lists_an_exception_day_at_the_exception_time_and_no_cycle_on_an_off_day()
    {
        var routine = WakeUp(At(10, 10, 5, 30), Off(12, 12) with { Id = Guid.NewGuid() }) with { CreatedAt = Midnight(1) };

        var history = RoutineCompletions.History([routine], [], new Dictionary<string, AlertAcknowledgement>(), NewYork, Local(14, 0, 0));

        Assert.Equal(Local(10, 5, 30), Instant.FromDateTimeOffset(history.Cycles.Single(cycle => cycle.Cycle == "2026-12-10T06:45").At));
        Assert.DoesNotContain(history.Cycles, cycle => cycle.Cycle.StartsWith("2026-12-12", StringComparison.Ordinal));
    }

    [Fact]
    public void A_check_off_saved_under_the_old_time_still_keeps_todays_step_from_ringing()
    {
        var routine = WakeUp();
        var canonical = RoutineRings.Canonical([routine]);
        var saved = RoutineRings.StepKey(Id, canonical(Id, "2026-12-16T07:00"), Meds);

        var rings = RoutineRings.Plan([routine], NewYork, Midnight(16), Midnight(17), ThreeHours, new HashSet<string> { saved });

        Assert.DoesNotContain(rings, ring => ring.StepId == Meds);
    }

    [Fact]
    public void Only_a_routine_that_keeps_clock_time_has_its_stamps_renamed()
    {
        var hourly = WakeUp() with { Repeat = RoutineRepeats.Interval, Unit = RoutineRepeats.Hours, Every = 3, Days = [], StartsOn = new LocalDate(2026, 12, 1) };
        var once = WakeUp() with { Days = [] };

        Assert.Equal("2026-12-16T06:45", RoutineRings.Canonical(WakeUp(), "2026-12-16T07:00"));
        Assert.Equal("2026-12-16T07:00", RoutineRings.Canonical(hourly, "2026-12-16T07:00"));
        Assert.Equal("2026-12-16T07:00", RoutineRings.Canonical(once, "2026-12-16T07:00"));
        Assert.Equal("not a stamp", RoutineRings.Canonical(WakeUp(), "not a stamp"));
    }

    [Fact]
    public void Two_outcomes_for_one_date_keep_the_one_saved_last()
    {
        var canonical = RoutineRings.Canonical([WakeUp()]);
        RoutineOutcome[] outcomes =
        [
            new(Id, "2026-12-16T07:00", RoutineOutcomes.SkippedStatus, "Wake up", Local(16, 7, 0), Local(15, 20, 0), null),
            new(Id, "2026-12-16T06:45", RoutineOutcomes.DoneStatus, "Wake up", Local(16, 6, 45), Local(16, 6, 40), null),
        ];

        var byCycle = RoutineOutcomes.ByCycle(outcomes, canonical);

        Assert.Equal(RoutineOutcomes.DoneStatus, Assert.Single(byCycle).Value.Status);
    }

    // ------------------------------------------------------------------ the checks on a save

    private static readonly Instant SavedAt = Local(15, 12, 0);

    private static RoutineRequest Request(IReadOnlyList<RoutineExceptionRequest?>? exceptions, int[]? days = null) =>
        new("Wake up", 6, 45, days ?? [1, 2, 3, 4, 5, 6, 7], true, 9, Exceptions: exceptions);

    private static (Dictionary<string, string[]> Errors, AlertRoutine? Valid) Validate(
        IReadOnlyList<RoutineExceptionRequest?>? exceptions, int[]? days = null, AlertRoutine? saved = null) =>
        AlertRoutines.Validate(Id, Request(exceptions, days), whole: true, SavedAt, saved);

    [Fact]
    public void A_save_stores_its_ranges_sorted_with_the_ids_it_sent()
    {
        var later = Guid.NewGuid();

        var (errors, valid) = Validate(
        [
            new(later, "2026-12-24", "2026-12-26", null, null, Off: true),
            new(Early, "2026-12-16", "2026-12-17", 5, 30),
        ]);

        Assert.Empty(errors);
        Assert.Equal(
            [At(16, 17, 5, 30), new RoutineException(later, new LocalDate(2026, 12, 24), new LocalDate(2026, 12, 26), null, null)],
            valid!.Exceptions);
    }

    [Fact]
    public void A_save_with_no_exceptions_keeps_the_stored_ones_and_an_empty_list_removes_them()
    {
        var saved = WakeUp(At(16, 17, 5, 30));

        Assert.Equal(saved.Exceptions, Validate(null, saved: saved).Valid!.Exceptions);
        Assert.Empty(Validate([], saved: saved).Valid!.Exceptions);
    }

    [Fact]
    public void A_range_that_ended_more_than_16_days_ago_is_dropped_on_save_and_a_recent_one_kept_for_history()
    {
        var (_, valid) = Validate(
        [
            new(Guid.NewGuid(), "2026-11-20", "2026-11-28", 5, 0),
            new(Early, "2026-12-01", "2026-12-02", 5, 0),
        ]);

        Assert.Equal([new LocalDate(2026, 12, 1)], valid!.Exceptions.Select(exception => exception.From));
    }

    public static TheoryData<string, RoutineExceptionRequest, string> Wrong() => new()
    {
        { "no from", new(null, null, "2026-12-17", 5, 30), "exceptions[0].from" },
        { "no to", new(null, "2026-12-16", "next week", 5, 30), "exceptions[0].to" },
        { "to before from", new(null, "2026-12-17", "2026-12-16", 5, 30), "exceptions[0].to" },
        { "over 366 dates", new(null, "2026-12-16", "2027-12-17", 5, 30), "exceptions[0].to" },
        { "no time", new(null, "2026-12-16", "2026-12-17", null, null), "exceptions[0].hour" },
        { "hour 24", new(null, "2026-12-16", "2026-12-17", 24, 0), "exceptions[0].hour" },
        { "minute 60", new(null, "2026-12-16", "2026-12-17", 5, 60), "exceptions[0].minute" },
        { "off with a time", new(null, "2026-12-16", "2026-12-17", 5, 30, Off: true), "exceptions[0].hour" },
    };

    [Theory]
    [MemberData(nameof(Wrong))]
    public void A_wrong_range_is_refused_under_its_own_field(string name, RoutineExceptionRequest exception, string field)
    {
        var (errors, valid) = Validate([exception]);

        Assert.Null(valid);
        Assert.True(errors.ContainsKey(field), $"{name}: {string.Join(", ", errors.Keys)}");
    }

    [Fact]
    public void A_whole_year_from_the_first_day_is_allowed()
    {
        Assert.Empty(Validate([new(null, "2026-12-16", "2027-12-15", 5, 30)]).Errors);
    }

    [Fact]
    public void Overlapping_ranges_are_refused_and_ranges_that_touch_are_not()
    {
        var (errors, _) = Validate([new(null, "2026-12-16", "2026-12-20", 5, 30), new(null, "2026-12-20", "2026-12-22", null, null, Off: true)]);
        Assert.Contains("same day", Assert.Single(errors["exceptions"]), StringComparison.Ordinal);

        Assert.Empty(Validate([new(null, "2026-12-16", "2026-12-19", 5, 30), new(null, "2026-12-20", "2026-12-22", null, null, Off: true)]).Errors);
    }

    [Fact]
    public void An_alarm_that_rings_once_takes_no_exceptions()
    {
        var (errors, _) = Validate([new(null, "2026-12-16", "2026-12-16", 5, 30)], days: []);

        Assert.True(errors.ContainsKey("exceptions"));
    }

    [Fact]
    public void An_alarm_every_few_minutes_takes_off_only()
    {
        RoutineRequest Every(RoutineExceptionRequest exception) =>
            new("Water", 6, 45, [], true, 9, Repeat: RoutineRepeats.Interval, Every: 90, Unit: RoutineRepeats.Minutes,
                StartsOn: "2026-12-01", Exceptions: [exception]);

        Assert.True(AlertRoutines.Validate(Id, Every(new(null, "2026-12-16", "2026-12-16", 5, 30)), true, SavedAt).Errors.ContainsKey("exceptions[0].off"));
        Assert.Empty(AlertRoutines.Validate(Id, Every(new(null, "2026-12-16", "2026-12-16", null, null, Off: true)), true, SavedAt).Errors);
    }

    [Fact]
    public void At_most_20_exceptions_and_each_id_once()
    {
        var many = Enumerable.Range(0, 21)
            .Select(day => (RoutineExceptionRequest?)new RoutineExceptionRequest(null, $"2027-01-{day + 1:00}", $"2027-01-{day + 1:00}", 5, 0))
            .ToList();
        Assert.True(Validate(many).Errors.ContainsKey("exceptions"));

        var twice = Validate([new(Early, "2026-12-16", "2026-12-16", 5, 0), new(Early, "2026-12-18", "2026-12-18", 5, 0)]);
        Assert.Equal(["Each exception id once."], twice.Errors["exceptions"]);
    }
}
