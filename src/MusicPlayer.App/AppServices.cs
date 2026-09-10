using MusicPlayer.Core.Data;
using MusicPlayer.Core.MediaLibrary;
using MusicPlayer.Core.Online;
using MusicPlayer.Core.Playback;
using MusicPlayer.Core.Stats;

namespace MusicPlayer;

/// <summary>
/// 由 Desktop 组合根构造、注入给 App 的应用级服务（手动组合，AOT 安全）。
/// </summary>
public sealed record AppServices(
    string DataFolder,
    Database Database,
    SongRepo Songs,
    PlaylistRepo Playlists,
    CoverRepo Covers,
    DirectoryRepo Directories,
    LyricsRepo Lyrics,
    SettingsRepo Settings,
    MediaScanner Scanner,
    EnrichmentService Enrichment,
    PlayerController Player,
    LibraryWatcher LibraryWatcher,
    ArtistImageService ArtistImages,
    StatsRecorder Stats,
    StatsRepo StatsQuery,
    BackupService Backup,
    ILanSync Lan,
    SyncLogRepo SyncLog,
    LibraryResetService Reset);
