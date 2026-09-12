using MusicPlayer.Core.Data;
using MusicPlayer.Core.Models;

namespace MusicPlayer.Core.Tests;

public class SongRepoDedupeTests
{
    [Fact]
    public void DedupeByContentKey_keeps_playlist_referenced_record()
    {
        using var temp = new TempDb();
        var songs = new SongRepo(temp.Db);
        var playlists = new PlaylistRepo(temp.Db);

        // 同一首歌（同内容 key "c:AAA"）两条记录：非 sync 真库文件 + sync 目录文件，且 sync 文件在歌单中。
        // 规则：**歌单中引用的优先保留**（删非歌单的），避免歌单悬空。
        var real = songs.Upsert(new Song { FilePath = @"C:\Music\A Song.mp3", Title = "A", AudioKey = "c:AAA", Format = "mp3" });
        var inPlaylist = songs.Upsert(new Song { FilePath = @"C:\Users\x\AppData\Local\MusicPlayer\sync\A.mp3", Title = "A", AudioKey = "c:AAA", Format = "mp3" });
        var pl = playlists.Create("歌单");
        playlists.AddSong(pl, inPlaylist);

        var result = songs.DedupeByContentKey();

        Assert.Equal(1, result.Removed);
        var left = songs.All();
        Assert.Single(left);
        Assert.Equal(inPlaylist, left[0].Id);             // 保留歌单中引用的记录
        Assert.Equal([inPlaylist], playlists.GetSongIds(pl)); // 歌单引用不悬空
    }

    [Fact]
    public void DedupeByContentKey_prefers_non_sync_when_neither_in_playlist()
    {
        using var temp = new TempDb();
        var songs = new SongRepo(temp.Db);

        // 都不在歌单 → 回退到原规则：保留非 sync 路径
        var real = songs.Upsert(new Song { FilePath = @"C:\Music\A.mp3", Title = "A", AudioKey = "c:AAA", Format = "mp3" });
        var sync = songs.Upsert(new Song { FilePath = @"C:\Users\x\AppData\Local\MusicPlayer\sync\A.mp3", Title = "A", AudioKey = "c:AAA", Format = "mp3" });

        var result = songs.DedupeByContentKey();

        Assert.Equal(1, result.Removed);
        Assert.Equal(real, songs.All()[0].Id);
    }

    [Fact]
    public void DedupeByContentKey_merges_legacy_key_copy_with_migrated_content()
    {
        using var temp = new TempDb();
        using var dir = new TempDir();
        // 两个不同文件，但内容相同（同一首歌的两份拷贝）
        var f1 = Path.Combine(dir.Path, "same1.mp3");
        var f2 = Path.Combine(dir.Path, "same2.mp3");
        File.WriteAllText(f1, "content-x");
        File.WriteAllText(f2, "content-x");
        var sha = MusicPlayer.Core.Models.AudioKeyGen.FromContent(File.ReadAllBytes(f1)); // 内容 hash（c: 前缀）
        var songs = new SongRepo(temp.Db);

        // 一份已迁移（c: 内容 key），另一份旧 key（路径 key），但内容相同 → 应归并成一份
        songs.Upsert(new Song { FilePath = f1, Title = "A", AudioKey = sha, Format = "mp3" });
        songs.Upsert(new Song { FilePath = f2, Title = "A", AudioKey = "abcdef123456", Format = "mp3" });

        var result = songs.DedupeByContentKey();

        Assert.Equal(1, result.Removed);
        Assert.Single(songs.All());
    }

    [Fact]
    public void DedupeByContentKey_does_not_touch_unique_songs()
    {
        using var temp = new TempDb();
        var songs = new SongRepo(temp.Db);
        songs.Upsert(new Song { FilePath = "a.mp3", Title = "A", AudioKey = "c:A", Format = "mp3" });
        songs.Upsert(new Song { FilePath = "b.mp3", Title = "B", AudioKey = "c:B", Format = "mp3" });

        Assert.Equal(0, songs.DedupeByContentKey().Removed);
        Assert.Equal(2, songs.All().Count);
    }

    [Fact]
    public void CountContentDuplicates_counts_duplicates_without_modifying()
    {
        using var temp = new TempDb();
        var songs = new SongRepo(temp.Db);
        songs.Upsert(new Song { FilePath = "a.mp3", Title = "A", AudioKey = "c:X", Format = "mp3" });
        songs.Upsert(new Song { FilePath = "b.mp3", Title = "A", AudioKey = "c:X", Format = "mp3" }); // 同内容
        songs.Upsert(new Song { FilePath = "c.mp3", Title = "C", AudioKey = "c:Y", Format = "mp3" }); // 唯一

        Assert.Equal(1, songs.CountContentDuplicates());
        Assert.Equal(3, songs.All().Count); // dry-run，不改库
    }

    [Fact]
    public void DedupeByContentKey_with_content_hasher_merges_unreadable_rows()
    {
        using var temp = new TempDb();
        var songs = new SongRepo(temp.Db);
        // content:// 路径在 Core 的 File API 下读不到（模拟 Android content:// 行），
        // 但提供内容 hasher 后能按真实内容 hash 归并 → 两条合一条
        var sha = MusicPlayer.Core.Models.AudioKeyGen.FromContent(System.Text.Encoding.UTF8.GetBytes("same-bytes"));
        songs.Upsert(new Song { FilePath = "content://media/external/downloads/1", Title = "A", AudioKey = "legacy-key-1", Format = "flac" });
        songs.Upsert(new Song { FilePath = "content://media/external/downloads/2", Title = "A", AudioKey = "legacy-key-2", Format = "flac" });

        var result = songs.DedupeByContentKey(_ => sha); // 假 hasher：两行都返回同内容 hash

        Assert.Equal(1, result.Removed);
        Assert.Single(songs.All());
    }

    [Fact]
    public void DeleteUnreadableSongs_removes_missing_files()
    {
        using var temp = new TempDb();
        using var dir = new TempDir();
        var songs = new SongRepo(temp.Db);
        var f1 = Path.Combine(dir.Path, "a.mp3");
        File.WriteAllText(f1, "x");
        songs.Upsert(new Song { FilePath = f1, Title = "A", AudioKey = "c:A", Format = "mp3" });                    // 文件存在
        songs.Upsert(new Song { FilePath = Path.Combine(dir.Path, "gone.mp3"), Title = "B", AudioKey = "c:B", Format = "mp3" }); // 文件不存在

        var removed = songs.DeleteUnreadableSongs();

        Assert.Equal(1, removed);
        var left = songs.All();
        Assert.Single(left);
        Assert.Equal("A", left[0].Title); // 保留文件存在的
    }

    [Fact]
    public void DeleteUnreadableSongs_uses_provided_fileExists()
    {
        using var temp = new TempDb();
        var songs = new SongRepo(temp.Db);
        songs.Upsert(new Song { FilePath = "content://media/external/downloads/1", Title = "A", AudioKey = "c:A", Format = "mp3" });
        songs.Upsert(new Song { FilePath = "content://media/external/downloads/2", Title = "B", AudioKey = "c:B", Format = "mp3" });

        Assert.Equal(0, songs.DeleteUnreadableSongs(fileExists: _ => true)); // 自定义判定全部可读 → 不删
        Assert.Equal(2, songs.All().Count);

        Assert.Equal(2, songs.DeleteUnreadableSongs()); // 默认 File.Exists 对 content:// 判不可读 → 全删
        Assert.Empty(songs.All());
    }

    [Fact]
    public void DedupeByContentKey_keeps_keep_lyrics_when_dup_has_lyrics()
    {
        using var temp = new TempDb();
        var songs = new SongRepo(temp.Db);
        var lyrics = new LyricsRepo(temp.Db);
        var keep = songs.Upsert(new Song { FilePath = "a.mp3", Title = "A", AudioKey = "c:X", Format = "mp3" });
        var dup = songs.Upsert(new Song { FilePath = "b.mp3", Title = "A", AudioKey = "c:X", Format = "mp3" });
        lyrics.Upsert(keep, "keep-lrc", "local");
        lyrics.Upsert(dup, "dup-lrc", "local"); // 保留项已有歌词 + 重复项也有 → 之前会 UNIQUE 冲突

        var result = songs.DedupeByContentKey(); // 不应抛异常

        Assert.Equal(1, result.Removed);
        Assert.Single(songs.All());
        Assert.Equal("keep-lrc", lyrics.Get(keep)); // 保留保留项歌词
        Assert.Null(lyrics.Get(dup));               // 重复项歌词已删
    }

    [Fact]
    public void DedupeByContentKey_merges_history_same_day()
    {
        using var temp = new TempDb();
        var songs = new SongRepo(temp.Db);
        var keep = songs.Upsert(new Song { FilePath = "a.mp3", Title = "A", AudioKey = "c:X", Format = "mp3" });
        var dup = songs.Upsert(new Song { FilePath = "b.mp3", Title = "A", AudioKey = "c:X", Format = "mp3" });
        InsertHistory(temp.Db, keep, "2026-08-31", 3, 120);
        InsertHistory(temp.Db, dup, "2026-08-31", 2, 80); // 同一天 → 累加，不冲突

        var result = songs.DedupeByContentKey();

        Assert.Equal(1, result.Removed);
        var (count, ms) = GetHistory(temp.Db, keep, "2026-08-31");
        Assert.Equal(5, count);
        Assert.Equal(200, ms);
    }

    private static void InsertHistory(Database db, long songId, string day, int count, long ms)
    {
        using var conn = db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "INSERT INTO play_history(day, song_id, play_count, play_ms) VALUES($d,$s,$c,$m)";
        cmd.Parameters.AddWithValue("$d", day);
        cmd.Parameters.AddWithValue("$s", songId);
        cmd.Parameters.AddWithValue("$c", count);
        cmd.Parameters.AddWithValue("$m", ms);
        cmd.ExecuteNonQuery();
    }

    private static (int Count, long Ms) GetHistory(Database db, long songId, string day)
    {
        using var conn = db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT play_count, play_ms FROM play_history WHERE song_id=$s AND day=$d";
        cmd.Parameters.AddWithValue("$s", songId);
        cmd.Parameters.AddWithValue("$d", day);
        using var r = cmd.ExecuteReader();
        if (!r.Read()) return (0, 0);
        return (r.GetInt32(0), r.GetInt64(1));
    }

    [Fact]
    public void DedupeByContentKey_reports_progress()
    {
        using var temp = new TempDb();
        var songs = new SongRepo(temp.Db);
        songs.Upsert(new Song { FilePath = "a.mp3", Title = "A", AudioKey = "c:X", Format = "mp3" });
        songs.Upsert(new Song { FilePath = "b.mp3", Title = "A", AudioKey = "c:X", Format = "mp3" }); // 同组
        songs.Upsert(new Song { FilePath = "c.mp3", Title = "C", AudioKey = "c:Y", Format = "mp3" }); // 独立组

        var last = (c: -1, t: -1);
        var calls = 0;
        songs.DedupeByContentKey(progress: (c, t) => { last = (c, t); calls++; });

        Assert.True(calls >= 1);
        Assert.Equal(3, last.t); // 3 行 → 文件粒度总数 3
        Assert.Equal(3, last.c); // 结束时报 (total, total)
    }

    [Fact]
    public void DedupeByContentKey_hasher_null_keeps_unreadable_rows_apart()
    {
        using var temp = new TempDb();
        var songs = new SongRepo(temp.Db);
        // 无 hasher 且文件读不到（content://）→ 各自独立，不去重（避免误合并）
        songs.Upsert(new Song { FilePath = "content://media/external/downloads/1", Title = "A", AudioKey = "legacy-key-1", Format = "flac" });
        songs.Upsert(new Song { FilePath = "content://media/external/downloads/2", Title = "A", AudioKey = "legacy-key-2", Format = "flac" });

        Assert.Equal(0, songs.DedupeByContentKey().Removed);
        Assert.Equal(2, songs.All().Count);
    }

    [Fact]
    public void DedupeByContentKey_backfills_content_key_for_unique_row()
    {
        using var temp = new TempDb();
        using var dir = new TempDir();
        var file = Path.Combine(dir.Path, "a.mp3");
        File.WriteAllText(file, "content-x");
        var expected = AudioKeyGen.FromContent(File.ReadAllBytes(file));
        var songs = new SongRepo(temp.Db);
        // 只有单行（没有同内容孪生行）也要被补成内容 hash：否则扫描按内容 hash 认不出这行，
        // 会一直拿"同一首歌两条记录"的状态僵着。
        songs.Upsert(new Song { FilePath = file, Title = "A", AudioKey = "ABCDEF123456", Format = "mp3" });

        var result = songs.DedupeByContentKey();

        Assert.Equal(0, result.Removed);
        Assert.Equal(1, result.Rekeyed);
        Assert.NotNull(songs.GetByAudioKey(expected));
        // 幂等：再跑一次不再改写 —— "Rekeyed == 0" 即迁移完成的信号
        Assert.Equal(0, songs.DedupeByContentKey().Rekeyed);
    }

    [Fact]
    public void DedupeByContentKey_never_persists_legacy_placeholder_key()
    {
        using var temp = new TempDb();
        var songs = new SongRepo(temp.Db);
        // 读不到内容（content:// 且无 hasher）→ 分组键是 "legacy:"+id 占位符，**绝不能**写回 audio_key
        songs.Upsert(new Song { FilePath = "content://media/external/audio/media/1", Title = "A", AudioKey = "OLDLONGKEY", Format = "mp3" });

        var result = songs.DedupeByContentKey();

        Assert.Equal(0, result.Rekeyed);
        Assert.Equal("OLDLONGKEY", songs.All()[0].AudioKey);
    }

    [Fact]
    public void DedupeByContentKey_prefers_row_inside_registered_folder()
    {
        using var temp = new TempDb();
        using var dir = new TempDir();
        var songs = new SongRepo(temp.Db);
        new DirectoryRepo(temp.Db).Upsert(dir.Path); // 注册为扫描目录
        // 两行都不在歌单、path 长度也不同：注册目录内那行（扫描来的，时长/标题正确）应胜出，
        // 否则清理完列表里仍是那条 "-:--" 的同步登记行，看起来像没修好。
        var scanned = songs.Upsert(new Song { FilePath = Path.Combine(dir.Path, "a.mp3"), Title = "A", AudioKey = "c:X", Format = "mp3" });
        songs.Upsert(new Song { FilePath = "content://media/external/audio/media/1", Title = "A", AudioKey = "c:X", Format = "mp3" });

        var result = songs.DedupeByContentKey();

        Assert.Equal(1, result.Removed);
        Assert.Equal(scanned, songs.All()[0].Id);
    }

    [Fact]
    public void DedupeByContentKey_rekeys_survivor_of_merged_group()
    {
        using var temp = new TempDb();
        using var dir = new TempDir();
        var f1 = Path.Combine(dir.Path, "a.mp3");
        var f2 = Path.Combine(dir.Path, "b.mp3");
        File.WriteAllText(f1, "same-bytes");
        File.WriteAllText(f2, "same-bytes");
        var expected = AudioKeyGen.FromContent(File.ReadAllBytes(f1));
        var songs = new SongRepo(temp.Db);
        // 两个不同 path、同内容、都是旧格式 key → 归并成一行，且幸存行也已是内容 hash
        songs.Upsert(new Song { FilePath = f1, Title = "A", AudioKey = "OLDKEY1", Format = "mp3" });
        songs.Upsert(new Song { FilePath = f2, Title = "A", AudioKey = "OLDKEY2", Format = "mp3" });

        var result = songs.DedupeByContentKey();

        Assert.Equal(1, result.Removed);
        var left = songs.All();
        Assert.Single(left);
        Assert.Equal(expected, left[0].AudioKey);
    }

    [Fact]
    public void DedupeByContentKey_with_hasher_rekeys_content_uri_rows()
    {
        using var temp = new TempDb();
        var songs = new SongRepo(temp.Db);
        var sha = AudioKeyGen.FromContent(System.Text.Encoding.UTF8.GetBytes("same"));
        songs.Upsert(new Song { FilePath = "content://media/external/audio/media/1", Title = "A", AudioKey = "old-1", Format = "flac" });
        songs.Upsert(new Song { FilePath = "content://media/external/audio/media/2", Title = "A", AudioKey = "old-2", Format = "flac" });

        var result = songs.DedupeByContentKey(_ => sha);

        Assert.Equal(1, result.Removed);
        Assert.Equal(2, result.Rekeyed); // 补 key 在归并之前：两行都先被补成本轮算出的内容 hash
        Assert.Single(songs.All());
        Assert.Equal(sha, songs.All()[0].AudioKey);
    }
}
