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

        // Android Activity 重建时播放器是进程级单例（可能仍在播），立即反映当前曲目而非空白
        if (_player.CurrentSong is not null)
        {
            OnCurrentSongChanged();
        }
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

    /// <summary>移动端字形（Segoe MDL2 私有区码点在安卓不渲染，改用系统 emoji）。</summary>
    public string PlayModeGlyphMobile => PlayMode switch
    {
        PlayModeKind.Order => "➡️",
        PlayModeKind.RepeatOne => "🔂",
        PlayModeKind.RepeatAll => "🔁",
        _ => "🔀"
    };

    /// <summary>播放模式矢量路径（Material 图标，跨平台渲染一致，替代 Segoe MDL2 私有区码点）。
    /// 顺序态用"列表播放"（list + 三角）图标，与循环/随机形状明确区分。</summary>
    public Avalonia.Media.StreamGeometry PlayModePath => PlayMode switch
    {
        // playlist_play：列表 + 播放三角，明确表示"顺序播放列表"
        PlayModeKind.Order => ParsePath("M4,10H14V12H4V10ZM4,6H14V8H4V6ZM4,14H10V16H4V14ZM14,14.5L19,17L14,19.5V14.5Z"),
        PlayModeKind.RepeatOne => ParsePath("M7,7 H17 V10 L21,6 L17,2 V5 H7 C4.2,5 2,7.2 2,10 H4 C4,8.3 5.3,7 7,7 Z M17,17 H7 V14 L3,18 L7,22 V19 H17 C19.8,19 22,16.8 22,14 H20 C20,15.7 18.7,17 17,17 Z M13,15 V9 H12 L10,10 V11 H11.5 V15 Z"),
        PlayModeKind.RepeatAll => ParsePath("M7,7 H17 V10 L21,6 L17,2 V5 H7 C4.2,5 2,7.2 2,10 H4 C4,8.3 5.3,7 7,7 Z M17,17 H7 V14 L3,18 L7,22 V19 H17 C19.8,19 22,16.8 22,14 H20 C20,15.7 18.7,17 17,17 Z"),
        _ => ParsePath("M10.6,9.2 L5.4,4 L4,5.4 L9.2,10.6 L10.6,9.2 Z M4,4 H8 V6 H5.4 L4,5.4 Z M18,4 L20,6 L8,18 L6,16 L18,4 Z M6,16 L8,18 L4,22 V18 H6 Z M20,6 L22,8 L18,12 L16.4,10.4 L20,6 Z M16.4,10.4 L18,12 L14,16 L12.4,14.4 L16.4,10.4 Z")
    };

    private static Avalonia.Media.StreamGeometry ParsePath(string data) => Avalonia.Media.StreamGeometry.Parse(data);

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
        OnPropertyChanged(nameof(PlayModeGlyphMobile));
        OnPropertyChanged(nameof(PlayModePath));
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
