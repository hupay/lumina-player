using NAudio.Dsp;
using NAudio.Wave;

namespace MusicPlayer.Core.Dsp;

/// <summary>级联 5 段峰形 EQ 的 ISampleProvider。纯托管 DSP，AOT 安全。</summary>
public sealed class EqFilter : ISampleProvider
{
    /// <summary>5 段中心频率（Hz）：低音/中低/中音/中高/高音。</summary>
    private static readonly float[] CentreFrequencies = [60f, 230f, 910f, 3600f, 14000f];

    private const float Q = 1.0f;

    private readonly ISampleProvider _source;
    private readonly float _sampleRate;
    private readonly BiQuadFilter[][] _filters; // [channel][band]

    public EqFilter(ISampleProvider source)
    {
        _source = source;
        _sampleRate = source.WaveFormat.SampleRate;
        var channels = source.WaveFormat.Channels;
        _filters = new BiQuadFilter[channels][];
        for (var c = 0; c < channels; c++)
        {
            _filters[c] = new BiQuadFilter[CentreFrequencies.Length];
            for (var b = 0; b < CentreFrequencies.Length; b++)
            {
                _filters[c][b] = BiQuadFilter.PeakingEQ(_sampleRate, CentreFrequencies[b], Q, 0f);
            }
        }
    }

    public WaveFormat WaveFormat => _source.WaveFormat;

    /// <summary>当前各段增益（dB）。</summary>
    public float[] Gains { get; } = new float[CentreFrequencies.Length];

    /// <summary>设置各段增益（dB），长度不足则只更新前 N 段。直接重建滤波器（增益变化会重置滤波器状态）。</summary>
    public void SetGains(float[] gains)
    {
        for (var b = 0; b < Math.Min(gains.Length, Gains.Length); b++)
        {
            Gains[b] = gains[b];
        }

        for (var c = 0; c < _filters.Length; c++)
        {
            for (var b = 0; b < CentreFrequencies.Length; b++)
            {
                _filters[c][b] = BiQuadFilter.PeakingEQ(_sampleRate, CentreFrequencies[b], Q, Gains[b]);
            }
        }
    }

    public int Read(float[] buffer, int offset, int count)
        => Read(buffer.AsSpan(offset, count));

    public int Read(Span<float> buffer)
    {
        var read = _source.Read(buffer);
        var channels = _source.WaveFormat.Channels;
        for (var i = 0; i < read; i++)
        {
            var channel = i % channels;
            var sample = buffer[i];
            for (var b = 0; b < _filters[channel].Length; b++)
            {
                sample = _filters[channel][b].Transform(sample);
            }
            buffer[i] = sample;
        }
        return read;
    }
}
