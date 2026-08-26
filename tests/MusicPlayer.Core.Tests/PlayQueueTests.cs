using MusicPlayer.Core.Models;
using MusicPlayer.Core.Playback;

namespace MusicPlayer.Core.Tests;

public class PlayQueueTests
{
    private static Song S(long id) => new() { Id = id, FilePath = $@"C:\music\{id}.mp3" };
    private static List<Song> Songs(params long[] ids) => ids.Select(S).ToList();

    [Fact]
    public void Sequential_next_and_list_loop_wrap()
    {
        var q = new PlayQueue();
        q.SetSongs(Songs(1, 2, 3), 0);

        Assert.Equal(1L, q.Current!.Id);
        Assert.Equal(2L, q.MoveNext()!.Id);
        Assert.Equal(3L, q.MoveNext()!.Id);
        Assert.Equal(1L, q.MoveNext()!.Id); // 列表循环回绕
    }

    [Fact]
    public void Off_mode_stops_at_end()
    {
        var q = new PlayQueue { RepeatMode = RepeatMode.Off };
        q.SetSongs(Songs(1, 2), 0);

        q.MoveNext();
        Assert.Null(q.MoveNext());
    }

    [Fact]
    public void Single_loop_replays_current()
    {
        var q = new PlayQueue { RepeatMode = RepeatMode.One };
        q.SetSongs(Songs(1, 2), 0);

        Assert.Equal(1L, q.MoveNext()!.Id);
    }

    [Fact]
    public void Force_next_advances_despite_single_loop()
    {
        var q = new PlayQueue { RepeatMode = RepeatMode.One };
        q.SetSongs(Songs(1, 2), 0);

        Assert.Equal(2L, q.MoveNextForce()!.Id);
    }

    [Fact]
    public void Previous_goes_back_and_wraps_to_end_on_all()
    {
        var q = new PlayQueue();
        q.SetSongs(Songs(1, 2, 3), 2);
        Assert.Equal(2L, q.MovePrevious()!.Id);

        q.SetSongs(Songs(1, 2, 3), 0);
        Assert.Equal(3L, q.MovePrevious()!.Id); // All 环绕到末尾
    }

    [Fact]
    public void Shuffle_covers_all_songs_exactly_once()
    {
        var q = new PlayQueue(new Random(42));
        q.SetShuffle(true);
        q.SetSongs(Songs(1, 2, 3, 4, 5, 6, 7, 8));

        var first = q.Current!.Id;
        var seen = new List<long> { first };
        for (var i = 0; i < 7; i++)
        {
            seen.Add(q.MoveNext()!.Id);
        }

        Assert.Equal(8, seen.Distinct().Count());       // 遍历完整一次，不重复
        Assert.Equal(first, q.MoveNext()!.Id);           // 列表循环+随机：回绕回到首位
    }

    [Fact]
    public void SetSongs_respects_start_index()
    {
        var q = new PlayQueue();
        q.SetSongs(Songs(1, 2, 3), 1);

        Assert.Equal(2L, q.Current!.Id);
    }

    [Fact]
    public void MoveToSong_jumps_to_target()
    {
        var q = new PlayQueue();
        q.SetSongs(Songs(1, 2, 3), 0);

        Assert.True(q.MoveToSong(3));
        Assert.Equal(3L, q.Current!.Id);
    }

    [Fact]
    public void RemoveSong_removes_from_queue()
    {
        var q = new PlayQueue();
        q.SetSongs(Songs(1, 2, 3), 0);

        q.RemoveSong(2);

        Assert.Equal(2, q.Count);
        Assert.DoesNotContain(q.Songs, s => s.Id == 2);
    }

    [Fact]
    public void CycleRepeat_cycles_modes()
    {
        var q = new PlayQueue { RepeatMode = RepeatMode.Off };
        q.CycleRepeat();
        Assert.Equal(RepeatMode.One, q.RepeatMode);
        q.CycleRepeat();
        Assert.Equal(RepeatMode.All, q.RepeatMode);
        q.CycleRepeat();
        Assert.Equal(RepeatMode.Off, q.RepeatMode);
    }
}
