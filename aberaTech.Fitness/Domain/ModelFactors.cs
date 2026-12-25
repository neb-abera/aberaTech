namespace aberaTech.Fitness.Domain;

/// <summary>One part of the forecast the athlete can turn off, with its source.</summary>
/// <param name="Id">The key stored in the athlete's settings when it is off.</param>
/// <param name="Name">What the page calls it.</param>
/// <param name="Effect">What it does to a forecast while it is on.</param>
/// <param name="WhenOff">What the model assumes instead while it is off.</param>
/// <param name="CitationId">The source of the effect.</param>
public sealed record ModelFactor(
    string Id, string Name, string Effect, string WhenOff, string CitationId,
    IReadOnlyList<FactorNote>? About = null);

/// <summary>A paragraph that explains a factor, and the work it rests on.</summary>
public sealed record FactorNote(string Text, string? CitationId = null);

/// <summary>
/// The parts of the forecast that are an assumption about the athlete, each one
/// a switch. The dose-response itself, the VDOT race equivalence, and the
/// altitude correction are measurements of how running works and have no switch.
/// Neb asked for this on 2026-12-14: more modular factors, and a choice of
/// whether ageing applies to him.
/// </summary>
public static class ModelFactors
{
    public const string Ageing = "ageing";
    public const string Trainability = "trainability";
    public const string PastPeak = "past-peak";
    public const string RaceWeight = "race-weight";
    public const string TrackSpikes = "track-spikes";
    public const string CrossTraining = "cross-training";

    /// <summary>
    /// Advanced spikes, PEBA foam with a carbon plate, ran a 3000 m time trial
    /// 2.4% faster than traditional spikes in 16 trained men
    /// (Rodrigo-Carranza, Muñoz de la Cruz, and Hoogkamer 2025). Applied to
    /// track races from 1500 m to 5000 m, the span the result reaches.
    /// </summary>
    public const double SpikeTimeFactor = 1 - 0.024;

    /// <summary>A race time in advanced spikes, from the time the VDOT tables give.</summary>
    public static double InSpikes(double seconds, IEnumerable<string>? disabled) =>
        IsOn(disabled, TrackSpikes) ? seconds * SpikeTimeFactor : seconds;

    public static IReadOnlyList<ModelFactor> All { get; } =
    [
        new(Ageing, "Ageing",
            "The fitness a training week can build falls 0.7% a year past age 34, and a past peak is discounted the same way.",
            "No ageing: the ceiling a week supports stays where it is at any age.",
            Citations.WmaAgeGrading.Id),
        new(Trainability, "Genetic trainability",
            "How much fitness a week of training buys you, as a multiple of the average person. The model starts from HERITAGE's spread, 1.00 ± 0.50, and moves toward what your runs show.",
            "How much fitness a week of training buys you, as a multiple of the average person. The model starts near the average, 1.00 ± 0.20, and moves toward what your runs show.",
            Citations.HeritageResponse.Id,
            [
                new("At 1.00 a week of training buys the average gain. At 1.50 it buys half again as much, and at 0.50 half as much. Every ceiling the forecast draws is the untrained VDOT 38 plus your week's gain times this number."),
                new("In HERITAGE, 473 sedentary adults did the same 20 weeks of supervised cycling, 3 sessions a week. VO2max rose about 400 ml/min on average, with an SD of about 200 and a range of −114 to +1,097 ml/min. As a multiple of the average, that is 1.00 ± 0.50.", Citations.HeritageGenomic.Id),
                new("The response runs in families. Siblings and parents were more alike than strangers, and up to 47% of the spread was heritable.", Citations.HeritageResponse.Id),
                new("The model never takes the number on faith. It starts from a belief and fits it to the evidence: your races and time trials, and the running after the first one since your last break. It reads how fast your VDOT rose for the hours you trained. With the switch on, the belief is HERITAGE's spread, 1.00 ± 0.50. With it off, the belief is 1.00 ± 0.20, near the average person. A few months of runs leave the number close to the belief. Years of runs and a few time trials pull it toward your own response."),
                new("HERITAGE had no untrained comparison group, so part of its spread is test-to-test variation, not biology. 0.50 is an upper bound on the true spread.", Citations.WilliamsonResponseReview.Id),
                new("A low number means a week buys less. It never means training does nothing. Everyone who failed to improve on 1 or 2 hours a week improved once they trained 2 hours more.", Citations.MonteroLundbyDose.Id),
                new("HERITAGE trained sedentary adults on a bike. It did not test trained runners, so it sets the width of the starting belief and nothing else. Your runs set where the number sits."),
            ]),
        new(PastPeak, "Past peak",
            "Fitness you held before comes back 2.5 times faster than new fitness is built.",
            "Every gain is built new, at the rate for fitness you never had.",
            Citations.MujikaRetraining.Id),
        new(RaceWeight, "Race weight",
            "Times are quoted at your goal weight and your weight plan, with absolute VO2 held as weight changes. The study added 7.5% external weight to men for one test. Holding absolute VO2 through years of fat loss is this site's assumption.",
            "Times are quoted at your current weight.",
            Citations.CuretonSparling.Id),
        new(TrackSpikes, "Track spikes",
            "A track 3200 m is raced in advanced spikes, 2.4% faster than the VDOT tables, which predate them.",
            "The 3200 m is quoted at the VDOT tables' time, as in traditional spikes or flats.",
            Citations.SpikesTimeTrial.Id),
        new(CrossTraining, "Cross-training",
            "An hour on the bike counts as 0.5 h of running, on the air bike as 0.45 h, and on the ski erg or the rower as 0.4 h, placed in its zone by heart rate. A session is an air bike session when its name says Assault, air bike, or Echo bike. These sessions ride along with every forecast week, as your lifting does. Trials of 5 to 6 weeks found cycling transferred to running almost fully. None ran longer, and none tested the ski erg or the rower, so the discounts are this site's judgment.",
            "Only running, rucking, and lifting count toward a run forecast.",
            Citations.MuttonCycleRun.Id,
            [
                new("Moderately fit runners who alternated cycling and running for 5 weeks gained as much VO2max and 5,000 m speed as runners who only ran.", Citations.MuttonCycleRun.Id),
                new("Trained runners who added 3 bike sessions a week for 6 weeks improved 5 km as much as those who added runs.", Citations.FlynnCrossTraining.Id),
                new("A review of cross-training found some VO2max transfers between modes, never more than the sport's own training gives. Specificity matters most for trained athletes.", Citations.TanakaCrossTraining.Id),
            ]),
    ];

    public static bool IsKnown(string id) => All.Any(f => f.Id == id);

    /// <summary>
    /// Factors that start off. Every factor has a source behind it, so all
    /// start on.
    /// </summary>
    public static IReadOnlyList<string> OffByDefault { get; } = [];

    /// <summary>True unless the athlete has turned this factor off.</summary>
    public static bool IsOn(IEnumerable<string>? disabled, string id) =>
        !(disabled ?? OffByDefault).Contains(id);
}
