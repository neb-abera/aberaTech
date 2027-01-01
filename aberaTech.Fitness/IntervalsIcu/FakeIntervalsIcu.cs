using System.Net;
using System.Net.Http.Json;
using System.Web;
using NodaTime;
using NodaTime.Text;

namespace aberaTech.Fitness.IntervalsIcu;

/// <summary>
/// An intervals.icu calendar in memory, for `make up` and `make e2e`: four
/// weeks of planned runs around today, in the shape of the owner's calendar.
/// Every number in it is made up.
/// </summary>
/// <remarks>
/// The step text holds the speeds and paces of one fixed VDOT, as a real
/// calendar holds those of the day it was written. The local site's VDOT
/// differs, so the page shows the case this fake is for: the week printed
/// from the VDOT on file while the calendar's own numbers lag. Development
/// only (IntervalsIcu__Fake). Production ignores it, which a test proves.
/// </remarks>
public sealed class FakeIntervalsIcu(Func<LocalDate>? today = null) : HttpMessageHandler
{
    public const int DaysBack = 7;
    public const int DaysAhead = 20;

    private const string Easy = "incline 1, 8.0-9.0 km/h";
    private const string EasyPace = "6:40-7:30/km Pace";
    private const string Strides =
        "Reps 6x\n- Stride, light and quick 20s intensity=interval\n- Walk or jog to full recovery 60s intensity=recovery";

    private readonly Func<LocalDate> _today =
        today ?? (() => SystemClock.Instance.GetCurrentInstant().InUtc().Date);

    /// <summary>The runs from a week back to three weeks on. A long run each Sunday, repetitions each Wednesday.</summary>
    public static IReadOnlyList<IcuEvent> Events(LocalDate today) =>
        Enumerable.Range(-DaysBack, DaysBack + DaysAhead + 1).Select(offset =>
        {
            var day = today.PlusDays(offset);
            var (name, description) = day.DayOfWeek switch
            {
                IsoDayOfWeek.Sunday => (
                    "Q1 L 60 min (8.5 km)",
                    $"- Long, easy, {Easy} 60m {EasyPace}"),
                IsoDayOfWeek.Wednesday => (
                    "Q2 R 46 min (6.8 km)",
                    $"- Easy, {Easy} 20m {EasyPace}\n\nReps 6x\n"
                    + "- Run 200 in 60 s, incline 1, 12.0 km/h 200mtr 4:55-5:05/km Pace press lap intensity=interval\n"
                    + "- Jog 200 in 90 s, incline 1, 8.0 km/h 200mtr press lap intensity=recovery\n\n"
                    + "- Moderate, incline 1, 8.5-8.6 km/h 10m 6:59-7:04/km Pace"),
                _ => (
                    "E day 38 min (5.9 km)",
                    $"- Easy, {Easy} 30m {EasyPace}\n\n{Strides}")
            };
            return new IcuEvent(
                1000 + offset + DaysBack,
                LocalDatePattern.Iso.Format(day) + "T07:00:00",
                "Run",
                "WORKOUT",
                name,
                description);
        }).ToList();

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var path = request.RequestUri?.AbsolutePath ?? string.Empty;
        if (request.Method != HttpMethod.Get) return Answer(HttpStatusCode.MethodNotAllowed);
        if (path.EndsWith("/activities", StringComparison.Ordinal)) return Answer(Array.Empty<IcuActivity>());
        if (!path.EndsWith("/events", StringComparison.Ordinal)) return Answer(HttpStatusCode.NotFound);

        var query = HttpUtility.ParseQueryString(request.RequestUri!.Query);
        var oldest = LocalDatePattern.Iso.Parse(query["oldest"] ?? string.Empty);
        var newest = LocalDatePattern.Iso.Parse(query["newest"] ?? string.Empty);
        if (!oldest.Success || !newest.Success) return Answer(HttpStatusCode.UnprocessableEntity);

        return Answer(Events(_today())
            .Where(e =>
            {
                var day = LocalDatePattern.Iso.Parse(e.StartDateLocal![..10]).Value;
                return day >= oldest.Value && day <= newest.Value;
            })
            .ToList());
    }

    private static Task<HttpResponseMessage> Answer(HttpStatusCode status) =>
        Task.FromResult(new HttpResponseMessage(status));

    private static Task<HttpResponseMessage> Answer<T>(T body) =>
        Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(body) });
}
