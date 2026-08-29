using MusicPlayer.Core.Data;
using MusicPlayer.Core.Models;

namespace MusicPlayer.Core.Tests;

public class SongRepoDedupeTests
{
    [Fact]
    public void DedupeByContentKey_keeps_non_sync_path_and_moves_refs()
    {
        using var temp = new TempDb();
        var songs = new SongRepo(temp.Db);
        var playlists = new PlaylistRepo(temp.Db);

        // 同一首歌（同内容 key "c:AAA"）两条记录：真库文件 + sync 目录文件（去重应保留真库文件）
        var real = songs.Upsert(new Song { FilePath = @"C:\Music\A Song.mp3", Title = "A", AudioKey = "c:AAA", Format = "mp3" });
        var dup = songs.Upsert(new Song { FilePath = @"C:\Users\x\AppData\Local\MusicPlayer\sync\A.mp3", Title = "A", AudioKey = "c:AAA", Format = "mp3" });
        var pl = playlists.Create("歌单");
        playlists.AddSong(pl, dup); // 把重复项放进歌单，验证引用被转移

        var removed = songs.DedupeByContentKey();

        Assert.Equal(1, removed);
        var left = songs.All();
        Assert.Single(left);
        Assert.Equal(real, left[0].Id);                 // 保留库文件，非 sync
        Assert.Equal([real], playlists.GetSongIds(pl)); // 歌单引用转移到保留项
    }

    [Fact]
    public void DedupeByContentKey_does_not_touch_unique_songs()
    {
        using var temp = new TempDb();
        var songs = new SongRepo(temp.Db);
        songs.Upsert(new Song { FilePath = "a.mp3", Title = "A", AudioKey = "c:A", Format = "mp3" });
        songs.Upsert(new Song { FilePath = "b.mp3", Title = "B", AudioKey = "c:B", Format = "mp3" });

        Assert.Equal(0, songs.DedupeByContentKey());
        Assert.Equal(2, songs.All().Count);
    }
}
