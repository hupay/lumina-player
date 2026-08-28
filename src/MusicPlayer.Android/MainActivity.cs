using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Avalonia.Android;
using AppType = MusicPlayer.App.App;

namespace MusicPlayer.Android;

[Activity(
    Label = "MusicPlayer",
    Theme = "@style/MyTheme.NoActionBar",
    Icon = "@drawable/icon",
    MainLauncher = true,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.UiMode)]
public class MainActivity : AvaloniaMainActivity
{
    private static TaskCompletionSource<Intent?>? _pendingPicker;

    /// <summary>当前前台 Activity（供 SAF 选择器等启动 ActivityForResult）。</summary>
    internal static MainActivity? Current { get; private set; }

    public MainActivity() { }

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        Current = this;
        // 前台 Activity 创建时启动常驻媒体服务：此时应用已在前台，Android 12+ 允许启动前台服务（见 Composition.cs）。
        MediaSessionBridge.Attach(this);
        RequestNotificationPermission();
    }

    private void RequestNotificationPermission()
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(33))
        {
            RequestPermissions([global::Android.Manifest.Permission.PostNotifications], 2000);
        }
    }

    protected override void OnDestroy()
    {
        if (Current == this)
        {
            Current = null;
        }
        base.OnDestroy();
    }

    public override void OnBackPressed()
    {
        // 返回键：关遮罩 → 回退页面 → 退出 Activity（后台播放由服务保活）
        if (AppType.BackRequested is not null)
        {
            AppType.BackRequested();
            return;
        }
        base.OnBackPressed();
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
        _pendingPicker?.TrySetResult(resultCode == Result.Ok ? data : null);
        _pendingPicker = null;
    }

    /// <summary>启动一个需要结果的 Intent（如 SAF 选择器）并等待结果。</summary>
    internal static Task<Intent?> LaunchForResult(Intent intent, int requestCode)
    {
        var activity = Current ?? throw new InvalidOperationException("无前台 Activity，无法启动选择器");
        _pendingPicker = new TaskCompletionSource<Intent?>();
        activity.StartActivityForResult(intent, requestCode);
        return _pendingPicker.Task;
    }
}
