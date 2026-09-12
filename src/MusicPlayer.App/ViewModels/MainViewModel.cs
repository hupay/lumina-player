using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MusicPlayer.Core.Data;
using MusicPlayer.Core.Models;
using MusicPlayer.Core.Playback;

namespace MusicPlayer.ViewModels;

public sealed partial class MainViewModel : ObservableObject
{
    private readonly AppServices _services;
    private object? _currentPage;

    private CancellationTokenSource? _positionSaveDebounce;
    private Song? _lastStatsSong;
    private DateTime _statsSessionStart;

    public MainViewModel(AppServices services, Func<Task<string?>>? pickFolder, Func<Task<string?>>? pickImage, Func<Task<string?>>? pickZip = null)
    {
        _services = services;
        Player = services.Player;

        // 记录一次软件启动（统计"哪天启动过"）
        services.Stats.RecordLaunch();
        // 清理时钟异常产生的脏统计时长
        try { services.Stats.Sanitize(); } catch { }
        // audio_key = 内容 hash（c: 前缀），是跨端（同步/去重/备份）的统一身份。旧库迁移有两条路：
        // ① 扫描走得到的行：MediaScanner 在读标签时重算内容 hash，按 path 命中就地改写；
        // ② 扫描走不到的行（如同步登记用的 MediaStore URI 行）：由设置页「清理重复」→ SongRepo.RekeyGroups 补。

        var saved = services.Settings.GetPlayback();
        ThemeService.ApplyAccent(saved.AccentColor);

        PlayerBar = new PlayerBarViewModel(Player, services.Settings, services.Covers, GoNowPlaying);
        Library = new LibraryViewModel(services, this, pickFolder, pickImage);
        services.LibraryWatcher.LibraryChanged += () => Dispatcher.UIThread.Post(Library.Reload);
        NowPlaying = new NowPlayingViewModel(Player, services);
        Background = new BackgroundManager(services, Player);
        Background.ApplySettings(saved);
        Settings = new SettingsViewModel(services, Library, pickFolder, pickImage, pickZip, Background);
        Stats = new StatsViewModel(services, this);
        CurrentPage = Library;

        // 位置/当前歌防抖落盘：即使未退出，播放进度也持续写入，重开即可接续
        Player.PositionChanged += (_, e) => DebouncedSavePosition(e.Position);
        Player.CurrentSongChanged += (_, _) => DebouncedSavePosition(Player.Position);
        // 播放统计采集：切歌/状态变化时累计上一首的播放时长并记录次数
        Player.CurrentSongChanged += (_, _) => FlushStats();
        Player.StateChanged += (_, _) =>
        {
            // 转入播放：记录本次播放起点；转出播放：结算这次时长
            if (Player.State == PlayerState.Playing)
            {
                _statsSessionStart = DateTime.UtcNow;
            }
            else
            {
                FlushStats();
            }
        };
        // 统计页实时刷新：切歌/播放状态变化时若正停留在统计页，则刷新数据
        Player.CurrentSongChanged += (_, _) => RefreshStatsIfVisible();
        Player.StateChanged += (_, _) => RefreshStatsIfVisible();

        RestorePlaybackState(saved);
    }

    private void RefreshStatsIfVisible()
    {
        if (IsStatsPage)
        {
            Dispatcher.UIThread.Post(Stats.Reload);
        }
    }

    /// <summary>把"上一首实际播放时长"计入统计（切歌/暂停/退出时调用）。
    /// 注意：_statsSessionStart 为 default 时表示刚开始记录，不累加（避免 now-default 产生巨时长）。</summary>
    private void FlushStats()
    {
        var now = DateTime.UtcNow;
        if (_lastStatsSong is { } song && _statsSessionStart != default)
        {
            var played = now - _statsSessionStart;
            if (played > TimeSpan.Zero && played < TimeSpan.FromHours(2))
            {
                _services.Stats.RecordPlay(song, played);
            }
        }

        // 开始记录新歌
        _lastStatsSong = Player.CurrentSong;
        _statsSessionStart = Player.State == PlayerState.Playing ? now : default;
    }

    private void DebouncedSavePosition(TimeSpan position)
    {
        _positionSaveDebounce?.Cancel();
        var cts = _positionSaveDebounce = new CancellationTokenSource();
        var songId = Player.CurrentSong?.Id ?? 0;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(2500, cts.Token);
                var s = _services.Settings.GetPlayback();
                s.LastSongId = songId;
                s.LastPositionMs = (long)position.TotalMilliseconds;
                _services.Settings.SetPlayback(s);
            }
            catch (TaskCanceledException)
            {
                // 取消即忽略
            }
        });
    }

    public PlayerController Player { get; }
    public PlayerBarViewModel PlayerBar { get; }
    public LibraryViewModel Library { get; }
    public NowPlayingViewModel NowPlaying { get; }
    public SettingsViewModel Settings { get; }
    public StatsViewModel Stats { get; }
    public BackgroundManager Background { get; } = null!;

    public object? CurrentPage
    {
        get => _currentPage;
        set => SetProperty(ref _currentPage, value);
    }

    [ObservableProperty]
    private bool _isLibraryPage = true;
    [ObservableProperty]
    private bool _isNowPlayingPage;
    [ObservableProperty]
    private bool _isSettingsPage;
    [ObservableProperty]
    private bool _isStatsPage;

    [RelayCommand]
    private void GoLibrary()
    {
        CurrentPage = Library;
        IsLibraryPage = true;
        IsNowPlayingPage = false;
        IsSettingsPage = false;
        IsStatsPage = false;
    }

    [RelayCommand]
    private void GoNowPlaying()
    {
        CurrentPage = NowPlaying;
        IsLibraryPage = false;
        IsNowPlayingPage = true;
        IsSettingsPage = false;
        IsStatsPage = false;
    }

    [RelayCommand]
    private void GoSettings()
    {
        CurrentPage = Settings;
        IsLibraryPage = false;
        IsNowPlayingPage = false;
        IsSettingsPage = true;
        IsStatsPage = false;
    }

    [RelayCommand]
    private void GoStats()
    {
        Stats.Reload();
        CurrentPage = Stats;
        IsLibraryPage = false;
        IsNowPlayingPage = false;
        IsSettingsPage = false;
        IsStatsPage = true;
    }

    public async Task PlaySongsAsync(IReadOnlyList<Song> songs, int startIndex, string? queueTitle = null, string? queueKind = null, string? queueArg = null)
    {
        await Player.PlaySongsAsync(songs, startIndex, queueTitle);
        SaveQueueInfo(queueKind ?? "all", queueArg, songs[startIndex].Id);
        GoNowPlaying();
    }

    /// <summary>播放状态变化时保存队列/位置信息（供退出后下次接续）。</summary>
    public void SaveQueueInfo(string kind, string? arg, long songId)
    {
        var s = _services.Settings.GetPlayback();
        s.LastQueueKind = kind;
        s.LastQueueArg = arg;
        s.LastSongId = songId;
        s.LastPositionMs = (long)Player.Position.TotalMilliseconds;
        _services.Settings.SetPlayback(s);
    }

    /// <summary>退出前保存当前播放位置/队列。</summary>
    public void SavePlaybackStateNow()
    {
        var s = _services.Settings.GetPlayback();
        if (Player.CurrentSong is { } song)
        {
            s.LastSongId = song.Id;
            s.LastPositionMs = (long)Player.Position.TotalMilliseconds;
        }
        s.RepeatMode = Player.Queue.RepeatMode;
        s.ShuffleMode = Player.Queue.ShuffleEnabled ? ShuffleMode.On : ShuffleMode.Off;
        _services.Settings.SetPlayback(s);
    }

    /// <summary>启动时恢复上次播放：重建队列、定位、seek 到上次位置，停在暂停态（不自动播）。</summary>
    private void RestorePlaybackState(PlaybackSettings saved)
    {
        Player.SetVolume(saved.Volume);
        Player.SetShuffle(saved.ShuffleMode == ShuffleMode.On);

        // 恢复循环模式（在 UI 绑定前完成，播放条直接读取）
        Player.Queue.RepeatMode = saved.RepeatMode;

        // Android 上播放器是进程级单例：Activity 重建时若仍在播/暂停，不得重建队列/重载
        // （AndroidAudioPlayer.LoadAsync 会无条件 StopInternal()，打断前台服务正在播的音频）。
        if (Player.State != PlayerState.Stopped)
        {
            return;
        }

        if (saved.LastSongId <= 0)
        {
            return;
        }

        var songs = BuildQueue(saved.LastQueueKind, saved.LastQueueArg);
        if (songs.Count == 0)
        {
            return;
        }

        var index = 0;
        for (var i = 0; i < songs.Count; i++)
        {
            if (songs[i].Id == saved.LastSongId)
            {
                index = i;
                break;
            }
        }

        _ = Task.Run(async () =>
        {
            await Player.PlaySongsAsync(songs, index, QueueTitleFor(saved), autoPlay: false);
            if (saved.LastPositionMs > 0)
            {
                Player.Seek(TimeSpan.FromMilliseconds(saved.LastPositionMs));
            }
            // 恢复播放后停在正在播放页，直观显示来源与恢复状态
            Dispatcher.UIThread.Post(GoNowPlaying);
        });
    }

    /// <summary>
    /// 按来源重建队列；来源已失效（歌单/专辑/歌手被删、无对应歌曲）时返回空，调用方应跳过恢复。
    /// </summary>
    private IReadOnlyList<Song> BuildQueue(string kind, string? arg)
    {
        switch (kind)
        {
            case "album" when arg is not null:
                var parts = arg.Split('|', 2);
                var album = parts[0];
                var albumArtist = parts.Length > 1 ? parts[1] : album;
                return _services.Songs.GetByAlbum(album, albumArtist);
            case "artist" when arg is not null:
                return _services.Songs.GetByArtist(arg);
            case "playlist" when long.TryParse(arg, out var id):
                // 歌单不存在 → GetByPlaylist 返回空 → 恢复自然跳过
                return _services.Songs.GetByPlaylist(id);
            default:
                return _services.Songs.All();
        }
    }

    /// <summary>按来源生成显示名（歌单/专辑/歌手带具体名称，媒体库歌曲列表显示"媒体库"）。</summary>
    private string QueueTitleFor(PlaybackSettings s) => s.LastQueueKind switch
    {
        "album" when s.LastQueueArg is string a => $"专辑：{a.Split('|')[0]}",
        "artist" when s.LastQueueArg is string a => $"歌手：{a}",
        "playlist" when long.TryParse(s.LastQueueArg, out var id) => PlaylistName(id) is { } n ? $"歌单：{n}" : "歌单",
        _ => "媒体库"
    };

    private string? PlaylistName(long id)
    {
        var playlist = _services.Playlists.All().FirstOrDefault(p => p.Id == id);
        return playlist?.Name;
    }
}
