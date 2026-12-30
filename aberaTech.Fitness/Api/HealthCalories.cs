using System.Globalization;
using aberaTech.Fitness.Data;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace aberaTech.Fitness.Api;

/// <summary>The food of one finished day, in kcal, as Apple Health adds it up.</summary>
public sealed record HealthCalorieDay(string Date, double Kcal);

/// <summary>What the phone sends: the food of its recent days.</summary>
public sealed record HealthCaloriesUpload(IReadOnlyList<HealthCalorieDay>? Days);

/// <summary>How many days were stored or changed, and how many already matched.</summary>
public sealed record HealthCaloriesResult(int Saved, int Unchanged);

/// <summary>
/// Daily food that reaches abera.tech from Apple Health, through the
/// aberaTech app on the owner's iPhone.
/// </summary>
/// <remarks>
/// Lose It writes each food he logs to Apple Health and has no server API.
/// Until 2026-12-30 the only route was a sign-in to loseit.com on the dev
/// box, which is off most of the week. On that day the daily totals in Apple
/// Health matched Lose It's own export within 1 kcal.
///
/// Apple Health holds the food alone. Lose It keeps its budget, and its
/// exercise estimate, to itself, so those stay with the box's weekly read
/// (<see cref="Sync.LoseItPlanImport"/>) and this never touches them.
/// </remarks>
public static class HealthCalories
{
    /// <summary>The SyncState row for food from the phone.</summary>
    public const string SyncSource = "apple-health-food";

    /// <summary>More than a year of days in one request is not a sync.</summary>
    public const int MaxDays = 400;

    /// <summary>More than anyone eats in a day.</summary>
    public const double MaxKcal = 20_000;

    /// <summary>Lose It's export and Apple Health round the same food differently, by up to this much.</summary>
    private const double SameKcal = 1;

    /// <summary>Checks the upload; null when it is good, the reason when it is not.</summary>
    public static string? Problem(HealthCaloriesUpload upload, LocalDate today)
    {
        if (upload.Days is not { Count: > 0 } days) return "No days sent.";
        if (days.Count > MaxDays) return $"At most {MaxDays} days a request.";

        var seen = new HashSet<LocalDate>();
        foreach (var day in days)
        {
            if (HealthWeights.Parse(day.Date) is not { } date) return $"Not a date: {day.Date}.";
            if (date > today) return $"A day from the future: {day.Date}.";
            if (!double.IsFinite(day.Kcal) || day.Kcal is <= 0 or > MaxKcal) return $"Implausible food on {day.Date}.";
            if (!seen.Add(date)) return "One total a day.";
        }

        return null;
    }

    /// <summary>What a stored upload says on the Data tab.</summary>
    public static string Describe(HealthCaloriesUpload upload, HealthCaloriesResult result) =>
        string.Create(CultureInfo.InvariantCulture,
            $"{result.Saved} new, {result.Unchanged} already here. Newest day {upload.Days!.Max(d => HealthWeights.Parse(d.Date))!.Value:yyyy-MM-dd}.");

    /// <summary>Stores the upload, which <see cref="Problem"/> passed.</summary>
    public static async Task<HealthCaloriesResult> ApplyAsync(
        FitnessDbContext database, HealthCaloriesUpload upload, CancellationToken cancellationToken)
    {
        var days = upload.Days!.ToDictionary(d => HealthWeights.Parse(d.Date)!.Value, d => d.Kcal);
        var from = days.Keys.Min();
        var stored = await database.LoseItDays.Where(d => d.Date >= from).ToDictionaryAsync(d => d.Date, cancellationToken);

        var saved = 0;
        foreach (var (date, kcal) in days)
        {
            if (!stored.TryGetValue(date, out var day)) database.LoseItDays.Add(day = new LoseItDay { Date = date });
            else if (Math.Abs(day.FoodKcal - kcal) < SameKcal) continue;

            day.FoodKcal = kcal;
            saved++;
        }

        await database.SaveChangesAsync(cancellationToken);
        return new HealthCaloriesResult(saved, days.Count - saved);
    }
}
