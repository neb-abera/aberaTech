using aberaTech.Fitness.Api;
using aberaTech.Fitness.Data;
using aberaTech.Fitness.Domain;
using NodaTime;
using Xunit;

namespace aberaTech.Server.Tests.Fitness;

/// <summary>
/// The DXA scan is the source of truth for body fat. A scale reading is an
/// estimate and says so: which scale, its raw value, and the correction from
/// the scan it was moved onto.
/// </summary>
public sealed class BodyFatTagTests
{
    private static readonly LocalDate ScanDay = new(2026, 12, 12);

    private static BodyMetric Reading(double fat, string? source) =>
        new() { Id = Guid.NewGuid(), Date = new LocalDate(2026, 12, 14), WeightKg = 79.5, BodyFatPercent = fat, BodyFatSource = source };

    [Fact]
    public void CorrectedScaleReadingNamesTheScanAndTheRawValue()
    {
        // A scan of 24.0% against a scale reading of 19.5% that morning.
        var offset = new BodyFatOffset(ScanDay, 24.0, ScanDay, 19.5);
        var corrected = BodyFatCalibration.Apply([Reading(19.1, BodyFatCalibration.Withings)], offset)[0];

        var tag = ReadinessReports.FatTag(corrected, offset);

        Assert.Equal("scale-corrected", tag.Kind);
        Assert.Equal(19.1, tag.RawPercent);
        Assert.Equal(4.5, tag.OffsetPoints);
        Assert.Equal("2026-12-12", tag.DxaDate);
        Assert.Equal("Withings scale, corrected +4.5 points to the DXA scan of 2026-12-12", tag.Label);
    }

    [Fact]
    public void ScaleReadingWithNoScanSaysItIsNotCorrected()
    {
        var tag = ReadinessReports.FatTag(Reading(19.1, BodyFatCalibration.Withings), null);

        Assert.Equal("scale", tag.Kind);
        Assert.Contains("not corrected", tag.Label);
    }

    [Fact]
    public void TypedReadingIsLogged()
    {
        var tag = ReadinessReports.FatTag(Reading(25, null), null);

        Assert.Equal("logged", tag.Kind);
    }
}
