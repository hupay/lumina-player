using MusicPlayer.Core.Data;
using MusicPlayer.Core.Models;

namespace MusicPlayer.Core.Online;

/// <summary>
/// 歌单双向同步：按名称合并对端歌单到本地（同名复用、缺名创建、整体替换曲目）。
/// 供 PC 服务端 Merge 与 Android 客户端 SyncOnce 复用，纯逻辑可单测。
/// </summary>
public static class PlaylistSync
{
    /// <summary>
    /// 按名称合并对端歌单：同名复用、缺名创建，曲目用 audioKey→本地 songId 映射后整体替换。
    /// 对端歌单引用的 audioKey 本地没有则跳该曲；引用的歌本地全无则整个歌单跳过（不建空歌单、不改本地同名）。
    /// 返回实际创建/更新的歌单数。
    /// </summary>
    public static int Apply(LanManifestDto remote, PlaylistRepo playlists, SongRepo songs)
    {
        var keyToId = new Dictionary<string, long>();
        foreach (var s in songs.All())
        {
            if (s.AudioKey.Length > 0) keyToId.TryAdd(s.AudioKey, s.Id);
        }

        var existing = playlists.All().ToDictionary(p => p.Name, p => p, StringComparer.Ordinal);

        var applied = 0;
        foreach (var dto in remote.Playlists)
        {
            if (string.IsNullOrWhiteSpace(dto.Name)) continue;

            var ids = dto.AudioKeys
                .Where(k => keyToId.ContainsKey(k))
                .Select(k => keyToId[k])
                .Distinct()
                .ToList();
            if (ids.Count == 0) continue; // 引用的歌本地还没有 → 跳过（不建空歌单）

            if (!existing.TryGetValue(dto.Name, out var local))
            {
                local = new Playlist { Id = playlists.Create(dto.Name), Name = dto.Name };
                existing[dto.Name] = local;
            }
            playlists.ReplaceSongs(local.Id, ids); // 先清空再按序插入（幂等，重复同步收敛）
            applied++;
        }
        return applied;
    }
}
