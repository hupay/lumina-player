using Avalonia;
using Avalonia.Media;

namespace MusicPlayer;

/// <summary>运行时替换主题点缀色（换整体配色）。所有控件通过 DynamicResource 引用这些 key。</summary>
public static class ThemeService
{
    public static void ApplyAccent(string hex)
    {
        if (Application.Current is not { } app)
        {
            return;
        }

        var accent = Color.Parse(hex);
        var ink = Color.Parse("#16161A");
        var raised = Color.Parse("#1D1D22");
        var soft = Color.Parse("#26262C");

        // 点缀色（按钮/进度/选中态等）
        app.Resources["ChampagneBrush"] = new SolidColorBrush(accent);
        app.Resources["ChampagneHoverBrush"] = new SolidColorBrush(Lerp(accent, Colors.White, 0.12f));
        app.Resources["ChampagneDimBrush"] = new SolidColorBrush(Lerp(accent, Colors.Black, 0.15f));
        app.Resources["ChampagneGradientBrush"] = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
            GradientStops =
            {
                new GradientStop(Lerp(accent, Colors.White, 0.1f), 0),
                new GradientStop(Lerp(accent, Colors.Black, 0.12f), 1)
            }
        };

        // 进度/音量滑块：已填充轨 + 滑块随主题色（未填充轨保持深灰中性，保证对比）
        app.Resources["SliderTrackValueFill"] = new SolidColorBrush(accent);
        app.Resources["SliderTrackValueFillPointerOver"] = new SolidColorBrush(Lerp(accent, Colors.White, 0.12f));
        app.Resources["SliderTrackValueFillPressed"] = new SolidColorBrush(Lerp(accent, Colors.Black, 0.15f));
        app.Resources["SliderThumbFill"] = new SolidColorBrush(accent);
        app.Resources["SliderThumbFillPointerOver"] = new SolidColorBrush(Lerp(accent, Colors.White, 0.12f));
        // Fluent 滑块握把实际用的 key
        app.Resources["SliderThumbBackground"] = new SolidColorBrush(accent);
        app.Resources["SliderThumbBackgroundPointerOver"] = new SolidColorBrush(Lerp(accent, Colors.White, 0.12f));
        app.Resources["SliderThumbBackgroundPressed"] = new SolidColorBrush(Lerp(accent, Colors.Black, 0.15f));
        app.Resources["SliderThumbBorderBrush"] = new SolidColorBrush(accent);
        app.Resources["SystemControlHighlightAccentBrush"] = new SolidColorBrush(accent);
        app.Resources["SystemControlHighlightAccentBrushPointerOver"] = new SolidColorBrush(Lerp(accent, Colors.White, 0.12f));
        app.Resources["SystemControlHighlightAccentBrushPressed"] = new SolidColorBrush(Lerp(accent, Colors.Black, 0.15f));

        // 页面底色随主题色派生：暗色调里带一点主题色相（整个页面同色调）
        var inkTinted = Lerp(accent, ink, 0.88f);
        app.Resources["InkBrush"] = new SolidColorBrush(inkTinted);
        app.Resources["InkRaisedBrush"] = new SolidColorBrush(Lerp(accent, raised, 0.86f));
        app.Resources["InkSoftBrush"] = new SolidColorBrush(Lerp(accent, soft, 0.80f));
        app.Resources["InkRaisedGlassBrush"] = new SolidColorBrush(Color.FromArgb(0xE6, inkTinted.R, inkTinted.G, inkTinted.B));
        app.Resources["InkGlassBrush"] = new SolidColorBrush(Color.FromArgb(0xB0, inkTinted.R, inkTinted.G, inkTinted.B));

        // 无背景时的窗口渐变也染上主题色
        app.Resources["AmbientBrush"] = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
            GradientStops =
            {
                new GradientStop(Lerp(accent, Color.Parse("#221F1A"), 0.86f), 0),
                new GradientStop(Lerp(accent, Color.Parse("#17181D"), 0.86f), 0.6),
                new GradientStop(Lerp(accent, Color.Parse("#1A1713"), 0.86f), 1)
            }
        };
    }

    private static Color Lerp(Color a, Color b, float t)
        => new(
            a.A,
            (byte)(a.R + (b.R - a.R) * t),
            (byte)(a.G + (b.G - a.G) * t),
            (byte)(a.B + (b.B - a.B) * t));
}
