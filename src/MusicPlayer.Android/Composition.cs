using MusicPlayer;
using MusicPlayer.Core.Data;
using MusicPlayer.Core.IO;
using MusicPlayer.Core.MediaLibrary;
using MusicPlayer.Core.Metadata;
using MusicPlayer.Core.Online;
using MusicPlayer.Core.Playback;
using MusicPlayer.Core.Stats;
using MusicPlayer.Android.Audio;
using MusicPlayer.Android.Media;
using MusicPlayer.Android.Services;
using AppType = MusicPlayer.App.App;

namespace MusicPlayer.Android;

/// <summary>
/// Android 组合根：构造全部服务并注入 App（对应 Desktop Program.cs.Compose）。
/// 数据目录走应用私有目录（covers/db/artists 为真实文件系统，零改动）；
/// 音乐文件访问走 SAF content://（SafFileSystem + MediaMetadataRetriever + MediaPlayer）。
/// </summary>
public static class AndroidComposition
{
    // 播放器进程级单例：Activity 重建（如唤醒/后台回收）时复用同一实例，
    // 避免新建一个未加载的播放器导致"实际在播但按钮显示暂停、进度无效"。
    private static PlayerController? _playerController;

    public static void Compose(global::Android.App.Application app)
    {
        AppType.WireGlobalErrorLogging();
        var context = app.ApplicationContext;
        var appData = context.FilesDir!.AbsolutePath;
        MusicPlayer.Core.Logging.Log.Init(Path.Combine(appData, "logs"));

        var db = new Database(Path.Combine(appData, "musicplayer.db"));
        var settings = new SettingsRepo(db);
        var songs = new SongRepo(db);
        var playlists = new PlaylistRepo(db);
        var covers = new CoverRepo(Path.Combine(appData, "covers"));
        var directories = new DirectoryRepo(db);
        var lyrics = new LyricsRepo(db);
        var fs = new SafFileSystem(context);
        var artistFolder = Path.Combine(appData, "artists");
        var carryover = new StatsCarryoverRepo(db);
        var scanner = new MediaScanner(songs, directories, new AndroidTagReader(context), fs, covers, lyrics, carryover);

        var http = OnlineHttpClient.Create();
        var itunes = new ItunesClient(http);                 // 自带 Apple 限速（~20 次/分）
        var enrichment = new EnrichmentService(
            http,
            itunes,
            new MusicBrainzClient(http),                     // MusicBrainz 要求 1 请求/秒
            new LrclibClient(http),                          // LRCLib 礼貌 1 请求/秒
            songs, covers, lyrics);
        var artistImages = new ArtistImageService(itunes, artistFolder);

        var controller = GetPlayer(context); // 播放器单例（Activity 重建复用，状态/进度延续）
        var watcher = new LibraryWatcher(scanner, directories);
        var reset = new LibraryResetService(db, covers, artistFolder, watcher);
        var stats = new StatsRecorder(db);
        var statsQuery = new StatsRepo(songs, db);
        var backup = new BackupService(db, appData, songs, playlists);
        var lanSync = new AndroidLanSync(context, songs, playlists, db, settings, appData, new SyncLogRepo(db), lyrics, covers);

        AppType.Services = new AppServices(appData, db, songs, playlists, covers, directories, lyrics, settings, scanner, enrichment, controller, watcher, artistImages, stats, statsQuery, backup, lanSync, new SyncLogRepo(db), reset);
        AppType.IsMobile = true; // 视图按移动端紧凑布局渲染
        // 常驻前台媒体服务改由 MainActivity.OnCreate 启动：Android 12+ 禁止 Application.onCreate（后台态）调 StartForegroundService，
        // 否则抛 ForegroundServiceStartNotAllowedException；前台 Activity 创建时才允许。
        AppType.PickFolder = SafPicker.PickFolderAsync;
        AppType.PickImage = SafPicker.PickImageAsync;
        AppType.ExitRequested = () => MainActivity.Current?.Finish();
    }

    private static PlayerController GetPlayer(global::Android.Content.Context context)
    {
        if (_playerController is null)
        {
            var player = new AndroidAudioPlayer(context);
            _playerController = new PlayerController(player);
        }
        return _playerController;
    }
}
