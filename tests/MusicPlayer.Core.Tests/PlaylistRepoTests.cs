using MusicPlayer.Core.Data;

namespace MusicPlayer.Core.Tests;

public class PlaylistRepoTests
{
    [Fact]
    public void Create_and_list()
    {
        using var temp = new TempDb();
        var repo = new PlaylistRepo(temp.Db);

        var id = repo.Create("我的最爱");
        repo.Create("通勤");

        var all = repo.All();
        Assert.Equal(2, all.Count);
        Assert.Equal("我的最爱", Assert.Single(all, p => p.Id == id).Name);
    }

    [Fact]
    public void Rename_and_delete()
    {
        using var temp = new TempDb();
        var repo = new PlaylistRepo(temp.Db);
        var id = repo.Create("旧名");

        repo.Rename(id, "新名");
        Assert.Equal("新名", Assert.Single(repo.All()).Name);

        repo.Delete(id);
        Assert.Empty(repo.All());
    }

    [Fact]
    public void ReplaceSongs_reorders_and_clears_others()
    {
        using var temp = new TempDb();
        var playlists = new PlaylistRepo(temp.Db);
        var songs = new SongRepo(temp.Db);
        var s1 = songs.Upsert(new Models.Song { FilePath = @"1.mp3" });
        var s2 = songs.Upsert(new Models.Song { FilePath = @"2.mp3" });
        var s3 = songs.Upsert(new Models.Song { FilePath = @"3.mp3" });
        var playlistId = playlists.Create("P");

        playlists.AddSong(playlistId, s1);
        playlists.AddSong(playlistId, s2);

        playlists.ReplaceSongs(playlistId, new[] { s3, s1 });

        Assert.Equal(new[] { s3, s1 }, playlists.GetSongIds(playlistId));
    }

    [Fact]
    public void Delete_playlist_cascades_items()
    {
        using var temp = new TempDb();
        var playlists = new PlaylistRepo(temp.Db);
        var songs = new SongRepo(temp.Db);
        var songId = songs.Upsert(new Models.Song { FilePath = @"1.mp3" });
        var playlistId = playlists.Create("P");
        playlists.AddSong(playlistId, songId);

        playlists.Delete(playlistId);

        // 歌单删除后 items 清空；歌曲本身保留在媒体库
        Assert.Single(songs.All());
    }
}
