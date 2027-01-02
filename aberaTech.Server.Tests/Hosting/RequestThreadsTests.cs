using System.Text.Json;
using Xunit;

namespace aberaTech.Server.Tests.Hosting;

public class RequestThreadsTests
{
    /// <summary>
    /// .NET starts with one worker thread per processor and adds more slowly.
    /// Production has half a processor, so one thread. A forecast holds its
    /// thread for seconds, and every other request waited for it.
    /// </summary>
    [Fact]
    public void A_forecast_leaves_threads_for_other_requests()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "aberaTech.Server.runtimeconfig.json");
        using var config = JsonDocument.Parse(File.ReadAllText(path));
        var properties = config.RootElement.GetProperty("runtimeOptions").GetProperty("configProperties");

        Assert.True(
            properties.TryGetProperty("System.Threading.ThreadPool.MinThreads", out var threads),
            "The server sets no minimum, so production starts with one thread.");
        Assert.Equal(32, threads.GetInt32());
    }
}
