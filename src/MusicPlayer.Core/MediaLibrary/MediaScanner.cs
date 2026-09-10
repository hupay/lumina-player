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
/// 入库时把标签里的内嵌封面落盘 <see cref="CoverRepo"/>、内嵌歌词写入 <see cref="LyricsRepo"/>（source="embedded"），
/// 并对“封面有标记但文件缺失/无歌词”的存量歌曲做一次补齐（heal）。
/// </summary>
public sealed class MediaScanner(
    SongRepo songs,
    DirectoryRepo directories,
    ITagReader tagReader,
    IFileSystem fs,
    CoverRepo? covers = null,
    LyricsRepo? lyrics = null,
    StatsCarryoverRepo? carryover = null)
{
    private static readonly string[] SupportedExtensions = [".mp3", ".wav", ".flac", ".m4a", ".aac"];

    /// <summary>本进程内已确认“无内嵌歌词”的歌曲 id：heal 时避免每轮周期扫描都重读其标签（有歌词或文件变更后会被清出该状态）。</summary>
    private readonly HashSet<long> _lyricMissed = [];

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
                // 存量补齐（两个方向）：
                // ① 封面文件在、库里却没标记（历史遗留）→ 只补标记，不必重读标签
                // ② 有封面标记但文件缺失 / 尚无歌词 → 重读一次标签把内嵌封面、歌词补落盘
                //    （歌词补齐对确实无内嵌歌词的歌记入 _lyricMissed，避免后续周期扫描反复重读）
                if (covers is not null && !prev.HasCover && covers.Get(prev.Id) is not null)
                {
                    prev.HasCover = true;
                    songs.Upsert(prev);
                }
                else if (NeedsHeal(prev) && tagReader.Read(file.Path) is { } healedTag)
                {
                    PersistExtras(prev.Id, healedTag);
                }
                skipped++;
                continue;
            }

            var tag = tagReader.Read(file.Path);
            if (tag is null)
            {
                failed++;
                continue;
            }

            var id = songs.Upsert(BuildSong(file, tag));
            PersistExtras(id, tag);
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

        // 「完全清空媒体库」曾按内容 hash 转存过逐歌统计/听歌历史：在扫描末尾集合式回填。
        // 必须放在扫描末尾（而非 Upsert 钩子）：未变化而被跳过的歌不会走 Upsert，挂到那里就永远补不回来。
        carryover?.ReattachAll();
        // 扫描只做增量入库，**不在此自动去重**（后台扫描/清理并发写库易锁冲突、拖慢扫描）。
        // 去重改由设置页"清理重复"手动触发（DedupeByContentKey，含歌单优先保留规则）。
        return new ScanResult(added, updated, skipped, failed);
    }

    /// <summary>跳过分支中需要「重读标签」的那类补齐（有封面标记但文件缺失 / 尚无歌词）。
    /// 反向的「文件在但没标记」不需要读标签，在 ScanFolder 里直接处理。</summary>
    private bool NeedsHeal(Song s)
        => (s.HasCover && covers is not null && covers.Get(s.Id) is null)
           || (lyrics is not null && !lyrics.Has(s.Id) && !_lyricMissed.Contains(s.Id));

    /// <summary>清空进程内记忆（如「完全清空媒体库」之后调用），避免旧 song id 残留状态。</summary>
    public void ResetState() => _lyricMissed.Clear();

    /// <summary>把标签里的内嵌封面落盘、内嵌歌词入库（source="embedded"；已有歌词不覆盖）。</summary>
    private void PersistExtras(long id, ReadTagResult tag)
    {
        if (covers is not null && tag.Cover is { Length: > 0 })
        {
            covers.Save(id, tag.Cover, notify: false);
        }

        if (lyrics is not null)
        {
            var text = tag.Lyrics?.Trim();
            if (!string.IsNullOrEmpty(text))
            {
                if (!lyrics.Has(id))
                {
                    lyrics.Upsert(id, text, "embedded");
                }
                _lyricMissed.Remove(id);
            }
            else if (!lyrics.Has(id))
            {
                _lyricMissed.Add(id); // 确实无内嵌歌词：记一次，避免每轮扫描重读
            }
        }
    }

    private Song BuildSong(IFileEntry file, ReadTagResult tag)
    {
        // 内容 hash 作为跨端统一 audioKey（流式读文件字节算 SHA-256，大文件不全量载入内存）。
        // 与 AudioKeyGen.FromContent 结果逐字节一致，只是避免整读造成内存/GC 峰值。
        var key = "";
        try
        {
            using var s = fs.OpenRead(file.Path);
            key = AudioKeyGen.FromStream(s);
        }
        catch { key = ""; }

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
            AudioKey = key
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
