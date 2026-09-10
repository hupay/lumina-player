using MusicPlayer.Core.Models;

namespace MusicPlayer.Core.MediaLibrary;

/// <summary>歌单播放的纯逻辑：在「按歌单顺序排好的歌曲列表」里定位被点击的歌。</summary>
public static class PlaylistPlayback
{
    /// <summary>返回歌曲在有序歌单中的下标；不在歌单内返回 -1。</summary>
    public static int IndexOf(IReadOnlyList<Song> orderedPlaylist, long songId)
    {
        for (var i = 0; i < orderedPlaylist.Count; i++)
        {
            if (orderedPlaylist[i].Id == songId)
            {
                return i;
            }
        }
        return -1;
    }
}
