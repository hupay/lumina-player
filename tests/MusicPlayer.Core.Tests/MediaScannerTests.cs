using MusicPlayer.Core.Data;
using MusicPlayer.Core.IO;
using MusicPlayer.Core.MediaLibrary;
using MusicPlayer.Core.Models;

namespace MusicPlayer.Core.Tests;

public class MediaScannerTests
{
    private static MediaScanner NewScanner(TempDb temp)
        => new(new SongRepo(temp.Db), new DirectoryRepo(temp.Db), new FakeTagReader(), new SystemFileSystem());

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
}
