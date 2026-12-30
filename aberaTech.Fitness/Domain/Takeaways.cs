namespace aberaTech.Fitness.Domain;

/// <summary>
/// The order the findings are read in, and the one sentence that leads them.
/// The page and the copied text both use it, so they cannot disagree.
/// </summary>
public static class Takeaways
{
    /// <summary>How many things the bottom line says to fix. The rest are in the list under it.</summary>
    public const int FixFirst = 3;

    /// <summary>
    /// Every kind of finding, most important first, with its name in the
    /// bottom line. A source that stopped leaves the rest stale, so it leads.
    /// Then injury risk, then what he is working on, then the bookkeeping.
    /// A null name is a lift, which names itself in its headline.
    /// </summary>
    internal static readonly IReadOnlyList<(string Kind, string? Topic)> Kinds =
    [
        ("sync-stale", "a stopped sync"),
        ("phone-quiet", "missing weigh-ins"),
        ("scale-unread", "the scale's sync"),
        ("durability-spike", "training load"),
        ("durability-streak", "a rest day"),
        ("durability-monotony", "an easier day"),
        ("energy-low", "eating enough to train"),
        ("weight-behind", "weight loss"),
        ("deficit-gap", "the food log"),
        ("calories-over", "calories over budget"),
        ("weight-stale", "a weigh-in"),
        ("calories-under", "calories under budget"),
        ("volume-gap", "getting back to running"),
        ("volume-down", "endurance volume"),
        ("aerobic-loss", "aerobic base"),
        ("strength-slide", null),
        ("durability-ramp", "training load"),
        ("durability-undercut", "training load"),
        ("threshold-suggestion", "heart rate thresholds"),
        ("anchor-missing", "a time trial"),
        ("anchor-stale", "a time trial"),
        ("ledger-due", "scoring a prediction"),
        ("ledger-empty", "locking a prediction"),
        ("weight-on-plan", "weight loss"),
        ("volume-up", "endurance volume"),
        ("aerobic-gain", "aerobic base"),
        ("strength-pr", null),
        ("durability-steady", "training load"),
        ("ledger-record", "prediction record")
    ];

    /// <summary>What needs work first, then what is going well, each by importance.</summary>
    public static IReadOnlyList<Highlight> Order(IEnumerable<Highlight> findings) =>
        findings.OrderBy(f => f.Positive).ThenBy(f => Rank(f.Kind)).ToArray();

    /// <summary>One line: what to fix, in order, and what is on track.</summary>
    public static string BottomLine(IEnumerable<Highlight> findings)
    {
        var ordered = Order(findings);
        if (ordered.Count == 0) return "Nothing to report yet.";

        var fix = Topics(ordered.Where(f => !f.Positive));
        var good = Topics(ordered.Where(f => f.Positive)).Except(fix).ToArray();

        var first = fix.Length == 0 ? "Nothing needs fixing." : $"Fix first: {string.Join(", then ", fix.Take(FixFirst))}.";
        return good.Length == 0 ? first : $"{first} On track: {List(good)}.";
    }

    private static string[] Topics(IEnumerable<Highlight> findings) => findings.Select(Topic).Distinct().ToArray();

    private static string Topic(Highlight finding)
    {
        if (Kinds.FirstOrDefault(k => k.Kind == finding.Kind).Topic is { } topic) return topic;
        var lift = finding.Headline.Split(':')[0];
        var bracket = lift.IndexOf(" (", StringComparison.Ordinal);
        return (bracket < 0 ? lift : lift[..bracket]).ToLowerInvariant();
    }

    private static int Rank(string kind)
    {
        for (var i = 0; i < Kinds.Count; i++)
        {
            if (Kinds[i].Kind == kind) return i;
        }

        return Kinds.Count;
    }

    private static string List(string[] items) => items.Length switch
    {
        1 => items[0],
        2 => $"{items[0]} and {items[1]}",
        _ => $"{string.Join(", ", items[..^1])}, and {items[^1]}"
    };
}
