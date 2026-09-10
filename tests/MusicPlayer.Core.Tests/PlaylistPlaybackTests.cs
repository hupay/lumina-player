using MusicPlayer.Core.MediaLibrary;
using MusicPlayer.Core.Models;

namespace MusicPlayer.Core.Tests;

public class PlaylistPlaybackTests
{
    private static List<Song> Ordered(params long[] ids)
        => ids.Select(id => new Song { Id = id, FilePath = $@"C:\music\{id}.mp3" }).ToList();

    [Fact]
    public void IndexOf_finds_song_position()
    {
        var ordered = Ordered(7, 3, 9);

        Assert.Equal(1, PlaylistPlayback.IndexOf(ordered, 3));
        Assert.Equal(2, PlaylistPlayback.IndexOf(ordered, 9));
    }

    [Fact]
    public void IndexOf_returns_minus_one_when_not_member()
    {
        Assert.Equal(-1, PlaylistPlayback.IndexOf(Ordered(7, 3), 42));
        Assert.Equal(-1, PlaylistPlayback.IndexOf([], 7));
    }
}
