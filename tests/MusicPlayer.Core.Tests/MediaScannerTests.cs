using MusicPlayer.Core.Data;
using MusicPlayer.Core.IO;
using MusicPlayer.Core.MediaLibrary;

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
}
