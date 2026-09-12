using MusicPlayer.Core.Data;
using MusicPlayer.Core.IO;
using MusicPlayer.Core.MediaLibrary;
using MusicPlayer.Core.Models;

namespace MusicPlayer.Core.Tests;

public class MediaScannerTests
{
    private static MediaScanner NewScanner(TempDb temp)
        => new(new SongRepo(temp.Db), new DirectoryRepo(temp.Db), new FakeTagReader(), new SystemFileSystem());

    private static MediaScanner NewScanner(TempDb temp, CoverRepo? covers, LyricsRepo? lyrics)
        => new(new SongRepo(temp.Db), new DirectoryRepo(temp.Db), new FakeTagReader(), new SystemFileSystem(), covers, lyrics);

    [Fact]
    public void Scan_adds_new_songs()
    {
        using var temp = new TempDb();
        using var dir = new TempDir();
        File.WriteAllText(Path.Combine(dir.Path, "a.mp3"), "x");
        File.WriteAllText(Path.Combine(dir.Path, "b.flac"), "y");

        var result = NewScanner(temp).ScanFolder(dir.Path);

        Assert.Equal(2, result.Added);
        Assert.Equal(2, new SongRepo(temp.Db).All().Count);
    }

    [Fact]
    public void Rescan_skips_unchanged_files()
    {
        using var temp = new TempDb();
        using var dir = new TempDir();
        File.WriteAllText(Path.Combine(dir.Path, "a.mp3"), "x");
        File.WriteAllText(Path.Combine(dir.Path, "b.flac"), "y");
        var scanner = NewScanner(temp);

        scanner.ScanFolder(dir.Path);
        var second = scanner.ScanFolder(dir.Path);

        Assert.Equal(2, second.Skipped);
        Assert.Equal(0, second.TotalChanged);
    }

    [Fact]
    public void Scan_updates_when_mtime_changes()
    {
        using var temp = new TempDb();
        using var dir = new TempDir();
        var file = Path.Combine(dir.Path, "a.mp3");
        File.WriteAllText(file, "x");
        var scanner = NewScanner(temp);

        scanner.ScanFolder(dir.Path);
        File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddSeconds(1));
        var second = scanner.ScanFolder(dir.Path);

        Assert.Equal(1, second.Updated);
    }

    [Fact]
    public void Scan_ignores_unsupported_extensions()
    {
        using var temp = new TempDb();
        using var dir = new TempDir();
        File.WriteAllText(Path.Combine(dir.Path, "a.mp3"), "x");
        File.WriteAllText(Path.Combine(dir.Path, "b.txt"), "x");

        var result = NewScanner(temp).ScanFolder(dir.Path);

        Assert.Equal(1, result.Added);
    }

    [Fact]
    public void Scan_removeMissing_deletes_stale_entries()
    {
        using var temp = new TempDb();
        using var dir = new TempDir();
        var file = Path.Combine(dir.Path, "a.mp3");
        File.WriteAllText(file, "x");
        var scanner = NewScanner(temp);

        scanner.ScanFolder(dir.Path);
        File.Delete(file);
        scanner.ScanFolder(dir.Path, removeMissing: true);

        Assert.Empty(new SongRepo(temp.Db).All());
    }

    [Fact]
    public void Scan_removeMissing_does_not_delete_songs_outside_folder()
    {
        using var temp = new TempDb();
        using var dir = new TempDir();
        using var other = new TempDir();
        var inFolder = Path.Combine(dir.Path, "a.mp3");
        var outside = Path.Combine(other.Path, "b.mp3");
        File.WriteAllText(inFolder, "content-a");   // 内容不同 → 内容 key 不同，不应被去重误删
        File.WriteAllText(outside, "content-b");
        var repo = new SongRepo(temp.Db);
        var scanner = new MediaScanner(repo, new DirectoryRepo(temp.Db), new FakeTagReader(), new SystemFileSystem());

        scanner.ScanFolder(dir.Path);                  // 扫 dir（含 a.mp3）
        scanner.ScanFolder(other.Path);                // 扫 other（含 b.mp3）
        File.Delete(inFolder);                          // 删 dir 里的 a
        scanner.ScanFolder(dir.Path, removeMissing: true); // 扫 dir 并移除缺失

        // b.mp3 在 other 文件夹，不属本次扫描 → 不应被删；a.mp3 在 dir 且已删 → 应被删
        var all = repo.All();
        Assert.Single(all);
        Assert.Equal(outside, all[0].FilePath);
    }

    [Fact]
    public void Scan_removeMissing_does_not_delete_content_uri_songs()
    {
        using var temp = new TempDb();
        using var dir = new TempDir(); // 空文件夹（无文件）
        var repo = new SongRepo(temp.Db);
        repo.Upsert(new Song { FilePath = "content://media/external/downloads/99", Title = "DL", AudioKey = "K", Format = "mp3" });
        var scanner = new MediaScanner(repo, new DirectoryRepo(temp.Db), new FakeTagReader(), new SystemFileSystem());

        scanner.ScanFolder(dir.Path, removeMissing: true);

        // content:// 下载歌不属于任何扫描文件夹 → 不被误删；空文件夹扫描也不应删除它
        var all = repo.All();
        Assert.Single(all);
        Assert.Equal("content://media/external/downloads/99", all[0].FilePath);
    }

    [Fact]
    public void Scan_uses_filename_as_title_when_tag_title_missing()
    {
        using var temp = new TempDb();
        using var dir = new TempDir();
        File.WriteAllText(Path.Combine(dir.Path, "a.mp3"), "x");

        var scanner = new MediaScanner(new SongRepo(temp.Db), new DirectoryRepo(temp.Db),
            new FakeTagReader { Result = new() { Title = "", DurationMs = 1000 } }, new SystemFileSystem());
        scanner.ScanFolder(dir.Path);

        var all = new SongRepo(temp.Db).All();
        Assert.Single(all);
        Assert.Equal("a", all[0].Title);
    }

    [Fact]
    public void Rescan_fixes_legacy_empty_title_even_if_unchanged()
    {
        using var temp = new TempDb();
        using var dir = new TempDir();
        var file = Path.Combine(dir.Path, "a.mp3");
        File.WriteAllText(file, "x");
        var repo = new SongRepo(temp.Db);
        // 模拟旧版本遗留的空标题行（文件未变，但因标题为空应被重读修复）
        repo.Upsert(new Song
        {
            FilePath = file,
            Title = "",
            SizeBytes = new FileInfo(file).Length,
            FileModifiedAt = File.GetLastWriteTimeUtc(file),
            AudioKey = "LEGACY",
            Format = "mp3"
        });

        var scanner = new MediaScanner(repo, new DirectoryRepo(temp.Db),
            new FakeTagReader { Result = new() { Title = "", DurationMs = 1000 } }, new SystemFileSystem());
        var second = scanner.ScanFolder(dir.Path);

        Assert.Equal(1, second.Updated);
        var all = repo.All();
        Assert.Single(all);
        Assert.Equal("a", all[0].Title);
    }

    [Fact]
    public void Scan_audioKey_is_stream_content_hash()
    {
        using var temp = new TempDb();
        using var dir = new TempDir();
        var file = Path.Combine(dir.Path, "a.mp3");
        File.WriteAllText(file, "content-x");
        var scanner = new MediaScanner(new SongRepo(temp.Db), new DirectoryRepo(temp.Db),
            new FakeTagReader(), new SystemFileSystem());

        scanner.ScanFolder(dir.Path);

        var all = new SongRepo(temp.Db).All();
        var song = Assert.Single(all);
        using (var s = File.OpenRead(file))
        {
            Assert.Equal(AudioKeyGen.FromStream(s), song.AudioKey);
        }
    }

    [Fact]
    public void Scan_persists_embedded_cover_file()
    {
        using var temp = new TempDb();
        using var dir = new TempDir();
        using var coversDir = new TempDir();
        File.WriteAllText(Path.Combine(dir.Path, "a.mp3"), "x");
        var covers = new CoverRepo(coversDir.Path);

        var scanner = new MediaScanner(new SongRepo(temp.Db), new DirectoryRepo(temp.Db),
            new FakeTagReader { Result = new() { Title = "T", Cover = new byte[] { 1, 2, 3, 4 }, DurationMs = 1000 } },
            new SystemFileSystem(), covers, null);
        scanner.ScanFolder(dir.Path);

        var song = Assert.Single(new SongRepo(temp.Db).All());
        Assert.True(song.HasCover);
        Assert.Equal(SongCoverSource.Embedded, song.CoverSource);
        var path = covers.Get(song.Id);   // 封面文件必须已落盘（此前缺失是本 bug 根因）
        Assert.NotNull(path);
        Assert.True(File.Exists(path));
    }

    [Fact]
    public void Scan_persists_embedded_lyrics_once()
    {
        using var temp = new TempDb();
        using var dir = new TempDir();
        var file = Path.Combine(dir.Path, "a.mp3");
        File.WriteAllText(file, "x");
        var lyrics = new LyricsRepo(temp.Db);
        var repo = new SongRepo(temp.Db);
        var tagger = new FakeTagReader { Result = new() { Title = "T", Lyrics = "第一行\n第二行", DurationMs = 1000 } };
        var scanner = new MediaScanner(repo, new DirectoryRepo(temp.Db), tagger, new SystemFileSystem(), null, lyrics);

        scanner.ScanFolder(dir.Path);
        var id = repo.All()[0].Id;
        Assert.True(lyrics.Has(id));
        Assert.Equal("第一行\n第二行", lyrics.Get(id));

        // 文件变更重扫：已有歌词不覆盖（保留首见内容）
        File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddSeconds(1));
        tagger.Result = tagger.Result with { Lyrics = "B" };
        var second = scanner.ScanFolder(dir.Path);
        Assert.Equal(1, second.Updated);
        Assert.Equal("第一行\n第二行", lyrics.Get(id));
    }

    /// <summary>反向补齐：封面文件在 covers 目录、但库里 has_cover=0（历史遗留）→ 扫描时补上标记，专辑卡片才能显示封面。</summary>
    [Fact]
    public void Scan_marks_has_cover_when_cover_file_already_exists()
    {
        using var temp = new TempDb();
        using var dir = new TempDir();
        using var coversDir = new TempDir();
        var file = Path.Combine(dir.Path, "a.mp3");
        File.WriteAllText(file, "x");
        var repo = new SongRepo(temp.Db);
        var id = repo.Upsert(new Song
        {
            FilePath = file,
            Title = "T",
            Format = "mp3",
            SizeBytes = new FileInfo(file).Length,
            FileModifiedAt = File.GetLastWriteTimeUtc(file),
            AudioKey = "c:" + new string('b', 16),
            HasCover = false,
            CoverSource = SongCoverSource.None
        });
        var covers = new CoverRepo(coversDir.Path);
        covers.Save(id, new byte[] { 1, 2, 3, 4 }, notify: false);   // 文件已在，但库里没标记

        var scanner = new MediaScanner(repo, new DirectoryRepo(temp.Db), new FakeTagReader(),
            new SystemFileSystem(), covers, null);
        var result = scanner.ScanFolder(dir.Path);

        Assert.Equal(1, result.Skipped);                 // 文件未变仍走跳过分支
        Assert.True(repo.GetById(id)!.HasCover);         // 但标记被补上
    }

    [Fact]
    public void Scan_heals_missing_cover_file_for_unchanged_song()
    {
        using var temp = new TempDb();
        using var dir = new TempDir();
        using var coversDir = new TempDir();
        var file = Path.Combine(dir.Path, "a.mp3");
        File.WriteAllText(file, "x");
        var repo = new SongRepo(temp.Db);
        // 模拟旧版本遗留：HasCover=true 但封面文件从未落盘，文件未变应走 heal 补存
        var id = repo.Upsert(new Song
        {
            FilePath = file,
            Title = "T",
            Format = "mp3",
            SizeBytes = new FileInfo(file).Length,
            FileModifiedAt = File.GetLastWriteTimeUtc(file),
            AudioKey = "c:" + new string('a', 16),
            HasCover = true,
            CoverSource = SongCoverSource.Embedded
        });
        var covers = new CoverRepo(coversDir.Path);
        var scanner = new MediaScanner(repo, new DirectoryRepo(temp.Db),
            new FakeTagReader { Result = new() { Title = "T", Cover = new byte[] { 9, 8, 7 }, DurationMs = 1000 } },
            new SystemFileSystem(), covers, null);

        var result = scanner.ScanFolder(dir.Path);

        Assert.Equal(1, result.Skipped);
        Assert.NotNull(covers.Get(id));
        Assert.True(File.Exists(covers.Get(id)!));
    }

    // ===== 入库身份 = 内容 hash（同一首歌不再出现"同步登记行 + 扫描导入行"两条） =====

    [Fact]
    public void Scan_absorbs_row_registered_at_other_path_and_rewrites_path()
    {
        using var temp = new TempDb();
        using var dir = new TempDir();
        var file = Path.Combine(dir.Path, "a.mp3");
        File.WriteAllText(file, "content-absorb");
        var repo = new SongRepo(temp.Db);
        var key = AudioKeyGen.FromContent(File.ReadAllBytes(file));
        // 模拟"同步下载登记"的行：path 是 MediaStore URI（不在任何扫描目录下）、时长缺失（列表显示 "-:--"）
        var synced = repo.Upsert(new Song
        {
            FilePath = "content://media/external/audio/media/1000008032",
            Title = "对端标题",
            Artist = "对端歌手",
            AudioKey = key,
            Format = "mp3",
            DurationMs = null
        });
        var scanner = new MediaScanner(repo, new DirectoryRepo(temp.Db),
            new FakeTagReader { Result = new() { Title = "标签标题", Artist = "", DurationMs = 1000 } }, new SystemFileSystem());

        var first = scanner.ScanFolder(dir.Path);

        Assert.Equal(0, first.Added); // 不新增：同一内容已在库
        Assert.Equal(1, first.Updated);
        var all = repo.All();
        Assert.Single(all);
        Assert.Equal(synced, all[0].Id);       // id 不变 → 歌单/历史/歌词/封面引用不悬空
        Assert.Equal(file, all[0].FilePath);   // path 改写成扫描到的路径
        Assert.Equal(1000, all[0].DurationMs); // 时长补上（不再 "-:--"）
        Assert.Equal("对端歌手", all[0].Artist); // 标签里的空字段不覆盖对端元数据

        // 收敛：下一轮按 path 命中直接跳过（不再重读标签 / 重算全量内容 hash）
        var second = scanner.ScanFolder(dir.Path);
        Assert.Equal(1, second.Skipped);
        Assert.Single(repo.All());
    }

    [Fact]
    public void Scan_does_not_rewrite_path_when_row_inside_scanned_folder()
    {
        using var temp = new TempDb();
        using var dir = new TempDir();
        var f1 = Path.Combine(dir.Path, "a.mp3");
        var f2 = Path.Combine(dir.Path, "b.mp3");
        File.WriteAllText(f1, "same-bytes");
        File.WriteAllText(f2, "same-bytes");
        var repo = new SongRepo(temp.Db);
        var dirs = new DirectoryRepo(temp.Db);
        dirs.Upsert(dir.Path); // 目录已注册（模拟"扫描导入过"）
        var key = AudioKeyGen.FromContent(File.ReadAllBytes(f2));
        var existingId = repo.Upsert(new Song
        {
            FilePath = f2,
            Title = "T",
            Format = "mp3",
            AudioKey = key,
            SizeBytes = new FileInfo(f2).Length,
            FileModifiedAt = File.GetLastWriteTimeUtc(f2),
            DurationMs = null
        });
        var scanner = new MediaScanner(repo, dirs,
            new FakeTagReader { Result = new() { Title = "T", DurationMs = 1000 } }, new SystemFileSystem());

        scanner.ScanFolder(dir.Path);

        var all = repo.All();
        Assert.Single(all);                    // 两份同内容真文件合成一行
        Assert.Equal(existingId, all[0].Id);
        Assert.Equal(f2, all[0].FilePath);     // 既有行本就在注册目录内 → 不改写 path（顺序无关、幂等）

        scanner.ScanFolder(dir.Path);          // 再扫一次结果一致：不来回翻转
        var again = repo.All();
        Assert.Single(again);
        Assert.Equal(f2, again[0].FilePath);
    }

    [Fact]
    public void Scan_absorb_keeps_existing_cover_and_heals_lyrics()
    {
        using var temp = new TempDb();
        using var dir = new TempDir();
        using var coversDir = new TempDir();
        var file = Path.Combine(dir.Path, "a.mp3");
        File.WriteAllText(file, "content-cover");
        var repo = new SongRepo(temp.Db);
        var covers = new CoverRepo(coversDir.Path);
        var lyrics = new LyricsRepo(temp.Db);
        var key = AudioKeyGen.FromContent(File.ReadAllBytes(file));
        var id = repo.Upsert(new Song
        {
            FilePath = "content://media/external/audio/media/7",
            Title = "T",
            Format = "mp3",
            AudioKey = key,
            HasCover = true,
            CoverSource = SongCoverSource.Sync
        });
        covers.Save(id, new byte[] { 1, 2, 3 }, notify: false); // 同步已落盘的封面
        var scanner = new MediaScanner(repo, new DirectoryRepo(temp.Db),
            new FakeTagReader { Result = new() { Title = "T", Lyrics = "内嵌歌词", DurationMs = 1000 } },
            new SystemFileSystem(), covers, lyrics);

        scanner.ScanFolder(dir.Path);

        var s = repo.GetById(id)!;
        Assert.True(s.HasCover);                      // 标签无封面，不能清掉已同步的封面标记
        Assert.Equal(SongCoverSource.Sync, s.CoverSource);
        Assert.NotNull(covers.Get(id));
        Assert.Equal("内嵌歌词", lyrics.Get(id));      // 内嵌歌词被补上
    }

    [Fact]
    public void Scan_does_not_absorb_legacy_key_row()
    {
        using var temp = new TempDb();
        using var dir = new TempDir();
        File.WriteAllText(Path.Combine(dir.Path, "a.mp3"), "content-legacy");
        var repo = new SongRepo(temp.Db);
        // 旧格式 key（非 c: 前缀）与内容 hash 不可比 → 吸收分支命中不了它，扫描会新增一行。
        // 钉住这个"迁移前"行为：存量旧 key 的行必须跑一次设置页「清理重复」才会被补成内容 hash。
        repo.Upsert(new Song { FilePath = "content://media/external/audio/media/9", Title = "T", AudioKey = "ABCDEF123456", Format = "mp3" });
        var scanner = new MediaScanner(repo, new DirectoryRepo(temp.Db), new FakeTagReader(), new SystemFileSystem());

        var result = scanner.ScanFolder(dir.Path);

        Assert.Equal(1, result.Added);
        Assert.Equal(2, repo.All().Count);
    }
}
