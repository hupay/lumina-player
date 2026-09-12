using MusicPlayer.Core.Data;

namespace MusicPlayer.Core.Online;

/// <summary>
/// 歌曲元数据双向同步：对同 audioKey 的本地歌，用对端 manifest 的 Title/Artist/Album 覆盖（编辑后同步覆盖，后改者赢）。
/// 仅覆盖非空字段；重扫会用文件标签覆盖编辑（已知限制，另行标记）。
/// </summary>
public static class MetadataSync
{
    /// <summary>应用对端歌曲元数据到本地库；返回被覆盖的歌曲数。</summary>
    public static int Apply(LanManifestDto remote, SongRepo songs)
    {
        var updated = 0;
        foreach (var dto in remote.Songs)
        {
            if (string.IsNullOrEmpty(dto.AudioKey)) continue;
            var local = songs.GetByAudioKey(dto.AudioKey);
            if (local is null) continue;
            var changed = false;
            if (!string.IsNullOrWhiteSpace(dto.Title) && local.Title != dto.Title) { local.Title = dto.Title; changed = true; }
            if (!string.IsNullOrWhiteSpace(dto.Artist) && local.Artist != dto.Artist) { local.Artist = dto.Artist; changed = true; }
            if (!string.IsNullOrWhiteSpace(dto.Album) && local.Album != dto.Album) { local.Album = dto.Album; changed = true; }
            // 时长：**仅在本地为空时补**（绝不覆盖）。让"已同步、还没等到扫描"的行下次同步就能去掉列表里的 "-:--"。
            if (local.DurationMs is null && dto.DurationMs is > 0) { local.DurationMs = dto.DurationMs; changed = true; }
            if (changed)
            {
                songs.Upsert(local);
                updated++;
            }
        }
        return updated;
    }
}
