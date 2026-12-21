using aberaTech.Scheduling.Alerts;
using NodaTime;
using Xunit;

namespace aberaTech.Server.Tests.Alerts;

/// <summary>
/// History heads a delayed ring with the time it rang. On 2026-12-21 Neb
/// delayed his 07:30 wake up by an hour and skipped it. The Day tab said
/// 08:30, and the phone's History said 07:30, because history ignored delays.
/// </summary>
public sealed class RoutineHistoryDelayTests
{
    private static readonly DateTimeZone NewYork = DateTimeZoneProviders.Tzdb["America/New_York"];
    private static readonly Guid Id = Guid.Parse("0D8C6F1E-3F6E-4A53-9D53-8F1B2A7C4D21");
    private static readonly Guid Wash = Guid.Parse("5a1e0000-0000-4000-8000-000000000021");
    private static readonly Instant LongAgo = Instant.FromUtc(2026, 1, 1, 0, 0);
    private const string Cycle = "2026-12-21T07:30";

    private static AlertRoutine WakeUp() =>
        new(Id, "wake up", 7, 30, [1, 2, 3, 4, 5, 6, 7], true, 9, LongAgo)
        {
            CreatedAt = LongAgo,
            Steps = [new AlertRoutineStep(Wash, "Wash face", 5, LongAgo)],
        };

    private static Instant Local(int hour, int minute) =>
        new LocalDateTime(2026, 12, 21, hour, minute).InZoneLeniently(NewYork).ToInstant();

    private static readonly RoutineDelay HourLate = new(Id, Cycle, 60, Local(7, 30), Local(7, 0));

    private static HistoryCycleView Today(HistoryView history) =>
        Assert.Single(history.Cycles, cycle => cycle.Cycle == Cycle);

    [Fact]
    public void A_delayed_skipped_ring_is_listed_at_its_delayed_time()
    {
        var skipped = new RoutineOutcome(Id, Cycle, RoutineOutcomes.SkippedStatus, "wake up", Local(7, 30), Local(7, 5), null);

        var history = RoutineCompletions.History(
            [WakeUp()], [], new Dictionary<string, AlertAcknowledgement>(), NewYork, Local(10, 0), [skipped], [HourLate]);

        var today = Today(history);
        Assert.Equal(Local(8, 30).ToDateTimeOffset(), today.At);
        Assert.Equal(Local(8, 35).ToDateTimeOffset(), Assert.Single(today.Steps).At);
    }

    [Fact]
    public void A_delayed_ring_with_a_check_off_is_listed_at_its_delayed_time()
    {
        var done = new RoutineCompletion(
            Guid.NewGuid(), Id, Wash, Cycle, "wake up", "Wash face", Local(7, 30), Local(8, 35), Local(8, 36), null, false);

        var history = RoutineCompletions.History(
            [WakeUp()], [done], new Dictionary<string, AlertAcknowledgement>(), NewYork, Local(10, 0), [], [HourLate]);

        Assert.Equal(Local(8, 30).ToDateTimeOffset(), Today(history).At);
    }

    [Fact]
    public void A_ring_with_no_delay_keeps_its_own_time()
    {
        var history = RoutineCompletions.History(
            [WakeUp()], [], new Dictionary<string, AlertAcknowledgement>(), NewYork, Local(10, 0), [], [HourLate with { Cycle = "2026-12-20T07:30" }]);

        Assert.Equal(Local(7, 30).ToDateTimeOffset(), Today(history).At);
    }
}
