using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using aberaTech.Scheduling.Alerts;
using aberaTech.Server.Tests.Alerts;
using aberaTech.Server.Tests.Fitness;
using aberaTech.Server.Tests.Security;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace aberaTech.Server.Tests.DevBox;

/// <summary>
/// A failed read by the box reaches the owner's phone once. A lost sign-in
/// never does: the box or a session signs in through Proton Pass (Neb,
/// 31 Dec 2026).
/// </summary>
public sealed class BoxReadAlertTests
{
    private const string Token = "box-token-for-alerts";

    [Theory]
    [InlineData("/api/devbox/loseit", "signed-out", 0)]
    [InlineData("/api/devbox/withings", "signed-out", 0)]
    [InlineData("/api/devbox/loseit", "timeout", 1)]
    [InlineData("/api/devbox/withings", "timeout", 1)]
    public async Task Only_a_failure_that_is_not_a_sign_in_alerts_the_phone(string path, string error, int alerts)
    {
        var pushover = new RecordingHandler(() => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(new { status = 1, request = "r" })
        });
        using var app = App(pushover);
        await app.SeedAsync(async d => await d.Database.EnsureCreatedAsync());
        using var box = app.Factory.CreateClient();
        box.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token);
        var ct = TestContext.Current.CancellationToken;

        using var first = await box.PostAsJsonAsync(path, new { error }, ct);
        using var second = await box.PostAsJsonAsync(path, new { error }, ct);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, first.StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, second.StatusCode);
        Assert.Equal(alerts, pushover.Requests.Count(seen => seen.Url.AbsoluteUri == PushoverClient.Endpoint));
    }

    [Fact]
    public async Task A_lost_Google_sign_in_alerts_nobody_and_a_lost_Claude_login_does()
    {
        var pushover = new RecordingHandler(() => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(new { status = 1, request = "r" })
        });
        using var app = App(pushover);
        await app.SeedAsync(async d => await d.Database.EnsureCreatedAsync());
        using var box = app.Factory.CreateClient();
        box.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token);
        var ct = TestContext.Current.CancellationToken;

        using var google = await box.PostAsJsonAsync("/api/devbox/heartbeat", new { sessions = 0, googleLogin = "signed-out" }, ct);
        Assert.Equal(HttpStatusCode.OK, google.StatusCode);
        Assert.Empty(pushover.Requests);

        using var claude = await box.PostAsJsonAsync("/api/devbox/heartbeat", new { sessions = 0, claudeLogin = "expired" }, ct);
        Assert.Equal(HttpStatusCode.OK, claude.StatusCode);
        Assert.Single(pushover.Requests);
    }

    private static FitnessApp App(RecordingHandler pushover) => new(builder =>
    {
        foreach (var (key, value) in ProbeSurfaceLimitsTests.Configured(DatabaseMigrationsTests.Unreachable))
        {
            if (!key.StartsWith("ConnectionStrings:", StringComparison.Ordinal)) builder.UseSetting(key, value);
        }

        builder.UseSetting("DevBox:SubscriptionId", "00000000-0000-0000-0000-00000000dead");
        builder.UseSetting("DevBox:HeartbeatToken", Token);
        builder.UseSetting("DevBox:Fake", "true");
        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton(new AlertsOptions
            {
                CalendarIcsUrl = AlertsRouteTests.FeedUrl,
                PushoverAppToken = AlertsRouteTests.AppToken,
                PushoverUserKey = AlertsRouteTests.UserKey,
                PushoverRetrySeconds = 0
            });
            services.AddHttpClient<PushoverClient>().ConfigurePrimaryHttpMessageHandler(() => pushover);
        });
    });
}
