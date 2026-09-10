using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using MusicPlayer;
using MusicPlayer.Core.Data;
using MusicPlayer.Core.IO;
using AppType = MusicPlayer.App.App;
using MusicPlayer.Core.MediaLibrary;
using MusicPlayer.Core.Metadata;
using MusicPlayer.Core.Online;
using MusicPlayer.Core.Playback;
using MusicPlayer.Core.Stats;
using MusicPlayer.Desktop.Audio;
using MusicPlayer.Desktop.Services;
using MusicPlayer.Views;

namespace MusicPlayer.Desktop;

internal static partial class Program
{
    // 托盘与媒体键钩子需保持引用存活，防 GC
    private static TrayService? _tray;
    private static MediaKeyHook? _mediaKeys;

    private static Mutex? _singleInstanceMutex;

    // 单实例互斥体：显式 Local\（会话内）。跨用户会话/不同提权级别互不阻塞，各自可跑一份——
    // 这是有意的（多用户应各有一份），也意味着"两个在播"只可能来自不同会话；同会话双击由下面的唤窗事件兜住。
    private const string SingleInstanceMutexName = @"Local\MusicPlayer_SingleInstance";

    // 次实例唤醒已有实例窗口的命名事件（同会话 IPC）：让"再次双击"表现为把已有窗口拉到前台，
    // 而不是静默退出让人以为没启动又点，更不会产生第二路音频。
    private const string ActivateEventName = @"Local\MusicPlayer_Activate";
    private static IClassicDesktopStyleApplicationLifetime? _lifetime;
    private static EventWaitHandle? _activateSignal;

    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Contains("--smoke"))
        {
            return Smoke.Run();
        }

        // 单一进程：已有实例则唤醒它的窗口后退出，避免重复启动
        _singleInstanceMutex = new Mutex(true, SingleInstanceMutexName, out var isNew);
        if (!isNew)
        {
            if (EventWaitHandle.TryOpenExisting(ActivateEventName, out var signal))
            {
                signal.Set();
                signal.Dispose();
            }
            return 0;
        }

        // 首实例：后台等待唤醒事件 → 把主窗口显示并激活（复用托盘"显示主窗口"的行为）
        try
        {
            _activateSignal = new EventWaitHandle(false, EventResetMode.AutoReset, ActivateEventName);
            new Thread(() =>
            {
                while (true)
                {
                    _activateSignal.WaitOne();
                    ActivateMainWindow();
                }
            })
            { IsBackground = true }.Start();
        }
        catch (Exception)
        {
            // 事件创建失败不影响启动，仅失去"次实例唤窗"能力
        }

        SetAppUserModelId();
        MusicPlayer.App.App.WireGlobalErrorLogging();
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    /// <summary>设置 AppUserModelID，让 Windows 音量合成器正确归组并显示 "MusicPlayer"，而非归到系统。</summary>
    private static void SetAppUserModelId()
    {
        try
        {
            SetCurrentProcessExplicitAppUserModelID("MusicPlayer.Desktop");
        }
        catch (DllNotFoundException) { /* 非 Windows 忽略 */ }
    }

    [System.Runtime.InteropServices.LibraryImport("shell32.dll", StringMarshalling = System.Runtime.InteropServices.StringMarshalling.Utf16)]
    private static partial void SetCurrentProcessExplicitAppUserModelID(string appId);

    /// <summary>把主窗口显示并激活（切到 UI 线程）。供"次实例双击"唤醒已有窗口复用。</summary>
    private static void ActivateMainWindow()
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_lifetime?.MainWindow is not { } window)
            {
                return;
            }
            window.Show();
            if (window.WindowState == WindowState.Minimized)
            {
                window.WindowState = WindowState.Normal;
            }
            window.Activate();
        });
    }

    public static AppBuilder BuildAvaloniaApp()
    {
        AppType.Services = Compose();
        AppType.PlatformSetup = WirePlatformServices;
        return AppBuilder.Configure<AppType>().UsePlatformDetect().WithInterFont();
    }

    /// <summary>窗口创建后接线 Windows 专属服务（托盘 + 媒体键）。运行于 UI 线程。</summary>
    private static void WirePlatformServices(IClassicDesktopStyleApplicationLifetime lifetime)
    {
        _lifetime = lifetime;

        // 安卓布局预览模式（MP_PREVIEW_ANDROID=1）：主窗口不是 MainWindow，没有桌面外壳 → 托盘/媒体键不接线
        if (lifetime.MainWindow is not MainWindow window)
        {
            return;
        }

        var player = AppType.Services!.Player;

        _tray = new TrayService(window, lifetime);
        _tray.ShowMini = () => Avalonia.Threading.Dispatcher.UIThread.Post(window.ShowMini);
        _tray.Initialize();

        // 若上次已授权局域网同步，自动恢复 Web API 服务端 + 广播
        if (AppType.Services!.Lan is LanSyncService lanSync)
        {
            lanSync.StartServerIfAuthorized();
        }

        _mediaKeys = new MediaKeyHook();
        _mediaKeys.PlayPausePressed += () => _ = player.TogglePlayPauseAsync();
        _mediaKeys.NextPressed += () => _ = player.NextAsync();
        _mediaKeys.PreviousPressed += () => _ = player.PreviousAsync();
    }

    /// <summary>手动组合根：构造全部服务并注入 App（AOT 安全，无反射容器）。</summary>
    private static AppServices Compose()
    {
        var appData = MusicPlayer.Core.Data.DataDirectoryStore.GetDataDir();
        Directory.CreateDirectory(appData);
        MusicPlayer.Core.Logging.Log.Init(Path.Combine(appData, "logs"));

        var db = new Database(Path.Combine(appData, "musicplayer.db"));
        var settings = new SettingsRepo(db);
        var songs = new SongRepo(db);
        var playlists = new PlaylistRepo(db);
        var covers = new CoverRepo(Path.Combine(appData, "covers"));
        var directories = new DirectoryRepo(db);
        var lyrics = new LyricsRepo(db);
        var artistFolder = Path.Combine(appData, "artists");
        var carryover = new StatsCarryoverRepo(db);
        var scanner = new MediaScanner(songs, directories, new AtTagReader(), new SystemFileSystem(), covers, lyrics, carryover);

        var http = OnlineHttpClient.Create();
        var itunes = new ItunesClient(http);                 // 自带 Apple 限速（~20 次/分）
        var enrichment = new EnrichmentService(
            http,
            itunes,
            new MusicBrainzClient(http),                     // MusicBrainz 要求 1 请求/秒
            new LrclibClient(http),                          // LRCLib 礼貌 1 请求/秒
            songs, covers, lyrics);
        var artistImages = new ArtistImageService(itunes, artistFolder);

        var player = new NAudioPlayer();
        var controller = new PlayerController(player);
        var watcher = new LibraryWatcher(scanner, directories);
        var reset = new LibraryResetService(db, covers, artistFolder, watcher);
        var stats = new StatsRecorder(db);
        var statsQuery = new StatsRepo(songs, db);
        var backup = new BackupService(db, appData, songs, playlists);
        var lanSync = new LanSyncService(songs, playlists, covers, db, appData);
        var syncLog = new SyncLogRepo(db);

        return new AppServices(appData, db, songs, playlists, covers, directories, lyrics, settings, scanner, enrichment, controller, watcher, artistImages, stats, statsQuery, backup, lanSync, syncLog, reset);
    }
}
