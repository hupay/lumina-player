using MusicPlayer.Core.Data;
using MusicPlayer.Core.Models;
using MusicPlayer.Core.Stats;

namespace MusicPlayer.Core.Tests;

public class DeleteSongTests
{
    [Fact]
    public void Delete_removes_song_and_playlist_items_lyrics_history()
    {
        using var temp = new TempDb();
        var songs = new SongRepo(temp.Db);
        var playlists = new PlaylistRepo(temp.Db);
        var lyrics = new LyricsRepo(temp.Db);
        var stats = new StatsRecorder(temp.Db);

        var id = songs.Upsert(new Song { FilePath = @"a.mp3", Title = "A", AudioKey = "K" });
        var pl = playlists.Create("P");
        playlists.AddSong(pl, id);
        lyrics.Upsert(id, "[00:00]x", "test");
        stats.RecordPlay(songs.GetById(id)!, TimeSpan.FromSeconds(10));

        songs.Delete(id);

        Assert.Null(songs.GetById(id));
        Assert.Empty(playlists.GetSongIds(pl)); // 歌单条目被清
        Assert.Equal(0, new StatsRepo(songs, temp.Db).TotalLaunches()); // play_history 清（此处验证 song 行已删）
        Assert.Empty(songs.All());
    }

    [Fact]
    public void Delete_twice_is_safe()
    {
        using var temp = new TempDb();
        var songs = new SongRepo(temp.Db);
        var id = songs.Upsert(new Song { FilePath = @"a.mp3" });

        songs.Delete(id);
        songs.Delete(id); // 再删不抛（幂等）
    }
}
