using MusicPlayer.Core.Dsp;
using NAudio.Wave;

namespace MusicPlayer.Core.Tests;

public class EqFilterTests
{
    private const float Tolerance = 0.005f;

    // 注意：测试源用单声道（1 channel），避免交错立体声下每声道被抽取导致信号频率偏移。
    private sealed class ConstSource(float value) : ISampleProvider
    {
        public WaveFormat WaveFormat => WaveFormat.CreateIeeeFloatWaveFormat(44100, 1);
        public int Read(float[] buffer, int offset, int count) { Array.Fill(buffer, value, offset, count); return count; }
        public int Read(Span<float> buffer) { buffer.Fill(value); return buffer.Length; }
    }

    private sealed class SineSource(float freq) : ISampleProvider
    {
        private int _pos;
        private readonly double _phasePerSample = 2 * Math.PI * freq / 44100;
        public WaveFormat WaveFormat => WaveFormat.CreateIeeeFloatWaveFormat(44100, 1);
        public int Read(float[] buffer, int offset, int count)
        {
            for (var i = 0; i < count; i++)
            {
                buffer[offset + i] = (float)Math.Sin(_phasePerSample * _pos++);
            }
            return count;
        }
        public int Read(Span<float> buffer)
        {
            for (var i = 0; i < buffer.Length; i++)
            {
                buffer[i] = (float)Math.Sin(_phasePerSample * _pos++);
            }
            return buffer.Length;
        }
    }

    private static float Rms(float[] samples, int from, int to)
    {
        var sum = 0.0;
        for (var i = from; i < to; i++)
        {
            sum += samples[i] * samples[i];
        }
        return (float)Math.Sqrt(sum / (to - from));
    }

    [Fact]
    public void Flat_eq_passes_signal_unchanged()
    {
        var eq = new EqFilter(new ConstSource(0.3f));
        var buf = new float[8192];
        var read = eq.Read(buf, 0, buf.Length);

        for (var i = 100; i < read; i++) // 跳过滤波初始瞬态
        {
            Assert.True(MathF.Abs(buf[i] - 0.3f) < Tolerance, $"sample {i} = {buf[i]}");
        }
    }

    [Fact]
    public void Boosting_band_increases_energy_at_center_frequency()
    {
        var eq = new EqFilter(new SineSource(910f));
        var buf = new float[44100];

        eq.Read(buf, 0, buf.Length);
        var flatRms = Rms(buf, 20000, buf.Length);

        eq.SetGains([0f, 0f, 12f, 0f, 0f]); // 提升 910Hz 段
        eq.Read(buf, 0, buf.Length);
        var boostedRms = Rms(buf, 20000, buf.Length);

        Assert.True(boostedRms > flatRms * 1.8f, $"flat={flatRms}, boosted={boostedRms}");
    }

    [Fact]
    public void Cutting_band_decreases_energy_at_center_frequency()
    {
        var eq = new EqFilter(new SineSource(910f));
        var buf = new float[44100];

        eq.Read(buf, 0, buf.Length);
        var flatRms = Rms(buf, 20000, buf.Length);

        eq.SetGains([0f, 0f, -12f, 0f, 0f]);
        eq.Read(buf, 0, buf.Length);
        var cutRms = Rms(buf, 20000, buf.Length);

        // 峰形 EQ 的 dbGain 是功率增益：-12dB ≈ 振幅 ×10^(-12/40)≈0.5，Q=1 带宽下实测约 0.64
        Assert.True(cutRms < flatRms * 0.75f, $"flat={flatRms}, cut={cutRms}");
    }

    [Fact]
    public void Gains_expose_band_values()
    {
        var eq = new EqFilter(new ConstSource(0.1f));
        eq.SetGains([-6f, 0f, 3f, 0f, 0f]);

        Assert.Equal(5, eq.Gains.Length);
        Assert.Equal(-6f, eq.Gains[0]);
        Assert.Equal(3f, eq.Gains[2]);
    }
}
