using MusicPlayer.Core.Models;
using MusicPlayer.Core.Playback;

namespace MusicPlayer.Core.Tests;

public class PlayerControllerTests
{
    private static List<Song> Songs(params long[] ids)
        => ids.Select(id => new Song { Id = id, FilePath = $@"C:\music\{id}.mp3" }).ToList();

    [Fact]
    public async Task PlaySongsAsync_loads_and_plays_start_song()
    {
        var fake = new FakeAudioPlayer();
        await using var c = new PlayerController(fake);

        await c.PlaySongsAsync(Songs(1, 2, 3), 0);

        Assert.Equal(1L, c.CurrentSong!.Id);
        Assert.Equal(PlayerState.Playing, c.State);
    }

    [Fact]
    public async Task NextAsync_advances_to_next()
    {
        var fake = new FakeAudioPlayer();
        await using var c = new PlayerController(fake);

        await c.PlaySongsAsync(Songs(1, 2, 3), 0);
        await c.NextAsync();

        Assert.Equal(2L, c.CurrentSong!.Id);
    }

    [Fact]
    public async Task PreviousAsync_goes_back()
    {
        var fake = new FakeAudioPlayer();
        await using var c = new PlayerController(fake);

        await c.PlaySongsAsync(Songs(1, 2, 3), 2);
        await c.PreviousAsync();

        Assert.Equal(2L, c.CurrentSong!.Id);
    }

    [Fact]
    public async Task NaturalEnded_advances_to_next_in_list_loop()
    {
        var fake = new FakeAudioPlayer();
        await using var c = new PlayerController(fake);

        await c.PlaySongsAsync(Songs(1, 2), 0);
        fake.RaiseNaturalEnded();

        Assert.Equal(2L, c.CurrentSong!.Id);
    }

    [Fact]
    public async Task NaturalEnded_replays_current_on_single_loop()
    {
        var fake = new FakeAudioPlayer();
        await using var c = new PlayerController(fake);

        await c.PlaySongsAsync(Songs(1, 2), 0);
        c.Queue.RepeatMode = RepeatMode.One;
        fake.RaiseNaturalEnded();

        Assert.Equal(1L, c.CurrentSong!.Id);
    }

    [Fact]
    public async Task NaturalEnded_stops_at_queue_end_when_off()
    {
        var fake = new FakeAudioPlayer();
        await using var c = new PlayerController(fake);

        await c.PlaySongsAsync(Songs(1, 2), 0);
        c.Queue.RepeatMode = RepeatMode.Off;
        fake.RaiseNaturalEnded();
        fake.RaiseNaturalEnded();

        Assert.Equal(PlayerState.Stopped, c.State);
    }

    [Fact]
    public async Task TogglePlayPause_cycles_playing_paused()
    {
        var fake = new FakeAudioPlayer();
        await using var c = new PlayerController(fake);

        await c.PlaySongsAsync(Songs(1), 0);
        Assert.Equal(PlayerState.Playing, c.State);

        await c.TogglePlayPauseAsync();
        Assert.Equal(PlayerState.Paused, c.State);

        await c.TogglePlayPauseAsync();
        Assert.Equal(PlayerState.Playing, c.State);
    }

    [Fact]
    public async Task Seek_and_volume_delegate_to_player()
    {
        var fake = new FakeAudioPlayer();
        await using var c = new PlayerController(fake);

        await c.PlaySongsAsync(Songs(1), 0);
        c.Seek(TimeSpan.FromSeconds(30));
        c.SetVolume(0.3f);

        Assert.Equal(TimeSpan.FromSeconds(30), fake.Position);
        Assert.Equal(0.3f, fake.Volume);
    }

    [Fact]
    public async Task Equalizer_gains_reapplied_after_song_load()
    {
        var fake = new FakeAudioPlayer();
        await using var c = new PlayerController(fake);
        var gains = new[] { 1f, 2f, 3f, 4f, 5f };

        c.SetEqualizerGains(gains);
        Assert.Equal(gains, fake.LastEqGains);

        // 加载新歌会重建音频链（增益归零），控制器需重新套用记忆的增益
        await c.PlaySongsAsync(Songs(1), 0);

        Assert.Equal(gains, fake.LastEqGains);
    }

    [Fact]
    public async Task PlayAsync_resumes_when_paused()
    {
        var fake = new FakeAudioPlayer();
        await using var c = new PlayerController(fake);

        await c.PlaySongsAsync(Songs(1), 0);
        await c.PauseAsync();
        Assert.Equal(PlayerState.Paused, c.State);

        await c.PlayAsync();
        Assert.Equal(PlayerState.Playing, c.State);
    }

    [Fact]
    public async Task PlayAsync_noop_when_playing()
    {
        var fake = new FakeAudioPlayer();
        await using var c = new PlayerController(fake);

        await c.PlaySongsAsync(Songs(1), 0);
        Assert.Equal(PlayerState.Playing, c.State);

        await c.PlayAsync(); // 已是播放态，不应切到暂停
        Assert.Equal(PlayerState.Playing, c.State);
    }

    [Fact]
    public async Task PauseAsync_pauses_when_playing()
    {
        var fake = new FakeAudioPlayer();
        await using var c = new PlayerController(fake);

        await c.PlaySongsAsync(Songs(1), 0);
        await c.PauseAsync();

        Assert.Equal(PlayerState.Paused, c.State);
    }

    [Fact]
    public async Task PauseAsync_noop_when_paused()
    {
        var fake = new FakeAudioPlayer();
        await using var c = new PlayerController(fake);

        await c.PlaySongsAsync(Songs(1), 0);
        await c.PauseAsync();
        await c.PauseAsync(); // 已是暂停态，不应恢复播放

        Assert.Equal(PlayerState.Paused, c.State);
    }

    // ============ 播放队列面板操作 ============

    [Fact]
    public async Task PlayAtOrderAsync_jumps_to_order_index()
    {
        var fake = new FakeAudioPlayer();
        await using var c = new PlayerController(fake);
        await c.PlaySongsAsync(Songs(1, 2, 3), 0); // order [1,2,3]

        await c.PlayAtOrderAsync(2);

        Assert.Equal(3L, c.CurrentSong!.Id);
        Assert.Equal(PlayerState.Playing, c.State);
    }

    [Fact]
    public async Task MoveQueueItem_changes_order_and_raises_QueueChanged()
    {
        var fake = new FakeAudioPlayer();
        await using var c = new PlayerController(fake);
        await c.PlaySongsAsync(Songs(1, 2, 3), 0);

        var changed = 0;
        c.QueueChanged += (_, _) => changed++;

        c.MoveQueueItem(2, -1); // 3 上移

        Assert.Equal(1, changed);
        Assert.Equal(new[] { 1L, 3L, 2L }, c.Queue.OrderedSongs.Select(s => s.Id));
        Assert.Equal(1L, c.CurrentSong!.Id); // 未移除当前，继续播放当前
    }

    [Fact]
    public async Task RemoveQueueItem_non_current_keeps_playing()
    {
        var fake = new FakeAudioPlayer();
        await using var c = new PlayerController(fake);
        await c.PlaySongsAsync(Songs(1, 2, 3), 0);

        var changed = 0;
        c.QueueChanged += (_, _) => changed++;

        c.RemoveQueueItem(2); // 移除 3

        Assert.Equal(1, changed);
        Assert.Equal(1L, c.CurrentSong!.Id);
        Assert.Equal(PlayerState.Playing, c.State);
        Assert.Equal(2, c.Queue.Count);
    }

    [Fact]
    public async Task RemoveQueueItem_current_reloads_next()
    {
        var fake = new FakeAudioPlayer();
        await using var c = new PlayerController(fake);
        await c.PlaySongsAsync(Songs(1, 2, 3), 0); // 当前 1

        c.RemoveQueueItem(0); // 移除当前 1

        Assert.Equal(2L, c.CurrentSong!.Id);     // 重载到队列首项 2
        Assert.Equal(PlayerState.Playing, c.State);
        Assert.Equal(2, c.Queue.Count);
    }
}
