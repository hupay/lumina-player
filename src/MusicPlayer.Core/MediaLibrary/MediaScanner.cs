using MusicPlayer.Core.Data;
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
/// </summary>
public sealed class MediaScanner(SongRepo songs, DirectoryRepo directories, ITagReader tagReader)
{
    private static readonly string[] SupportedExtensions = [".mp3", ".wav", ".flac", ".m4a", ".aac"];

    public ScanResult ScanFolder(string folderPath, bool removeMissing = false)
    {
        if (!Directory.Exists(folderPath))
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
            seen.Add(file);
            var info = new FileInfo(file);
            if (existing.TryGetValue(file, out var prev)
                && prev.SizeBytes == info.Length
                && prev.FileModifiedAt == info.LastWriteTimeUtc)
            {
                skipped++;
                continue;
            }

            var tag = tagReader.Read(file);
            if (tag is null)
            {
                failed++;
                continue;
            }

            songs.Upsert(BuildSong(file, info, tag));
            if (existing.ContainsKey(file)) updated++; else added++;
        }

        if (removeMissing)
        {
            foreach (var pair in existing)
            {
                if (!seen.Contains(pair.Key))
                {
                    songs.Delete(pair.Value.Id);
                }
            }
        }

        directories.Upsert(folderPath, DateTime.UtcNow);
        return new ScanResult(added, updated, skipped, failed);
    }

    private static Song BuildSong(string filePath, FileInfo info, ReadTagResult tag)
        => new()
        {
            FilePath = filePath,
            Title = tag.Title,
            Artist = tag.Artist,
            Album = tag.Album,
            AlbumArtist = tag.AlbumArtist,
            Genre = tag.Genre,
            Year = tag.Year,
            Track = tag.Track,
            Disc = tag.Disc,
            DurationMs = tag.DurationMs,
            Format = info.Extension.TrimStart('.').ToLowerInvariant(),
            SizeBytes = info.Length,
            FileModifiedAt = info.LastWriteTimeUtc,
            AddedAt = DateTime.UtcNow,
            HasCover = tag.Cover is not null,
            CoverSource = tag.Cover is not null ? SongCoverSource.Embedded : SongCoverSource.None
        };

    private static IEnumerable<string> EnumerateAudioFiles(string folder)
    {
        foreach (var file in Directory.EnumerateFiles(folder, "*.*", SearchOption.AllDirectories))
        {
            if (SupportedExtensions.Contains(System.IO.Path.GetExtension(file).ToLowerInvariant()))
            {
                yield return file;
            }
        }
    }
}
