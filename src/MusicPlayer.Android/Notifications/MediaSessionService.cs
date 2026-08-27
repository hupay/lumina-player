using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.Media;
using Android.Media.Session;
using Android.OS;
using MusicPlayer.Core.Models;
using MusicPlayer.Core.Playback;
using AppType = MusicPlayer.App.App;

// .NET for Android 对 MediaStyle/MediaMetadata/PlaybackState 等 Builder 的流式方法
// 标注为可空返回，导致链式调用产生 CS8602/CS8603 空引用误报；本类所有解引用均带空值守卫。
#pragma warning disable CS8602, CS8603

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

    /// <summary>播放位置上报节流：SystemUI 按 playbackSpeed 外推，无需逐帧推送。</summary>
    private static readonly TimeSpan PositionThrottle = TimeSpan.FromMilliseconds(500);

    private PlayerController? _player;
    private MediaSession? _session;
    private Bitmap? _artwork;
    private long _artworkSongId = -1;
    private long _lastPositionMs = -1;
    private DateTime _lastPositionAt = DateTime.MinValue;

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
        _player.PositionChanged += OnPositionChanged; // 实时进度 → 通知栏时间轨道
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
            _player.PositionChanged -= OnPositionChanged;
        }
        _artwork?.Recycle();
        _artwork = null;
        _session?.Release();
        _session = null;
        base.OnDestroy();
    }

    private void OnPlayerChanged(object? sender, EventArgs e) => UpdateNotification();

    private void OnPositionChanged(object? sender, PositionChangedEventArgs e)
    {
        // 播放中每 250ms 轮询一次；节流后仅推 PlaybackState（线程安全 IPC），不重建通知。
        if (_session is null || _player is null) return;
        var player = _player;
        var session = _session;
        var now = DateTime.UtcNow;
        if (now - _lastPositionAt < PositionThrottle) return;
        var pos = (long)player.Position.TotalMilliseconds;
        if (pos == _lastPositionMs) return; // 暂停/未播放：位置未变，跳过
        _lastPositionAt = now;
        _lastPositionMs = pos;
        session.SetPlaybackState(BuildPlaybackState(player, pos));
    }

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

        var player = _player;
        var session = _session;
        var song = player.CurrentSong;
        var state = player.State;

        // 同步会话元数据（标题/歌手/专辑/时长/封面）——通知栏时间轨道的总时长取自 metadata
        SetSessionMetadata(session, player, song);

        // 同步会话播放状态（锁屏/通知栏据此渲染）
        _lastPositionMs = (long)player.Position.TotalMilliseconds;
        _lastPositionAt = DateTime.UtcNow;
        session.SetPlaybackState(BuildPlaybackState(player, _lastPositionMs));

        var builder = new Notification.Builder(this, ChannelId)
            .SetSmallIcon(Resource.Drawable.icon)
            .SetContentTitle(song?.DisplayTitle ?? "MusicPlayer")
            .SetContentText(song?.DisplayArtist ?? (state == PlayerState.Playing ? "正在播放" : "未在播放"))
            .SetVisibility(NotificationVisibility.Public)
            .SetContentIntent(OpenAppPendingIntent())
            .SetStyle(new Notification.MediaStyle()
                .SetMediaSession(session.SessionToken)
                .SetShowActionsInCompactView(0, 1, 2));

        StartForeground(NotificationId, builder.Build()); // 常驻：无论是否播放都在通知栏
    }

    private void SetSessionMetadata(MediaSession session, PlayerController player, Song? song)
    {
        if (song is null)
        {
            session.SetMetadata(new MediaMetadata.Builder().Build());
            return;
        }

        var builder = new MediaMetadata.Builder()
            .PutString(MediaMetadata.MetadataKeyTitle, song.DisplayTitle)
            .PutString(MediaMetadata.MetadataKeyArtist, song.DisplayArtist)
            .PutString(MediaMetadata.MetadataKeyAlbum, song.DisplayAlbum)
            .PutLong(MediaMetadata.MetadataKeyDuration, (long)player.Duration.TotalMilliseconds);

        // 封面文件随歌曲 id 缓存解码；换歌才重新解码并回收旧位图
        if (song.Id != _artworkSongId)
        {
            _artworkSongId = song.Id;
            var coverPath = AppType.Services?.Covers.Get(song.Id);
            var decoded = coverPath is null ? null : DecodeScaled(coverPath, 512);
            _artwork?.Recycle();
            _artwork = decoded;
        }
        if (_artwork is not null)
        {
            builder.PutBitmap(MediaMetadata.MetadataKeyAlbumArt, _artwork);
        }

        session.SetMetadata(builder.Build());
    }

    /// <summary>按最长边缩放解码封面，避免整图解码占用过多内存。</summary>
    private static Bitmap? DecodeScaled(string path, int maxDim)
    {
        var bounds = new BitmapFactory.Options { InJustDecodeBounds = true };
        BitmapFactory.DecodeFile(path, bounds);
        if (bounds.OutWidth <= 0 || bounds.OutHeight <= 0)
        {
            return null;
        }
        var sample = 1;
        while (Math.Max(bounds.OutWidth / sample, bounds.OutHeight / sample) > maxDim)
        {
            sample *= 2;
        }
        return BitmapFactory.DecodeFile(path, new BitmapFactory.Options { InSampleSize = sample });
    }

    private PlaybackState BuildPlaybackState(PlayerController player, long positionMs)
    {
        // 播放中 speed=1 供 SystemUI 在两次上报之间外推；暂停/停止 speed=0 防止位置漂移
        var speed = player.State == PlayerState.Playing ? 1f : 0f;
        return new PlaybackState.Builder()
            .SetActions(PlaybackState.ActionPlayPause | PlaybackState.ActionSkipToNext
                        | PlaybackState.ActionSkipToPrevious | PlaybackState.ActionSeekTo)
            .SetState(ToCompatState(player.State), positionMs, speed)
            .Build();
    }

    private PendingIntent OpenAppPendingIntent()
        => PendingIntent.GetActivity(this, 0, new Intent(this, typeof(MainActivity)),
            PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable)!;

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
