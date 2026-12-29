using System.Threading.RateLimiting;
using aberaTech.Scheduling.Domain;

namespace aberaTech.Scheduling.Api;

/// <summary>
/// How often one browser and one phone number may write in a minute, and how
/// often one address may book.
/// </summary>
/// <remarks>
/// The address's own ceiling is <see cref="SchedulingEndpoints.PublicWritePolicy"/>.
/// It was the only limit, at five, so the sixth person in a room on one Wi-Fi
/// network was refused. It is now sized for a room, and these two hold one
/// person to what the address used to get.
///
/// A browser names itself in a header, so a script can name itself anew on
/// each request. This stops a stuck button and a person who keeps trying. The
/// address's ceiling stops the script. A request that names no browser shares
/// one allowance with every other such request from its address.
///
/// A booking sends an invite from the host's Google account to whatever address
/// was typed, and a billed text to whatever number. A join sends no email, and
/// a room needs many. So bookings have a lower ceiling of their own per
/// address, which no made-up browser gets around.
///
/// The number is counted within one address. Counted across all of them, a
/// refusal would tell a stranger elsewhere that this number had just joined.
/// </remarks>
public sealed class PublicWriteLimits(int perBrowser, int perNumber, int bookingsPerAddress, Func<HttpContext, string> addressOf) : IDisposable
{
    public const string BrowserHeader = "X-Schedule-Browser";

    private const int LongestId = 64;

    private readonly PartitionedRateLimiter<string> _browsers = PerMinute(perBrowser);
    private readonly PartitionedRateLimiter<string> _numbers = PerMinute(perNumber);
    private readonly PartitionedRateLimiter<string> _bookings = PerMinute(bookingsPerAddress);

    /// <summary>Counts one write by this browser. False when it has had its minute's worth.</summary>
    public bool TakeBrowser(HttpContext context)
    {
        var id = context.Request.Headers[BrowserHeader].ToString();
        var known = id.Length is > 0 and <= LongestId && id.All(letter => char.IsAsciiLetterOrDigit(letter) || letter == '-');
        return Take(_browsers, $"{addressOf(context)} {(known ? id : string.Empty)}");
    }

    /// <summary>Counts one write that names this number. False when it has had its minute's worth.</summary>
    public bool TakeNumber(HttpContext context, PhoneNumber number) =>
        Take(_numbers, $"{addressOf(context)} {number.E164}");

    /// <summary>Counts one booking by this address, whatever comes of it. False when it has had its minute's worth.</summary>
    public bool TakeBooking(HttpContext context) => Take(_bookings, addressOf(context));

    public void Dispose()
    {
        _bookings.Dispose();
        _browsers.Dispose();
        _numbers.Dispose();
    }

    private static bool Take(PartitionedRateLimiter<string> limiter, string key)
    {
        using var lease = limiter.AttemptAcquire(key);
        return lease.IsAcquired;
    }

    private static PartitionedRateLimiter<string> PerMinute(int permits) =>
        PartitionedRateLimiter.Create<string, string>(key => RateLimitPartition.GetFixedWindowLimiter(
            key, _ => new FixedWindowRateLimiterOptions { PermitLimit = permits, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
}
