using System.Diagnostics;
using MusicPlayer.Core.Online;

namespace MusicPlayer.Core.Tests;

public class RateLimiterTests
{
    [Fact]
    public async Task WaitAsync_enforces_min_interval_between_calls()
    {
        var limiter = new AsyncRateLimiter(TimeSpan.FromMilliseconds(80));
        var sw = Stopwatch.StartNew();

        await limiter.WaitAsync();
        await limiter.WaitAsync();
        sw.Stop();

        Assert.True(sw.Elapsed >= TimeSpan.FromMilliseconds(75), $"elapsed={sw.Elapsed}");
    }

    [Fact]
    public async Task Zero_interval_does_not_block()
    {
        var limiter = new AsyncRateLimiter(TimeSpan.Zero);
        var sw = Stopwatch.StartNew();

        await limiter.WaitAsync();
        await limiter.WaitAsync();
        sw.Stop();

        Assert.True(sw.Elapsed < TimeSpan.FromMilliseconds(200));
    }
}
