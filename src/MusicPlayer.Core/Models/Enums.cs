namespace MusicPlayer.Core.Models;

public enum RepeatMode
{
    Off,   // 顺序播放，队列播完即停
    One,   // 单曲循环
    All    // 列表循环
}

public enum ShuffleMode
{
    Off,
    On
}

/// <summary>封面来源，决定是否已具备封面/是否需要在线上补齐。</summary>
public enum SongCoverSource
{
    None,
    Embedded,
    Itunes,
    Musicbrainz,
    Sync
}
