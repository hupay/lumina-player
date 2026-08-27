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
            if (existing.TryGetValue(file.Path, out var prev)
                && prev.SizeBytes == file.Length
                && prev.FileModifiedAt == file.ModifiedUtc)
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
                if (!seen.Contains(pair.Key))
                {
                    songs.Delete(pair.Value.Id);
                }
            }
        }

        directories.Upsert(folderPath, DateTime.UtcNow);
        return new ScanResult(added, updated, skipped, failed);
    }

    private static Song BuildSong(IFileEntry file, ReadTagResult tag)
        => new()
        {
            FilePath = file.Path,
            Title = tag.Title,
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
            AudioKey = AudioKeyGen.Compute(file.Path, file.Length, file.ModifiedUtc)
        };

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
}
