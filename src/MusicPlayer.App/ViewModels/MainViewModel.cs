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

    public MainViewModel(AppServices services, Func<Task<string?>>? pickFolder, Func<Task<string?>>? pickImage)
    {
        _services = services;
        Player = services.Player;

        var saved = services.Settings.GetPlayback();
        ThemeService.ApplyAccent(saved.AccentColor);

        PlayerBar = new PlayerBarViewModel(Player, services.Settings, services.Covers, GoNowPlaying);
        Library = new LibraryViewModel(services, this, pickFolder);
        services.LibraryWatcher.LibraryChanged += () => Dispatcher.UIThread.Post(Library.Reload);
        NowPlaying = new NowPlayingViewModel(Player, services);
        Background = new BackgroundManager(services, Player);
        Background.ApplySettings(saved);
        Settings = new SettingsViewModel(services, Library, pickFolder, pickImage, Background);
        CurrentPage = Library;

        // 位置/当前歌防抖落盘：即使未退出，播放进度也持续写入，重开即可接续
        Player.PositionChanged += (_, e) => DebouncedSavePosition(e.Position);
        Player.CurrentSongChanged += (_, _) => DebouncedSavePosition(Player.Position);

        RestorePlaybackState(saved);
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

    [RelayCommand]
    private void GoLibrary()
    {
        CurrentPage = Library;
        IsLibraryPage = true;
        IsNowPlayingPage = false;
        IsSettingsPage = false;
    }

    [RelayCommand]
    private void GoNowPlaying()
    {
        CurrentPage = NowPlaying;
        IsLibraryPage = false;
        IsNowPlayingPage = true;
        IsSettingsPage = false;
    }

    [RelayCommand]
    private void GoSettings()
    {
        CurrentPage = Settings;
        IsLibraryPage = false;
        IsNowPlayingPage = false;
        IsSettingsPage = true;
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

    private static string? QueueTitleFor(PlaybackSettings s) => s.LastQueueKind switch
    {
        "album" => "专辑",
        "artist" => "歌手",
        "playlist" => "歌单",
        _ => "媒体库"
    };
}
