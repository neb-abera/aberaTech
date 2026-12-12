using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using aberaTech.Fitness.Api;
using aberaTech.Fitness.Data;
using aberaTech.Server.App;
using aberaTech.Server.Tests.Fitness;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using Xunit;

namespace aberaTech.Server.Tests.App;

/// <summary>
/// Apple Health weigh-ins from the owner's aberaTech app: his token stores
/// them as the Log tab's weigh-ins, one a day. A household member's app may not, and
/// nothing without a token may.
/// </summary>
public sealed class AppHealthRouteTests : IDisposable
{
    private readonly MemoryAppAccessStore _store = new();
    private readonly FitnessApp _app;
    private readonly string _token = AppTokens.New();
    private readonly string _memberToken = AppTokens.New();

    public AppHealthRouteTests()
    {
        _app = new FitnessApp(builder =>
        {
            builder.UseSetting("Admin:GoogleClientId", "test-client");
            builder.UseSetting("Admin:GoogleClientSecret", "test-secret");
            builder.UseSetting("Admin:AllowedEmails:0", "owner@example.test");
            builder.UseSetting("App:Household:0:Name", "Sam");
            builder.UseSetting("App:Household:0:Emails:0", "member.first@example.test");
            builder.ConfigureTestServices(services =>
            {
                services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
                services.RemoveAll<IAppAccessStore>();
                services.AddSingleton<IAppAccessStore>(_store);
            });
        });
        _store.AddSessionAsync(Guid.NewGuid(), AppTokens.Hash(_token), "Neb", "iPhone", FitnessApp.Now, CancellationToken.None)
            .GetAwaiter().GetResult();
        _store.AddSessionAsync(Guid.NewGuid(), AppTokens.Hash(_memberToken), "Sam", "iPhone", FitnessApp.Now, CancellationToken.None)
            .GetAwaiter().GetResult();
    }

    public void Dispose() => _app.Dispose();

    private HttpClient Phone(string? token)
    {
        var client = _app.Factory.CreateClient();
        if (token is not null) client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private static HealthWeightsUpload Upload(params (string Date, double Kg)[] weights) =>
        new([.. weights.Select(w => new HealthWeight(w.Date, w.Kg))]);

    private async Task<Dictionary<LocalDate, BodyMetric>> StoredAsync()
    {
        using var scope = _app.Factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<FitnessDbContext>();
        return await database.BodyMetrics.AsNoTracking().ToDictionaryAsync(m => m.Date);
    }

    [Fact]
    public async Task The_owners_app_stores_his_weigh_ins_and_a_repeat_changes_nothing()
    {
        // 170.6 lb and 170.0 lb, his Lose It entries of 19 and 21 November.
        using var phone = Phone(_token);
        var upload = Upload(("2026-06-13", 77.38), ("2026-06-15", 77.11));

        var first = await phone.PostAsJsonAsync(AppHealth.WeightsPath, upload);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(new HealthWeightsResult(2, 0), await first.Content.ReadFromJsonAsync<HealthWeightsResult>());

        var again = await phone.PostAsJsonAsync(AppHealth.WeightsPath, upload);
        Assert.Equal(new HealthWeightsResult(0, 2), await again.Content.ReadFromJsonAsync<HealthWeightsResult>());

        var stored = await StoredAsync();
        Assert.Equal(77.11, stored[new LocalDate(2026, 6, 15)].WeightKg, precision: 6);
        Assert.Equal(2, stored.Count);
    }

    [Fact]
    public async Task A_day_already_held_takes_the_phones_weight_and_keeps_its_body_fat()
    {
        await _app.SeedAsync(database =>
        {
            database.BodyMetrics.Add(new BodyMetric { Id = Guid.NewGuid(), Date = new LocalDate(2026, 6, 14), WeightKg = 79.4, BodyFatPercent = 20 });
            return Task.CompletedTask;
        });

        using var phone = Phone(_token);
        var response = await phone.PostAsJsonAsync(AppHealth.WeightsPath, Upload(("2026-06-14", 78.0)));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var day = (await StoredAsync())[new LocalDate(2026, 6, 14)];
        Assert.Equal(78.0, day.WeightKg, precision: 6);
        Assert.Equal(20, day.BodyFatPercent);
    }

    [Fact]
    public async Task Body_fat_from_the_scale_is_stored_and_a_day_without_one_keeps_what_it_held()
    {
        await _app.SeedAsync(database =>
        {
            database.BodyMetrics.Add(new BodyMetric { Id = Guid.NewGuid(), Date = new LocalDate(2026, 6, 13), WeightKg = 77.5, BodyFatPercent = 18 });
            return Task.CompletedTask;
        });

        using var phone = Phone(_token);
        var upload = new HealthWeightsUpload([new HealthWeight("2026-06-13", 77.5), new HealthWeight("2026-06-15", 77.1, 17.4)]);
        var response = await phone.PostAsJsonAsync(AppHealth.WeightsPath, upload);
        Assert.Equal(new HealthWeightsResult(1, 1), await response.Content.ReadFromJsonAsync<HealthWeightsResult>());

        var stored = await StoredAsync();
        Assert.Equal(18, stored[new LocalDate(2026, 6, 13)].BodyFatPercent);
        Assert.Equal(17.4, stored[new LocalDate(2026, 6, 15)].BodyFatPercent);

        // A new body fat on a day already held is a change.
        var again = await phone.PostAsJsonAsync(AppHealth.WeightsPath,
            new HealthWeightsUpload([new HealthWeight("2026-06-15", 77.1, 17.0)]));
        Assert.Equal(new HealthWeightsResult(1, 0), await again.Content.ReadFromJsonAsync<HealthWeightsResult>());
        Assert.Equal(17.0, (await StoredAsync())[new LocalDate(2026, 6, 15)].BodyFatPercent);
    }

    [Theory]
    [InlineData(1.0)]
    [InlineData(61.0)]
    public async Task An_implausible_body_fat_is_refused(double fat)
    {
        using var phone = Phone(_token);
        var response = await phone.PostAsJsonAsync(AppHealth.WeightsPath,
            new HealthWeightsUpload([new HealthWeight("2026-06-15", 77.1, fat)]));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(await StoredAsync());
    }

    [Theory]
    [InlineData("2026-06-14", 29.0)]
    [InlineData("2026-06-14", 251.0)]
    [InlineData("2026-06-20", 77.0)]
    [InlineData("14 June", 77.0)]
    public async Task An_implausible_weigh_in_is_refused_and_nothing_is_stored(string date, double kg)
    {
        using var phone = Phone(_token);
        var response = await phone.PostAsJsonAsync(AppHealth.WeightsPath, Upload(("2026-06-13", 77.0), (date, kg)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(await StoredAsync());
    }

    [Fact]
    public async Task Without_the_owners_token_nothing_is_stored()
    {
        using var stranger = Phone(null);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await stranger.PostAsJsonAsync(AppHealth.WeightsPath, Upload(("2026-06-13", 77.0)))).StatusCode);

        using var member = Phone(_memberToken);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await member.PostAsJsonAsync(AppHealth.WeightsPath, Upload(("2026-06-13", 77.0)))).StatusCode);

        using var revoked = Phone(AppTokens.New());
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await revoked.PostAsJsonAsync(AppHealth.WeightsPath, Upload(("2026-06-13", 77.0)))).StatusCode);

        Assert.Empty(await StoredAsync());
    }

    private async Task<SyncState?> HealthStateAsync()
    {
        using var scope = _app.Factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<FitnessDbContext>();
        return await database.SyncStates.AsNoTracking().SingleOrDefaultAsync(s => s.Source == HealthWeights.SyncSource);
    }

    [Fact]
    public async Task An_upload_records_when_the_phone_last_sent_and_the_newest_day()
    {
        using var phone = Phone(_token);
        await phone.PostAsJsonAsync(AppHealth.WeightsPath, Upload(("2026-06-15", 77.11), ("2026-06-13", 77.38)));

        var state = await HealthStateAsync();
        Assert.Equal<Instant?>(FitnessApp.Now, state!.LastRunAt);
        Assert.Equal("2 new, 0 already here. Newest weigh-in 2026-06-15.", state.LastOutcome);
    }

    [Fact]
    public async Task A_run_that_sent_nothing_records_why_and_the_Data_tab_shows_it()
    {
        using var phone = Phone(_token);
        var response = await phone.PostAsJsonAsync(AppHealth.StatusPath, new HealthSyncReport("Apple Health could not be read: locked."));
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal("Apple Health could not be read: locked.", (await HealthStateAsync())!.LastOutcome);

        using (var scope = _app.Factory.Services.CreateScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<FitnessDbContext>();
            var status = await IngestEndpoints.StatusAsync(database, false, false, CancellationToken.None);
            Assert.True(status.AppleHealth.Connected);
            Assert.Equal("Apple Health could not be read: locked.", status.AppleHealth.LastOutcome);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task An_empty_report_is_refused(string outcome)
    {
        using var phone = Phone(_token);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await phone.PostAsJsonAsync(AppHealth.StatusPath, new HealthSyncReport(outcome))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await phone.PostAsJsonAsync(AppHealth.StatusPath, new HealthSyncReport(new string('x', HealthWeights.MaxOutcomeLength + 1)))).StatusCode);
        Assert.Null(await HealthStateAsync());
    }

    [Fact]
    public async Task Only_the_owners_app_may_report()
    {
        using var member = Phone(_memberToken);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await member.PostAsJsonAsync(AppHealth.StatusPath, new HealthSyncReport("Up to date."))).StatusCode);
        using var stranger = Phone(null);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await stranger.PostAsJsonAsync(AppHealth.StatusPath, new HealthSyncReport("Up to date."))).StatusCode);
        Assert.Null(await HealthStateAsync());
    }

    [Fact]
    public async Task Members_app_reads_the_goals_and_the_last_120_days_of_weigh_ins()
    {
        using (var owner = Phone(_token))
        {
            await owner.PostAsJsonAsync(AppHealth.WeightsPath, Upload(("2026-01-02", 80.0), ("2026-06-13", 77.38)));
        }

        using var member = Phone(_memberToken);
        var response = await member.GetAsync("/api/app/fitness");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var fitness = await response.Content.ReadFromJsonAsync<AppFitnessDto>();

        // 15 June is today in FitnessApp: 2 January is outside the 120 days.
        Assert.Equal([new AppWeighInDto("2026-06-13", 170.6)], fitness!.Weight);
        Assert.NotNull(fitness.Sections);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Phone(null).GetAsync("/api/app/fitness")).StatusCode);
    }
}
