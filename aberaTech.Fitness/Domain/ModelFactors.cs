namespace aberaTech.Fitness.Domain;

/// <summary>One part of the forecast the athlete can turn off, with its source.</summary>
/// <param name="Id">The key stored in the athlete's settings when it is off.</param>
/// <param name="Name">What the page calls it.</param>
/// <param name="Effect">What it does to a forecast while it is on.</param>
/// <param name="WhenOff">What the model assumes instead while it is off.</param>
/// <param name="CitationId">The source of the effect.</param>
public sealed record ModelFactor(string Id, string Name, string Effect, string WhenOff, string CitationId);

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
    public const string NaturalAbility = "natural-ability";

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
            "Your response to training is unknown until your runs show it: anywhere from none to 2.5 times the average, as HERITAGE found.",
            "You respond within about 20% of the average person, before your runs say otherwise.",
            Citations.HeritageResponse.Id),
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
        new(NaturalAbility, "Natural beast mode",
            "Not scientific, and off unless you turn it on. Your untrained level comes from a result of your own on little training, carried to today's age and weight. Training gains are added on top. You set how much of the gap to the population's VDOT 38 applies, from 0% to 100%. This rule is this site's assumption. No study or coaching text prescribes it. HERITAGE shows only that people differ widely.",
            "Your untrained level is the population's, VDOT 38.",
            Citations.HeritageResponse.Id)
    ];

    public static bool IsKnown(string id) => All.Any(f => f.Id == id);

    /// <summary>
    /// Factors that start off. Natural beast mode is this site's assumption,
    /// with no study behind it. Neb, 2026-12-14: off by default, and a name
    /// that says it is not science.
    /// </summary>
    public static IReadOnlyList<string> OffByDefault { get; } = [NaturalAbility];

    /// <summary>True unless the athlete has turned this factor off.</summary>
    public static bool IsOn(IEnumerable<string>? disabled, string id) =>
        !(disabled ?? OffByDefault).Contains(id);
}
