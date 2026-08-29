using Android.Content;
using Android.Media;
using MusicPlayer.Core.Models;
using MusicPlayer.Core.Playback;

namespace MusicPlayer.Android.Audio;

/// <summary>
/// Android 音频实现：系统 MediaPlayer（content:// 直接播放，不复制文件）。
/// 进度由上层 <see cref="PlayerController"/> 轮询。不提供频谱（不实现 ISpectrumSource，UI 自动降级）。
/// </summary>
public sealed class AndroidAudioPlayer : IAudioPlayer
{
    private readonly Context _context;
    private MediaPlayer? _player;
    private bool _manualStop;
    private float _volume = 0.8f;

    public AndroidAudioPlayer(Context context) => _context = context;

    public PlayerState State { get; private set; } = PlayerState.Stopped;
    public TimeSpan Duration { get; private set; }

    public event EventHandler<PlaybackStateChangedEventArgs>? StateChanged;
    public event EventHandler? NaturalEnded;

    public float Volume
    {
        get => _volume;
        set
        {
            _volume = Math.Clamp(value, 0f, 1f);
            try { _player?.SetVolume(_volume, _volume); } catch { } // 已释放时防崩
        }
    }

    public TimeSpan Position
    {
        get
        {
            var p = _player;
            if (p is null) return TimeSpan.Zero;
            try
            {
                return TimeSpan.FromMilliseconds(p.CurrentPosition);
            }
            catch { return TimeSpan.Zero; } // 播放器正被 Reset/Release 并发置空/释放时读会抛，见点12
        }
        set
        {
            var p = _player;
            if (p is null) return;
            try { p.SeekTo((int)value.TotalMilliseconds); } catch { }
        }
    }

    public async Task LoadAsync(Song song)
    {
        StopInternal();

        var player = new MediaPlayer();
        // PrepareAsync() 是 void（原生异步，靠 Prepared/Error 事件回调），用 TCS 等待
        var prepared = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        player.Prepared += (_, _) => prepared.TrySetResult(true);
        player.Error += (_, args) => prepared.TrySetException(
            new InvalidOperationException($"MediaPlayer 加载失败 what={args.What} extra={args.Extra}"));
        try
        {
            player.SetDataSource(_context, global::Android.Net.Uri.Parse(song.FilePath));
            player.PrepareAsync();
            await prepared.Task;
        }
        catch
        {
            player.Release();
            SetState(PlayerState.Stopped);
            return; // 无法加载：保持停止
        }

        player.Completion += OnCompletion;
        player.SetVolume(_volume, _volume);
        _player = player;
        Duration = TimeSpan.FromMilliseconds(player.Duration);
        SetState(PlayerState.Stopped);
    }

    public Task PlayAsync()
    {
        var p = _player;
        if (p is null)
        {
            return Task.CompletedTask;
        }
        // LoadAsync 内部 StopInternal 会把 _manualStop 置 true；重新播放必须清除，
        // 否则歌曲自然播完时 OnCompletion 会误判为手动停止而不触发队列下一首。
        _manualStop = false;
        try { p.Start(); } catch { return Task.CompletedTask; } // 已释放/并发置空时防崩（点12）
        SetState(PlayerState.Playing);
        return Task.CompletedTask;
    }

    public Task PauseAsync()
    {
        var p = _player;
        if (p is null)
        {
            return Task.CompletedTask;
        }
        try { p.Pause(); } catch { return Task.CompletedTask; }
        SetState(PlayerState.Paused);
        return Task.CompletedTask;
    }

    public Task StopAsync()
    {
        StopInternal();
        return Task.CompletedTask;
    }

    public ValueTask DisposeAsync()
    {
        StopInternal();
        return ValueTask.CompletedTask;
    }

    private void OnCompletion(object? sender, EventArgs e)
    {
        if (_manualStop)
        {
            SetState(PlayerState.Stopped);
            return;
        }

        // 音频流自然结束（非手动停止）
        SetState(PlayerState.Stopped);
        NaturalEnded?.Invoke(this, EventArgs.Empty);
    }

    private void StopInternal()
    {
        _manualStop = true;
        var p = _player;
        if (p is not null)
        {
            p.Completion -= OnCompletion;
            try { p.Stop(); } catch { }
            // Reset/Release 可能抛 IllegalStateException（重复释放/并发读），必须隔离，否则从位置轮询触发崩溃（点12）
            try { p.Reset(); } catch { }
            try { p.Release(); } catch { }
            _player = null;
        }
        Duration = TimeSpan.Zero;
        SetState(PlayerState.Stopped);
    }

    private void SetState(PlayerState state)
    {
        if (State == state)
        {
            return;
        }
        State = state;
        StateChanged?.Invoke(this, new PlaybackStateChangedEventArgs(state));
    }
}
