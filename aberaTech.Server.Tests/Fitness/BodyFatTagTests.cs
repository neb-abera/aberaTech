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
    private static readonly LocalDate ScanDay = new(2026, 12, 16);

    private static BodyMetric Reading(double fat, string? source) =>
        new() { Id = Guid.NewGuid(), Date = new LocalDate(2026, 12, 18), WeightKg = 78.267, BodyFatPercent = fat, BodyFatSource = source };

    [Fact]
    public void CorrectedScaleReadingNamesTheScanAndTheRawValue()
    {
        // 16 Dec 2026: DXA 26.6%, the scale 21.72% that morning.
        var offset = new BodyFatOffset(ScanDay, 26.6, ScanDay, 21.72);
        var corrected = BodyFatCalibration.Apply([Reading(20.46, BodyFatCalibration.Withings)], offset)[0];

        var tag = ReadinessReports.FatTag(corrected, offset);

        Assert.Equal("scale-corrected", tag.Kind);
        Assert.Equal(20.46, tag.RawPercent);
        Assert.Equal(4.88, tag.OffsetPoints);
        Assert.Equal("2026-12-16", tag.DxaDate);
        Assert.Equal("Withings scale, corrected +4.88 points to the DXA scan of 2026-12-16", tag.Label);
    }

    [Fact]
    public void ScaleReadingWithNoScanSaysItIsNotCorrected()
    {
        var tag = ReadinessReports.FatTag(Reading(20.46, BodyFatCalibration.Withings), null);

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
