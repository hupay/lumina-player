using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MusicPlayer.Core.Data;
using MusicPlayer.Core.Models;
using MusicPlayer.Core.Playback;

namespace MusicPlayer.ViewModels;

/// <summary>底部播放条：传输控制、进度、音量、顺序模式。</summary>
public sealed partial class PlayerBarViewModel : ObservableObject
{
    private readonly PlayerController _player;
    private readonly SettingsRepo _settings;
    private readonly CoverLoader _covers;
    private readonly Action? _openNowPlaying;
    private bool _dragging;
    private double _seekPercent;

    public PlayerBarViewModel(PlayerController player, SettingsRepo settings, CoverRepo covers, Action? openNowPlaying = null)
    {
        _player = player;
        _settings = settings;
        _covers = new CoverLoader(covers);
        _openNowPlaying = openNowPlaying;
        covers.CoverSaved += OnCoverSaved;

        var saved = settings.GetPlayback();
        _seekPercent = 0;
        _volumePercent = saved.Volume * 100;
        _player.SetVolume(saved.Volume);

        _player.CurrentSongChanged += (_, _) => Dispatcher.UIThread.Post(OnCurrentSongChanged);
        _player.StateChanged += (_, _) => Dispatcher.UIThread.Post(() => OnPropertyChanged(nameof(IsPlaying)));
        _player.PositionChanged += (_, e) => Dispatcher.UIThread.Post(() => OnPositionChanged(e.Position));
    }

    public string? Title => _player.CurrentSong?.DisplayTitle;
    public string? Artist => _player.CurrentSong?.DisplayArtist;
    public bool HasMedia => _player.CurrentSong is not null;
    public bool IsPlaying => _player.State == PlayerState.Playing;

    private Bitmap? _cover;
    public Bitmap? Cover
    {
        get => _cover;
        private set => SetProperty(ref _cover, value);
    }
    public string DurationText => TimeFormat.Format(_player.Duration);
    public string PositionText => TimeFormat.Format(TimeSpan.FromSeconds(_seekPercent / 100 * _player.Duration.TotalSeconds));
    // ============ 播放模式（合并 随机/循环 为一个按钮）：顺序→单曲→列表→随机 ============
    private const char PlayOrderGlyph = (char)0xE8EE;  // 顺序（置灰）
    private const char RepeatOneGlyph = (char)0xE8ED;
    private const char RepeatAllGlyph = (char)0xE8EE;
    private const char ShuffleGlyph = (char)0xE8B1;

    /// <summary>播放模式（供 UI 显示图标/文字/颜色）。</summary>
    public enum PlayModeKind { Order, RepeatOne, RepeatAll, Shuffle }

    public PlayModeKind PlayMode => (_player.Queue.RepeatMode, _player.Queue.ShuffleEnabled) switch
    {
        (RepeatMode.One, _) => PlayModeKind.RepeatOne,
        (RepeatMode.All, true) => PlayModeKind.Shuffle,
        (RepeatMode.All, false) => PlayModeKind.RepeatAll,
        _ => PlayModeKind.Order
    };

    public string PlayModeGlyph => PlayMode switch
    {
        PlayModeKind.Order => PlayOrderGlyph.ToString(),
        PlayModeKind.RepeatOne => RepeatOneGlyph.ToString(),
        PlayModeKind.RepeatAll => RepeatAllGlyph.ToString(),
        _ => ShuffleGlyph.ToString()
    };

    public string PlayModeText => PlayMode switch
    {
        PlayModeKind.Order => "顺序播放",
        PlayModeKind.RepeatOne => "单曲循环",
        PlayModeKind.RepeatAll => "列表循环",
        _ => "随机播放"
    };

    /// <summary>激活态用金色，顺序态用灰。</summary>
    public bool PlayModeActive => PlayMode != PlayModeKind.Order;

    [RelayCommand]
    private void CyclePlayMode()
    {
        switch (PlayMode)
        {
            case PlayModeKind.Order:
                _player.Queue.RepeatMode = RepeatMode.One;
                _player.SetShuffle(false);
                break;
            case PlayModeKind.RepeatOne:
                _player.Queue.RepeatMode = RepeatMode.All;
                _player.SetShuffle(false);
                break;
            case PlayModeKind.RepeatAll:
                _player.Queue.RepeatMode = RepeatMode.All;
                _player.SetShuffle(true);
                break;
            default: // Shuffle -> 顺序
                _player.Queue.RepeatMode = RepeatMode.Off;
                _player.SetShuffle(false);
                break;
        }
        RefreshPlayMode();
    }

    private void RefreshPlayMode()
    {
        OnPropertyChanged(nameof(PlayMode));
        OnPropertyChanged(nameof(PlayModeGlyph));
        OnPropertyChanged(nameof(PlayModeText));
        OnPropertyChanged(nameof(PlayModeActive));
    }

    public double SeekPercent
    {
        get => _seekPercent;
        set
        {
            if (Math.Abs(_seekPercent - value) < 0.05)
            {
                return;
            }
            SetProperty(ref _seekPercent, value);
            // 无条件 seek：即使 Slider 的 PointerPressed 未触发（自定义模板拦截），拖动也会生效
            if (_player.Duration.TotalSeconds > 0)
            {
                _player.Seek(TimeSpan.FromSeconds(value / 100 * _player.Duration.TotalSeconds));
            }
            OnPropertyChanged(nameof(PositionText));
        }
    }

    private double _volumePercent;
    private CancellationTokenSource? _volumeSaveDebounce;
    public double VolumePercent
    {
        get => _volumePercent;
        set
        {
            if (Math.Abs(_volumePercent - value) < 0.5)
            {
                return;
            }
            SetProperty(ref _volumePercent, value);
            _player.SetVolume((float)(value / 100));
            OnPropertyChanged(nameof(VolumePercentText));
            DebouncedPersistVolume();
        }
    }

    /// <summary>音量变化后 500ms 防抖持久化，避免关闭时丢失。</summary>
    private void DebouncedPersistVolume()
    {
        _volumeSaveDebounce?.Cancel();
        var cts = _volumeSaveDebounce = new CancellationTokenSource();
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(500, cts.Token);
                await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(PersistSettings);
            }
            catch (TaskCanceledException)
            {
                // 取消即忽略
            }
        });
    }

    public string VolumePercentText => $"{VolumePercent:F0}%";

    [RelayCommand]
    private void OpenNowPlaying() => _openNowPlaying?.Invoke();

    [RelayCommand]
    private void TogglePlayPause() => _ = _player.TogglePlayPauseAsync();

    [RelayCommand]
    private void Next() => _ = _player.NextAsync();

    [RelayCommand]
    private void Previous() => _ = _player.PreviousAsync();

    /// <summary>用户按下进度条开始拖动。</summary>
    public void BeginSeek() => _dragging = true;

    /// <summary>松开进度条：提交 seek 并持久化音量（如适用）。</summary>
    public void EndSeek()
    {
        _dragging = false;
        _player.Seek(TimeSpan.FromSeconds(_seekPercent / 100 * _player.Duration.TotalSeconds));
        PersistSettings();
    }

    public void PersistSettings()
    {
        var s = _settings.GetPlayback();
        s.Volume = (float)(_volumePercent / 100);
        _settings.SetPlayback(s);
    }

    private void OnCoverSaved(long songId)
    {
        if (_player.CurrentSong?.Id != songId)
        {
            return;
        }
        Dispatcher.UIThread.Post(() =>
        {
            _covers.Invalidate(songId);
            Cover = _covers.Get(songId);
        });
    }

    private void OnCurrentSongChanged()
    {
        var song = _player.CurrentSong;
        Cover = song is null ? null : _covers.Get(song.Id);
        OnPropertyChanged(nameof(Cover));
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Artist));
        OnPropertyChanged(nameof(HasMedia));
        OnPropertyChanged(nameof(DurationText));
        RefreshPlayMode();
        _seekPercent = 0;
        OnPropertyChanged(nameof(SeekPercent));
        OnPropertyChanged(nameof(PositionText));
    }

    private void OnPositionChanged(TimeSpan position)
    {
        if (_dragging)
        {
            return;
        }
        if (_player.Duration.TotalSeconds > 0)
        {
            _seekPercent = position.TotalSeconds / _player.Duration.TotalSeconds * 100;
            OnPropertyChanged(nameof(SeekPercent));
        }
        OnPropertyChanged(nameof(PositionText));
    }
}
