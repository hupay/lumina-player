using Android.Content;
using MusicPlayer.Android.Notifications;

namespace MusicPlayer.Android;

/// <summary>
/// 启动常驻前台媒体服务：通知栏常驻（无论是否播放都显示） + 后台播放保活。
/// 服务内部自行订阅播放器状态并更新通知；本类只在组合根注入 Services 后调用一次启动。
/// </summary>
public static class MediaSessionBridge
{
    private static bool _attached; // 进程级守卫：MainActivity 因配置变化重建时避免重复启动/重复建会话

    public static void Attach(Context context)
    {
        if (_attached)
        {
            return;
        }
        _attached = true;
        var intent = new Intent(context, typeof(MediaSessionService)).SetAction(MediaSessionService.ActionSync);
        if (OperatingSystem.IsAndroidVersionAtLeast(26))
        {
            context.StartForegroundService(intent);
        }
        else
        {
            context.StartService(intent);
        }
    }
}
