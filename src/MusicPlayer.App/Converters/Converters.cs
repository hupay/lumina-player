using System.Globalization;
using Avalonia;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace MusicPlayer.Converters;

/// <summary>bool → 字形：parameter 为 true 态字形，false 态默认 "▶"。</summary>
public sealed class BoolToGlyphConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var trueGlyph = parameter as string ?? "⏸";
        return value is true ? trueGlyph : "▶";
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

/// <summary>bool → 不透明度（用于高亮/置灰切换）。</summary>
public sealed class BoolToOpacityConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is true ? 1.0 : 0.4;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

/// <summary>bool → 画刷（true 用香槟金，false 用次级灰）。</summary>
public sealed class BoolToBrushConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is true
            ? (IBrush)new SolidColorBrush(Color.Parse("#C9A96A"))
            : (IBrush)new SolidColorBrush(Color.Parse("#5A564E"));

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

/// <summary>bool 取反（用于 IsVisible 切换）。</summary>
public sealed class InverseBoolConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is not true;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is not true;
}

/// <summary>非 null 对象 → true（用于 IsVisible 绑定到可空属性）。</summary>
public sealed class NotNullToBoolConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is not null;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

/// <summary>毫秒长整型 → 时长文本（x小时y分 / x分y秒）。</summary>
public sealed class MsToTimeConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var ms = value is long l ? l : 0;
        var span = TimeSpan.FromMilliseconds(ms);
        return span.TotalHours >= 1 ? $"{(int)span.TotalHours}:{span.Minutes:00}:{span.Seconds:00}"
            : $"{span.Minutes}:{span.Seconds:00}";
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

/// <summary>桌面尺寸 → 移动端紧凑尺寸（parameter 为桌面值，移动端 ×0.6）。用于 CD 盘/卡片等固定尺寸元素。</summary>
public sealed class MobileSizeConverter : IValueConverter
{
    private const double MobileScale = 0.6;

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        // XAML 里 ConverterParameter=150 可能是字符串也可能已被解析成数值，统一 ToString 再解析，避免取到原对象导致尺寸/圆角失效
        var s = parameter?.ToString();
        if (s is null || !double.TryParse(s, NumberStyles.Float, culture, out var desktop))
        {
            return value;
        }
        var v = MusicPlayer.App.App.IsMobile ? desktop * MobileScale : desktop;
        // 目标类型是 CornerRadius（如歌手卡片的圆角）时返回 CornerRadius，否则 binding 无法把 double 转成 CornerRadius → 落成方角
        return targetType == typeof(CornerRadius) ? new CornerRadius(v) : v;
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

/// <summary>平台可见性：parameter 为 "mobile" / "desktop"，对应 App.IsMobile 决定可见。用于桌面/移动端切换同一元素。</summary>
public sealed class PlatformVisibilityConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => (parameter as string) == (MusicPlayer.App.App.IsMobile ? "mobile" : "desktop");

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

/// <summary>遮罩弹层垂直对齐：移动端靠上（贴近触发处），桌面居中。</summary>
public sealed class PlatformModalAlignmentConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => MusicPlayer.App.App.IsMobile
            ? Avalonia.Layout.VerticalAlignment.Top
            : Avalonia.Layout.VerticalAlignment.Center;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

/// <summary>遮罩弹层外边距：移动端顶部留出约 130dp，桌面为 0（配合居中）。</summary>
public sealed class ModalMarginConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => MusicPlayer.App.App.IsMobile
            ? new Avalonia.Thickness(0, 130, 0, 0)
            : new Avalonia.Thickness(0);


    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
