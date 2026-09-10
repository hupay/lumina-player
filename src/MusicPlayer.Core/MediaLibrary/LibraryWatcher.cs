using MusicPlayer.Core.Data;

namespace MusicPlayer.Core.MediaLibrary;

/// <summary>媒体库监听的可控面：供「完全清空」停止自动重扫（测试可传桩）。</summary>
public interface ILibraryWatchControl
{
    /// <summary>当前是否有目录处于监听中。</summary>
    bool IsWatching { get; }

    /// <summary>停止监听全部目录：挂起后续扫描、取消防抖、释放 FileSystemWatcher，并等待在飞扫描结束。</summary>
    Task StopWatchingAsync();

    /// <summary>恢复监听能力（清空后用户再次「添加目录」时由 <see cref="LibraryWatcher.Watch"/> 隐式恢复）。</summary>
    void ResumeWatching();
}

/// <summary>
/// 后台媒体库监控：监听已记录目录的新增/变更并触发增量扫描（防抖合并），
/// 另有周期全量扫描兜底。扫描后触发 <see cref="LibraryChanged"/>，由 UI 刷新。
/// </summary>
public sealed class LibraryWatcher : IDisposable, ILibraryWatchControl
{
    private readonly MediaScanner _scanner;
    private readonly DirectoryRepo _directories;
    private readonly Dictionary<string, FileSystemWatcher> _watchers = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Timer> _debounces = new(StringComparer.OrdinalIgnoreCase);
    private readonly Timer _periodic;

    /// <summary>扫描串行闸门：保证「停止监听」能等到在飞的一次扫描结束（否则它可能在清空 directories 之后又把目录写回）。</summary>
    private readonly SemaphoreSlim _scanGate = new(1, 1);
    private volatile bool _suspended;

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

    public bool IsWatching => _watchers.Count > 0;

    /// <summary>开始监听某个目录（含子目录）。</summary>
    public void Watch(string folder)
    {
        _suspended = false;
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

    /// <summary>停止监听全部目录（保留周期定时器；挂起状态下扫描直接短路）。</summary>
    public async Task StopWatchingAsync()
    {
        _suspended = true;
        await _scanGate.WaitAsync().ConfigureAwait(false);
        try
        {
            lock (_debounces)
            {
                foreach (var timer in _debounces.Values)
                {
                    timer.Dispose();
                }
                _debounces.Clear();
            }
            foreach (var watcher in _watchers.Values)
            {
                try
                {
                    watcher.EnableRaisingEvents = false;
                    watcher.Dispose();
                }
                catch
                {
                    // 释放异常忽略：正在停止监听，不因此中断重置
                }
            }
            _watchers.Clear();
        }
        finally
        {
            _scanGate.Release();
        }
    }

    public void ResumeWatching() => _suspended = false;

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
        RunGuarded(() =>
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
        });
    }

    private void ScanAll()
    {
        if (_suspended)
        {
            return;
        }
        foreach (var folder in _directories.All())
        {
            Scan(folder);
        }
    }

    /// <summary>串行执行一次扫描；挂起（停止监听）时直接跳过。</summary>
    private void RunGuarded(Action action)
    {
        if (_suspended)
        {
            return;
        }
        _scanGate.Wait();
        try
        {
            if (_suspended)
            {
                return;
            }
            action();
        }
        finally
        {
            _scanGate.Release();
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
        _scanGate.Dispose();
    }
}
