using MusicPlayer.Core.Data;

namespace MusicPlayer.Core.MediaLibrary;

/// <summary>
/// 后台媒体库监控：监听已记录目录的新增/变更并触发增量扫描（防抖合并），
/// 另有周期全量扫描兜底。扫描后触发 <see cref="LibraryChanged"/>，由 UI 刷新。
/// </summary>
public sealed class LibraryWatcher : IDisposable
{
    private readonly MediaScanner _scanner;
    private readonly DirectoryRepo _directories;
    private readonly Dictionary<string, FileSystemWatcher> _watchers = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Timer> _debounces = new(StringComparer.OrdinalIgnoreCase);
    private readonly Timer _periodic;

    public LibraryWatcher(MediaScanner scanner, DirectoryRepo directories)
    {
        _scanner = scanner;
        _directories = directories;
        foreach (var folder in directories.All())
        {
            Watch(folder);
        }
        _periodic = new Timer(_ => ScanAll(), null, TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(10));
    }

    /// <summary>一次扫描完成（可能有新增/变更）后触发。</summary>
    public event Action? LibraryChanged;

    /// <summary>开始监听某个目录（含子目录）。</summary>
    public void Watch(string folder)
    {
        if (!Directory.Exists(folder) || _watchers.ContainsKey(folder))
        {
            return;
        }

        FileSystemWatcher watcher;
        try
        {
            watcher = new FileSystemWatcher(folder)
            {
                IncludeSubdirectories = true,
                EnableRaisingEvents = true
            };
        }
        catch (PlatformNotSupportedException)
        {
            // Android 等无 FileSystemWatcher 的平台：静默降级为周期全量扫描（_periodic）
            return;
        }
        watcher.Created += (_, _) => Debounce(folder);
        watcher.Changed += (_, _) => Debounce(folder);
        watcher.Renamed += (_, _) => Debounce(folder);
        watcher.Deleted += (_, _) => Debounce(folder);
        _watchers[folder] = watcher;
    }

    private void Debounce(string folder)
    {
        lock (_debounces)
        {
            if (_debounces.TryGetValue(folder, out var existing))
            {
                existing.Change(TimeSpan.FromSeconds(3), Timeout.InfiniteTimeSpan);
                return;
            }
            var timer = new Timer(_ =>
            {
                lock (_debounces)
                {
                    _debounces.Remove(folder);
                }
                Scan(folder);
            }, null, TimeSpan.FromSeconds(3), Timeout.InfiniteTimeSpan);
            _debounces[folder] = timer;
        }
    }

    private void Scan(string folder)
    {
        try
        {
            _scanner.ScanFolder(folder, removeMissing: true);
            LibraryChanged?.Invoke();
        }
        catch
        {
            // 文件占用/扫描异常忽略，下次触发再扫
        }
    }

    private void ScanAll()
    {
        foreach (var folder in _directories.All())
        {
            Scan(folder);
        }
    }

    public void Dispose()
    {
        _periodic.Dispose();
        foreach (var watcher in _watchers.Values)
        {
            watcher.Dispose();
        }
        foreach (var timer in _debounces.Values)
        {
            timer.Dispose();
        }
    }
}
