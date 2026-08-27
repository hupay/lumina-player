using Android.App;
using Android.Runtime;
using Avalonia;
using Avalonia.Android;

namespace MusicPlayer.Android;

/// <summary>Avalonia 12 安卓入口：自定义 Application，组合根注入服务后交给 Avalonia。</summary>
[Application]
public class AndroidApp : AvaloniaAndroidApplication<MusicPlayer.App.App>
{
    public AndroidApp(IntPtr javaReference, JniHandleOwnership transfer)
        : base(javaReference, transfer)
    {
    }

    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder)
    {
        AndroidComposition.Compose(this);
        return base.CustomizeAppBuilder(builder).WithInterFont();
    }
}
