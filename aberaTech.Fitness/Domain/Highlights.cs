using System.Globalization;
using NodaTime;

namespace aberaTech.Fitness.Domain;

/// <summary>One thing the data says, with its evidence.</summary>
/// <param name="Kind">Stable key. <see cref="Takeaways"/> holds the full list, in order of importance.</param>
/// <param name="Headline">The claim, short enough for a card.</param>
/// <param name="Evidence">The numbers behind it, so the claim is checkable.</param>
/// <param name="Positive">Whether this is progress or a warning.</param>
public sealed record Highlight(string Kind, string Headline, string Evidence, bool Positive);

/// <summary>Endurance minutes on one day.</summary>
public sealed record DayMinutes(LocalDate Date, double Minutes);

/// <summary>A dated one-rep-max estimate for one exercise.</summary>
public sealed record E1RmPoint(LocalDate Date, string Exercise, double E1Rm);

/// <summary>What moved, which way, with the numbers attached.</summary>
/// <remarks>
/// Each highlight fires on a measurable change and carries its evidence.
/// Every comparison is with his own recent training. Until 2026-12-29 volume
/// was scored against a 160 minute default nobody had set, and a lift against
/// its best of any date, so a squat that had gained for a month read as down
/// from April.
/// </remarks>
public static class Highlights
{
    /// <summary>Fractional pace change below which two months are treated as equal.</summary>
    private const double AerobicNoiseFloor = 0.02;

    /// <summary>
    /// How recent a lift session has to be for its best or its slide to be news.
    /// On 2026-11-04 the digest called April's deadlift a new PR, because no
    /// deadlift had been logged since.
    /// </summary>
    public const int RecentDays = 14;

    /// <summary>Days before the latest session a lift is compared with: 12 weeks.</summary>
    public const int StrengthWindowDays = 84;

    /// <summary>Days in each of the two blocks the volume rules compare.</summary>
    public const int VolumeWindowDays = 28;

    /// <summary>Days with no run or ruck after which the gap is the finding.</summary>
    public const int VolumeGapDays = 14;

    /// <summary>Fractional rise over the block before that counts as volume up.</summary>
    public const double VolumeRise = 0.10;

    /// <summary>Fractional fall over the block before that counts as volume down.</summary>
    public const double VolumeFall = 0.20;

    /// <summary>Training days the earlier block needs before a percentage of it means anything.</summary>
    public const int VolumeMinimumDays = 4;

    /// <param name="dailyMinutes">One entry a day, oldest first, ending today.</param>
    /// <param name="today">
    /// When given, only what happened lately is reported: a lift session or a
    /// month of runs older than that says nothing new. Tests of the rules
    /// alone leave it out.
    /// </param>
    public static IReadOnlyList<Highlight> Build(
        IReadOnlyList<MonthlyAerobicPoint> aerobicTrend,
        IReadOnlyList<DayMinutes> dailyMinutes,
        IReadOnlyList<E1RmPoint> e1RmHistory,
        LocalDate? today = null)
    {
        var highlights = new List<Highlight>();

        if (today is { } day)
        {
            // A month counts while it is this month or last month.
            var lastMonth = day.PlusMonths(-1);
            if (aerobicTrend.Count > 0
                && !((aerobicTrend[^1].Year == day.Year && aerobicTrend[^1].Month == day.Month)
                     || (aerobicTrend[^1].Year == lastMonth.Year && aerobicTrend[^1].Month == lastMonth.Month)))
            {
                aerobicTrend = [];
            }

            e1RmHistory = e1RmHistory
                .GroupBy(p => p.Exercise)
                .Where(g => g.Max(p => p.Date) >= day.PlusDays(-RecentDays))
                .SelectMany(g => g)
                .ToArray();
        }

        AddAerobic(highlights, aerobicTrend);
        AddVolume(highlights, dailyMinutes);
        AddStrength(highlights, e1RmHistory);

        return highlights;
    }

    private static void AddAerobic(List<Highlight> highlights, IReadOnlyList<MonthlyAerobicPoint> trend)
    {
        // Compare the two most recent months that actually contain runs.
        if (trend.Count < 2) return;

        var last = trend[^1];
        var previous = trend[^2];
        var change = (previous.MedianNormalizedSecPerKm - last.MedianNormalizedSecPerKm)
                     / previous.MedianNormalizedSecPerKm;

        if (Math.Abs(change) < AerobicNoiseFloor) return;

        var evidence =
            $"Easy pace at the same heart rate: {Pace(previous.MedianNormalizedSecPerKm)}/km over {previous.RunCount} runs, " +
            $"then {Pace(last.MedianNormalizedSecPerKm)}/km over {last.RunCount}.";

        // A treadmill month's pace is the belt's reading; say so next to the number.
        if (last.IndoorRuns * 2 > last.RunCount)
        {
            evidence += $" {last.IndoorRuns} of the latest month's runs were on a treadmill, whose distance is an estimate.";
        }

        highlights.Add(change > 0
            ? new Highlight("aerobic-gain",
                $"Aerobic base up {Format.Percent(change)} month over month", evidence, Positive: true)
            : new Highlight("aerobic-loss",
                $"Aerobic base down {Format.Percent(Math.Abs(change))} month over month", evidence, Positive: false));
    }

    private static void AddVolume(List<Highlight> highlights, IReadOnlyList<DayMinutes> days)
    {
        if (days.LastOrDefault(d => d.Minutes > 0) is not { } last) return;

        var idle = Period.Between(last.Date, days[^1].Date, PeriodUnits.Days).Days;
        if (idle >= VolumeGapDays)
        {
            highlights.Add(new Highlight("volume-gap",
                Text($"No run or ruck in {idle} days"),
                Text($"The last one was on {last.Date:ddd yyyy-MM-dd}."),
                Positive: false));
            return;
        }

        var before = days.SkipLast(VolumeWindowDays).TakeLast(VolumeWindowDays).ToArray();
        if (before.Count(d => d.Minutes > 0) < VolumeMinimumDays) return;

        var weeks = VolumeWindowDays / 7.0;
        var recentPerWeek = days.TakeLast(VolumeWindowDays).Sum(d => d.Minutes) / weeks;
        var beforePerWeek = before.Sum(d => d.Minutes) / weeks;
        var change = recentPerWeek / beforePerWeek - 1;
        var evidence = Text($"{recentPerWeek:0} min a week of runs and rucks over the last {VolumeWindowDays} days, {beforePerWeek:0} over the {VolumeWindowDays} before.");

        if (change >= VolumeRise)
        {
            highlights.Add(new Highlight("volume-up", $"Endurance volume up {Format.Percent(change)}", evidence, Positive: true));
        }
        else if (change <= -VolumeFall)
        {
            highlights.Add(new Highlight("volume-down", $"Endurance volume down {Format.Percent(-change)}", evidence, Positive: false));
        }
    }

    private static void AddStrength(List<Highlight> highlights, IReadOnlyList<E1RmPoint> history)
    {
        foreach (var exercise in history.GroupBy(p => p.Exercise))
        {
            var latest = exercise.MaxBy(p => p.Date)!;
            var window = exercise
                .Where(p => p.Date < latest.Date && p.Date >= latest.Date.PlusDays(-StrengthWindowDays))
                .ToArray();
            if (window.Length == 0) continue;

            var best = window.MaxBy(p => p.E1Rm)!;
            var evidence = Text($"{latest.E1Rm:0.#} kg on {latest.Date:yyyy-MM-dd}. The best of the {StrengthWindowDays / 7} weeks before was {best.E1Rm:0.#} kg on {best.Date:yyyy-MM-dd}.");

            // Under one percent is rounding in the estimate.
            if (latest.E1Rm >= best.E1Rm * 1.01)
            {
                highlights.Add(new Highlight("strength-pr",
                    $"{exercise.Key}: estimated one-rep max up {Format.Percent(latest.E1Rm / best.E1Rm - 1)}", evidence, Positive: true));
            }
            else if (latest.E1Rm < best.E1Rm * 0.93)
            {
                highlights.Add(new Highlight("strength-slide",
                    $"{exercise.Key}: estimated one-rep max down {Format.Percent(1 - latest.E1Rm / best.E1Rm)}", evidence, Positive: false));
            }
        }
    }

    /// <summary>Days after which a time trial no longer says where the athlete is.</summary>
    public const int AnchorStaleAfterDays = 90;

    /// <summary>
    /// Whether the anchor every projection launches from is worth launching from.
    /// </summary>
    /// <remarks>
    /// The console projected for weeks from a VDOT that was the default, and
    /// said so only in a caption nobody read. A model is only as good as its
    /// last measured anchor, so an unmeasured or stale one is a finding on the
    /// dashboard, next to the trends it is quietly distorting.
    /// </remarks>
    public static Highlight? Anchor(LocalDate? measuredOn, LocalDate today)
    {
        if (measuredOn is not { } measured)
        {
            return new Highlight("anchor-missing",
                "Your anchor is the default, not a measurement",
                "Every projection launches from the default VDOT because no race, time trial, or AFT is recorded. Run a time trial at any distance and name the run for it, such as \"5 mile time trial\", or enter a race on the Data tab.",
                Positive: false);
        }

        var age = Period.Between(measured, today, PeriodUnits.Days).Days;
        if (age <= AnchorStaleAfterDays) return null;

        return new Highlight("anchor-stale",
            $"Your anchor is {age} days old",
            $"Your anchor test was on {measured:yyyy-MM-dd}. After {AnchorStaleAfterDays} days of training it no longer says where you are. Run a new race or time trial.",
            Positive: false);
    }

    private static string Text(FormattableString value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Pace(double secPerKm)
    {
        var s = (int)Math.Round(secPerKm);
        return $"{s / 60}:{s % 60:00}";
    }
}
