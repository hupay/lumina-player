using System.Net;
using MusicPlayer.Core.Online;

namespace MusicPlayer.Core.Tests;

public class ArtistImageServiceTests
{
    private static HttpResponseMessage Json(string json) => new(HttpStatusCode.OK) { Content = new StringContent(json) };

    private static ArtistImageService NewService(HttpClient http, string folder, TimeSpan? cooldown = null)
        => new(new ItunesClient(http, new AsyncRateLimiter(TimeSpan.Zero)), folder, cooldown);

    [Fact]
    public async Task Fetches_and_caches_artist_image()
    {
        var handler = new StubHttpHandler(req =>
            req.RequestUri!.ToString().Contains("itunes.apple.com/search")
                ? Json("""{"resultCount":1,"results":[{"artworkUrl100":"https://x/100x100.jpg"}]}""")
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([7, 7]) });
        using var http = new HttpClient(handler);
        using var dir = new TempDir();
        var service = NewService(http, dir.Path);

        var path = await service.FetchAsync("胡夏");

        Assert.NotNull(path);
        Assert.True(File.Exists(path));
        Assert.Equal(path, service.GetLocalPath("胡夏"));   // 已缓存，不再请求
    }

    /// <summary>
    /// 失败**不能**永久缓存：曾经失败即写死"无图"，导致歌手图永远不出现（本次修的就是这个）。
    /// 冷却到期后应允许重试并成功。
    /// </summary>
    [Fact]
    public async Task Failure_is_not_cached_forever()
    {
        var failing = true;
        var handler = new StubHttpHandler(req =>
            failing
                ? new HttpResponseMessage(HttpStatusCode.InternalServerError)
                : Json("""{"resultCount":1,"results":[{"artworkUrl100":"https://x/100x100.jpg"}]}"""));
        using var http = new HttpClient(handler);
        using var dir = new TempDir();
        var service = NewService(http, dir.Path, cooldown: TimeSpan.Zero);

        Assert.Null(await service.FetchAsync("A-Lin"));   // 第一次：失败

        failing = false;
        var path = await service.FetchAsync("A-Lin");     // 冷却为零 → 允许重试

        Assert.NotNull(path);
        Assert.True(File.Exists(path));
    }

    /// <summary>冷却期内不重试（避免撞对端限流）：连续两次失败调用只打一次网络。</summary>
    [Fact]
    public async Task Skips_retry_within_cooldown()
    {
        var calls = 0;
        var handler = new StubHttpHandler(_ =>
        {
            calls++;
            return new HttpResponseMessage(HttpStatusCode.InternalServerError);
        });
        using var http = new HttpClient(handler);
        using var dir = new TempDir();
        var service = NewService(http, dir.Path, cooldown: TimeSpan.FromMinutes(5));

        Assert.Null(await service.FetchAsync("A-Lin"));
        Assert.Null(await service.FetchAsync("A-Lin"));

        Assert.Equal(1, calls);
    }
}
