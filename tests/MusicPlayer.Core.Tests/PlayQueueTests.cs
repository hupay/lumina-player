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

    // ============ 队列面板 API（OrderedSongs / CurrentOrderIndex / MoveInOrder） ============

    [Fact]
    public void OrderedSongs_returns_songs_in_play_order()
    {
        var q = new PlayQueue();
        q.SetSongs(Songs(1, 2, 3), 1);

        Assert.Equal(new[] { 2L, 1L, 3L }, q.OrderedSongs.Select(s => s.Id));
    }

    [Fact]
    public void OrderedSongs_reflects_shuffle_order_without_duplicates()
    {
        var q = new PlayQueue(new Random(7));
        q.SetShuffle(true);
        q.SetSongs(Songs(1, 2, 3, 4, 5));

        var ordered = q.OrderedSongs.Select(s => s.Id).ToList();
        Assert.Equal(5, ordered.Count);
        Assert.Equal(5, ordered.Distinct().Count());   // 随机顺序不重复
        Assert.Equal(q.Current!.Id, ordered[0]);       // 当前歌始终在播放顺序首位
        Assert.Equal(0, q.CurrentOrderIndex);
    }

    [Fact]
    public void CurrentOrderIndex_tracks_current_position()
    {
        var q = new PlayQueue();
        q.SetSongs(Songs(1, 2, 3), 0);

        Assert.Equal(0, q.CurrentOrderIndex);
        q.MoveNext();
        Assert.Equal(1, q.CurrentOrderIndex);
        q.MoveNext();
        Assert.Equal(2, q.CurrentOrderIndex);
    }

    [Fact]
    public void MoveInOrder_swaps_adjacent_items()
    {
        var q = new PlayQueue();
        q.SetSongs(Songs(1, 2, 3, 4), 0); // order [1,2,3,4]

        q.MoveInOrder(0, 1); // 1 下移 → [2,1,3,4]
        Assert.Equal(new[] { 2L, 1L, 3L, 4L }, q.OrderedSongs.Select(s => s.Id));

        q.MoveInOrder(2, -1); // 位置 2 的 3 上移 → [2,3,1,4]
        Assert.Equal(new[] { 2L, 3L, 1L, 4L }, q.OrderedSongs.Select(s => s.Id));
    }

    [Fact]
    public void MoveInOrder_boundaries_are_noops()
    {
        var q = new PlayQueue();
        q.SetSongs(Songs(1, 2, 3), 0);

        q.MoveInOrder(0, -1); // 首位不能上移
        q.MoveInOrder(2, 1);  // 末位不能下移
        q.MoveInOrder(-1, 0);
        q.MoveInOrder(99, 0);

        Assert.Equal(new[] { 1L, 2L, 3L }, q.OrderedSongs.Select(s => s.Id));
    }

    [Fact]
    public void MoveInOrder_moving_current_updates_position()
    {
        var q = new PlayQueue();
        q.SetSongs(Songs(1, 2, 3), 0); // 当前 1，order [1,2,3]，pos 0

        q.MoveInOrder(0, 1); // 当前项下移 → [2,1,3]，pos 1

        Assert.Equal(1L, q.Current!.Id);         // 仍是同一首歌
        Assert.Equal(1, q.CurrentOrderIndex);    // 但位置已移动
        Assert.Equal(new[] { 2L, 1L, 3L }, q.OrderedSongs.Select(s => s.Id));
    }
}
