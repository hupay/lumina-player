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
    public static void Compose(global::Android.App.Application app)
    {
        var context = app.ApplicationContext;
        var appData = context.FilesDir!.AbsolutePath;

        var db = new Database(Path.Combine(appData, "musicplayer.db"));
        var settings = new SettingsRepo(db);
        var songs = new SongRepo(db);
        var playlists = new PlaylistRepo(db);
        var covers = new CoverRepo(Path.Combine(appData, "covers"));
        var directories = new DirectoryRepo(db);
        var lyrics = new LyricsRepo(db);
        var fs = new SafFileSystem(context);
        var scanner = new MediaScanner(songs, directories, new AndroidTagReader(context), fs);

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

        var player = new AndroidAudioPlayer(context);
        var controller = new PlayerController(player);
        MediaSessionBridge.Attach(context, controller); // 播放→前台媒体服务（通知栏控制 + 后台保活）
        var watcher = new LibraryWatcher(scanner, directories);
        var stats = new StatsRecorder(db);
        var statsQuery = new StatsRepo(songs, db);
        var backup = new BackupService(db, appData, songs, playlists);
        var lanSync = new AndroidLanSync(context, songs, playlists, db, settings, appData);

        AppType.Services = new AppServices(appData, db, songs, playlists, covers, directories, lyrics, settings, scanner, enrichment, controller, watcher, artistImages, stats, statsQuery, backup, lanSync);
        AppType.IsMobile = true; // 视图按移动端紧凑布局渲染
        AppType.PickFolder = SafPicker.PickFolderAsync;
        AppType.PickImage = SafPicker.PickImageAsync;
        AppType.ExitRequested = () => MainActivity.Current?.Finish();
    }
}
