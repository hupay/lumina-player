using MusicPlayer.Core.Data;
using MusicPlayer.Core.IO;
using MusicPlayer.Core.MediaLibrary;
using MusicPlayer.Core.Models;
using MusicPlayer.Core.Stats;

namespace MusicPlayer.Core.Tests;

public class LibraryResetServiceTests
{
    private static LibraryResetService NewService(TempDb temp, TempDir covers, TempDir artists, ILibraryWatchControl? watcher = null)
        => new(temp.Db, new CoverRepo(covers.Path), artists.Path, watcher);

    private static int Count(Database db, string table)
    {
        using var conn = db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT COUNT(*) FROM {table}";
        return Convert.ToInt32(cmd.ExecuteScalar() ?? 0);
    }

    private static Song NewSong(string path, string audioKey, long playCount = 0) => new()
    {
        FilePath = path,
        Title = "T",
        AudioKey = audioKey,
        Format = "mp3",
        PlayCount = (int)playCount
    };

    /// <summary>硬性保证：清库绝不删除用户磁盘上的音频文件与目录。</summary>
    [Fact]
    public async Task Reset_does_not_delete_audio_files_on_disk()
    {
        using var temp = new TempDb();
        using var audio = new TempDir();
        using var covers = new TempDir();
        using var artists = new TempDir();
        var file = Path.Combine(audio.Path, "song.mp3");
        File.WriteAllText(file, "user music");

        var songs = new SongRepo(temp.Db);
        var id = songs.Upsert(NewSong(file, "c:AAA"));
        new PlaylistRepo(temp.Db).AddSong(new PlaylistRepo(temp.Db).Create("P"), id);
        new LyricsRepo(temp.Db).Upsert(id, "[00:01.00]l", "embedded");
        new DirectoryRepo(temp.Db).Upsert(audio.Path);
        File.WriteAllText(Path.Combine(covers.Path, "1.jpg"), "cover");
        File.WriteAllText(Path.Combine(artists.Path, "abc.jpg"), "artist");

        var result = await NewService(temp, covers, artists).ResetAsync(new ResetOptions(PreserveStats: true));

        Assert.True(File.Exists(file));                 // 用户的音频文件必须原封不动
        Assert.True(Directory.Exists(audio.Path));
        Assert.Equal(0, Count(temp.Db, "songs"));
        Assert.Equal(0, Count(temp.Db, "playlists"));
        Assert.Equal(0, Count(temp.Db, "playlist_items"));
        Assert.Equal(0, Count(temp.Db, "lyrics"));
        Assert.Empty(new DirectoryRepo(temp.Db).All());
        Assert.Equal(1, result.SongsDeleted);
    }

    [Fact]
    public async Task Reset_deletes_cover_and_artist_cache_files()
    {
        using var temp = new TempDb();
        using var covers = new TempDir();
        using var artists = new TempDir();
        File.WriteAllText(Path.Combine(covers.Path, "1.jpg"), "c1");
        File.WriteAllText(Path.Combine(covers.Path, "2.png"), "c2");
        File.WriteAllText(Path.Combine(artists.Path, "abc.jpg"), "a1");

        var result = await NewService(temp, covers, artists).ResetAsync(new ResetOptions(true));

        Assert.False(File.Exists(Path.Combine(covers.Path, "1.jpg")));
        Assert.False(File.Exists(Path.Combine(covers.Path, "2.png")));
        Assert.False(File.Exists(Path.Combine(artists.Path, "abc.jpg")));
        Assert.Equal(2, result.CoverFilesDeleted);
        Assert.Equal(1, result.ArtistFilesDeleted);
    }

    /// <summary>缓存目录里用户自己放的非图片文件不能删（白名单）。</summary>
    [Fact]
    public async Task Reset_leaves_unrelated_files_in_cache_folder()
    {
        using var temp = new TempDb();
        using var covers = new TempDir();
        using var artists = new TempDir();
        var stray = Path.Combine(covers.Path, "readme.txt");
        File.WriteAllText(stray, "keep me");

        await NewService(temp, covers, artists).ResetAsync(new ResetOptions(true));

        Assert.True(File.Exists(stray));
    }

    [Fact]
    public async Task Reset_keeps_settings_and_launch_calendar()
    {
        using var temp = new TempDb();
        using var covers = new TempDir();
        using var artists = new TempDir();
        var settings = new SettingsRepo(temp.Db);
        settings.Set("playback", "{\"accent\":\"#111111\"}");
        new StatsRecorder(temp.Db).RecordLaunch();

        await NewService(temp, covers, artists).ResetAsync(new ResetOptions(true));

        Assert.Equal("{\"accent\":\"#111111\"}", settings.Get("playback"));   // 设置保留
        Assert.Equal(1, Count(temp.Db, "app_launches"));                    // 听歌日历保留
    }

    [Fact]
    public async Task Reset_stops_watcher_before_wiping()
    {
        using var temp = new TempDb();
        using var covers = new TempDir();
        using var artists = new TempDir();
        var watcher = new FakeLibraryWatch();
        Assert.True(watcher.IsWatching);

        await NewService(temp, covers, artists, watcher).ResetAsync(new ResetOptions(true));

        Assert.True(watcher.Stopped);
        Assert.False(watcher.IsWatching);
    }

    [Fact]
    public async Task Reset_reports_songs_without_audio_key()
    {
        using var temp = new TempDb();
        using var covers = new TempDir();
        using var artists = new TempDir();
        new SongRepo(temp.Db).Upsert(NewSong(@"C:\music\a.mp3", ""));

        var result = await NewService(temp, covers, artists).ResetAsync(new ResetOptions(true));

        Assert.Equal(1, result.SongsWithoutAudioKey);
        Assert.True(result.StatsPreserved);
    }

    [Fact]
    public async Task Reset_is_idempotent_on_empty_library_and_missing_cache_folders()
    {
        using var temp = new TempDb();
        using var covers = new TempDir();
        var service = new LibraryResetService(temp.Db, new CoverRepo(covers.Path), Path.Combine(covers.Path, "no_such_artists"));

        var first = await service.ResetAsync(new ResetOptions(true));
        var second = await service.ResetAsync(new ResetOptions(true));

        Assert.Equal(0, first.SongsDeleted);
        Assert.Equal(0, second.SongsDeleted);
        Assert.Empty(first.Warnings);   // 缓存目录不存在不算失败
        Assert.Empty(second.Warnings);
    }

    /// <summary>清库保留统计：重新导入同一内容（内容 hash 相同）后逐歌统计与听歌历史自动回挂。</summary>
    [Fact]
    public async Task Reset_preserves_stats_and_reattach_restores_them_after_rescan()
    {
        using var temp = new TempDb();
        using var audio = new TempDir();
        using var covers = new TempDir();
        using var artists = new TempDir();
        File.WriteAllText(Path.Combine(audio.Path, "a.mp3"), "content-x");

        var songs = new SongRepo(temp.Db);
        var directories = new DirectoryRepo(temp.Db);
        var carryover = new StatsCarryoverRepo(temp.Db);
        var scanner = new MediaScanner(songs, directories, new FakeTagReader(), new SystemFileSystem(), null, null, carryover);

        scanner.ScanFolder(audio.Path);
        var song = Assert.Single(songs.All());
        new StatsRecorder(temp.Db).RecordPlay(song, TimeSpan.FromSeconds(90));

        var result = await NewService(temp, covers, artists).ResetAsync(new ResetOptions(PreserveStats: true));
        Assert.True(result.StatsPreserved);
        Assert.Empty(songs.All());
        Assert.True(carryover.Summary().Songs >= 1);        // 统计已按内容 hash 转存

        // 重新导入相同内容：song id 重建，但内容 hash 一致 → 回挂
        scanner.ScanFolder(audio.Path);
        var reimported = Assert.Single(songs.All());
        Assert.Equal(1, reimported.PlayCount);
        Assert.Equal(90_000, reimported.TotalPlayMs);
        Assert.Equal(1, Count(temp.Db, "play_history"));
        Assert.Equal(0, carryover.Summary().Songs);         // 已消费，不会重复回挂
    }

    [Fact]
    public async Task Reset_without_preserve_drops_carryover()
    {
        using var temp = new TempDb();
        using var covers = new TempDir();
        using var artists = new TempDir();
        var songs = new SongRepo(temp.Db);
        var songId = songs.Upsert(NewSong(@"C:\music\a.mp3", "c:AAA"));
        new StatsRecorder(temp.Db).RecordPlay(songs.GetById(songId)!, TimeSpan.FromSeconds(30));

        var result = await NewService(temp, covers, artists).ResetAsync(new ResetOptions(PreserveStats: false));

        Assert.False(result.StatsPreserved);
        Assert.Equal(0, Count(temp.Db, "stats_carryover"));
        Assert.Equal(0, Count(temp.Db, "history_carryover"));
    }

    /// <summary>转存必须跨进程重启仍有效（统计存 DB 而非内存）。</summary>
    [Fact]
    public async Task Carryover_survives_a_fresh_service_instance()
    {
        using var temp = new TempDb();
        using var covers = new TempDir();
        using var artists = new TempDir();
        var songs = new SongRepo(temp.Db);
        var id = songs.Upsert(NewSong(@"C:\music\a.mp3", "c:BBB"));
        new StatsRecorder(temp.Db).RecordPlay(songs.GetById(id)!, TimeSpan.FromSeconds(15));

        await NewService(temp, covers, artists).ResetAsync(new ResetOptions(true));

        // 模拟重启：用同一 DB 文件新建服务/仓储
        var reopened = new StatsCarryoverRepo(new Database(temp.DbPath));
        Assert.Equal(1, reopened.Summary().Songs);
    }
}
