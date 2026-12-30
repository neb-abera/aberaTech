using aberaTech.Fitness.Domain;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace aberaTech.Fitness.Api;

/// <summary>The equivalents table with the sources its steps cite.</summary>
public sealed record EquivalentsDto(
    double Vdot,
    IReadOnlyList<RaceEquivalent> Races,
    IReadOnlyList<CalculationStep> Steps,
    IReadOnlyList<Citation> Sources);

/// <summary>The interval targets with the sources their steps cite.</summary>
public sealed record IntervalsDto(
    double Vdot,
    IReadOnlyList<IntervalOption> Options,
    IReadOnlyList<CalculationStep> Steps,
    IReadOnlyList<Citation> Sources);

/// <summary>
/// The pace calculator. It stores nothing: each answer is computed from the
/// numbers in the request by <see cref="PaceCalculator"/>.
/// </summary>
public static class CalculatorEndpoints
{
    /// <summary>The VDOT range the equations are used over.</summary>
    public const double MinVdot = 20;
    public const double MaxVdot = 90;

    public static RouteGroupBuilder MapCalculatorEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/calculator/equivalents", (double? distanceMeters, double? seconds, double? vdot) =>
        {
            if (vdot is { } score)
            {
                if (distanceMeters is not null || seconds is not null)
                {
                    return Fail("Send a race or a VDOT, one of the two.");
                }

                if (!(score >= MinVdot && score <= MaxVdot)) return Fail($"VDOT {MinVdot:0}-{MaxVdot:0}.");
                return Results.Ok(Equivalents(PaceCalculator.FromVdot(score)));
            }

            if (distanceMeters is not { } meters || seconds is not { } time)
            {
                return Fail("A race needs a distance and a time.");
            }

            if (!(meters >= 100 && meters <= 100_000)) return Fail("Distance 100 m to 100 km.");
            if (!(time >= 10 && time <= 86_400)) return Fail("Time 10 seconds to 24 hours.");

            var result = PaceCalculator.FromRace(meters, time);
            if (!(result.Vdot >= MinVdot && result.Vdot <= MaxVdot))
            {
                return Fail($"That race is VDOT {result.Vdot:0.0}. The calculator covers {MinVdot:0} to {MaxVdot:0}. Check the distance and the time.");
            }

            return Results.Ok(Equivalents(result));
        });

        api.MapGet("/calculator/intervals", (double? vdot, double? repMeters, int? reps, double? weeklyMeters) =>
        {
            if (vdot is not { } score || !(score >= MinVdot && score <= MaxVdot))
            {
                return Fail($"VDOT {MinVdot:0}-{MaxVdot:0}.");
            }

            if (repMeters is not { } meters || !(meters >= 100 && meters <= 5000))
            {
                return Fail("Rep distance 100 m to 5 km.");
            }

            if (reps is not { } count || count is < 1 or > 60) return Fail("Reps 1-60.");
            if (weeklyMeters is { } weekly && !(weekly >= 1000 && weekly <= 400_000))
            {
                return Fail("Weekly distance 1 km to 400 km, or leave it out.");
            }

            var result = PaceCalculator.Intervals(score, meters, count, weeklyMeters);
            return Results.Ok(new IntervalsDto(result.Vdot, result.Options, result.Steps, SourcesOf(result.Steps)));
        });

        return api;
    }

    private static EquivalentsDto Equivalents(RaceEquivalents result)
    {
        // The Riegel column and the two caveats show with and without a race.
        IReadOnlyList<Citation> sources =
        [
            .. SourcesOf(result.Steps)
                .Append(Citations.Riegel)
                .Append(Citations.VickersVertosick)
                .Append(Citations.HaugenMiddleDistance)
                .DistinctBy(c => c.Id),
        ];
        return new EquivalentsDto(result.Vdot, result.Races, result.Steps, sources);
    }

    private static Citation[] SourcesOf(IEnumerable<CalculationStep> steps) =>
        steps
            .Select(s => s.CitationId)
            .Where(id => id is not null)
            .Distinct()
            .Select(id => Citations.All.Single(c => c.Id == id))
            .ToArray();

    private static IResult Fail(string message) =>
        Results.Text(message, "text/plain", statusCode: StatusCodes.Status400BadRequest);
}
