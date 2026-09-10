using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using MusicPlayer.Core.Logging;
using MusicPlayer.ViewModels;
using MusicPlayer.Views;

namespace MusicPlayer.App;

public partial class App : Application
{
    /// <summary>由 Desktop 组合根注入的服务（Avalonia 以无参构造 App，故用静态承载）。</summary>
    public static AppServices? Services { get; set; }

    /// <summary>全局未处理异常 → ERROR 日志（每个平台调用一次）。</summary>
    public static void WireGlobalErrorLogging()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            Log.Error("UnhandledDomainException", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Log.Error("UnobservedTaskException", e.Exception);
            e.SetObserved();
        };
        Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            Log.Error("UnhandledDispatcherException", e.Exception);
            e.Handled = true;
        };
    }

    /// <summary>平台特有接线（托盘/媒体键等），由 Desktop 头注入，在窗口创建后调用。</summary>
    public static Action<IClassicDesktopStyleApplicationLifetime>? PlatformSetup { get; set; }

    /// <summary>平台文件夹/图片选择器（SAF 等）。Desktop 用 MainWindow 自带的 StorageProvider 版，不设置；Android 头注入 SAF 版供 MainView 使用。</summary>
    public static Func<Task<string?>>? PickFolder { get; set; }
    public static Func<Task<string?>>? PickImage { get; set; }

    /// <summary>Android 返回键处理（关遮罩/回退页面/退出），由 MainView 注册。</summary>
    public static Action? BackRequested { get; set; }

    /// <summary>请求退出（Android 结束 Activity），由平台头注入。</summary>
    public static Action? ExitRequested { get; set; }

    /// <summary>是否移动端（Android）。视图据此切换紧凑布局（x:Static 引用）。</summary>
    public static bool IsMobile { get; set; }

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            // 开发预览：MP_PREVIEW_ANDROID=1 时改用「安卓外壳」（MainView：含底部导航）当主窗口，
            // 便于在桌面上复现安卓端布局问题（仅切 IsMobile 换不出外壳）
            if (AndroidPreviewWindow.IsRequested)
            {
                IsMobile = true;
                desktop.MainWindow = new AndroidPreviewWindow();
            }
            else
            {
                desktop.MainWindow = new MainWindow();
            }
            // 退出时保底保存播放历史（位置/队列/播放模式）
            desktop.Exit += (_, _) =>
            {
                (desktop.MainWindow?.DataContext as MainViewModel)?.SavePlaybackStateNow();
                Services?.Stats.RecordClose(); // 记录关闭（日历黑点）
            };
            PlatformSetup?.Invoke(desktop);
        }
        // Android：Avalonia 12 用 IActivityApplicationLifetime（Activity 可多次重建，故用工厂）
        else if (ApplicationLifetime is IActivityApplicationLifetime activityLifetime)
        {
            activityLifetime.MainViewFactory = () => new MainView();
        }
        // iOS 等其他单视图平台
        else if (ApplicationLifetime is ISingleViewApplicationLifetime singleView)
        {
            singleView.MainView = new MainView();
        }

        base.OnFrameworkInitializationCompleted();
    }
}
