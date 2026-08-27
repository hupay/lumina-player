using MusicPlayer.Core.Dsp;
using MusicPlayer.Core.Models;
using MusicPlayer.Core.Playback;
using NAudio.Wave;

// WasapiOut 虽被官方弃用（推荐 WasapiPlayer），但它保证逐块调用 provider.Read，是频谱分析工作的前提。
#pragma warning disable CS0618

namespace MusicPlayer.Desktop.Audio;

/// <summary>
/// Windows 音频实现：Media Foundation 系统解码（MP3/WAV/FLAC/AAC）+ WASAPI 输出。
/// 信号链：MediaFoundationReader → Volume → EQ(5段) → SpectrumAnalyzer → WasapiOut。
/// 用 WasapiOut 而非 WasapiPlayer：WasapiPlayer 为 zero-copy 渲染循环，可能绕过 provider.Read，
/// 导致 SpectrumAnalyzer 拿不到样本、频谱无数据；WasapiOut 确定逐块读取，能保障频谱采集。
/// </summary>
public sealed class NAudioPlayer : IAudioPlayer, ISpectrumSource, IEqualizer
{
    private MediaFoundationReader? _reader;
    private WasapiOut? _output;   // 用 WasapiOut 保障频谱采样（WasapiPlayer zero-copy 会跳过 Read）
    private EqFilter? _eq;
    private float _volume = 0.8f;
    private bool _manualStop;

    public PlayerState State { get; private set; } = PlayerState.Stopped;
    public TimeSpan Duration { get; private set; }

    public float Volume
    {
        get => _output is not null ? _output.Volume : _volume;
        set
        {
            _volume = Math.Clamp(value, 0f, 1f);
            if (_output is not null)
            {
                _output.Volume = _volume;
            }
        }
    }

    public TimeSpan Position
    {
        get => _reader?.CurrentTime ?? TimeSpan.Zero;
        set
        {
            if (_reader is not null)
            {
                _reader.CurrentTime = value;
            }
        }
    }

    public event EventHandler<PlaybackStateChangedEventArgs>? StateChanged;
    public event EventHandler? NaturalEnded;
    public event EventHandler<SpectrumUpdatedEventArgs>? SpectrumUpdated;

    public Task LoadAsync(Song song)
    {
        StopInternal();

        var reader = new MediaFoundationReader(song.FilePath);
        _reader = reader;
        Duration = reader.TotalTime;

        ISampleProvider chain = reader.ToSampleProvider();
        _eq = new EqFilter(chain);
        var spectrum = new SpectrumAnalyzer(_eq);
        spectrum.SpectrumUpdated += (_, e) => SpectrumUpdated?.Invoke(this, e);

#pragma warning disable CS0618 // WasapiOut 虽弃用，但保证逐块读取以支持频谱分析
        var output = new WasapiOut();
        output.Init(spectrum.ToWaveProvider());
#pragma warning restore CS0618
        output.Volume = _volume;
        output.PlaybackStopped += OnPlaybackStopped;
        _output = output;

        SetState(PlayerState.Stopped);
        return Task.CompletedTask;
    }

    public Task PlayAsync()
    {
        if (_output is null) return Task.CompletedTask;
        // LoadAsync 内部的 StopInternal 会把 _manualStop 置 true；重新播放必须清除，
        // 否则歌曲自然播完时 OnPlaybackStopped 会误判为手动停止而不触发队列下一首。
        _manualStop = false;
        SetState(PlayerState.Playing);
        _output.Play();
        return Task.CompletedTask;
    }

    public Task PauseAsync()
    {
        if (_output is null) return Task.CompletedTask;
        SetState(PlayerState.Paused);
        _output.Pause();
        return Task.CompletedTask;
    }

    public Task StopAsync()
    {
        _manualStop = true;
        if (_output is not null)
        {
            _output.Stop();
        }
        SetState(PlayerState.Stopped);
        return Task.CompletedTask;
    }

    public void SetGains(float[] gains) => _eq?.SetGains(gains);

    private void OnPlaybackStopped(object? sender, StoppedEventArgs e)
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
        if (_output is not null)
        {
            _output.PlaybackStopped -= OnPlaybackStopped;
            _output.Stop();
            _output.Dispose();
            _output = null;
        }
        _reader?.Dispose();
        _reader = null;
        _eq = null;
        SetState(PlayerState.Stopped);
    }

    private void SetState(PlayerState state)
    {
        if (State == state) return;
        State = state;
        StateChanged?.Invoke(this, new PlaybackStateChangedEventArgs(state));
    }

    public ValueTask DisposeAsync()
    {
        StopInternal();
        return ValueTask.CompletedTask;
    }
}
