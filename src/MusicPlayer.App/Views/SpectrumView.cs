using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace MusicPlayer.Views;

/// <summary>
/// 频谱可视化控件：根据幅度数组绘制平滑流动的频谱条。
/// - 对数(log)归一化：压缩动态范围，低频大信号不会过度突出成"粗圆柱"
/// - 对数频段映射：低频段更密集分配条，视觉更均衡
/// - 平滑衰减：每条随时间缓慢回落，波浪柔和流动
/// 数据由音频线程产生，经 Dispatcher 汇入 UI 线程后赋值 Magnitudes。
/// </summary>
public sealed class SpectrumView : Control
{
    public static readonly StyledProperty<float[]?> MagnitudesProperty =
        AvaloniaProperty.Register<SpectrumView, float[]?>(nameof(Magnitudes));

    public float[]? Magnitudes
    {
        get => GetValue(MagnitudesProperty);
        set => SetValue(MagnitudesProperty, value);
    }

    private const int BarCount = 48;
    private const double Spacing = 2.5;
    private const float Decay = 0.82f;   // 每帧回落系数，越大回落越慢

    private readonly float[] _display = new float[BarCount];

    private static readonly IBrush BarBrush =
        new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
            GradientStops =
            {
                new GradientStop(Color.Parse("#DCC391"), 0),
                new GradientStop(Color.Parse("#B08D57"), 1)
            }
        };

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == MagnitudesProperty)
        {
            InvalidateVisual();
        }
    }

    public override void Render(DrawingContext context)
    {
        var mags = Magnitudes;
        if (mags is null || mags.Length == 0 || Bounds.Width <= 0 || Bounds.Height <= 0)
        {
            return;
        }

        var peak = 0f;
        for (var p = 0; p < mags.Length; p++)
        {
            if (mags[p] > peak) peak = mags[p];
        }
        if (peak < 0.001f)
        {
            Array.Clear(_display, 0, _display.Length);
            return;
        }

        // 对数峰值（dB-like），作为归一化分母，压缩动态范围
        var logPeak = MathF.Log(1f + peak);

        var barWidth = (Bounds.Width - (BarCount - 1) * Spacing) / BarCount;
        if (barWidth <= 0)
        {
            return;
        }

        var logN = Math.Log(mags.Length);
        for (var i = 0; i < BarCount; i++)
        {
            // 对数频段映射：低频更密集
            var t = i / (double)(BarCount - 1);
            var index = (int)(Math.Exp(t * logN) - 1);
            index = Math.Clamp(index, 0, mags.Length - 1);

            // log 归一化
            var v = MathF.Log(1f + mags[index]) / Math.Max(logPeak, 0.0001f);
            v = Math.Clamp(v, 0f, 1f);

            // 平滑衰减：新值到达即刻上冲，随后缓慢回落
            _display[i] = Math.Max(v, _display[i] * Decay);

            var height = Math.Max(1.5, _display[i] * Bounds.Height);
            var x = i * (barWidth + Spacing);
            context.FillRectangle(BarBrush, new Rect(x, Bounds.Height - height, barWidth, height), (float)(barWidth / 2));
        }
    }
}
