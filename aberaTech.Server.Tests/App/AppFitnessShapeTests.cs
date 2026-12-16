using aberaTech.Fitness.Api;
using aberaTech.Server.App;
using Xunit;

namespace aberaTech.Server.Tests.App;

/// <summary>
/// The fitness summary the iPhone app reads. Build 56 showed every
/// forecast "by" the Goals tab due date, the lifetime 3200 m too, though
/// its forecast is read five years out, and headed the run goals with the
/// workbook column name "Run calculator" (15 Dec 2026).
/// </summary>
public class AppFitnessShapeTests
{
    private static GoalRowDto Row(string label, string dueOn, bool lifetime = false) =>
        new(3, label, "metric", "s", true, null, null, 570, "F",
            new StandingDto("metric", 806, "Measured", "", "2026-12-03"), false, null, null,
            new GoalForecastDto(0.2, 640, "Trajectory", "", null, DueOn: dueOn),
            null, Lifetime: lifetime);

    private static readonly GoalsDto Goals = new(
        new GoalSourceDto("sheet", true, true, null, null, null, null),
        "2028-12-31", 8, "stated",
        [
            new GoalSectionDto("Lifetime goal", null, null, null, null, null, [Row("3200 m", "2031-12-14", lifetime: true)]),
            new GoalSectionDto("Run calculator", null, null, null, null, null, [Row("5 mile run", "2028-12-31")]),
        ]);

    [Fact]
    public void Each_goal_carries_the_date_its_forecast_is_read_at()
    {
        var shaped = AppFitness.Shape(Goals, []);
        var lifetime = shaped.Sections[0].Goals[0];
        Assert.Equal("2031-12-14", lifetime.DueOn);
        Assert.True(lifetime.Lifetime);
        var run = shaped.Sections[1].Goals[0];
        Assert.Equal("2028-12-31", run.DueOn);
        Assert.False(run.Lifetime);
        Assert.Equal("2028-12-31", shaped.DueOn);
    }

    [Fact]
    public void The_run_goals_are_headed_Running_on_the_phone()
    {
        Assert.Equal(["Lifetime goal", "Running"], AppFitness.Shape(Goals, []).Sections.Select(s => s.Name));
    }
}
