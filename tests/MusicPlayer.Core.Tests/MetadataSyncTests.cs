using MusicPlayer.Core.Data;
using MusicPlayer.Core.Models;
using MusicPlayer.Core.Online;

namespace MusicPlayer.Core.Tests;

public class MetadataSyncTests
{
    [Fact]
    public void Apply_overwrites_local_metadata_for_same_audio_key()
    {
        using var temp = new TempDb();
        var songs = new SongRepo(temp.Db);
        songs.Upsert(new Song { FilePath = "a.mp3", Title = "旧", Artist = "旧歌", Album = "旧专", AudioKey = "K" });

        var remote = new LanManifestDto();
        remote.Songs.Add(new LanSongDto { AudioKey = "K", Title = "新", Artist = "新歌", Album = "新专" });

        var n = MetadataSync.Apply(remote, songs);

        Assert.Equal(1, n);
        var s = songs.GetByAudioKey("K")!;
        Assert.Equal("新", s.Title);
        Assert.Equal("新歌", s.Artist);
        Assert.Equal("新专", s.Album);
    }

    [Fact]
    public void Apply_ignores_peer_empty_fields_and_unknown_key()
    {
        using var temp = new TempDb();
        var songs = new SongRepo(temp.Db);
        songs.Upsert(new Song { FilePath = "a.mp3", Title = "旧", Artist = "旧歌", Album = "旧专", AudioKey = "K" });

        var remote = new LanManifestDto();
        remote.Songs.Add(new LanSongDto { AudioKey = "K", Title = "新", Artist = "" }); // 空 Artist 不覆盖
        remote.Songs.Add(new LanSongDto { AudioKey = "NOPE" }); // 本地无此歌

        var n = MetadataSync.Apply(remote, songs);

        Assert.Equal(1, n);
        var s = songs.GetByAudioKey("K")!;
        Assert.Equal("新", s.Title);
        Assert.Equal("旧歌", s.Artist); // 空不被覆盖
    }

    [Fact]
    public void Apply_fills_missing_duration_only()
    {
        using var temp = new TempDb();
        var songs = new SongRepo(temp.Db);
        songs.Upsert(new Song { FilePath = "a.mp3", Title = "T", AudioKey = "K1", DurationMs = null });
        songs.Upsert(new Song { FilePath = "b.mp3", Title = "T", AudioKey = "K2", DurationMs = 1234 });

        var remote = new LanManifestDto();
        remote.Songs.Add(new LanSongDto { AudioKey = "K1", DurationMs = 5000 });
        remote.Songs.Add(new LanSongDto { AudioKey = "K2", DurationMs = 5000 });
        remote.Songs.Add(new LanSongDto { AudioKey = "K3", DurationMs = 5000 }); // 本地无此歌

        var n = MetadataSync.Apply(remote, songs);

        Assert.Equal(1, n);
        Assert.Equal(5000, songs.GetByAudioKey("K1")!.DurationMs); // 本地为空 → 补（列表里不再显示 "-:--"）
        Assert.Equal(1234, songs.GetByAudioKey("K2")!.DurationMs); // 本地已有 → 绝不覆盖
    }
}
