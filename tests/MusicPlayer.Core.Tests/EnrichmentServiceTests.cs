using System.Net;
using MusicPlayer.Core.Data;
using MusicPlayer.Core.Models;
using MusicPlayer.Core.Online;

namespace MusicPlayer.Core.Tests;

public class EnrichmentServiceTests
{
    private static HttpResponseMessage Json(string json) => new(HttpStatusCode.OK) { Content = new StringContent(json) };

    private static async Task<(EnrichmentService Service, Song Song, SongRepo Songs, CoverRepo Covers, LyricsRepo Lyrics)> BuildAsync(
        StubHttpHandler handler)
    {
        var temp = new TempDb();
        var songs = new SongRepo(temp.Db);
        var covers = new CoverRepo(Path.Combine(Path.GetTempPath(), $"mp_covers_{Guid.NewGuid():N}"));
        var lyrics = new LyricsRepo(temp.Db);
        var http = new HttpClient(handler);

        var song = new Song { FilePath = @"C:\music\a.mp3", Title = "Song", Artist = "Artist", Album = "Album" };
        var id = songs.Upsert(song);
        song.Id = id;

        // 各客户端自带真实限速（iTunes 3s / MusicBrainz 1s / LRCLib 1s）；测试注入零间隔以免等待
        var service = new EnrichmentService(
            http,
            new ItunesClient(http, new AsyncRateLimiter(TimeSpan.Zero)),
            new MusicBrainzClient(http, new AsyncRateLimiter(TimeSpan.Zero)),
            new LrclibClient(http, new AsyncRateLimiter(TimeSpan.Zero)),
            songs, covers, lyrics);

        return (service, song, songs, covers, lyrics);
    }

    [Fact]
    public async Task Enrich_fetches_cover_from_itunes_and_lyrics()
    {
        var handler = new StubHttpHandler(req =>
        {
            var u = req.RequestUri!.ToString();
            if (u.Contains("itunes.apple.com/search"))
                return Json("""{"resultCount":1,"results":[{"artworkUrl100":"https://x/100x100.jpg"}]}""");
            if (u.Contains("600x600"))
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([9, 9, 9]) };
            if (u.Contains("lrclib.net"))
                return Json("""{"syncedLyrics":"[00:00.00]ly","plainLyrics":"ly"}""");
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var (service, song, songs, covers, lyrics) = await BuildAsync(handler);
        var result = await service.EnrichAsync(song, fetchCover: true, fetchLyrics: true);

        Assert.True(result.CoverFetched);
        Assert.Equal("itunes", result.CoverSource);
        Assert.Equal(new byte[] { 9, 9, 9 }, File.ReadAllBytes(covers.Get(song.Id)!));
        Assert.True(result.LyricsFetched);
        Assert.Equal("[00:00.00]ly", lyrics.Get(song.Id));

        var stored = songs.GetById(song.Id)!;
        Assert.True(stored.HasCover);
        Assert.Equal(SongCoverSource.Itunes, stored.CoverSource);
    }

    [Fact]
    public async Task Enrich_falls_back_to_musicbrainz_when_itunes_misses()
    {
        var handler = new StubHttpHandler(req =>
        {
            var u = req.RequestUri!.ToString();
            if (u.Contains("itunes.apple.com/search"))
                return Json("""{"resultCount":0,"results":[]}""");
            if (u.Contains("musicbrainz.org/ws"))
                return Json("""{"recordings":[{"releases":[{"id":"rel-9"}]}]}""");
            if (u.Contains("coverartarchive.org"))
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([5, 6]) };
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var (service, song, _, covers, _) = await BuildAsync(handler);
        var result = await service.EnrichAsync(song, fetchCover: true, fetchLyrics: false);

        Assert.True(result.CoverFetched);
        Assert.Equal("musicbrainz", result.CoverSource);
        Assert.Equal(new byte[] { 5, 6 }, File.ReadAllBytes(covers.Get(song.Id)!));
    }

    [Fact]
    public async Task Enrich_skips_when_cover_already_present()
    {
        var handler = new StubHttpHandler(_ =>
            throw new InvalidOperationException("不应发起任何请求，因为封面已存在"));
        var (service, song, _, _, _) = await BuildAsync(handler);
        song.HasCover = true;
        song.CoverSource = SongCoverSource.Embedded;

        var result = await service.EnrichAsync(song, fetchCover: true, fetchLyrics: false);

        Assert.False(result.CoverFetched);
        Assert.Empty(handler.Requests);
    }
}
