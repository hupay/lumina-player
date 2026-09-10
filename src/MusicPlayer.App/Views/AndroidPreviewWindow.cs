using Avalonia.Controls;
using Avalonia.Media;

namespace MusicPlayer.Views;

/// <summary>
/// **开发用**：在桌面以「安卓外壳」预览 UI——直接托管 <see cref="MainView"/>
/// （顶部栏 + 内容区 + 紧凑播放条 + **底部导航**），用于在桌面上复现/验证安卓端布局问题。
/// <para>为什么需要它：仅切 <c>App.IsMobile</c> 只能换「页面内部布局」，换不出安卓外壳
/// （桌面是 MainWindow 的左侧栏，安卓是 MainView 的底部工具栏），底部栏问题在桌面上根本看不见。</para>
/// <para>用法：设环境变量 <c>MP_PREVIEW_ANDROID=1</c> 后启动桌面版；窗口默认 400×860，可继续拖窄测试窄屏。</para>
/// <para>限制：目录/图片选择器在安卓走 SAF（<c>App.PickFolder</c>/<c>App.PickImage</c>，桌面为 null）→ 预览里选择器不可用；
/// 托盘/媒体键等桌面外壳能力也不接线（见 Desktop 的 WirePlatformServices）。</para>
/// </summary>
public sealed class AndroidPreviewWindow : Window
{
    /// <summary>是否要求以安卓布局预览（环境变量 <c>MP_PREVIEW_ANDROID=1</c>）。</summary>
    public static bool IsRequested =>
        Environment.GetEnvironmentVariable("MP_PREVIEW_ANDROID") == "1";

    public AndroidPreviewWindow()
    {
        Title = "MusicPlayer — 安卓布局预览";
        Width = 400;
        Height = 860;
        MinWidth = 320;
        MinHeight = 480;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        // 与 MainWindow 一致的窗口底色（MainView 的背景层仅在跟随封面时铺满）
        if (this.TryGetResource("InkBrush", null, out var brush) && brush is IBrush ink)
        {
            Background = ink;
        }

        Content = new MainView();
    }
}
