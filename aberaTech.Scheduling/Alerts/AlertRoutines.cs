using NodaTime;
using NodaTime.Text;

namespace aberaTech.Scheduling.Alerts;

/// <summary>
/// A routine alarm: a wall-clock time, how it repeats, a label and a
/// snooze. It rings on a paired phone as a phone alarm. The server stores
/// it and never fires it, and never converts its time.
/// </summary>
/// <param name="Days">
/// ISO weekdays, Monday 1 to Sunday 7, unique and sorted. Empty with
/// Repeat "weekdays" rings once at the next hour:minute. Always empty with
/// Repeat "interval".
/// </param>
public sealed record AlertRoutine(
    Guid Id,
    string Label,
    int Hour,
    int Minute,
    IReadOnlyList<int> Days,
    bool Enabled,
    int SnoozeMinutes,
    Instant UpdatedAt)
{
    /// <summary>The steps that ring after it, in order. Each offset counts from the item before it.</summary>
    public IReadOnlyList<AlertRoutineStep> Steps { get; init; } = [];

    /// <summary>When it was first stored. History lists no cycle before it.</summary>
    public Instant CreatedAt { get; init; } = UpdatedAt;

    /// <summary>"weekdays": on Days, every Every weeks. "interval": every Every Units from StartsOn.</summary>
    public string Repeat { get; init; } = RoutineRepeats.Weekdays;

    /// <summary>The N of "every N": 1 to 999.</summary>
    public int Every { get; init; } = 1;

    /// <summary>minutes, hours, days, weeks, months or years. Always weeks with Repeat "weekdays".</summary>
    public string Unit { get; init; } = RoutineRepeats.Weeks;

    /// <summary>
    /// The local date the series counts from. Null for weekdays every week,
    /// which counts from nothing.
    /// </summary>
    public LocalDate? StartsOn { get; init; }

    /// <summary>It rings once and then deletes itself: weekdays with no days.</summary>
    public bool RingsOnce => Repeat == RoutineRepeats.Weekdays && Days.Count == 0;

    /// <summary>It rings again after a ring: anything that does not ring once.</summary>
    public bool Repeats => !RingsOnce;

    /// <summary>
    /// Date ranges that ring at another time, or not at all, in place of the
    /// schedule. Sorted by start and never overlapping. Outside every range
    /// the schedule applies.
    /// </summary>
    public IReadOnlyList<RoutineException> Exceptions { get; init; } = [];

    /// <summary>
    /// Each ring keeps the routine's hour:minute on the clock: weekdays, or an
    /// interval of days, weeks, months or years. Such a routine has one cycle
    /// a date. An interval of minutes or hours is elapsed time, and one that
    /// rings once has a single ring.
    /// </summary>
    public bool KeepsClockTime =>
        !RingsOnce && !(Repeat == RoutineRepeats.Interval && Unit is RoutineRepeats.Minutes or RoutineRepeats.Hours);

    /// <summary>
    /// The change to the whole alarm that applies to the ring planned at
    /// <paramref name="scheduled"/>, or null. A change to one step never
    /// moves the ring.
    /// </summary>
    public RoutineException? ExceptionOn(LocalDateTime scheduled) =>
        Exceptions.FirstOrDefault(exception => exception.IsWhole && exception.Applies(scheduled));

    /// <summary>The change to <paramref name="stepId"/> that applies to the cycle planned at <paramref name="scheduled"/>, or null.</summary>
    public RoutineException? StepChangeOn(Guid stepId, LocalDateTime scheduled) =>
        Exceptions.FirstOrDefault(exception => exception.StepId == stepId && exception.Applies(scheduled));
}

/// <summary>
/// A change to a routine for a range of dates, both ends included. Hour and
/// Minute replace the routine's time on each date in the range, and its steps
/// move with the ring by their own offsets. Hour null is Off: the routine and
/// its steps do not ring on those dates. The cycle keeps its stamp, the date
/// with the routine's own hour:minute, so check-offs, outcomes and delays
/// still find it. Neb asked for this on 2026-12-15: an earlier wake-up for a
/// day or a couple of weeks that returns to the normal time on its own.
/// With <see cref="StepId"/> it changes that step alone. Neb asked for that
/// on 2026-12-17.
/// </summary>
public sealed record RoutineException(Guid Id, LocalDate From, LocalDate To, int? Hour, int? Minute)
{
    /// <summary>
    /// ISO weekdays, Monday 1 to Sunday 7, sorted, or null. Null changes the
    /// dates the schedule rings on. Set, the exception applies on those
    /// weekdays of the range only, and with a time it rings on each of them,
    /// on a day the schedule skips too. Neb asked on 2026-12-15 for an
    /// exception that adds a day, such as a Saturday wake-up.
    /// </summary>
    public IReadOnlyList<int>? Days { get; init; }

    /// <summary>
    /// The step it changes, or null for the whole alarm. A step's change
    /// gives it another offset from the item before it, or turns it off. The
    /// ring and the other steps keep their own offsets. Hour and Minute are
    /// null with a step.
    /// </summary>
    public Guid? StepId { get; init; }

    /// <summary>The step's offset in minutes while the change holds. Null with a step is off. Always null for the whole alarm.</summary>
    public int? OffsetMinutes { get; init; }

    /// <summary>
    /// On the last date, only the rings planned before this time change.
    /// Null covers the whole last date. The planned time is the cycle's
    /// stamp, the routine's own time.
    /// </summary>
    public LocalTime? UntilTime { get; init; }

    /// <summary>How the change was entered, "the next 3 rings", kept to say it back. To already holds the last date.</summary>
    public RoutineExceptionSpan? Span { get; init; }

    /// <summary>It changes the whole alarm.</summary>
    public bool IsWhole => StepId is null;

    /// <summary>Nothing rings: the alarm with its steps, or the one step.</summary>
    public bool Off => IsWhole ? Hour is null : OffsetMinutes is null;

    /// <summary>True when it applies on <paramref name="date"/>: in the range, and on one of its weekdays when it names them.</summary>
    public bool Applies(LocalDate date) =>
        From <= date && date <= To && (Days is null || Days.Contains((int)date.DayOfWeek));

    /// <summary>True when it applies to the ring planned at <paramref name="scheduled"/>: on the last date, only before <see cref="UntilTime"/>.</summary>
    public bool Applies(LocalDateTime scheduled) =>
        Applies(scheduled.Date) && (scheduled.Date != To || UntilTime is not { } until || scheduled.TimeOfDay < until);

    /// <summary>It rings on its weekdays whether or not the schedule does.</summary>
    public bool AddsDays => Days is not null && !Off && IsWhole;

    /// <summary>The weekdays it covers: its own, or all seven.</summary>
    public IReadOnlyList<int> Weekdays => Days ?? [1, 2, 3, 4, 5, 6, 7];

    /// <summary>Equal by value, the weekdays included.</summary>
    public bool Equals(RoutineException? other) =>
        other is not null && Id == other.Id && From == other.From && To == other.To && Hour == other.Hour && Minute == other.Minute
        && (Days is null ? other.Days is null : other.Days is not null && Days.SequenceEqual(other.Days))
        && StepId == other.StepId && OffsetMinutes == other.OffsetMinutes && UntilTime == other.UntilTime && Span == other.Span;

    public override int GetHashCode() => HashCode.Combine(Id, From, To, Hour, Minute, Days?.Count, StepId, OffsetMinutes);

    /// <summary>The time it rings at on a date in the range. Null when Off or for a step.</summary>
    public LocalTime? Time => IsWhole && Hour is { } hour ? new LocalTime(hour, Minute ?? 0) : null;
}

/// <summary>"For the next 3 rings": a count, 1 to 366, and rings, days, or weeks.</summary>
public sealed record RoutineExceptionSpan(int Count, string Unit);

/// <summary>The units a span is entered in, as the phone spells them.</summary>
public static class RoutineSpans
{
    public const string Rings = "rings";

    public const string Days = "days";

    public const string Weeks = "weeks";

    public const int MaxCount = 366;

    /// <summary>The column width of the unit.</summary>
    public const int MaxUnitLength = 8;

    public static readonly IReadOnlyList<string> Units = [Rings, Days, Weeks];
}

/// <summary>"For the next N rings, days, or weeks", as the phone sends it.</summary>
public sealed record RoutineSpanRequest(int? Count, string? Unit);

/// <summary>
/// An exception as the page and the phone send it. From and To are
/// "yyyy-MM-dd". Off true rings nothing on those dates, and then Hour and
/// Minute are left out. A missing id gets a new one. Days, ISO weekdays,
/// limits it to those weekdays of the range and, with a time, rings on them
/// even where the schedule does not. Missing or null changes the schedule's
/// own dates. StepId changes that step alone: OffsetMinutes, 0 to 1440, or
/// off when OffsetMinutes is left out. UntilTime is "HH:mm" and ends the
/// change at that time on the To date. Span says back how it was entered.
/// Every field after Days is optional, so an older phone keeps working.
/// </summary>
public sealed record RoutineExceptionRequest(
    Guid? Id,
    string? From,
    string? To,
    int? Hour,
    int? Minute,
    bool? Off = null,
    IReadOnlyList<int>? Days = null,
    Guid? StepId = null,
    int? OffsetMinutes = null,
    string? UntilTime = null,
    RoutineSpanRequest? Span = null);

/// <summary>How a routine alarm repeats, as the page and the phone spell it.</summary>
public static class RoutineRepeats
{
    public const string Weekdays = "weekdays";

    public const string Interval = "interval";

    public const string Minutes = "minutes";

    public const string Hours = "hours";

    public const string Days = "days";

    public const string Weeks = "weeks";

    public const string Months = "months";

    public const string Years = "years";

    /// <summary>The column width of Repeat and of Unit.</summary>
    public const int MaxLength = 16;

    public const int MinEvery = 1;

    public const int MaxEvery = 999;

    public static readonly IReadOnlyList<string> Choices = [Weekdays, Interval];

    public static readonly IReadOnlyList<string> Units = [Minutes, Hours, Days, Weeks, Months, Years];

    private static readonly LocalDatePattern Date = LocalDatePattern.CreateWithInvariantCulture("uuuu'-'MM'-'dd");

    /// <summary>"2026-11-25": StartsOn as the page and the phone read and send it.</summary>
    public static string? Format(LocalDate? date) => date is { } given ? Date.Format(given) : null;

    /// <summary>The date a "yyyy-MM-dd" text names, or null when it names none.</summary>
    public static LocalDate? Parse(string? text) =>
        text is { Length: 10 } && Date.Parse(text) is { Success: true } parsed ? parsed.Value : null;
}

/// <summary>
/// A step of a routine alarm: a sub-alarm that rings OffsetMinutes after the
/// item before it, the routine's own ring for the first step. Its id is the
/// phone's own when the phone made it. CreatedAt is when the server first
/// stored it, so history lists it only for cycles after that.
/// </summary>
public sealed record AlertRoutineStep(Guid Id, string Label, int OffsetMinutes, Instant CreatedAt)
{
    /// <summary>1 rings at every ring of the routine. 2 rings every other day, from StartsOn.</summary>
    public int EveryDays { get; init; } = 1;

    /// <summary>The first day it rings when EveryDays is above 1, in the routine's zone. Null when EveryDays is 1.</summary>
    public LocalDate? StartsOn { get; init; }

    /// <summary>
    /// True when it rings in the routine's ring on <paramref name="date"/>:
    /// every ring, or a whole number of EveryDays from StartsOn, before or after it.
    /// </summary>
    public bool RingsOn(LocalDate date) =>
        EveryDays <= 1 || StartsOn is not { } start
        || ((Period.Between(start, date, PeriodUnits.Days).Days % EveryDays) + EveryDays) % EveryDays == 0;
}

/// <summary>
/// A step as the page and the phone send it. A missing id gets a new one.
/// EveryDays missing is 1. StartsOn is "yyyy-MM-dd", and needed when EveryDays is above 1.
/// </summary>
public sealed record RoutineStepRequest(Guid? Id, string? Label, int? OffsetMinutes, int? EveryDays = null, string? StartsOn = null);

/// <summary>"HH:mm" as the page and the phone send an exception's end time.</summary>
public static class RoutineExceptionFields
{
    private static readonly LocalTimePattern Time = LocalTimePattern.CreateWithInvariantCulture("HH':'mm");

    /// <summary>The time "HH:mm" names, or null when it names none.</summary>
    public static LocalTime? ParseTime(string? text) =>
        text is { Length: 5 } && Time.Parse(text) is { Success: true } parsed ? parsed.Value : null;

    public static string? FormatTime(LocalTime? time) => time is { } given ? Time.Format(given) : null;
}

/// <summary>The bounds of a routine alarm, and the check a create or an update passes before it is stored.</summary>
/// <summary>What a restore of a deleted routine found.</summary>
public enum RoutineRestore
{
    Restored,

    /// <summary>No routine by that id was deleted within the window.</summary>
    NotFound,

    /// <summary><see cref="AlertRoutines.MaxRoutines"/> are already kept.</summary>
    Full,
}

public static class AlertRoutines
{
    /// <summary>How long after a delete Undo can bring a routine back.</summary>
    public static readonly Duration RestoreWindow = Duration.FromDays(1);

    /// <summary>At most this many. A create beyond it is refused.</summary>
    public const int MaxRoutines = 50;

    public const int MaxLabelLength = 60;

    /// <summary>What an empty, blank or missing label is stored as.</summary>
    public const string DefaultLabel = "Alarm";

    public const int MinSnoozeMinutes = 1;

    public const int MaxSnoozeMinutes = 30;

    public const int DefaultSnoozeMinutes = 9;

    /// <summary>At most this many steps in one routine.</summary>
    public const int MaxSteps = 20;

    /// <summary>One offset, and the sum of them all: a day.</summary>
    public const int MaxStepOffsetMinutes = 1440;

    /// <summary>A step rings at most this many days apart.</summary>
    public const int MaxEveryDays = 365;

    /// <summary>What an empty, blank or missing step label is stored as.</summary>
    public const string DefaultStepLabel = "Step";

    /// <summary>At most this many exceptions in one routine.</summary>
    public const int MaxExceptions = 20;

    /// <summary>One exception covers at most this many dates: a year.</summary>
    public const int MaxExceptionDays = 366;

    /// <summary>
    /// The fields that are wrong, by the name the body spells them, or the
    /// routine to store. A create may leave out enabled (true) and
    /// snoozeMinutes (9). An update sends the whole body. Repeat, every,
    /// unit and startsOn may be left out of either: a create takes weekdays,
    /// 1, weeks and no date, and an update keeps what <paramref name="saved"/>
    /// holds, so a phone build that knows none of them erases none of them.
    /// </summary>
    public static (Dictionary<string, string[]> Errors, AlertRoutine? Valid) Validate(
        Guid id, RoutineRequest request, bool whole, Instant now, AlertRoutine? saved = null)
    {
        var errors = new Dictionary<string, string[]>();

        var label = string.IsNullOrWhiteSpace(request.Label) ? DefaultLabel : request.Label.Trim();
        if (label.Length > MaxLabelLength || label.Any(char.IsControl))
        {
            errors["label"] = [$"At most {MaxLabelLength} characters, no control characters."];
        }

        if (request.Hour is not (>= 0 and <= 23)) errors["hour"] = ["0 to 23."];
        if (request.Minute is not (>= 0 and <= 59)) errors["minute"] = ["0 to 59."];

        int[] days = [];
        if (request.Days is not { } given
            || given.Any(day => day is < 1 or > 7)
            || given.Distinct().Count() != given.Count)
        {
            errors["days"] = ["Weekdays 1 (Monday) to 7 (Sunday), each once. Empty rings once."];
        }
        else
        {
            days = [.. given.Order()];
        }

        var (repeat, every, unit, startsOn) = ValidateRepeat(request, saved, days, errors);

        if (whole && request.Enabled is null) errors["enabled"] = ["true or false."];

        if (request.SnoozeMinutes is { } snooze ? snooze is < MinSnoozeMinutes or > MaxSnoozeMinutes : whole)
        {
            errors["snoozeMinutes"] = [$"{MinSnoozeMinutes} to {MaxSnoozeMinutes}."];
        }

        var steps = ValidateSteps(request.Steps, errors, now);
        var stepIds = (steps ?? saved?.Steps ?? []).Select(step => step.Id).ToHashSet();
        var exceptions = ValidateExceptions(request.Exceptions, repeat, unit, days, stepIds, errors);

        if (errors.Count > 0) return (errors, null);

        // History reads back KeepFor. An exception that ended before that changes nothing it shows.
        var kept = now.InUtc().Date.PlusDays(-(int)RoutineCompletions.KeepFor.TotalDays - 2);
        exceptions?.RemoveAll(exception => exception.To < kept);

        return (errors, new AlertRoutine(
            id,
            label,
            request.Hour!.Value,
            request.Minute!.Value,
            days,
            request.Enabled ?? true,
            request.SnoozeMinutes ?? DefaultSnoozeMinutes,
            now)
        {
            Steps = steps ?? [],
            // Kept changes lose the ones to steps this save removed: they change nothing.
            Exceptions = exceptions
                         ?? (repeat == RoutineRepeats.Weekdays && days.Length == 0
                             ? []
                             : [.. (saved?.Exceptions ?? []).Where(exception => exception.StepId is not { } step || stepIds.Contains(step))]),
            Repeat = repeat,
            Every = every,
            Unit = unit,
            StartsOn = startsOn,
        });
    }

    /// <summary>
    /// How the routine repeats, once checked. Weekdays repeat by weeks, and
    /// every 2 weeks or more needs a day and a start date. Weekdays every
    /// week stores no start date. An interval takes no days and needs a
    /// start date.
    /// </summary>
    private static (string Repeat, int Every, string Unit, LocalDate? StartsOn) ValidateRepeat(
        RoutineRequest request, AlertRoutine? saved, int[] days, Dictionary<string, string[]> errors)
    {
        var repeat = request.Repeat ?? saved?.Repeat ?? RoutineRepeats.Weekdays;
        var every = request.Every ?? saved?.Every ?? RoutineRepeats.MinEvery;
        var unit = request.Unit ?? saved?.Unit ?? RoutineRepeats.Weeks;
        var startsOn = request.StartsOn is null ? saved?.StartsOn : RoutineRepeats.Parse(request.StartsOn);

        if (!RoutineRepeats.Choices.Contains(repeat)) errors["repeat"] = ["weekdays or interval."];
        if (!RoutineRepeats.Units.Contains(unit)) errors["unit"] = ["minutes, hours, days, weeks, months or years."];
        if (every is < RoutineRepeats.MinEvery or > RoutineRepeats.MaxEvery)
        {
            errors["every"] = [$"{RoutineRepeats.MinEvery} to {RoutineRepeats.MaxEvery}."];
        }

        if (request.StartsOn is not null && startsOn is null) errors["startsOn"] = ["A date as yyyy-MM-dd."];

        if (repeat == RoutineRepeats.Weekdays)
        {
            if (!errors.ContainsKey("unit") && unit != RoutineRepeats.Weeks) errors["unit"] = ["weeks when it repeats on weekdays."];
            if (every == RoutineRepeats.MinEvery)
            {
                // Every week counts from nothing. A date sent with it is not kept.
                errors.Remove("startsOn");
                startsOn = null;
            }
            else if (!errors.ContainsKey("every"))
            {
                if (days.Length == 0 && !errors.ContainsKey("days")) errors["days"] = ["At least one weekday when it repeats every 2 weeks or more."];
                if (startsOn is null && !errors.ContainsKey("startsOn")) errors["startsOn"] = ["The date the weeks count from, as yyyy-MM-dd."];
            }
        }
        else if (repeat == RoutineRepeats.Interval)
        {
            if (days.Length > 0) errors["days"] = ["Empty when it repeats by an interval."];
            if (startsOn is null && !errors.ContainsKey("startsOn")) errors["startsOn"] = ["The date the interval counts from, as yyyy-MM-dd."];
        }

        return (repeat, every, unit, startsOn);
    }

    /// <summary>
    /// The exceptions to store, or null when the body sent none, which keeps
    /// the stored ones. Errors go under "exceptions" for the list and
    /// "exceptions[i].from" and the like for one. A routine that rings once
    /// takes none. One every N minutes or hours takes Off only for the whole
    /// alarm: its rings have no single time to move. A change to one step is
    /// taken on any repeating alarm, and names a step it has. Two changes to
    /// the same target may not share a date. A whole change and a step
    /// change may.
    /// </summary>
    private static List<RoutineException>? ValidateExceptions(
        IReadOnlyList<RoutineExceptionRequest?>? given,
        string repeat,
        string unit,
        int[] days,
        IReadOnlySet<Guid> stepIds,
        Dictionary<string, string[]> errors)
    {
        if (given is null) return null;
        if (given.Count == 0) return [];

        if (repeat == RoutineRepeats.Weekdays && days.Length == 0)
        {
            errors["exceptions"] = ["An alarm that rings once takes no exceptions. Change its time instead."];
            return null;
        }

        if (given.Count > MaxExceptions)
        {
            errors["exceptions"] = [$"At most {MaxExceptions} exceptions."];
            return null;
        }

        var elapsed = repeat == RoutineRepeats.Interval && unit is RoutineRepeats.Minutes or RoutineRepeats.Hours;
        var exceptions = new List<RoutineException>();
        var ids = new HashSet<Guid>();
        for (var index = 0; index < given.Count; index++)
        {
            var name = $"exceptions[{index}]";
            if (given[index] is not { } exception)
            {
                errors[name] = ["An exception: from, to, and a time or off."];
                continue;
            }

            var from = RoutineRepeats.Parse(exception.From);
            var to = RoutineRepeats.Parse(exception.To);
            if (from is null) errors[$"{name}.from"] = ["A date as yyyy-MM-dd."];
            if (to is null) errors[$"{name}.to"] = ["A date as yyyy-MM-dd."];
            if (from is { } start && to is { } end)
            {
                if (end < start) errors[$"{name}.to"] = ["On or after from."];
                else if (Period.DaysBetween(start, end) >= MaxExceptionDays) errors[$"{name}.to"] = [$"At most {MaxExceptionDays} days, from included."];
            }

            var step = exception.StepId is { } named && named != Guid.Empty ? named : (Guid?)null;
            bool off;
            if (step is { } stepId)
            {
                if (!stepIds.Contains(stepId)) errors[$"{name}.stepId"] = ["A step of this alarm."];
                if (exception.Hour is not null || exception.Minute is not null) errors[$"{name}.hour"] = ["Left out with a step: a step takes offsetMinutes."];
                // As the phone reads it: a step change with no offset is off.
                off = exception.Off ?? exception.OffsetMinutes is null;
                if (off && exception.OffsetMinutes is not null) errors[$"{name}.offsetMinutes"] = ["Left out when off."];
                else if (!off && exception.OffsetMinutes is not (>= 0 and <= MaxStepOffsetMinutes))
                {
                    errors[$"{name}.offsetMinutes"] = [$"0 to {MaxStepOffsetMinutes} minutes after the item before it, or off."];
                }
            }
            else
            {
                off = exception.Off == true;
                if (exception.OffsetMinutes is not null) errors[$"{name}.offsetMinutes"] = ["Only with a stepId."];
                if (off)
                {
                    if (exception.Hour is not null || exception.Minute is not null) errors[$"{name}.hour"] = ["Left out when off."];
                }
                else if (elapsed)
                {
                    errors[$"{name}.off"] = ["An alarm every few minutes or hours takes off only."];
                }
                else
                {
                    if (exception.Hour is not (>= 0 and <= 23)) errors[$"{name}.hour"] = ["0 to 23, or off."];
                    if (exception.Minute is not (>= 0 and <= 59)) errors[$"{name}.minute"] = ["0 to 59."];
                }
            }

            int[]? weekdays = null;
            if (exception.Days is { } listed)
            {
                if (listed.Count == 0 || listed.Any(day => day is < 1 or > 7) || listed.Distinct().Count() != listed.Count)
                {
                    errors[$"{name}.days"] = ["Weekdays 1 (Monday) to 7 (Sunday), each once, at least one."];
                }
                else if (elapsed && !off && step is null)
                {
                    errors[$"{name}.days"] = ["An alarm every few minutes or hours can only be off on chosen weekdays."];
                }
                else
                {
                    weekdays = [.. listed.Order()];
                }
            }

            LocalTime? until = null;
            if (exception.UntilTime is { } text)
            {
                until = RoutineExceptionFields.ParseTime(text);
                if (until is null) errors[$"{name}.untilTime"] = ["A time as HH:mm."];
            }

            RoutineExceptionSpan? span = null;
            if (exception.Span is { } entered)
            {
                if (entered.Count is not (>= 1 and <= RoutineSpans.MaxCount) || !RoutineSpans.Units.Contains(entered.Unit ?? ""))
                {
                    errors[$"{name}.span"] = [$"A count of 1 to {RoutineSpans.MaxCount} and \"rings\", \"days\" or \"weeks\"."];
                }
                else
                {
                    span = new RoutineExceptionSpan(entered.Count.Value, entered.Unit!);
                }
            }

            var id = exception.Id is { } sent && sent != Guid.Empty ? sent : Guid.NewGuid();
            if (!ids.Add(id)) errors["exceptions"] = ["Each exception id once."];
            if (from is { } first && to is { } last && last >= first)
            {
                exceptions.Add(new RoutineException(
                    id, first, last, off || step is not null ? null : exception.Hour, off || step is not null ? null : exception.Minute)
                {
                    Days = weekdays,
                    StepId = step,
                    OffsetMinutes = off || step is null ? null : exception.OffsetMinutes,
                    UntilTime = until,
                    Span = span,
                });
            }
        }

        var sorted = exceptions.OrderBy(exception => exception.From).ToList();
        for (var one = 0; one < sorted.Count && !errors.ContainsKey("exceptions"); one++)
        {
            for (var other = one + 1; other < sorted.Count; other++)
            {
                if (!Overlap(sorted[one], sorted[other])) continue;
                var (a, b) = (sorted[one], sorted[other]);
                errors["exceptions"] =
                [
                    $"Two exceptions cover the same day: {RoutineRepeats.Format(a.From)} to {RoutineRepeats.Format(a.To)} "
                    + $"and {RoutineRepeats.Format(b.From)} to {RoutineRepeats.Format(b.To)}.",
                ];
                break;
            }
        }

        return sorted;
    }

    /// <summary>True when both change the same target, the whole alarm or one step, and one date of both ranges is a weekday both cover.</summary>
    private static bool Overlap(RoutineException a, RoutineException b)
    {
        if (a.StepId != b.StepId) return false;
        var first = a.From > b.From ? a.From : b.From;
        var last = a.To < b.To ? a.To : b.To;
        for (var date = first; date <= last && Period.DaysBetween(first, date) < 7; date = date.PlusDays(1))
        {
            if (a.Applies(date) && b.Applies(date)) return true;
        }

        return false;
    }

    /// <summary>
    /// The steps to store, or null when the body sent none. Errors go under
    /// "steps" for the list and "steps[i].label" or "steps[i].offsetMinutes"
    /// for one step. Every step gets <paramref name="now"/> as its creation
    /// time. An update carries the stored time over (<see cref="KeepCreated"/>).
    /// </summary>
    private static List<AlertRoutineStep>? ValidateSteps(
        IReadOnlyList<RoutineStepRequest?>? given, Dictionary<string, string[]> errors, Instant now)
    {
        if (given is null) return null;

        if (given.Count > MaxSteps)
        {
            errors["steps"] = [$"At most {MaxSteps} steps."];
            return null;
        }

        var steps = new List<AlertRoutineStep>();
        var ids = new HashSet<Guid>();
        var sum = 0;
        for (var index = 0; index < given.Count; index++)
        {
            if (given[index] is not { } step)
            {
                errors[$"steps[{index}]"] = ["A step: label and offsetMinutes."];
                continue;
            }

            var label = string.IsNullOrWhiteSpace(step.Label) ? DefaultStepLabel : step.Label.Trim();
            if (label.Length > MaxLabelLength || label.Any(char.IsControl))
            {
                errors[$"steps[{index}].label"] = [$"At most {MaxLabelLength} characters, no control characters."];
            }

            if (step.OffsetMinutes is not (>= 0 and <= MaxStepOffsetMinutes) || step.OffsetMinutes is not { } offset)
            {
                errors[$"steps[{index}].offsetMinutes"] = [$"0 to {MaxStepOffsetMinutes} minutes after the item before it."];
                continue;
            }

            var every = step.EveryDays ?? 1;
            if (every is < 1 or > MaxEveryDays)
            {
                errors[$"steps[{index}].everyDays"] = [$"1 (every ring) to {MaxEveryDays} days."];
                continue;
            }

            LocalDate? startsOn = null;
            if (every > 1)
            {
                if (step.StartsOn is not { } text
                    || !LocalDatePattern.Iso.Parse(text).TryGetValue(default, out var date))
                {
                    errors[$"steps[{index}].startsOn"] = ["The first day it rings, yyyy-MM-dd."];
                    continue;
                }

                startsOn = date;
            }

            sum += offset;
            var id = step.Id is { } sent && sent != Guid.Empty ? sent : Guid.NewGuid();
            if (!ids.Add(id)) errors["steps"] = ["Each step id once."];
            steps.Add(new AlertRoutineStep(id, label, offset, now) { EveryDays = every, StartsOn = startsOn });
        }

        if (sum > MaxStepOffsetMinutes)
        {
            errors["steps"] = [$"The offsets add up to at most {MaxStepOffsetMinutes} minutes."];
        }

        return steps;
    }

    /// <summary>
    /// The steps an update stores: the ones it sent, each keeping the
    /// creation time of the stored step with its id, or the stored steps
    /// when it sent none.
    /// </summary>
    public static AlertRoutine KeepCreated(AlertRoutine update, AlertRoutine saved, bool stepsSent) =>
        update with
        {
            CreatedAt = saved.CreatedAt,
            Steps = stepsSent
                ? [.. update.Steps.Select(step =>
                    saved.Steps.FirstOrDefault(old => old.Id == step.Id) is { } old ? step with { CreatedAt = old.CreatedAt } : step)]
                : saved.Steps,
        };

    /// <summary>
    /// The minutes from the routine's own ring to each step's ring, in order,
    /// for its ring on <paramref name="date"/>. A step that does not ring that
    /// day is left out and takes no time: the step after it follows the one
    /// before it by its own offset. Neb asked on 2026-11-26 for one night
    /// routine with tretinoin and night serum on alternate days.
    /// </summary>
    /// <remarks>
    /// A change to one step (<see cref="RoutineException.StepId"/>) that
    /// applies to the cycle planned at <paramref name="scheduled"/> turns
    /// that step off, and it is left out the same way, or gives it another
    /// offset. Neb asked for that on 2026-12-17.
    /// </remarks>
    public static IReadOnlyList<(AlertRoutineStep Step, int Minutes)> Offsets(AlertRoutine routine, LocalDateTime scheduled)
    {
        var total = 0;
        var result = new List<(AlertRoutineStep, int)>();
        foreach (var step in routine.Steps)
        {
            if (!step.RingsOn(scheduled.Date)) continue;
            var change = routine.StepChangeOn(step.Id, scheduled);
            if (change is { Off: true }) continue;
            result.Add((step, total += change?.OffsetMinutes ?? step.OffsetMinutes));
        }

        return result;
    }

    /// <summary>The steps of the ring with this stamp, or none when the stamp is not one.</summary>
    public static IReadOnlyList<(AlertRoutineStep Step, int Minutes)> Offsets(AlertRoutine routine, string cycle) =>
        RoutineRings.ParseStamp(cycle) is { } scheduled ? Offsets(routine, scheduled) : [];

    /// <summary>
    /// The longest a step of the routine can ring after its ring: each
    /// step's largest offset, saved or changed, added up.
    /// </summary>
    public static Duration Reach(AlertRoutine routine) =>
        Duration.FromMinutes(routine.Steps.Sum(step => Math.Max(
            step.OffsetMinutes,
            routine.Exceptions.Where(exception => exception.StepId == step.Id).Max(exception => exception.OffsetMinutes) ?? 0)));

    /// <summary>The order the status lists them in: hour, minute, then label.</summary>
    public static IReadOnlyList<AlertRoutine> Sorted(IEnumerable<AlertRoutine> routines) =>
    [
        .. routines
            .OrderBy(routine => routine.Hour)
            .ThenBy(routine => routine.Minute)
            .ThenBy(routine => routine.Label, StringComparer.Ordinal)
            .ThenBy(routine => routine.Id)
    ];
}

/// <summary>
/// A routine alarm as the page and the phone send it. Every field is checked
/// by <see cref="AlertRoutines.Validate"/>. Steps null or missing on an
/// update keeps the stored steps, and an empty list removes them. Repeat,
/// Every, Unit and StartsOn null or missing take the defaults on a create
/// and keep the stored values on an update. Exceptions null or missing keeps
/// the stored ones on an update, and an empty list removes them.
/// </summary>
public sealed record RoutineRequest(
    string? Label,
    int? Hour,
    int? Minute,
    IReadOnlyList<int>? Days,
    bool? Enabled,
    int? SnoozeMinutes,
    IReadOnlyList<RoutineStepRequest?>? Steps = null,
    string? Repeat = null,
    int? Every = null,
    string? Unit = null,
    string? StartsOn = null,
    IReadOnlyList<RoutineExceptionRequest?>? Exceptions = null);
