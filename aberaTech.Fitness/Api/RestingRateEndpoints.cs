using System.Globalization;
using aberaTech.Fitness.Data;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using NodaTime.Text;

namespace aberaTech.Fitness.Api;

/// <summary>One resting metabolic rate test to log.</summary>
public sealed record RestingRateLog(string Date, double KcalPerDay);

/// <summary>A logged resting metabolic rate.</summary>
public sealed record RestingRateDto(Guid Id, string Date, double KcalPerDay);

/// <summary>The measured resting rates the calories check reads. The newest is in use.</summary>
public static class RestingRateEndpoints
{
    public static RouteGroupBuilder MapRestingRateEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/resting-rates", async (FitnessDbContext database, CancellationToken cancellationToken) =>
        {
            var rates = await database.RestingRates.AsNoTracking().OrderByDescending(r => r.Date).ToListAsync(cancellationToken);
            return Results.Ok(rates.Select(r => new RestingRateDto(r.Id, r.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), r.KcalPerDay)));
        });

        api.MapPost("/resting-rates", async (RestingRateLog log, FitnessDbContext database, IClock clock, CancellationToken cancellationToken) =>
        {
            if (string.IsNullOrWhiteSpace(log.Date) || LocalDatePattern.Iso.Parse(log.Date.Trim()) is not { Success: true } parsed)
            {
                return Fail("The test date is yyyy-mm-dd.");
            }

            var date = parsed.Value;
            if (date > clock.GetCurrentInstant().InUtc().Date.PlusDays(1)) return Fail("The test date cannot be in the future.");
            if (double.IsNaN(log.KcalPerDay) || log.KcalPerDay is < 800 or > 4000) return Fail("A resting rate is 800 to 4,000 kcal a day.");
            if (await database.RestingRates.AnyAsync(r => r.Date == date, cancellationToken))
            {
                return Fail("A resting rate is already logged for that day. Remove it first to replace it.");
            }

            var rate = new RestingRate { Id = Guid.NewGuid(), Date = date, KcalPerDay = Math.Round(log.KcalPerDay), RecordedAt = clock.GetCurrentInstant() };
            database.RestingRates.Add(rate);
            await database.SaveChangesAsync(cancellationToken);
            return Results.Ok(new { rate.Id });
        });

        api.MapDelete("/resting-rates/{id:guid}", async (Guid id, FitnessDbContext database, CancellationToken cancellationToken) =>
            await database.RestingRates.Where(r => r.Id == id).ExecuteDeleteAsync(cancellationToken) == 0 ? Results.NotFound() : Results.NoContent());

        return api;
    }

    private static IResult Fail(string message) => Results.Text(message, "text/plain", statusCode: StatusCodes.Status400BadRequest);
}
