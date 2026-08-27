using MusicPlayer.Core.Data;
using MusicPlayer.Core.Models;

namespace MusicPlayer.Core.Tests;

public class BackupServiceTests
{
    [Fact]
    public void Export_creates_zip_with_db_and_covers()
    {
        using var temp = new TempDb();
        using var dir = new TempDir();
        var dataDir = Path.Combine(dir.Path, "data");
        Directory.CreateDirectory(Path.Combine(dataDir, "covers"));
        var songs = new SongRepo(temp.Db);
        var playlists = new PlaylistRepo(temp.Db);
        songs.Upsert(new Song { FilePath = Path.Combine(dir.Path, "a.mp3"), Title = "A" });
        // 模拟封面文件
        File.WriteAllBytes(Path.Combine(dataDir, "covers", "1.jpg"), [1, 2, 3]);

        var zip = Path.Combine(dir.Path, "export.zip");
        new BackupService(temp.Db, dataDir, songs, playlists).Export(zip);

        Assert.True(File.Exists(zip));
    }

    [Fact]
    public void Export_has_no_audio_files()
    {
        using var temp = new TempDb();
        using var dir = new TempDir();
        var dataDir = Path.Combine(dir.Path, "data");
        var songs = new SongRepo(temp.Db);
        var playlists = new PlaylistRepo(temp.Db);
        songs.Upsert(new Song { FilePath = Path.Combine(dir.Path, "a.mp3") });
        var zip = Path.Combine(dir.Path, "export.zip");

        new BackupService(temp.Db, dataDir, songs, playlists).Export(zip);

        using var z = System.IO.Compression.ZipFile.OpenRead(zip);
        var audioEntries = z.Entries.Where(e => !e.FullName.StartsWith("covers/")
            && !e.FullName.Equals("musicplayer.db")).ToList();
        Assert.Empty(audioEntries); // 不含任何歌曲文件
    }

    [Fact]
    public void Import_merges_songs_and_playlists_by_audio_key()
    {
        using var src = new TempDb();
        using var srcDir = new TempDir();
        var srcSongs = new SongRepo(src.Db);
        var srcPlaylists = new PlaylistRepo(src.Db);
        // 源库：一首歌 + 一个歌单
        var song = new Song { FilePath = Path.Combine(srcDir.Path, "a.mp3"), Title = "A", AudioKey = "KEY_A" };
        var songId = srcSongs.Upsert(song);
        var plId = srcPlaylists.Create("我的最爱");
        srcPlaylists.AddSong(plId, songId);

        var zip = Path.Combine(srcDir.Path, "export.zip");
        new BackupService(src.Db, srcDir.Path, srcSongs, srcPlaylists).Export(zip);

        // 目标库：空
        using var dst = new TempDb();
        var dstSongs = new SongRepo(dst.Db);
        var dstPlaylists = new PlaylistRepo(dst.Db);
        var backup = new BackupService(dst.Db, srcDir.Path, dstSongs, dstPlaylists);

        var count = backup.Import(zip);

        // 歌曲按 path 导入了
        Assert.Equal(1, count);
        var imported = dstSongs.All().First();
        Assert.Equal("A", imported.Title);
        Assert.Equal("KEY_A", imported.AudioKey);

        // 歌单合并，歌单项关联到本地歌曲
        var pl = Assert.Single(dstPlaylists.All());
        Assert.Equal("我的最爱", pl.Name);
        Assert.Contains(imported.Id, dstPlaylists.GetSongIds(pl.Id));
    }
}
