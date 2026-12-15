using aberaTech.Fitness.Api;
using aberaTech.Fitness.Data;
using NodaTime;
using Xunit;

namespace aberaTech.Server.Tests.Fitness;

/// <summary>The link the track week shows beside the run its fitness came from.</summary>
public sealed class ActivityLinksTests
{
    private static Activity Run(string source, string? key) => new()
    {
        Id = Guid.NewGuid(),
        Source = source,
        ExternalId = key,
        StartedAt = Instant.FromUtc(2026, 11, 26, 12, 0),
        Sport = "run",
    };

    [Fact]
    public void An_intervals_icu_run_links_to_its_activity_page() =>
        Assert.Equal("https://intervals.icu/activities/i123456", ActivityLinks.For(Run("intervals-icu", "intervals:i123456")));

    [Fact]
    public void A_garmin_archive_run_with_its_id_links_to_garmin_connect() =>
        Assert.Equal("https://connect.garmin.com/modern/activity/19876543210", ActivityLinks.For(Run("garmin-export", "garmin:19876543210")));

    [Theory]
    [InlineData("garmin-export", "garmin:1764158400")]
    [InlineData("garmin-csv", "garmin:20261126T120000")]
    [InlineData("garmin-fit", "fit:1764158400")]
    [InlineData("intervals-icu", null)]
    public void A_run_with_no_page_gets_no_link(string source, string? key) =>
        Assert.Null(ActivityLinks.For(Run(source, key)));
}
