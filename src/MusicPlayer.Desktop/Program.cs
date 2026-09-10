using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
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

    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Contains("--smoke"))
        {
            return Smoke.Run();
        }

        // 单一进程：已有实例则直接退出，避免重复启动
        _singleInstanceMutex = new Mutex(true, "MusicPlayer_SingleInstance", out var isNew);
        if (!isNew)
        {
            return 0;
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

    public static AppBuilder BuildAvaloniaApp()
    {
        AppType.Services = Compose();
        AppType.PlatformSetup = WirePlatformServices;
        return AppBuilder.Configure<AppType>().UsePlatformDetect().WithInterFont();
    }

    /// <summary>窗口创建后接线 Windows 专属服务（托盘 + 媒体键）。运行于 UI 线程。</summary>
    private static void WirePlatformServices(IClassicDesktopStyleApplicationLifetime lifetime)
    {
        var window = (MainWindow)lifetime.MainWindow!;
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
        var scanner = new MediaScanner(songs, directories, new AtTagReader(), new SystemFileSystem(), covers, lyrics);

        var http = OnlineHttpClient.Create();
        var itunes = new ItunesClient(http);
        var rateLimiter = new AsyncRateLimiter(TimeSpan.FromSeconds(1));
        var enrichment = new EnrichmentService(
            http,
            itunes,
            new MusicBrainzClient(http),
            new LrclibClient(http),
            rateLimiter,
            songs, covers, lyrics);
        var artistImages = new ArtistImageService(itunes, rateLimiter, Path.Combine(appData, "artists"));

        var player = new NAudioPlayer();
        var controller = new PlayerController(player);
        var watcher = new LibraryWatcher(scanner, directories);
        var stats = new StatsRecorder(db);
        var statsQuery = new StatsRepo(songs, db);
        var backup = new BackupService(db, appData, songs, playlists);
        var lanSync = new LanSyncService(songs, playlists, covers, db, appData);
        var syncLog = new SyncLogRepo(db);

        return new AppServices(appData, db, songs, playlists, covers, directories, lyrics, settings, scanner, enrichment, controller, watcher, artistImages, stats, statsQuery, backup, lanSync, syncLog);
    }
}
