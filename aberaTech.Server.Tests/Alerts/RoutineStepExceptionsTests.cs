using aberaTech.Scheduling.Alerts;
using NodaTime;
using Xunit;

namespace aberaTech.Server.Tests.Alerts;

/// <summary>
/// A change to one step of a routine alarm, a change that ends at a time on
/// its last date, and the span a change was entered as. The rules are the
/// phone's (AlarmCore RoutineException.swift, suite StepAndSpanExceptionTests).
/// Neb asked on 2026-12-17 to mark one sub-alarm with a change as well as the
/// whole alarm.
/// </summary>
public sealed class RoutineStepExceptionsTests
{
    private static readonly DateTimeZone NewYork = DateTimeZoneProviders.Tzdb["America/New_York"];
    private static readonly Duration ThreeHours = Duration.FromHours(3);
    private static readonly Guid Id = Guid.Parse("0D8C6F1E-3F6E-4A53-9D53-8F1B2A7C4D10");
    private static readonly Guid Meds = Guid.Parse("5a1e0000-0000-4000-8000-000000000001");
    private static readonly Guid Beauty = Guid.Parse("5a1e0000-0000-4000-8000-000000000002");
    private static readonly Guid Early = Guid.Parse("e1e10000-0000-4000-8000-000000000001");
    private static readonly Guid Second = Guid.Parse("e1e10000-0000-4000-8000-000000000002");
    private static readonly Instant LongAgo = Instant.FromUtc(2026, 1, 1, 0, 0);
    private static readonly Instant SavedAt = Local(15, 12, 0);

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

    private static RoutineException Whole(int fromDay, int toDay, int hour, int minute) =>
        new(Early, new LocalDate(2026, 12, fromDay), new LocalDate(2026, 12, toDay), hour, minute);

    private static RoutineException Step(Guid step, int fromDay, int toDay, int? offsetMinutes, Guid? id = null) =>
        new(id ?? Second, new LocalDate(2026, 12, fromDay), new LocalDate(2026, 12, toDay), null, null)
        {
            StepId = step,
            OffsetMinutes = offsetMinutes,
        };

    private static Instant Midnight(int day) => new LocalDate(2026, 12, day).AtStartOfDayInZone(NewYork).ToInstant();

    private static Instant Local(int day, int hour, int minute) =>
        new LocalDateTime(2026, 12, day, hour, minute).InZoneLeniently(NewYork).ToInstant();

    private static IReadOnlyList<RoutineRing> Plan(AlertRoutine routine, int fromDay, int toDay) =>
        RoutineRings.Plan([routine], NewYork, Midnight(fromDay), Midnight(toDay + 1) - Duration.Epsilon, ThreeHours);

    private static IReadOnlyList<RoutineRing> Day(AlertRoutine routine, int day) => Plan(routine, day, day);

    // ------------------------------------------------------------------ rings

    [Fact]
    public void A_step_change_moves_that_step_alone_and_the_ring_stays()
    {
        var routine = WakeUp(Step(Meds, 17, 18, 20));

        Assert.Equal(
            [(Local(17, 6, 45), (Guid?)null), (Local(17, 7, 5), Meds), (Local(17, 7, 15), Beauty)],
            Day(routine, 17).Select(ring => (ring.AlertAt, ring.StepId)));
        // The day after the range rings as saved.
        Assert.Equal(
            [Local(19, 6, 45), Local(19, 6, 50), Local(19, 7, 0)],
            Day(routine, 19).Select(ring => ring.AlertAt));
    }

    [Fact]
    public void A_step_change_can_turn_the_step_off_and_the_later_steps_count_without_it()
    {
        var change = Step(Meds, 17, 17, null);
        Assert.True(change.Off);
        var routine = WakeUp(change);

        var rings = Day(routine, 17);

        Assert.Equal([(Guid?)null, Beauty], rings.Select(ring => ring.StepId));
        // Beauty care's 10 minutes count from the ring, since the step before it is off.
        Assert.Equal(Local(17, 6, 55), rings[1].AlertAt);
        Assert.Equal(RoutineRings.StepKey(Id, "2026-12-17T06:45", Beauty), rings[1].Key);
        Assert.Equal(3, Day(routine, 18).Count);
    }

    [Fact]
    public void A_step_change_leaves_the_ring_of_the_alarm_alone()
    {
        var routine = WakeUp(Step(Meds, 17, 20, null));

        Assert.Equal(Local(17, 6, 45), Day(routine, 17).First(ring => ring.StepId is null).AlertAt);
    }

    [Fact]
    public void A_change_until_a_time_covers_the_rings_planned_before_it_on_the_last_date()
    {
        var change = Whole(17, 18, 5, 30) with { UntilTime = new LocalTime(6, 0) };

        Assert.Equal(Local(17, 5, 30), Day(WakeUp(change), 17)[0].AlertAt);
        // 06:45 on the last date is after 06:00, so it rings at its own time.
        Assert.Equal(Local(18, 6, 45), Day(WakeUp(change), 18)[0].AlertAt);
        Assert.Equal(Local(18, 5, 30), Day(WakeUp(change with { UntilTime = new LocalTime(7, 0) }), 18)[0].AlertAt);
    }

    [Fact]
    public void A_step_change_until_a_time_reads_the_cycles_planned_time()
    {
        var change = Step(Meds, 17, 18, 20) with { UntilTime = new LocalTime(6, 45) };

        Assert.Equal(Local(17, 7, 5), Day(WakeUp(change), 17)[1].AlertAt);
        // The cycle is planned at 06:45, not before 06:45.
        Assert.Equal(Local(18, 6, 50), Day(WakeUp(change), 18)[1].AlertAt);
    }

    [Fact]
    public void A_whole_change_and_a_step_change_on_the_same_dates_both_apply()
    {
        var routine = WakeUp(Whole(17, 18, 5, 30), Step(Meds, 17, 18, 0));

        Assert.Equal(
            [Local(17, 5, 30), Local(17, 5, 30), Local(17, 5, 40)],
            Day(routine, 17).Select(ring => ring.AlertAt));
    }

    [Fact]
    public void A_whole_change_ignores_step_changes_when_it_moves_the_ring()
    {
        Assert.Equal(Whole(17, 18, 5, 30), WakeUp(Step(Meds, 17, 18, null), Whole(17, 18, 5, 30)).ExceptionOn(new LocalDate(2026, 12, 17).At(new LocalTime(6, 45))));
    }

    [Fact]
    public void An_alarm_every_few_hours_takes_a_step_change()
    {
        var routine = WakeUp(Step(Meds, 17, 17, 30)) with
        {
            Days = [],
            Repeat = RoutineRepeats.Interval,
            Every = 6,
            Unit = RoutineRepeats.Hours,
            StartsOn = new LocalDate(2026, 12, 1),
        };

        var rings = Day(routine, 17).Where(ring => ring.StepId == Meds).Select(ring => ring.AlertAt);

        Assert.Equal([Local(17, 1, 15), Local(17, 7, 15), Local(17, 13, 15), Local(17, 19, 15)], rings);
    }

    [Fact]
    public void History_lists_the_step_at_its_changed_time_and_leaves_an_off_step_out()
    {
        var routine = WakeUp(Step(Meds, 16, 16, 20), Step(Beauty, 16, 16, null, Early));
        var now = Local(16, 12, 0);

        var history = RoutineCompletions.History([routine], [], new Dictionary<string, AlertAcknowledgement>(), NewYork, now);
        var today = history.Cycles.Single(cycle => cycle.Cycle == "2026-12-16T06:45");

        Assert.Equal([(Meds, Local(16, 7, 5))], today.Steps.Select(step => (step.StepId, Instant.FromDateTimeOffset(step.At))));
    }

    [Fact]
    public void A_delay_moves_a_changed_step_with_its_cycle()
    {
        var routine = WakeUp(Step(Meds, 17, 17, 20));

        var rings = RoutineDelays.CycleRings(routine, "2026-12-17T06:45", Local(17, 6, 45), Duration.FromMinutes(30)).ToList();

        Assert.Equal([Local(17, 7, 15), Local(17, 7, 35), Local(17, 7, 45)], rings.Select(ring => ring.At));
    }

    // ------------------------------------------------------------------ the checks on a save

    private static RoutineRequest Request(IReadOnlyList<RoutineExceptionRequest?>? exceptions, string repeat = RoutineRepeats.Weekdays) =>
        repeat == RoutineRepeats.Weekdays
            ? new("Wake up", 6, 45, [1, 2, 3, 4, 5, 6, 7], true, 9, Steps(), Exceptions: exceptions)
            : new("Wake up", 6, 45, [], true, 9, Steps(), Repeat: RoutineRepeats.Interval, Every: 90, Unit: RoutineRepeats.Minutes,
                StartsOn: "2026-12-01", Exceptions: exceptions);

    private static IReadOnlyList<RoutineStepRequest?> Steps() =>
        [new RoutineStepRequest(Meds, "Take medication", 5), new RoutineStepRequest(Beauty, "Beauty care", 10)];

    private static (Dictionary<string, string[]> Errors, AlertRoutine? Valid) Validate(
        IReadOnlyList<RoutineExceptionRequest?>? exceptions, string repeat = RoutineRepeats.Weekdays) =>
        AlertRoutines.Validate(Id, Request(exceptions, repeat), whole: true, SavedAt);

    [Fact]
    public void A_save_keeps_every_new_field()
    {
        var (errors, valid) = Validate(
        [
            new(Second, "2026-12-17", "2026-12-19", null, null, StepId: Meds, OffsetMinutes: 15, UntilTime: "07:00",
                Span: new RoutineSpanRequest(3, RoutineSpans.Days)),
            new(Early, "2026-12-17", "2026-12-17", null, null, Off: true, StepId: Beauty),
        ]);

        Assert.Empty(errors);
        var step = valid!.Exceptions.Single(exception => exception.Id == Second);
        Assert.Equal(Meds, step.StepId);
        Assert.Equal(15, step.OffsetMinutes);
        Assert.Equal(new LocalTime(7, 0), step.UntilTime);
        Assert.Equal(new RoutineExceptionSpan(3, RoutineSpans.Days), step.Span);
        Assert.False(step.Off);
        Assert.True(valid.Exceptions.Single(exception => exception.Id == Early).Off);
    }

    [Fact]
    public void A_step_change_with_no_offset_and_no_off_is_off_as_the_phone_reads_it()
    {
        var (errors, valid) = Validate([new(Second, "2026-12-17", "2026-12-17", null, null, StepId: Meds)]);

        Assert.Empty(errors);
        Assert.True(Assert.Single(valid!.Exceptions).Off);
    }

    [Fact]
    public void An_older_phone_that_sends_none_of_the_new_fields_still_saves_a_whole_change()
    {
        var (errors, valid) = Validate([new(Early, "2026-12-17", "2026-12-17", 5, 30)]);

        Assert.Empty(errors);
        var exception = Assert.Single(valid!.Exceptions);
        Assert.Null(exception.StepId);
        Assert.Null(exception.UntilTime);
        Assert.Null(exception.Span);
    }

    public static TheoryData<string, RoutineExceptionRequest, string> Wrong() => new()
    {
        { "a step the alarm lacks", new(null, "2026-12-17", "2026-12-17", null, null, StepId: Guid.NewGuid()), "exceptions[0].stepId" },
        { "a step with a time", new(null, "2026-12-17", "2026-12-17", 5, 30, StepId: Meds, OffsetMinutes: 5), "exceptions[0].hour" },
        { "an offset over a day", new(null, "2026-12-17", "2026-12-17", null, null, StepId: Meds, OffsetMinutes: 1441), "exceptions[0].offsetMinutes" },
        { "a negative offset", new(null, "2026-12-17", "2026-12-17", null, null, StepId: Meds, OffsetMinutes: -1), "exceptions[0].offsetMinutes" },
        { "off with an offset", new(null, "2026-12-17", "2026-12-17", null, null, Off: true, StepId: Meds, OffsetMinutes: 5), "exceptions[0].offsetMinutes" },
        { "on with no offset", new(null, "2026-12-17", "2026-12-17", null, null, Off: false, StepId: Meds), "exceptions[0].offsetMinutes" },
        { "an offset on the whole alarm", new(null, "2026-12-17", "2026-12-17", 5, 30, OffsetMinutes: 5), "exceptions[0].offsetMinutes" },
        { "an until time that is not one", new(null, "2026-12-17", "2026-12-17", 5, 30, UntilTime: "7am"), "exceptions[0].untilTime" },
        { "until 24:00", new(null, "2026-12-17", "2026-12-17", 5, 30, UntilTime: "24:00"), "exceptions[0].untilTime" },
        { "a span of none", new(null, "2026-12-17", "2026-12-17", 5, 30, Span: new RoutineSpanRequest(0, RoutineSpans.Rings)), "exceptions[0].span" },
        { "a span over 366", new(null, "2026-12-17", "2026-12-17", 5, 30, Span: new RoutineSpanRequest(367, RoutineSpans.Days)), "exceptions[0].span" },
        { "a span in months", new(null, "2026-12-17", "2026-12-17", 5, 30, Span: new RoutineSpanRequest(2, "months")), "exceptions[0].span" },
    };

    [Theory]
    [MemberData(nameof(Wrong))]
    public void A_wrong_field_is_refused_by_its_name(string name, RoutineExceptionRequest exception, string field)
    {
        var (errors, valid) = Validate([exception]);

        Assert.Null(valid);
        Assert.True(errors.ContainsKey(field), $"{name}: {string.Join(", ", errors.Keys)}");
    }

    [Fact]
    public void A_step_change_and_a_whole_change_on_the_same_days_do_not_clash_and_two_changes_to_one_step_do()
    {
        RoutineExceptionRequest StepChange(string from, string to) => new(null, from, to, null, null, StepId: Meds, OffsetMinutes: 0);

        Assert.Empty(Validate([new(null, "2026-12-17", "2026-12-18", 5, 30), StepChange("2026-12-17", "2026-12-18")]).Errors);
        Assert.Empty(Validate(
        [
            StepChange("2026-12-17", "2026-12-18"),
            new(null, "2026-12-17", "2026-12-18", null, null, StepId: Beauty, OffsetMinutes: 1),
        ]).Errors);
        Assert.Contains(
            "same day",
            Assert.Single(Validate([StepChange("2026-12-17", "2026-12-18"), StepChange("2026-12-18", "2026-12-19")]).Errors["exceptions"]),
            StringComparison.Ordinal);
    }

    [Fact]
    public void An_alarm_every_few_minutes_takes_step_changes_and_whole_changes_off_only()
    {
        Assert.Empty(Validate(
            [new(null, "2026-12-17", "2026-12-17", null, null, StepId: Meds, OffsetMinutes: 20)], RoutineRepeats.Interval).Errors);
        Assert.Empty(Validate([new(null, "2026-12-17", "2026-12-17", null, null, Off: true)], RoutineRepeats.Interval).Errors);
        Assert.True(Validate([new(null, "2026-12-17", "2026-12-17", 5, 30)], RoutineRepeats.Interval).Errors.ContainsKey("exceptions[0].off"));
    }

    [Fact]
    public void A_save_of_the_steps_alone_drops_the_changes_to_steps_it_removed()
    {
        var saved = WakeUp(Step(Meds, 17, 17, null), Step(Beauty, 18, 18, 1, Early));
        var request = new RoutineRequest("Wake up", 6, 45, [1, 2, 3, 4, 5, 6, 7], true, 9, [new RoutineStepRequest(Beauty, "Beauty care", 10)]);

        var (errors, valid) = AlertRoutines.Validate(Id, request, whole: true, SavedAt, saved);

        Assert.Empty(errors);
        Assert.Equal([Beauty], valid!.Exceptions.Select(exception => exception.StepId));
    }
}
