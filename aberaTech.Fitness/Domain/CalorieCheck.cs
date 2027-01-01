using System.Globalization;
using NodaTime;

namespace aberaTech.Fitness.Domain;

/// <summary>One day's totals from Lose It, in kcal.</summary>
/// <param name="Exercise">Lose It's estimate.</param>
/// <param name="Budget">What the plan allows, before exercise.</param>
/// <param name="Eer">Lose It's estimate of the energy spent without exercise.</param>
/// <param name="Estimate">Set when only the food is that day's own (<see cref="CalorieDays"/>).</param>
public sealed record LoggedDay(LocalDate Date, double Food, double Exercise, double Budget, double Eer, DayEstimate? Estimate = null)
{
    /// <summary>The least food a day holds to count as logged (<see cref="Citations.TurnerMcGrievyLogging"/>).</summary>
    public const double MinimumFood = 800;

    public bool Complete => Food >= MinimumFood;
}

public sealed record FatFreeMass(LocalDate ScannedOn, double Kg);

public sealed record MeasuredRestingRate(LocalDate Date, double KcalPerDay);

/// <summary>The calories line, what it rests on, its arithmetic, and the checks that failed.</summary>
public sealed record CalorieReading(string Reading, IReadOnlyList<string> Notes, IReadOnlyList<CalculationStep> Steps, IReadOnlyList<Highlight> Findings);

/// <summary>
/// What Lose It says he eats, read against its budget, his fat-free mass,
/// his resting rate, and the scale.
/// </summary>
/// <remarks>
/// The means are over the last <see cref="WindowDays"/> days that are over.
/// A day under <see cref="LoggedDay.MinimumFood"/> is left out and counted.
/// The days left out put a standard error on each mean, with the finite
/// population correction, so a full week carries none.
///
/// The three checks:
/// 1. The loss the log predicts against the loss the scale shows, over the
///    same days. The log's deficit is Lose It's energy estimate plus exercise
///    less food. A kilogram holds between 6,569 kcal (Thomas 2014) and Lose
///    It's own 7,700, and less while the first water leaves.
/// 2. Food less exercise per kilogram of fat-free mass, against the level at
///    which trained men lost endurance power (Jurov 2022).
/// 3. Food less exercise against the budget, within days.
/// </remarks>
public static class CalorieCheck
{
    public const int WindowDays = 7;

    /// <summary>Logged days a mean needs.</summary>
    public const int MinimumDays = 3;

    /// <summary>Days after which the newest totals are not this week's.</summary>
    public const int StaleAfterDays = 7;

    /// <summary>Jurov 2022: the mean food less exercise, kcal per kg of fat-free mass, at which endurance power fell.</summary>
    public const double EnduranceFell = 17.3;

    /// <summary>The share of the planned deficit a miss passes to be a finding: what dieters miss on average.</summary>
    public const double MissShare = 1 - WeightForecast.RuleShare;

    /// <summary>The share of days between two weigh-ins that must be logged to check one against the other.</summary>
    private const double MinimumLoggedShare = 5.0 / 7;

    /// <summary>Thomas 2014: the energy in a kilogram lost at week 24, in kcal.</summary>
    private const double LateKcalPerKg = 6569;

    /// <summary>The energy in a kilogram lost, as Lose It counts it.</summary>
    private const double LoseItKcalPerKg = 7700;

    private const string Limits =
        "Exercise calories are estimates. Food that is not logged makes the deficit look bigger than it is. A day logged in part, but over 800 kcal, counts as full.";

    private const string FoodSource = "The iPhone sends each finished day's food.";
    private const string BudgetSource = "The budget comes with the dev box's next read of Lose It, at least once a week.";

    /// <param name="weighIns">In pounds, the unit the plan is in.</param>
    /// <param name="foodOnly">Food has arrived from the iPhone and no budget has been read to set it against.</param>
    /// <returns>Null when there is no plan to read the calories against.</returns>
    public static CalorieReading? Read(
        WeightPlan? plan, IReadOnlyList<LoggedDay> days, IReadOnlyList<DatedValue> weighIns, FatFreeMass? lean, MeasuredRestingRate? resting, LocalDate today,
        bool foodOnly = false)
    {
        if (plan is null) return null;

        var past = days.Where(d => d.Date >= plan.StartedOn && d.Date < today).ToArray();
        if (past.Length == 0)
        {
            return foodOnly
                ? Only("Food arrives from the iPhone, and no budget has been read from Lose It yet", BudgetSource)
                : Only("No daily figures read from Lose It yet", $"{FoodSource} {BudgetSource}");
        }

        var to = past.Max(d => d.Date);
        if (DaysBetween(to, today) > StaleAfterDays) return Only(Text($"Not read since {to:yyyy-MM-dd}"), $"{FoodSource} Its last sync is on the Data tab, under Apple Health.");

        var from = LocalDate.Max(plan.StartedOn, to.PlusDays(1 - WindowDays));
        var span = DaysBetween(from, to) + 1;
        var logged = past.Where(d => d.Date >= from && d.Complete).ToArray();
        if (logged.Length < MinimumDays)
        {
            return Only(Text($"{Count(logged.Length, "full day")} logged from {from:yyyy-MM-dd} to {to:yyyy-MM-dd}, and a reading needs {MinimumDays}"),
                Text($"A full day has {LoggedDay.MinimumFood:N0} kcal of food or more logged."));
        }

        // Rounded once, so the figures on the page add up.
        var food = Math.Round(logged.Average(d => d.Food));
        var exercise = Math.Round(logged.Average(d => d.Exercise));
        var budget = Math.Round(logged.Average(d => d.Budget));
        var eer = Math.Round(logged.Average(d => d.Eer));
        var net = food - exercise;
        var over = net - budget;
        var deficit = eer + exercise - food;
        var plannedDeficit = BodyMass.Kg(plan.LbPerWeek) * LoseItKcalPerKg / 7;
        var bar = plannedDeficit * MissShare;

        var side = over switch { 0 => "on", > 0 => Text($"{over:N0} over"), _ => Text($"{-over:N0} under") };
        var reading = Text($"{food:N0} kcal a day eaten, {exercise:N0} burned in exercise: {side} the budget of {budget:N0}");

        var left = span - logged.Length;
        var notes = new List<string>
        {
            Text($"Averages of {logged.Length} logged days of {span}, {from:yyyy-MM-dd} to {to:yyyy-MM-dd}.")
            + (left > 0 ? Text($" Left out: {left} with nothing or under {LoggedDay.MinimumFood:N0} kcal logged.") : "")
        };
        var steps = new List<CalculationStep>
        {
            new("Days that count", Text($"{LoggedDay.MinimumFood:N0} kcal of food or more"), Text($"{logged.Length} of {span}"), Citations.TurnerMcGrievyLogging.Id),
            new("Food less exercise", Text($"{food:N0} − {exercise:N0}"), Text($"{net:N0} kcal a day"), null),
            new("Miss that warns", Text($"{plannedDeficit:N0} × {MissShare * 100:0.0}%"), Text($"{bar:N0} kcal a day"), Citations.ThomasWeightLoss.Id)
        };
        var findings = new List<Highlight>();

        var doubt = StandardError(logged.Select(d => d.Food - d.Exercise - d.Budget).ToArray(), span);
        var eaten = Text($"{food:N0} eaten less {exercise:N0} of exercise is {net:N0}");

        // Check 2: enough to train on.
        var tooLow = false;
        if (lean is null)
        {
            notes.Add("Food per kg of fat-free mass needs a DXA scan with a weight, on the Data tab.");
        }
        else
        {
            var available = net / lean.Kg;
            var study = Text($"In 12 trained men endurance power fell at {EnduranceFell:0.0}");
            tooLow = available + doubt / lean.Kg <= EnduranceFell;
            if (tooLow)
            {
                findings.Add(new Highlight("energy-low",
                    Text($"Too little food to train on: {available:0.0} kcal per kg of fat-free mass a day"),
                    Text($"{net:N0} kcal after exercise, over {lean.Kg:0.0} kg of fat-free mass. {study} (Jurov 2022). Eating the whole budget gives {budget / lean.Kg:0.0}."),
                    Positive: false));
            }

            notes.Add(Text($"Food less exercise is {available:0.0} kcal per kg of fat-free mass a day (DXA scan {lean.ScannedOn:yyyy-MM-dd}). {study} (Jurov 2022)."));
            steps.Add(new("Per kg of fat-free mass", Text($"{net:N0} ÷ {lean.Kg:0.0}"), Text($"{available:0.0} kcal per kg a day"), Citations.JurovEnergy.Id));
        }

        if (resting is not null)
        {
            notes.Add(Text($"Food less exercise is {100 * net / resting.KcalPerDay:0}% of the resting rate of {resting.KcalPerDay:N0}, measured on {resting.Date:yyyy-MM-dd}."));
            steps.Add(new("Share of the resting rate", Text($"{net:N0} ÷ {resting.KcalPerDay:N0}"), Text($"{100 * net / resting.KcalPerDay:0}%"), null));
        }

        // Check 3: off the budget, before the scale can show it.
        var against = Text($"{eaten}, against a budget of {budget:N0}, over {logged.Length} logged days from {from:yyyy-MM-dd} to {to:yyyy-MM-dd}.");
        if (over - doubt > bar)
        {
            var leaves = deficit >= 0 ? Text($"a deficit of {deficit:N0}") : Text($"a surplus of {-deficit:N0}");
            findings.Add(new Highlight("calories-over",
                Text($"Eating {over:N0} kcal a day over the budget"),
                Text($"{against} That leaves {leaves} kcal a day, and the plan is {plannedDeficit:N0}."),
                Positive: false));
        }
        else if (-over - doubt > bar && !tooLow)
        {
            findings.Add(new Highlight("calories-under",
                Text($"Eating {-over:N0} kcal a day under the budget"),
                $"{against} Food that was not logged would look the same.",
                Positive: false));
        }

        // Check 1: whether the scale shows the deficit.
        steps.Add(new("Deficit the log shows", Text($"{eer:N0} + {exercise:N0} − {food:N0}"), Text($"{deficit:N0} kcal a day"), null));
        var earlyDays = Math.Clamp(DaysBetween(from, plan.StartedOn.PlusDays(WeightForecast.EarlyDays)), 0, span);
        var lateKcal = LateKcalPerKg * (1 - (1 - WeightForecast.EarlyEnergyRatio) * earlyDays / span);
        steps.Add(new("Loss at Lose It's energy per kg", Text($"{deficit:N0} × 7 ÷ {LoseItKcalPerKg:N0}"), Text($"{deficit * 7 / LoseItKcalPerKg:0.0} kg a week"), null));
        steps.Add(new("Loss at the measured energy per kg", Text($"{deficit:N0} × 7 ÷ {lateKcal:N0}"), Text($"{deficit * 7 / lateKcal:0.0} kg a week"), Citations.ThomasWeightLoss.Id));

        var (note, gap) = AgainstTheScale(plan, past, weighIns, today, Predicted(deficit, lateKcal));
        if (note is not null) notes.Add(note);
        if (gap is not null) findings.Add(gap);

        if (Estimated(logged) is { } estimated) notes.Add(estimated);
        notes.Add(Limits);
        return new CalorieReading(reading, notes, steps, findings);
    }

    /// <summary>How many of the days are estimates and what they rest on, or null when Lose It's own figures cover them all.</summary>
    private static string? Estimated(IReadOnlyList<LoggedDay> logged)
    {
        var estimates = logged.Select(d => d.Estimate).OfType<DayEstimate>().ToArray();
        if (estimates.Length == 0) return null;

        var newest = estimates.MaxBy(e => e.BudgetOf)!;
        var extra = Math.Round(newest.Extra);
        var beyond = extra > 0 ? Text($", plus {extra:N0} kcal, what Lose It adds to them on an average day")
            : extra < 0 ? Text($", less {-extra:N0} kcal, what Lose It takes off them on an average day")
            : "";
        return (estimates.Length == 1 ? "1 of these days is an estimate" : Text($"{estimates.Length} of these days are estimates"))
               + Text($": food from Apple Health, the budget of {newest.BudgetOf:yyyy-MM-dd}, and exercise from the recorded workouts{beyond}. The dev box's next read of Lose It replaces them.");
    }

    /// <summary>The scale's rate against the rate the log predicts over the same days: a note, or a finding.</summary>
    private static (string? Note, Highlight? Gap) AgainstTheScale(
        WeightPlan plan, IReadOnlyList<LoggedDay> past, IReadOnlyList<DatedValue> weighIns, LocalDate today, (double Low, double High) week)
    {
        var predicts = week.High > 0
            ? Text($"The log predicts a loss of {week.Low:0.0} to {week.High:0.0} kg a week. ")
            : Text($"The log predicts a gain of {-week.High:0.0} to {-week.Low:0.0} kg a week. ");

        var since = weighIns.Where(w => w.Date >= plan.StartedOn && w.Date <= today).ToArray();
        if (since.Length == 0) return (predicts + "The scale cannot check it yet: no weigh-in since the plan began.", null);

        var newest = since.Max(w => w.Date);
        if (DaysBetween(newest, today) > WeightCheck.RateStaleAfterDays)
        {
            return (predicts + Text($"The scale cannot check it: the last weigh-in was on {newest:yyyy-MM-dd}."), null);
        }

        var recent = since.Where(w => w.Date > newest.PlusDays(-WeightCheck.WindowDays)).ToArray();
        if (WeightForecast.Fit(plan, recent) is not { ObservedLbPerWeek: { } lb, ObservedSd: { } lbSd } state)
        {
            var first = recent.Min(w => w.Date);
            var ready = LocalDate.Max(first.PlusDays(WeightForecast.MinimumSpanDays), today);
            var count = recent.Select(w => w.Date).Distinct().Count();
            var where = recent.Length == since.Length ? "since the plan began" : Text($"in the last {WeightCheck.WindowDays} days");
            var over = count > 1 ? Text($", over {Count(DaysBetween(first, newest), "day")}") : "";
            return (predicts + Text($"The scale cannot check it yet: {Count(count, "weigh-in")} {where}{over}. It needs one on or after {ready:yyyy-MM-dd}."), null);
        }

        // The food of the newest weigh-in's own day is not on that morning's scale.
        var span = DaysBetween(state.FirstWeighIn, state.LevelOn);
        var logged = past.Where(d => d.Date >= state.FirstWeighIn && d.Date < state.LevelOn && d.Complete).ToArray();
        if (logged.Length < span * MinimumLoggedShare)
        {
            return (predicts + Text($"The scale cannot check it: food is logged on {logged.Length} of the {span} days between the weigh-ins."), null);
        }

        var deficits = logged.Select(d => d.Eer + d.Exercise - d.Food).ToArray();
        var (low, high) = Predicted(deficits.Average(), LateKcalPerKg * state.Discount);
        var rate = BodyMass.Kg(lb);
        var sd = Math.Sqrt(Math.Pow(BodyMass.Kg(lbSd), 2) + Math.Pow(StandardError(deficits, span) * 7 / LoseItKcalPerKg, 2));

        if (rate >= low && rate <= high)
        {
            return (Text($"The scale agrees with the log: {Signed(rate)} ± {sd:0.0} kg a week lost, and the log predicts {Signed(low)} to {Signed(high)}."), null);
        }

        var less = rate < low;
        if (rate >= low - 2 * sd && rate <= high + 2 * sd)
        {
            return (Text($"The scale shows {(less ? "less" : "more")} loss than the log predicts, within the scale's error: {Signed(rate)} kg a week, or {Signed(rate - 2 * sd)} to {Signed(rate + 2 * sd)} with that error, against {Signed(low)} to {Signed(high)} from {state.FirstWeighIn:yyyy-MM-dd} to {state.LevelOn:yyyy-MM-dd}. More weigh-ins narrow it."), null);
        }

        return (null, new Highlight("deficit-gap",
            Text($"The scale shows {(less ? "less" : "more")} loss than the food log predicts"),
            Text($"The log predicts {Signed(low)} to {Signed(high)} kg a week from {state.FirstWeighIn:yyyy-MM-dd} to {state.LevelOn:yyyy-MM-dd}. The scale shows {Signed(rate)} ± {sd:0.0}. ")
            + (less
                ? "Either food is not logged, or you burn less than Lose It estimates."
                : "Either you burn more than Lose It estimates, or part of the loss is water."),
            Positive: false));
    }

    /// <summary>Kilograms a week from a daily deficit, at the two energies a kilogram may hold.</summary>
    private static (double Low, double High) Predicted(double deficit, double lateKcalPerKg)
    {
        var a = deficit * 7 / LoseItKcalPerKg;
        var b = deficit * 7 / lateKcalPerKg;
        return (Math.Min(a, b), Math.Max(a, b));
    }

    /// <summary>The standard error of a mean over three or more days of a <paramref name="span"/>; zero when every day is in it.</summary>
    private static double StandardError(double[] values, int span)
    {
        if (values.Length >= span) return 0;
        var mean = values.Average();
        var variance = values.Sum(v => (v - mean) * (v - mean)) / (values.Length - 1);
        return Math.Sqrt(variance / values.Length * (1 - (double)values.Length / span));
    }

    /// <summary>A line with no figures. The note says what brings them, so the row never opens empty.</summary>
    private static CalorieReading Only(string reading, string note) => new(reading, [note], [], []);

    private static int DaysBetween(LocalDate from, LocalDate to) => Period.Between(from, to, PeriodUnits.Days).Days;

    private static string Count(int count, string thing) => Text($"{count} {thing}{(count == 1 ? "" : "s")}");

    private static string Signed(double value) => value.ToString("0.0;−0.0;0.0", CultureInfo.InvariantCulture);

    private static string Text(FormattableString value) => value.ToString(CultureInfo.InvariantCulture);
}
