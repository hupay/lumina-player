using System.Globalization;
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
