using MusicPlayer.Core.Data;
using MusicPlayer.Core.IO;
using MusicPlayer.Core.MediaLibrary;

namespace MusicPlayer.Core.Tests;

public class LibraryWatcherTests
{
    [Fact]
    public async Task StopWatching_clears_watchers_and_watch_resumes()
    {
        using var temp = new TempDb();
        using var dir = new TempDir();
        var directories = new DirectoryRepo(temp.Db);
        directories.Upsert(dir.Path);
        var scanner = new MediaScanner(new SongRepo(temp.Db), directories, new FakeTagReader(), new SystemFileSystem());
        using var watcher = new LibraryWatcher(scanner, directories);

        Assert.True(watcher.IsWatching);

        await watcher.StopWatchingAsync();
        Assert.False(watcher.IsWatching);

        watcher.Watch(dir.Path);            // 清空后用户再次「添加目录」→ 恢复监听
        Assert.True(watcher.IsWatching);
    }

    /// <summary>停止监听后，目录里的文件变动不应再触发扫描（否则清空的库会被自动导回）。</summary>
    [Trait("Category", "Timing")]
    [Fact]
    public async Task Scan_does_not_fire_after_stop()
    {
        using var temp = new TempDb();
        using var dir = new TempDir();
        var directories = new DirectoryRepo(temp.Db);
        directories.Upsert(dir.Path);
        var scanner = new MediaScanner(new SongRepo(temp.Db), directories, new FakeTagReader(), new SystemFileSystem());
        using var watcher = new LibraryWatcher(scanner, directories);

        var fired = false;
        watcher.LibraryChanged += () => fired = true;

        await watcher.StopWatchingAsync();
        File.WriteAllText(Path.Combine(dir.Path, "new.mp3"), "x");
        await Task.Delay(TimeSpan.FromSeconds(3.5));   // 超过 3s 防抖窗口

        Assert.False(fired);
    }
}
