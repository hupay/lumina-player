using MusicPlayer.Core.Dsp;
using MusicPlayer.Core.Models;

namespace MusicPlayer.Core.Playback;

public enum PlayerState
{
    Stopped,
    Loading,
    Playing,
    Paused
}

public sealed class PlaybackStateChangedEventArgs(PlayerState state) : EventArgs
{
    public PlayerState State { get; } = state;
}

/// <summary>
/// 平台音频播放器抽象。Windows 由 NAudio 实现；未来 Android 由 MediaPlayer 实现。
/// 进度由上层 <see cref="PlayerController"/> 轮询，不在本接口内推送。
/// </summary>
public interface IAudioPlayer : IAsyncDisposable
{
    PlayerState State { get; }
    TimeSpan Position { get; set; }
    TimeSpan Duration { get; }
    float Volume { get; set; }

    event EventHandler<PlaybackStateChangedEventArgs>? StateChanged;
    /// <summary>音频流自然播完（非手动停止）。</summary>
    event EventHandler? NaturalEnded;

    Task LoadAsync(Song song);
    Task PlayAsync();
    Task PauseAsync();
    Task StopAsync();
}

/// <summary>支持频谱输出的播放器（NAudio 实现）。</summary>
public interface ISpectrumSource
{
    event EventHandler<SpectrumUpdatedEventArgs>? SpectrumUpdated;
}

/// <summary>支持均衡器调节的播放器。</summary>
public interface IEqualizer
{
    void SetGains(float[] gains);
}
