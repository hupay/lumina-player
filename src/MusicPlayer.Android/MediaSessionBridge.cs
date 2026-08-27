using Android.Content;
using MusicPlayer.Core.Playback;
using MusicPlayer.Android.Notifications;

namespace MusicPlayer.Android;

/// <summary>把播放器状态桥接到前台媒体服务：播放→启动服务，停止→停服务。</summary>
public static class MediaSessionBridge
{
    private static Context? _ctx;
    private static PlayerController? _player;
    private static bool _serviceStarted;

    public static void Attach(Context context, PlayerController player)
    {
        _ctx = context;
        _player = player;
        player.StateChanged += (_, e) => OnStateChanged(e.State);
    }

    private static void OnStateChanged(PlayerState state)
    {
        if (_ctx is null || _player is null)
        {
            return;
        }

        switch (state)
        {
            case PlayerState.Playing when !_serviceStarted:
                // 播放即启动前台媒体服务（后台保活 + 通知栏控制）
                var start = new Intent(_ctx, typeof(MediaSessionService)).SetAction(MediaSessionService.ActionSync);
                if (OperatingSystem.IsAndroidVersionAtLeast(26))
                {
                    _ctx.StartForegroundService(start);
                }
                else
                {
                    _ctx.StartService(start);
                }
                _serviceStarted = true;
                break;
            case PlayerState.Stopped:
                _ctx.StopService(new Intent(_ctx, typeof(MediaSessionService)));
                _serviceStarted = false;
                break;
        }
    }
}
