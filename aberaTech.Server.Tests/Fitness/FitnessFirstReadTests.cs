using System.Net;
using aberaTech.Fitness.Api;
using aberaTech.Fitness.Sync;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace aberaTech.Server.Tests.Fitness;

/// <summary>The first visitor after a deploy does not wait for the forecast's fit.</summary>
public sealed class FitnessFirstReadTests
{
    [Fact]
    public async Task The_first_goals_request_finds_the_fit_already_sampled()
    {
        using var app = new FitnessApp();
        await app.SeedAsync(FitnessSeed.AthleteAsync);
        var cache = app.Factory.Services.GetRequiredService<PosteriorCache>();
        Assert.Equal(0, cache.Fits);

        var before = app.Commands.Reads;
        await ActivatorUtilities.CreateInstance<FitnessFirstRead>(app.Factory.Services)
            .ReadAsync(TestContext.Current.CancellationToken);
        Assert.Equal(1, cache.Fits);
        var atStart = app.Commands.Reads - before;

        using var client = app.Factory.CreateClient();
        using var response = await client.GetAsync("/api/fitness/goals", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, cache.Fits);

        // One read leaves the code in its slow stage. The next visitor then
        // waited 6 to 9 s at half a CPU. After four, each read took 1 s.
        var aVisitor = app.Commands.Reads - before - atStart;
        Assert.Equal(4 * aVisitor, atStart);
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("false", false)]
    public void The_site_works_the_goals_out_at_its_start_unless_told_not_to(string? setting, bool registered)
    {
        using var app = new FitnessApp(builder => builder.UseSetting("Fitness:ReadAtStart", setting ?? "true"));
        Assert.Equal(registered, app.Factory.Services.GetServices<IHostedService>().OfType<FitnessFirstRead>().Any());
        if (setting is null) Assert.True(new aberaTech.Fitness.FitnessOptions().ReadAtStart);
    }
}
