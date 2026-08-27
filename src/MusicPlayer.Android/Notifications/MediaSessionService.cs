using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Media;
using Android.Media.Session;
using Android.OS;
using MusicPlayer.Core.Playback;
using AppType = MusicPlayer.App.App;

namespace MusicPlayer.Android.Notifications;

/// <summary>
/// 常驻前台媒体服务：通知栏常驻（无论是否播放都显示，含播放控制）+ 后台播放保活。
/// 由 <see cref="MediaSessionBridge"/> 在应用启动时启动；播放器状态变化时更新通知。
/// </summary>
[Service(Exported = false, ForegroundServiceType = ForegroundService.TypeMediaPlayback)]
public class MediaSessionService : Service
{
    public const string ChannelId = "playback";
    public const string ActionSync = "com.musicplayer.app.SYNC";
    private const int NotificationId = 1001;

    private PlayerController? _player;
    private MediaSession? _session;

    public override void OnCreate()
    {
        base.OnCreate();
        CreateChannel();

        _player = AppType.Services?.Player;
        if (_player is null)
        {
            StopSelf();
            return;
        }

        _session = new MediaSession(this, "MusicPlayer");
        _session.SetCallback(new SessionCallback(_player));
        _session.SetFlags(MediaSessionFlags.HandlesMediaButtons | MediaSessionFlags.HandlesTransportControls);
        _session.Active = true;

        _player.CurrentSongChanged += OnPlayerChanged;
        _player.StateChanged += OnPlayerChanged;
    }

    public override IBinder? OnBind(Intent? intent) => null; // 仅启动（started service），不绑定

    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        UpdateNotification(); // 每次启动/同步都刷新通知并置前台（常驻）
        return StartCommandResult.NotSticky;
    }

    public override void OnDestroy()
    {
        if (_player is not null)
        {
            _player.CurrentSongChanged -= OnPlayerChanged;
            _player.StateChanged -= OnPlayerChanged;
        }
        _session?.Release();
        _session = null;
        base.OnDestroy();
    }

    private void OnPlayerChanged(object? sender, EventArgs e) => UpdateNotification();

    private void UpdateNotification()
    {
        // 播放器未就绪时也给一个基础通知并置前台（满足 StartForegroundService 时限）
        if (_player is null || _session is null)
        {
            StartForeground(NotificationId, new Notification.Builder(this, ChannelId)
                .SetSmallIcon(Resource.Drawable.icon)
                .SetContentTitle("MusicPlayer")
                .Build());
            return;
        }

        var song = _player.CurrentSong;
        var state = _player.State;

        // 同步会话播放状态（锁屏/通知栏据此渲染）
        var pbState = new PlaybackState.Builder()
            .SetActions(PlaybackState.ActionPlayPause | PlaybackState.ActionSkipToNext
                        | PlaybackState.ActionSkipToPrevious | PlaybackState.ActionSeekTo)
            .SetState(ToCompatState(state), (long)_player.Position.TotalMilliseconds, 1f)
            .Build();
        _session.SetPlaybackState(pbState);

        var builder = new Notification.Builder(this, ChannelId)
            .SetSmallIcon(Resource.Drawable.icon)
            .SetContentTitle(song?.DisplayTitle ?? "MusicPlayer")
            .SetContentText(song?.DisplayArtist ?? (state == PlayerState.Playing ? "正在播放" : "未在播放"))
            .SetVisibility(NotificationVisibility.Public)
            .SetContentIntent(OpenAppPendingIntent())
            .SetStyle(new Notification.MediaStyle()
                .SetMediaSession(_session.SessionToken)
                .SetShowActionsInCompactView(0, 1, 2));

        StartForeground(NotificationId, builder.Build()); // 常驻：无论是否播放都在通知栏
    }

    private PendingIntent OpenAppPendingIntent()
        => PendingIntent.GetActivity(this, 0, new Intent(this, typeof(MainActivity)),
            PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable);

    private static PlaybackStateCode ToCompatState(PlayerState state) => state switch
    {
        PlayerState.Playing => PlaybackStateCode.Playing,
        PlayerState.Paused => PlaybackStateCode.Paused,
        _ => PlaybackStateCode.Stopped
    };

    private void CreateChannel()
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(26))
        {
            return;
        }
        var channel = new NotificationChannel(ChannelId, "播放控制",
            NotificationImportance.Low)
        {
            Description = "当前播放歌曲与控制"
        };
        ((NotificationManager?)GetSystemService(NotificationService))?.CreateNotificationChannel(channel);
    }

    private sealed class SessionCallback : MediaSession.Callback
    {
        private readonly PlayerController _player;

        public SessionCallback(PlayerController player) => _player = player;

        public override void OnPlay() => _ = _player.PlayAsync();
        public override void OnPause() => _ = _player.PauseAsync();
        public override void OnStop() => _ = _player.StopAsync();
        public override void OnSkipToNext() => _ = _player.NextAsync();
        public override void OnSkipToPrevious() => _ = _player.PreviousAsync();
        public override void OnSeekTo(long pos) => _player.Seek(TimeSpan.FromMilliseconds(pos));
    }
}
