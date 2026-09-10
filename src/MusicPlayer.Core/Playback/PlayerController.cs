using MusicPlayer.Core.Models;

namespace MusicPlayer.Core.Playback;

/// <summary>
/// 播放控制器：绑定 <see cref="IAudioPlayer"/> 与 <see cref="PlayQueue"/>，驱动播放/暂停/上下首/顺序逻辑，
/// 轮询进度并转发频谱。UI 层消费本类即可，不直接接触平台播放器。
/// </summary>
public sealed class PlayerController : IAsyncDisposable
{
    private static readonly TimeSpan PositionPollInterval = TimeSpan.FromMilliseconds(250);

    private readonly IAudioPlayer _player;
    private readonly Timer _positionTimer;
    private bool _manualStop;
    private float[] _equalizerGains = new float[5];
    private int _toggleGate;   // 播放/暂停重入守卫：媒体键与 UI 同击时只翻转一次

    public PlayerController(IAudioPlayer player)
    {
        _player = player;
        _player.StateChanged += OnPlayerStateChanged;
        _player.NaturalEnded += OnNaturalEnded;
        if (_player is ISpectrumSource spectrumSource)
        {
            spectrumSource.SpectrumUpdated += OnSpectrumUpdated;
        }
        _positionTimer = new Timer(_ => PollPosition(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    public PlayQueue Queue { get; } = new();
    public Song? CurrentSong => Queue.Current;
    public PlayerState State => _player.State;

    /// <summary>当前播放队列来源描述（媒体库 / 专辑 / 歌手 / 歌单）。</summary>
    public string? QueueTitle { get; private set; }
    public TimeSpan Position => _player.Position;
    public TimeSpan Duration => _player.Duration;
    public float Volume { get => _player.Volume; set => _player.Volume = value; }
    public ISpectrumSource? Spectrum => _player as ISpectrumSource;
    public IEqualizer? Equalizer => _player as IEqualizer;

    public event EventHandler? CurrentSongChanged;
    public event EventHandler<PlaybackStateChangedEventArgs>? StateChanged;
    public event EventHandler<PositionChangedEventArgs>? PositionChanged;
    public event EventHandler<Dsp.SpectrumUpdatedEventArgs>? SpectrumUpdated;
    /// <summary>队列结构变化（移动/移除等），供队列面板刷新。</summary>
    public event EventHandler? QueueChanged;

    public async Task PlaySongsAsync(IReadOnlyList<Song> songs, int startIndex, string? queueTitle = null, bool autoPlay = true)
    {
        if (songs.Count == 0) return;
        Queue.SetSongs(songs, startIndex);
        QueueTitle = queueTitle;
        await LoadAndPlayAsync(Queue.Current, autoPlay);
    }

    public async Task PlaySongAsync(Song song)
    {
        Queue.MoveToSong(song.Id);
        await LoadAndPlayAsync(Queue.Current);
    }

    public async Task TogglePlayPauseAsync()
    {
        // 重入守卫：媒体键 + UI 同一瞬间各触发一次时，第二次直接忽略（否则会连续暂停→播放，看起来"没反应"）
        if (Interlocked.Exchange(ref _toggleGate, 1) == 1)
        {
            return;
        }
        try
        {
            if (Queue.Current is null) return;
            switch (_player.State)
            {
                case PlayerState.Playing:
                    await _player.PauseAsync();
                    break;
                case PlayerState.Paused:
                    await _player.PlayAsync();
                    break;
                default:
                    // Stopped：若已加载（恢复/停止过）直接续播，否则重新加载
                    if (Queue.HasCurrent && _player.State == PlayerState.Loading)
                    {
                        await LoadAndPlayAsync(Queue.Current);
                    }
                    else
                    {
                        await _player.PlayAsync(); // 从当前（已 seek）位置续播
                    }
                    break;
            }
        }
        finally
        {
            Interlocked.Exchange(ref _toggleGate, 0);
        }
    }

    /// <summary>仅当暂停时恢复播放（供媒体会话/通知栏"播放"键）。</summary>
    public Task PlayAsync()
        => _player.State == PlayerState.Paused ? _player.PlayAsync() : Task.CompletedTask;

    /// <summary>仅当播放中时暂停（供媒体会话/通知栏"暂停"键）。</summary>
    public Task PauseAsync()
        => _player.State == PlayerState.Playing ? _player.PauseAsync() : Task.CompletedTask;

    public async Task NextAsync()
    {
        var next = Queue.MoveNextForce();
        if (next is not null)
        {
            await LoadAndPlayAsync(next);
        }
    }

    public async Task PreviousAsync()
    {
        var previous = Queue.MovePrevious();
        if (previous is not null)
        {
            await LoadAndPlayAsync(previous);
        }
    }

    public async Task StopAsync()
    {
        _manualStop = true;
        await _player.StopAsync();
        _positionTimer.Change(Timeout.Infinite, Timeout.Infinite);
    }

    public void Seek(TimeSpan position) => _player.Position = position;
    public void SetVolume(float volume) => _player.Volume = Math.Clamp(volume, 0f, 1f);
    public void SetShuffle(bool enabled)
    {
        Queue.SetShuffle(enabled);
        CurrentSongChanged?.Invoke(this, EventArgs.Empty);
    }

    public void CycleRepeat()
    {
        Queue.CycleRepeat();
        CurrentSongChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>跳到播放顺序中的指定项播放。</summary>
    public async Task PlayAtOrderAsync(int orderIndex)
    {
        var ordered = Queue.OrderedSongs;
        if (orderIndex < 0 || orderIndex >= ordered.Count) return;
        await PlaySongAsync(ordered[orderIndex]);
    }

    /// <summary>队列项上移/下移（delta = ±1）。</summary>
    public void MoveQueueItem(int orderIndex, int delta)
    {
        Queue.MoveInOrder(orderIndex, delta);
        QueueChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>从队列移除一项；若移除的是当前曲则重载队列首项（自然继续播下一首）。</summary>
    public void RemoveQueueItem(int orderIndex)
    {
        var ordered = Queue.OrderedSongs;
        if (orderIndex < 0 || orderIndex >= ordered.Count) return;
        var wasCurrent = orderIndex == Queue.CurrentOrderIndex;
        Queue.RemoveSong(ordered[orderIndex].Id);
        QueueChanged?.Invoke(this, EventArgs.Empty);
        if (wasCurrent)
        {
            _ = LoadAndPlayAsync(Queue.Current, autoPlay: State == PlayerState.Playing);
        }
    }

    /// <summary>设置均衡器增益：记忆当前值，并在每次加载新歌后重新套用。</summary>
    public void SetEqualizerGains(float[] gains)
    {
        _equalizerGains = (float[])gains.Clone();
        Equalizer?.SetGains(gains);
    }

    private async Task LoadAndPlayAsync(Song? song, bool autoPlay = true)
    {
        if (song is null) return;
        await _player.LoadAsync(song);
        // 新歌会重建音频链（含 EQ 滤波器，增益归零），重新套用当前均衡器设置
        Equalizer?.SetGains(_equalizerGains);
        CurrentSongChanged?.Invoke(this, EventArgs.Empty);
        if (autoPlay)
        {
            _manualStop = false;
            await _player.PlayAsync();
            _positionTimer.Change(TimeSpan.Zero, PositionPollInterval);
        }
        else
        {
            _positionTimer.Change(TimeSpan.Zero, PositionPollInterval);
        }
    }

    private void OnNaturalEnded(object? sender, EventArgs e)
    {
        if (_manualStop) return;
        if (Queue.RepeatMode == RepeatMode.One)
        {
            // 单曲循环：回到开头重播
            _player.Position = TimeSpan.Zero;
            _ = _player.PlayAsync();
            return;
        }
        var next = Queue.MoveNext();
        if (next is null)
        {
            _ = _player.StopAsync();
            _positionTimer.Change(Timeout.Infinite, Timeout.Infinite);
        }
        else
        {
            _ = LoadAndPlayAsync(next);
        }
    }

    private void OnPlayerStateChanged(object? sender, PlaybackStateChangedEventArgs e)
        => StateChanged?.Invoke(this, e);

    private void PollPosition()
    {
        try
        {
            PositionChanged?.Invoke(this, new PositionChangedEventArgs(_player.Position));
        }
        catch // 播放器已释放/并发 stop 时读位置可能抛（Android IllegalStateException），不能从 timer 回调漏出导致崩溃（点12）
        {
            // 忽略轮询
        }
    }

    public ValueTask DisposeAsync()
    {
        _positionTimer.Dispose();
        if (Spectrum is not null)
        {
            Spectrum.SpectrumUpdated -= OnSpectrumUpdated;
        }
        return _player.DisposeAsync();
    }

    private void OnSpectrumUpdated(object? sender, Dsp.SpectrumUpdatedEventArgs e)
        => SpectrumUpdated?.Invoke(this, e);
}

public sealed class PositionChangedEventArgs(TimeSpan position) : EventArgs
{
    public TimeSpan Position { get; } = position;
}
