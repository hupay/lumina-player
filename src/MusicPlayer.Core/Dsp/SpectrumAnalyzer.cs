using NAudio.Dsp;
using NAudio.Wave;

namespace MusicPlayer.Core.Dsp;

/// <summary>
/// 对输入流做 FFT 频谱分析，周期性触发 <see cref="SpectrumUpdated"/>。
/// 运行在音频线程，事件消费方应自行做线程调度（UI 侧用 Dispatcher）。
/// </summary>
public sealed class SpectrumAnalyzer : ISampleProvider
{
    private const int FftSize = 1024;
    private const int Channel = 0; // 取第一声道做分析

    private readonly ISampleProvider _source;
    private readonly int _channels;
    private readonly float[] _window;
    private readonly float[] _buffer;
    private readonly Complex[] _fft;
    private int _bufferIndex;

    public SpectrumAnalyzer(ISampleProvider source)
    {
        _source = source;
        _channels = source.WaveFormat.Channels;
        _buffer = new float[FftSize * _channels];
        _window = new float[FftSize];
        _fft = new Complex[FftSize];
        for (var i = 0; i < FftSize; i++)
        {
            _window[i] = 0.5f * (1f - MathF.Cos(2f * MathF.PI * i / (FftSize - 1))); // Hann 窗
        }
    }

    public WaveFormat WaveFormat => _source.WaveFormat;

    public event EventHandler<SpectrumUpdatedEventArgs>? SpectrumUpdated;

    public int Read(float[] buffer, int offset, int count)
        => Read(buffer.AsSpan(offset, count));

    public int Read(Span<float> buffer)
    {
        var read = _source.Read(buffer);
        for (var i = 0; i < read; i++)
        {
            _buffer[_bufferIndex++] = buffer[i];
            if (_bufferIndex >= _buffer.Length)
            {
                ComputeSpectrum();
                _bufferIndex = 0;
            }
        }
        return read;
    }

    private void ComputeSpectrum()
    {
        for (var i = 0; i < FftSize; i++)
        {
            var sample = _buffer[i * _channels + Channel];
            _fft[i] = new Complex { X = sample * _window[i], Y = 0 };
        }

        FastFourierTransform.FFT(true, (int)Math.Log2(FftSize), _fft);

        var magnitudes = new float[FftSize / 2];
        for (var i = 0; i < magnitudes.Length; i++)
        {
            magnitudes[i] = MathF.Sqrt(_fft[i].X * _fft[i].X + _fft[i].Y * _fft[i].Y);
        }

        SpectrumUpdated?.Invoke(this, new SpectrumUpdatedEventArgs(magnitudes));
    }
}
