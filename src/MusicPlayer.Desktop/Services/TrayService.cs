using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.Input;

namespace MusicPlayer.Desktop.Services;

/// <summary>
/// 系统托盘：关闭窗口后驻留托盘，提供「显示主窗口 / 退出」。
/// </summary>
internal sealed class TrayService(Window window, IClassicDesktopStyleApplicationLifetime lifetime) : IDisposable
{
    private TrayIcon? _tray;

    public void Initialize()
    {
        _tray = new TrayIcon
        {
            Icon = CreateIcon(),
            ToolTipText = "MusicPlayer",
            IsVisible = true,
            Menu = new NativeMenu
            {
                Items =
                {
                    new NativeMenuItem("显示主窗口") { Command = new RelayCommand(ShowWindow) },
                    new NativeMenuItemSeparator(),
                    new NativeMenuItem("退出") { Command = new RelayCommand(() => lifetime.Shutdown()) }
                }
            }
        };
    }

    private void ShowWindow()
    {
        window.Show();
        window.WindowState = WindowState.Normal;
        window.Activate();
    }

    private static WindowIcon CreateIcon()
    {
        var size = new PixelSize(16, 16);
        var bitmap = new RenderTargetBitmap(size, new Vector(16, 16));
        using (var ctx = bitmap.CreateDrawingContext())
        {
            ctx.FillRectangle(new SolidColorBrush(Color.Parse("#C9A96A")), new Rect(0, 0, 16, 16), 4);
            ctx.FillRectangle(Brushes.Black, new Rect(4, 3, 2.5, 9));
            ctx.FillRectangle(Brushes.Black, new Rect(9.5, 3, 2.5, 9));
            ctx.DrawEllipse(Brushes.Black, null, new Rect(2.5, 10, 4, 4));
            ctx.DrawEllipse(Brushes.Black, null, new Rect(8, 10, 4, 4));
        }
        return new WindowIcon(bitmap);
    }

    public void Dispose() => _tray?.Dispose();
}
