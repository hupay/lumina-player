using MusicPlayer.Core.Data;
using MusicPlayer.Core.Models;
using MusicPlayer.Core.Online;

namespace MusicPlayer.Core.Tests;

public class PlaylistSyncTests
{
    private static long AddSong(SongRepo songs, string key)
        => songs.Upsert(new Song { FilePath = $"{key}.mp3", Title = key, AudioKey = key });

    private static LanManifestDto Manifest(params (string Name, string[] Keys)[] playlists)
    {
        var m = new LanManifestDto();
        foreach (var (name, keys) in playlists)
        {
            m.Playlists.Add(new LanPlaylistDto
            {
                Name = name,
                AudioKeys = keys.ToList()
            });
        }
        return m;
    }

    [Fact]
    public void Apply_creates_playlist_mapping_existing_keys()
    {
        using var temp = new TempDb();
        var songs = new SongRepo(temp.Db);
        var playlists = new PlaylistRepo(temp.Db);
        var k1 = AddSong(songs, "K1");
        var k2 = AddSong(songs, "K2");

        var applied = PlaylistSync.Apply(Manifest(("测试", ["K1", "K2", "K9"])), playlists, songs);

        Assert.Equal(1, applied); // 仅"测试"（K9 缺席不影响已生成的歌单）
        var p = Assert.Single(playlists.All());
        Assert.Equal("测试", p.Name);
        Assert.Equal([k1, k2], playlists.GetSongIds(p.Id)); // K9 缺席被跳过
    }

    [Fact]
    public void Apply_reuses_same_name_and_replaces_songs()
    {
        using var temp = new TempDb();
        var songs = new SongRepo(temp.Db);
        var playlists = new PlaylistRepo(temp.Db);
        var k1 = AddSong(songs, "K1");
        var k2 = AddSong(songs, "K2");
        var k3 = AddSong(songs, "K3");
        var id = playlists.Create("测试");
        playlists.ReplaceSongs(id, [k1]);

        var applied = PlaylistSync.Apply(Manifest(("测试", ["K1", "K2", "K3"])), playlists, songs);

        Assert.Equal(1, applied);
        Assert.Single(playlists.All());             // 未重复创建
        Assert.Equal([k1, k2, k3], playlists.GetSongIds(id)); // 整体替换
    }

    [Fact]
    public void Apply_skips_playlist_when_none_of_its_keys_exist_locally()
    {
        using var temp = new TempDb();
        var songs = new SongRepo(temp.Db);
        var playlists = new PlaylistRepo(temp.Db);

        var applied = PlaylistSync.Apply(Manifest(("空歌单", ["K9", "K10"])), playlists, songs);

        Assert.Equal(0, applied);
        Assert.Empty(playlists.All()); // 不建空歌单
    }

    [Fact]
    public void Apply_last_writer_wins_on_name_collision()
    {
        using var temp = new TempDb();
        var songs = new SongRepo(temp.Db);
        var playlists = new PlaylistRepo(temp.Db);
        var k1 = AddSong(songs, "K1");
        var k2 = AddSong(songs, "K2");

        // 同一名称两份，后一份覆盖
        var applied = PlaylistSync.Apply(Manifest(("X", ["K1"]), ("X", ["K2"])), playlists, songs);

        Assert.Equal(2, applied);
        var x = Assert.Single(playlists.All());
        Assert.Equal([k2], playlists.GetSongIds(x.Id));
    }
}
