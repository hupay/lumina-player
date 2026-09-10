using System.Diagnostics;
using System.Net;
using MusicPlayer.Core.Online;

namespace MusicPlayer.Core.Tests;

public class OnlineClientTests
{
    private static HttpResponseMessage Json(string json) => new(HttpStatusCode.OK) { Content = new StringContent(json) };

    /// <summary>零间隔限速器：客户端默认自带真实限速（iTunes 3s / MusicBrainz &amp; LRCLib 1s），测试必须注入它否则会白等。</summary>
    private static AsyncRateLimiter Fast => new(TimeSpan.Zero);

    /// <summary>UA 必须带产品名 + 版本 + 可联系邮箱（MusicBrainz 强制要求可联系信息）。</summary>
    [Fact]
    public void UserAgent_carries_version_and_contact()
    {
        var ua = OnlineHttpClient.BuildUserAgent();

        Assert.StartsWith("MusicPlayer/", ua);
        Assert.Matches(@"^MusicPlayer/\d+\.\d+", ua);
        Assert.Contains($"+mailto:{OnlineHttpClient.ContactEmail}", ua);
    }

    /// <summary>iTunes 客户端自限速（Apple 约 20 次/分），不再依赖调用方记得限速。</summary>
    [Fact]
    public async Task Itunes_client_self_rate_limits()
    {
        var handler = new StubHttpHandler(_ => Json("""{"resultCount":0,"results":[]}"""));
        using var http = new HttpClient(handler);
        var client = new ItunesClient(http, new AsyncRateLimiter(TimeSpan.FromMilliseconds(150)));

        var sw = Stopwatch.StartNew();
        await client.SearchAsync("A", "B");
        await client.SearchAsync("A", "B");
        sw.Stop();

        Assert.True(sw.ElapsedMilliseconds >= 140, $"两次搜索之间应受限速约束，实测仅 {sw.ElapsedMilliseconds} ms");
    }

    [Fact]
    public async Task Itunes_parses_search_response()
    {
        var handler = new StubHttpHandler(req =>
        {
            Assert.Contains("itunes.apple.com/search", req.RequestUri!.ToString());
            return Json("""{"resultCount":1,"results":[{"trackName":"Song","artistName":"Artist","artworkUrl100":"https://x/100x100.jpg"}]}""");
        });
        using var http = new HttpClient(handler);
        var client = new ItunesClient(http, Fast);

        var track = await client.SearchAsync("Artist", "Song");

        Assert.NotNull(track);
        Assert.Equal("Song", track!.TrackName);
        Assert.Equal("https://x/100x100.jpg", track.ArtworkUrl100);
    }

    /// <summary>
    /// 防回归：搜索地区必须是 TW。曾用 `country=CN`，而中国大陆区 iTunes Store 已无音乐内容 →
    /// 搜索恒返回 0 条，歌手图与在线封面（iTunes 主路径）全部静默失效。
    /// </summary>
    [Fact]
    public async Task Itunes_search_uses_tw_storefront()
    {
        var handler = new StubHttpHandler(req =>
        {
            var url = req.RequestUri!.ToString();
            Assert.Contains("country=TW", url);
            Assert.DoesNotContain("country=CN", url);
            return Json("""{"resultCount":1,"results":[{"trackName":"Song","artistName":"Artist","artworkUrl100":"https://x/100x100.jpg"}]}""");
        });
        using var http = new HttpClient(handler);
        var client = new ItunesClient(http, Fast);

        Assert.NotNull(await client.SearchAsync("胡夏", "知否知否"));
    }

    [Fact]
    public async Task Itunes_returns_null_on_empty_results()
    {
        var handler = new StubHttpHandler(_ => Json("""{"resultCount":0,"results":[]}"""));
        using var http = new HttpClient(handler);
        var client = new ItunesClient(http, Fast);

        Assert.Null(await client.SearchAsync("Artist", "Song"));
    }

    [Fact]
    public async Task Itunes_downloads_highres_artwork()
    {
        var handler = new StubHttpHandler(req =>
        {
            Assert.EndsWith("600x600.jpg", req.RequestUri!.ToString());
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3]) };
        });
        using var http = new HttpClient(handler);
        var client = new ItunesClient(http, Fast);

        var bytes = await client.DownloadArtworkAsync("https://x/100x100.jpg");

        Assert.Equal(new byte[] { 1, 2, 3 }, bytes);
    }

    [Fact]
    public async Task MusicBrainz_finds_cover_url()
    {
        var handler = new StubHttpHandler(_ => Json("""{"recordings":[{"id":"r1","releases":[{"id":"rel-1"}]}]}"""));
        using var http = new HttpClient(handler);
        var client = new MusicBrainzClient(http, Fast);

        var url = await client.FindCoverUrlAsync("Artist", "Song");

        Assert.Equal("https://coverartarchive.org/release/rel-1/front-500", url);
    }

    [Fact]
    public async Task Lrclib_returns_synced_lyrics_preferring_synced()
    {
        var handler = new StubHttpHandler(_ => Json("""{"syncedLyrics":"[00:01.00]hello","plainLyrics":"hello"}"""));
        using var http = new HttpClient(handler);
        var client = new LrclibClient(http, Fast);

        var lyrics = await client.GetSyncedLyricsAsync("Artist", "Song");

        Assert.Equal("[00:01.00]hello", lyrics);
    }

    [Fact]
    public async Task Lrclib_returns_null_on_404()
    {
        var handler = new StubHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
        using var http = new HttpClient(handler);
        var client = new LrclibClient(http, Fast);

        Assert.Null(await client.GetSyncedLyricsAsync("Artist", "Song"));
    }
}
