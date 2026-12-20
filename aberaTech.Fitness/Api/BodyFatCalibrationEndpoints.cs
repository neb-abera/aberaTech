using System.Globalization;
using aberaTech.Fitness.Data;
using aberaTech.Fitness.Domain;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using NodaTime.Text;

namespace aberaTech.Fitness.Api;

/// <summary>One DXA scan to log: the day, its body fat, and the total mass it measured in kg when known.</summary>
public sealed record DxaScanLog(string Date, double BodyFatPercent, double? WeightKg = null);

/// <summary>A logged DXA scan.</summary>
public sealed record DxaScanDto(Guid Id, string Date, double BodyFatPercent, double? WeightKg = null);

/// <summary>The offset in use, with its arithmetic, or null when no scan pairs with a scale weigh-in yet.</summary>
public sealed record BodyFatOffsetDto(string ScanDate, double DxaPercent, string ScaleDate, double ScalePercent, double Points);

public sealed record BodyFatCalibrationDto(IReadOnlyList<DxaScanDto> Scans, BodyFatOffsetDto? Offset);

/// <summary>The DXA scans that set the scale's body fat offset.</summary>
public static class BodyFatCalibrationEndpoints
{
    public static RouteGroupBuilder MapBodyFatCalibrationEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/body-fat-calibration", async (FitnessDbContext database, CancellationToken cancellationToken) =>
            Results.Ok(await CalibrationAsync(database, cancellationToken)));

        api.MapPost("/dxa-scans", async (DxaScanLog log, FitnessDbContext database, PosteriorCache cache, IClock clock, CancellationToken cancellationToken) =>
        {
            if (string.IsNullOrWhiteSpace(log.Date) || LocalDatePattern.Iso.Parse(log.Date.Trim()) is not { Success: true } parsed)
            {
                return Fail("The scan date is yyyy-mm-dd.");
            }

            var date = parsed.Value;
            if (date > clock.GetCurrentInstant().InUtc().Date.PlusDays(1)) return Fail("The scan date cannot be in the future.");
            if (double.IsNaN(log.BodyFatPercent) || log.BodyFatPercent is < 2 or > 60) return Fail("Body fat is 2 to 60 percent.");
            if (log.WeightKg is { } kg && (double.IsNaN(kg) || kg is < 30 or > 250)) return Fail("The scan's weight is 30 to 250 kg.");
            if (await database.DxaScans.AnyAsync(s => s.Date == date, cancellationToken))
            {
                return Fail("A scan is already logged for that day. Remove it first to replace it.");
            }

            var scan = new DxaScan { Id = Guid.NewGuid(), Date = date, BodyFatPercent = Math.Round(log.BodyFatPercent, 2), WeightKg = log.WeightKg is { } w ? Math.Round(w, 3) : null, RecordedAt = clock.GetCurrentInstant() };
            database.DxaScans.Add(scan);
            await database.SaveChangesAsync(cancellationToken);
            cache.Invalidate();
            return Results.Ok(new { scan.Id });
        });

        api.MapDelete("/dxa-scans/{id:guid}", async (Guid id, FitnessDbContext database, PosteriorCache cache, CancellationToken cancellationToken) =>
        {
            var removed = await database.DxaScans.Where(s => s.Id == id).ExecuteDeleteAsync(cancellationToken);
            if (removed == 0) return Results.NotFound();
            cache.Invalidate();
            return Results.NoContent();
        });

        return api;
    }

    internal static async Task<BodyFatCalibrationDto> CalibrationAsync(FitnessDbContext database, CancellationToken cancellationToken)
    {
        var scans = await database.DxaScans.AsNoTracking().OrderByDescending(s => s.Date).ToListAsync(cancellationToken);
        var metrics = await ScaleReadingsNearAsync(database, scans, cancellationToken);
        var offset = BodyFatCalibration.Offset(scans, metrics);
        return new BodyFatCalibrationDto(
            scans.Select(s => new DxaScanDto(s.Id, Iso(s.Date), s.BodyFatPercent, s.WeightKg)).ToList(),
            offset is null ? null : new BodyFatOffsetDto(Iso(offset.ScanDate), offset.DxaPercent, Iso(offset.ScaleDate), offset.ScalePercent, offset.Points));
    }

    /// <summary>The scale weigh-ins close enough to a scan to pair with it.</summary>
    internal static async Task<IReadOnlyList<BodyMetric>> ScaleReadingsNearAsync(
        FitnessDbContext database, IReadOnlyList<DxaScan> scans, CancellationToken cancellationToken)
    {
        if (scans.Count == 0) return [];
        var from = scans.Min(s => s.Date).PlusDays(-BodyFatCalibration.PairingDays);
        var to = scans.Max(s => s.Date).PlusDays(BodyFatCalibration.PairingDays);
        return await database.BodyMetrics.AsNoTracking()
            .Where(m => m.Date >= from && m.Date <= to && m.BodyFatPercent != null && m.BodyFatSource != null)
            .ToListAsync(cancellationToken);
    }


    private static string Iso(LocalDate date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static IResult Fail(string message) => Results.Text(message, "text/plain", statusCode: StatusCodes.Status400BadRequest);
}
