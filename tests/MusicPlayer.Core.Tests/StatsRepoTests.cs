using MusicPlayer.Core.Data;
using MusicPlayer.Core.Models;
using MusicPlayer.Core.Stats;

namespace MusicPlayer.Core.Tests;

public class StatsRepoTests
{
    private static Song NewSong(string path) => new()
    {
        FilePath = path, Title = "T", Artist = "A", Album = "AL",
        DurationMs = 100_000
    };

    [Fact]
    public void RecordPlay_increments_song_agg()
    {
        using var temp = new TempDb();
        var songs = new SongRepo(temp.Db);
        var stats = new StatsRecorder(temp.Db);
        var id = songs.Upsert(NewSong(@"a.mp3"));

        stats.RecordPlay(songs.GetById(id)!, TimeSpan.FromSeconds(30));

        var loaded = songs.GetById(id)!;
        Assert.Equal(1, loaded.PlayCount);
        Assert.Equal(30_000, loaded.TotalPlayMs);
        Assert.NotNull(loaded.LastPlayedAt);
    }

    [Fact]
    public void RecordPlay_accumulates_multiple()
    {
        using var temp = new TempDb();
        var songs = new SongRepo(temp.Db);
        var stats = new StatsRecorder(temp.Db);
        var id = songs.Upsert(NewSong(@"a.mp3"));

        stats.RecordPlay(songs.GetById(id)!, TimeSpan.FromSeconds(20));
        stats.RecordPlay(songs.GetById(id)!, TimeSpan.FromSeconds(10));

        var loaded = songs.GetById(id)!;
        Assert.Equal(2, loaded.PlayCount);
        Assert.Equal(30_000, loaded.TotalPlayMs);
    }

    [Fact]
    public void RecordPlay_ignores_zero_or_negative()
    {
        using var temp = new TempDb();
        var songs = new SongRepo(temp.Db);
        var stats = new StatsRecorder(temp.Db);
        var id = songs.Upsert(NewSong(@"a.mp3"));

        stats.RecordPlay(songs.GetById(id)!, TimeSpan.Zero);

        Assert.Equal(0, songs.GetById(id)!.PlayCount);
    }

    [Fact]
    public void TopByPlays_orders_by_count()
    {
        using var temp = new TempDb();
        var songs = new SongRepo(temp.Db);
        var stats = new StatsRecorder(temp.Db);
        var id1 = songs.Upsert(NewSong(@"a.mp3"));
        var id2 = songs.Upsert(NewSong(@"b.mp3"));
        stats.RecordPlay(songs.GetById(id1)!, TimeSpan.FromSeconds(10));
        stats.RecordPlay(songs.GetById(id2)!, TimeSpan.FromSeconds(10));
        stats.RecordPlay(songs.GetById(id2)!, TimeSpan.FromSeconds(10));

        var top = new StatsRepo(songs, temp.Db).TopByPlays(10);
        Assert.Equal(id2, top[0].Id);
    }

    [Fact]
    public void RecordLaunch_records_days()
    {
        using var temp = new TempDb();
        var songs = new SongRepo(temp.Db);
        var stats = new StatsRecorder(temp.Db);
        var repo = new StatsRepo(songs, temp.Db);

        stats.RecordLaunch();
        stats.RecordLaunch();

        Assert.Equal(2, repo.TotalLaunches());
        Assert.Single(repo.LaunchDays()); // 同一天去重
    }

    [Fact]
    public void GetOverview_aggregates()
    {
        using var temp = new TempDb();
        var songs = new SongRepo(temp.Db);
        var stats = new StatsRecorder(temp.Db);
        var id = songs.Upsert(NewSong(@"a.mp3"));
        stats.RecordPlay(songs.GetById(id)!, TimeSpan.FromSeconds(30));

        var o = new StatsRepo(songs, temp.Db).GetOverview();
        Assert.Equal(30_000, o.TotalPlayMs);
        Assert.Equal(1, o.TotalPlays);
        Assert.Equal(1, o.DistinctSongs);
    }
}
