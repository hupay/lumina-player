using MusicPlayer.Core.Dsp;
using MusicPlayer.Core.Models;
using MusicPlayer.Core.Playback;
using NAudio.Wave;

namespace MusicPlayer.Desktop.Audio;

/// <summary>
/// Windows 音频实现：Media Foundation 系统解码（MP3/WAV/FLAC/AAC）+ WASAPI 输出。
/// 信号链：MediaFoundationReader → Volume → EQ(5段) → SpectrumAnalyzer → WasapiPlayer。
/// </summary>
public sealed class NAudioPlayer : IAudioPlayer, ISpectrumSource, IEqualizer
{
    private MediaFoundationReader? _reader;
    private WasapiPlayer? _output;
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

        var output = new WasapiPlayerBuilder().Build();
        output.Init(spectrum.ToWaveProvider());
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
