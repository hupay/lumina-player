namespace MusicPlayer.Core.Dsp;

public sealed class SpectrumUpdatedEventArgs(float[] magnitudes) : EventArgs
{
    /// <summary>FFT 各频段幅度（长度 = fftSize / 2）。</summary>
    public float[] Magnitudes { get; } = magnitudes;
}
