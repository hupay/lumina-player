using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace MusicPlayer.Views;

/// <summary>
/// 频谱可视化控件：根据幅度数组绘制一排骨架条。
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

    private const int BarCount = 44;
    private const double Spacing = 3.0;
    private const float MaxMagnitude = 60f;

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
        if (mags is null || mags.Length == 0 || Bounds.Width <= 0)
        {
            return;
        }

        var barWidth = (Bounds.Width - (BarCount - 1) * Spacing) / BarCount;
        for (var i = 0; i < BarCount; i++)
        {
            var index = (int)(i * (mags.Length - 1) / (double)(BarCount - 1));
            var v = Math.Clamp(mags[index] / MaxMagnitude, 0f, 1f);
            var height = Math.Max(2.0, v * Bounds.Height);
            var x = i * (barWidth + Spacing);
            context.FillRectangle(BarBrush, new Rect(x, Bounds.Height - height, barWidth, height), (float)(barWidth / 2));
        }
    }
}
