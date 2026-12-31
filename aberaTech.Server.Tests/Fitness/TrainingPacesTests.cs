using aberaTech.Fitness.Domain;
using Xunit;

namespace aberaTech.Server.Tests.Fitness;

public sealed class TrainingPacesTests
{
    [Fact]
    public void Produces_the_five_daniels_zones_in_order()
    {
        var paces = TrainingPaces.For(37);

        Assert.Equal(["E", "M", "T", "I", "R"], paces.Select(p => p.Zone).ToArray());

        // Each zone is faster than the one before it, and each band's fast end
        // is faster than its slow end.
        for (var i = 1; i < paces.Count; i++)
        {
            Assert.True(paces[i].FastSecPerKm < paces[i - 1].FastSecPerKm);
        }

        Assert.All(paces, p => Assert.True(p.FastSecPerKm < p.SlowSecPerKm));
    }

    [Fact]
    public void The_plan_paces_put_moderate_after_easy()
    {
        var paces = TrainingPaces.ForPlan(37);

        Assert.Equal(["E", "Mod", "M", "T", "I", "R"], paces.Select(p => p.Zone).ToArray());
        // The five bands themselves are unchanged.
        Assert.Equal(TrainingPaces.For(37), paces.Where(p => p.Zone != "Mod").ToArray());
    }

    [Fact]
    public void Moderate_is_20_to_30_seconds_a_mile_faster_than_the_middle_of_easy()
    {
        // An invented runner between two whole VDOT values.
        const double vdot = 40.5;
        var easy = TrainingPaces.For(vdot)[0];
        var middle = (easy.FastSecPerKm + easy.SlowSecPerKm) / 2;

        var mod = TrainingPaces.Moderate(vdot);

        Assert.Equal("Moderate", mod.Name);
        Assert.Equal(30, (middle - mod.FastSecPerKm) * 1.609344, 6);
        Assert.Equal(20, (middle - mod.SlowSecPerKm) * 1.609344, 6);
        // The two ends are 10 s per mile apart, which is 6.2 s per km.
        Assert.Equal(363, Math.Round(mod.FastSecPerKm));
        Assert.Equal(6.2, mod.SlowSecPerKm - mod.FastSecPerKm, 1);
        // It sits inside the Easy band.
        Assert.InRange(mod.FastSecPerKm, easy.FastSecPerKm, easy.SlowSecPerKm);
        Assert.InRange(mod.SlowSecPerKm, easy.FastSecPerKm, easy.SlowSecPerKm);
    }

    [Fact]
    public void Vdot_50_threshold_lands_near_daniels_published_tables()
    {
        // Daniels' printed T pace for VDOT 50 is about 4:31/km; the band
        // computed from his published intensity range should bracket the
        // mid-4:20s. The tables carry empirical smoothing, so the assertion is
        // a window, not a second.
        var threshold = TrainingPaces.For(50).Single(p => p.Zone == "T");

        Assert.InRange(threshold.FastSecPerKm, 245, 275);
        Assert.InRange(threshold.SlowSecPerKm, 255, 285);
    }

    [Fact]
    public void Easy_pace_for_the_current_athlete_matches_the_observed_base()
    {
        // At VDOT 37 the easy band should contain ~6:30-7:30/km, the pace the
        // athlete's own August base runs actually happened at. The model and
        // the training data describing the same runner is the whole check.
        var easy = TrainingPaces.For(37).Single(p => p.Zone == "E");

        Assert.True(easy.FastSecPerKm < 420);
        Assert.True(easy.SlowSecPerKm > 440);
    }

    [Fact]
    public void A_fitter_athlete_gets_faster_paces_across_the_board()
    {
        var slower = TrainingPaces.For(37);
        var faster = TrainingPaces.For(51);

        for (var i = 0; i < slower.Count; i++)
        {
            Assert.True(faster[i].FastSecPerKm < slower[i].FastSecPerKm);
            Assert.True(faster[i].SlowSecPerKm < slower[i].SlowSecPerKm);
        }
    }
}
