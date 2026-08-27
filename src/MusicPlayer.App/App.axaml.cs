using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using MusicPlayer.ViewModels;
using MusicPlayer.Views;

namespace MusicPlayer.App;

public partial class App : Application
{
    /// <summary>由 Desktop 组合根注入的服务（Avalonia 以无参构造 App，故用静态承载）。</summary>
    public static AppServices? Services { get; set; }

    /// <summary>平台特有接线（托盘/媒体键等），由 Desktop 头注入，在窗口创建后调用。</summary>
    public static Action<IClassicDesktopStyleApplicationLifetime>? PlatformSetup { get; set; }

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            desktop.MainWindow = new MainWindow();
            // 退出时保底保存播放历史（位置/队列/播放模式）
            desktop.Exit += (_, _) =>
                (desktop.MainWindow?.DataContext as MainViewModel)?.SavePlaybackStateNow();
            PlatformSetup?.Invoke(desktop);
        }

        base.OnFrameworkInitializationCompleted();
    }
}
