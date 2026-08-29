using Android.Content;
using Android.Provider;
using MusicPlayer.Core.IO;

namespace MusicPlayer.Android.Media;

/// <summary>
/// SAF 文件系统：以 content:// 树 URI 递归枚举文档。
/// <see cref="IFileEntry.Path"/> 是文档的 content:// URI；元数据来自 DocumentsContract 查询。
/// </summary>
public sealed class SafFileSystem : IFileSystem
{
    private readonly Context _context;

    public SafFileSystem(Context context) => _context = context;

    public bool DirectoryExists(string folder)
    {
        var uri = global::Android.Net.Uri.Parse(folder);
        return uri is not null && uri.Scheme == "content";
    }

    public IEnumerable<IFileEntry> EnumerateFiles(string folder, bool recursive)
    {
        var treeUri = global::Android.Net.Uri.Parse(folder);
        if (treeUri is null || treeUri.Scheme != "content")
        {
            yield break;
        }
        foreach (var entry in EnumerateChildren(treeUri, DocumentsContract.GetTreeDocumentId(treeUri), recursive))
        {
            yield return entry;
        }
    }

    /// <summary>按 content:// URI 读全部字节（通过 ContentResolver），供内容 hash 计算。</summary>
    public byte[] ReadAllBytes(string path)
    {
        try
        {
            using var input = _context.ContentResolver!.OpenInputStream(global::Android.Net.Uri.Parse(path))!;
            using var ms = new MemoryStream();
            input.CopyTo(ms);
            return ms.ToArray();
        }
        catch { return []; }
    }

    private IEnumerable<IFileEntry> EnumerateChildren(global::Android.Net.Uri treeUri, string parentDocId, bool recursive)
    {
        var childrenUri = DocumentsContract.BuildChildDocumentsUriUsingTree(treeUri, parentDocId);
        using var cursor = _context.ContentResolver!.Query(childrenUri, null, null, null, null);
        if (cursor is null)
        {
            yield break;
        }

        var colId = cursor.GetColumnIndex(DocumentsContract.Document.ColumnDocumentId);
        var colMime = cursor.GetColumnIndex(DocumentsContract.Document.ColumnMimeType);
        var colName = cursor.GetColumnIndex(DocumentsContract.Document.ColumnDisplayName);
        var colSize = cursor.GetColumnIndex(DocumentsContract.Document.ColumnSize);
        var colModified = cursor.GetColumnIndex(DocumentsContract.Document.ColumnLastModified);

        while (cursor.MoveToNext())
        {
            var docId = cursor.GetString(colId);
            var mime = cursor.GetString(colMime);
            var docUri = DocumentsContract.BuildDocumentUriUsingTree(treeUri, docId);

            if (mime == DocumentsContract.Document.MimeTypeDir)
            {
                if (recursive)
                {
                    foreach (var sub in EnumerateChildren(treeUri, docId, recursive))
                    {
                        yield return sub;
                    }
                }
                continue;
            }

            var name = colName >= 0 ? cursor.GetString(colName) : docId;
            var size = colSize >= 0 && !cursor.IsNull(colSize) ? cursor.GetLong(colSize) : 0L;
            var modifiedMs = colModified >= 0 && !cursor.IsNull(colModified) ? cursor.GetLong(colModified) : 0L;
            yield return new SafEntry(docUri.ToString()!, name, size, FromEpochMs(modifiedMs));
        }
    }

    private static DateTime FromEpochMs(long ms)
        => DateTimeOffset.FromUnixTimeMilliseconds(ms).UtcDateTime;

    private sealed record SafEntry(string Path, string Name, long Length, DateTime ModifiedUtc) : IFileEntry;
}
