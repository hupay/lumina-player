using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using CommunityToolkit.Mvvm.Input;

namespace MusicPlayer.Desktop.Services;

/// <summary>
/// 系统托盘：关闭窗口后驻留托盘，提供「显示主窗口 / 退出」。
/// </summary>
internal sealed class TrayService(Window window, IClassicDesktopStyleApplicationLifetime lifetime) : IDisposable
{
    private TrayIcon? _tray;

    /// <summary>打开迷你模式（由 Program 接线到主窗口）。</summary>
    public Action? ShowMini { get; set; }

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
                    new NativeMenuItem("迷你模式") { Command = new RelayCommand(() => ShowMini?.Invoke()) },
                    new NativeMenuItemSeparator(),
                    new NativeMenuItem("退出") { Command = new RelayCommand(() => lifetime.Shutdown()) }
                }
            }
        };
    }

    private void ShowWindow()
        => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            window.Show();
            window.WindowState = WindowState.Normal;
            window.Activate();
        });

    private static WindowIcon CreateIcon()
    {
        using var stream = AssetLoader.Open(new Uri("avares://MusicPlayer.App/Assets/music.ico"));
        return new WindowIcon(stream);
    }

    public void Dispose() => _tray?.Dispose();
}
