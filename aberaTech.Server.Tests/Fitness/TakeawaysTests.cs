using System.Text.RegularExpressions;
using aberaTech.Fitness.Domain;
using Xunit;

namespace aberaTech.Server.Tests.Fitness;

/// <summary>What the page says first, and in what order it says the rest.</summary>
public sealed class TakeawaysTests
{
    private static Highlight Bad(string kind, string headline = "x") => new(kind, headline, "", false);

    private static Highlight Good(string kind, string headline = "x") => new(kind, headline, "", true);

    [Fact]
    public void What_needs_work_comes_first_and_the_most_important_leads()
    {
        var ordered = Takeaways.Order([Good("volume-up"), Bad("ledger-empty"), Good("weight-on-plan"), Bad("weight-behind"), Bad("sync-stale")]);

        Assert.Equal(["sync-stale", "weight-behind", "ledger-empty", "weight-on-plan", "volume-up"], ordered.Select(f => f.Kind));
    }

    [Fact]
    public void The_bottom_line_names_what_to_fix_in_order_then_what_is_on_track()
    {
        var line = Takeaways.BottomLine([
            Good("durability-steady"), Good("strength-pr", "Squat (Barbell): estimated one-rep max up 6%"), Good("volume-up"),
            Bad("weight-stale"), Bad("weight-behind")]);

        Assert.Equal("Fix first: weight loss, then a weigh-in. On track: endurance volume, squat, and training load.", line);
    }

    [Fact]
    public void The_bottom_line_stops_at_three_things_to_fix()
    {
        var line = Takeaways.BottomLine([Bad("sync-stale"), Bad("weight-behind"), Bad("anchor-stale"), Bad("ledger-due")]);

        Assert.Equal("Fix first: a stopped sync, then weight loss, then a time trial.", line);
    }

    [Fact]
    public void A_quiet_week_says_so()
    {
        Assert.Equal("Nothing to report yet.", Takeaways.BottomLine([]));
        Assert.Equal("Nothing needs fixing. On track: endurance volume and aerobic base.", Takeaways.BottomLine([Good("aerobic-gain"), Good("volume-up")]));
    }

    /// <summary>One lift down and another up under the same name, or the same topic twice, is said once, as the thing to fix.</summary>
    [Fact]
    public void A_topic_is_named_once() =>
        Assert.Equal("Fix first: squat.", Takeaways.BottomLine([
            Bad("strength-slide", "Squat (Barbell): estimated one-rep max down 9%"), Good("strength-pr", "Squat (Smith): estimated one-rep max up 2%")]));

    /// <summary>A kind with no place in the order would sink to the bottom unseen, which is the defect this page had.</summary>
    [Fact]
    public void Every_kind_the_code_can_raise_has_a_place_in_the_order()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !Directory.Exists(Path.Combine(root.FullName, "aberaTech.Fitness", "Domain"))) root = root.Parent;
        Assert.NotNull(root);

        var raised = Directory.EnumerateFiles(Path.Combine(root.FullName, "aberaTech.Fitness"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .SelectMany(f => Regex.Matches(File.ReadAllText(f), @"new Highlight\(\s*""([a-z-]+)""").Select(m => m.Groups[1].Value))
            .ToHashSet();

        Assert.Equal(Takeaways.Kinds.Select(k => k.Kind).Order(), raised.Order());
    }
}
