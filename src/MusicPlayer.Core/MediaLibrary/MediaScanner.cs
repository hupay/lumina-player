using MusicPlayer.Core.Data;
using MusicPlayer.Core.IO;
using MusicPlayer.Core.Metadata;
using MusicPlayer.Core.Models;

namespace MusicPlayer.Core.MediaLibrary;

public sealed record ScanResult(int Added, int Updated, int Skipped, int Failed)
{
    public int TotalChanged => Added + Updated;
    public override string ToString() => $"新增 {Added}，更新 {Updated}，跳过 {Skipped}，失败 {Failed}";
}

/// <summary>
/// 文件夹递归扫描 + 增量导入：文件 mtime/大小未变则跳过；缺失文件可选移除。
/// 文件访问经 <see cref="IFileSystem"/>（Windows=System.IO；Android=SAF content:// URI）。
/// </summary>
public sealed class MediaScanner(SongRepo songs, DirectoryRepo directories, ITagReader tagReader, IFileSystem fs)
{
    private static readonly string[] SupportedExtensions = [".mp3", ".wav", ".flac", ".m4a", ".aac"];

    public ScanResult ScanFolder(string folderPath, bool removeMissing = false)
    {
        if (!fs.DirectoryExists(folderPath))
        {
            return new ScanResult(0, 0, 0, 0);
        }

        var existing = songs.All().ToDictionary(s => s.FilePath, StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var added = 0;
        var updated = 0;
        var skipped = 0;
        var failed = 0;

        foreach (var file in EnumerateAudioFiles(folderPath))
        {
            seen.Add(file.Path);
            // 文件未变、已有非空标题、且 audioKey 已是内容 hash（c: 前缀）才跳过；
            // 否则重读并迁移为内容 hash（旧 key 是 path+size+mtime 派生，跨端不一致会导致歌曲表重复）。
            if (existing.TryGetValue(file.Path, out var prev)
                && prev.SizeBytes == file.Length
                && prev.FileModifiedAt == file.ModifiedUtc
                && !string.IsNullOrWhiteSpace(prev.Title)
                && prev.AudioKey.StartsWith("c:", StringComparison.Ordinal))
            {
                skipped++;
                continue;
            }

            var tag = tagReader.Read(file.Path);
            if (tag is null)
            {
                failed++;
                continue;
            }

            songs.Upsert(BuildSong(file, tag));
            if (existing.ContainsKey(file.Path)) updated++; else added++;
        }

        if (removeMissing)
        {
            foreach (var pair in existing)
            {
                var path = pair.Key;
                // 只删"本文件夹下"且已不存在的歌；跳过 content://（Android 下载/SAF 歌，路径不在本文件夹，误删会让下载的歌"消失"）
                if (path.StartsWith("content:", StringComparison.OrdinalIgnoreCase)) continue;
                if (!IsUnderFolder(path, folderPath)) continue;
                if (!seen.Contains(path))
                {
                    songs.Delete(pair.Value.Id);
                }
            }
        }

        directories.Upsert(folderPath, DateTime.UtcNow);
        // 扫描只做增量入库，**不在此自动去重**（后台扫描/清理并发写库易锁冲突、拖慢扫描）。
        // 去重改由设置页"清理重复"手动触发（DedupeByContentKey，含歌单优先保留规则）。
        return new ScanResult(added, updated, skipped, failed);
    }

    private Song BuildSong(IFileEntry file, ReadTagResult tag)
    {
        // 内容 hash 作为跨端统一 audioKey（读文件字节算 SHA-256），同一首歌两端 key 一致 → 不再重复同步/入库
        byte[] content;
        try { content = fs.ReadAllBytes(file.Path); } catch { content = []; }
        return new Song
        {
            FilePath = file.Path,
            // 无标题标签时用文件名回退作为标题（Android 的 FilePath 是 content:// URI，
            // Path.GetFileNameWithoutExtension 会把 URI 截成乱码，故不用它）
            Title = string.IsNullOrWhiteSpace(tag.Title) ? Path.GetFileNameWithoutExtension(file.Name) : tag.Title,
            Artist = tag.Artist,
            Album = tag.Album,
            AlbumArtist = tag.AlbumArtist,
            Genre = tag.Genre,
            Year = tag.Year,
            Track = tag.Track,
            Disc = tag.Disc,
            DurationMs = tag.DurationMs,
            Format = Path.GetExtension(file.Name).TrimStart('.').ToLowerInvariant(),
            SizeBytes = file.Length,
            FileModifiedAt = file.ModifiedUtc,
            AddedAt = DateTime.UtcNow,
            HasCover = tag.Cover is not null,
            CoverSource = tag.Cover is not null ? SongCoverSource.Embedded : SongCoverSource.None,
            AudioKey = content.Length > 0 ? AudioKeyGen.FromContent(content) : ""
        };
    }

    private IEnumerable<IFileEntry> EnumerateAudioFiles(string folder)
    {
        foreach (var file in fs.EnumerateFiles(folder, recursive: true))
        {
            if (SupportedExtensions.Contains(Path.GetExtension(file.Name).ToLowerInvariant()))
            {
                yield return file;
            }
        }
    }

    /// <summary>判断文件路径是否位于某文件夹之下（供 removeMissing 限定作用域，Android content:// 另判）。</summary>
    private static bool IsUnderFolder(string path, string folder)
    {
        if (string.IsNullOrEmpty(folder)) return false;
        var basePath = folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var withSep = basePath + Path.DirectorySeparatorChar;
        return path.StartsWith(withSep, StringComparison.OrdinalIgnoreCase)
            || path.Equals(basePath, StringComparison.OrdinalIgnoreCase);
    }
}
