using Android.App;
using Android.Content;
using Android.Provider;

namespace MusicPlayer.Android.Media;

/// <summary>SAF 选择器：选文件夹返回 content:// 树 URI；选图片复制到缓存返回本地路径。</summary>
public static class SafPicker
{
    private const int FolderRequest = 1001;
    private const int ImageRequest = 1002;

    public static async Task<string?> PickFolderAsync()
    {
        var intent = new Intent(Intent.ActionOpenDocumentTree);
        intent.AddFlags(ActivityFlags.GrantReadUriPermission | ActivityFlags.GrantWriteUriPermission | ActivityFlags.GrantPersistableUriPermission);
        var data = await MainActivity.LaunchForResult(intent, FolderRequest);
        var uri = data?.Data;
        if (uri is null)
        {
            return null;
        }

        // 持久化访问权限：重启后仍可读写该目录
        var flags = ActivityFlags.GrantReadUriPermission | ActivityFlags.GrantWriteUriPermission;
        try { Application.Context.ContentResolver!.TakePersistableUriPermission(uri, flags); } catch { }

        return uri.ToString();
    }

    public static async Task<string?> PickImageAsync()
    {
        var intent = new Intent(Intent.ActionOpenDocument);
        intent.AddCategory(Intent.CategoryOpenable);
        intent.SetType("image/*");
        var data = await MainActivity.LaunchForResult(intent, ImageRequest);
        var uri = data?.Data;
        if (uri is null)
        {
            return null;
        }

        // 复制到缓存目录：背景图读取仍走真实文件路径
        var context = Application.Context;
        var name = QueryDisplayName(context, uri) ?? $"img_{Guid.NewGuid():N}.jpg";
        var dest = Path.Combine(context.CacheDir!.AbsolutePath!, name);
        using var input = context.ContentResolver!.OpenInputStream(uri);
        if (input is null)
        {
            return null;
        }
        using var output = File.Create(dest);
        await input.CopyToAsync(output);
        return dest;
    }

    private static string? QueryDisplayName(Context context, global::Android.Net.Uri uri)
    {
        using var cursor = context.ContentResolver!.Query(uri, null, null, null, null);
        if (cursor is null || !cursor.MoveToFirst())
        {
            return null;
        }
        var idx = cursor.GetColumnIndex(OpenableColumns.DisplayName);
        return idx >= 0 ? cursor.GetString(idx) : null;
    }
}
