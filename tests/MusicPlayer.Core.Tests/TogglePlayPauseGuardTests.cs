using MusicPlayer.Core.Models;
using MusicPlayer.Core.Playback;

namespace MusicPlayer.Core.Tests;

/// <summary>播放/暂停重入守卫：媒体键与 UI 同击（并发两次）时只应翻转一次。</summary>
public class TogglePlayPauseGuardTests
{
    [Fact]
    public async Task Concurrent_toggles_only_flip_once()
    {
        var player = new SlowAudioPlayer();
        await using var controller = new PlayerController(player);
        await controller.PlaySongsAsync([new Song { Id = 1, FilePath = @"C:\music\1.mp3" }], 0);
        Assert.Equal(PlayerState.Playing, controller.State);

        await Task.WhenAll(controller.TogglePlayPauseAsync(), controller.TogglePlayPauseAsync());

        Assert.Equal(1, player.PauseCalls);              // 无守卫时会是 2（两次都读到 Playing）
        Assert.Equal(PlayerState.Paused, controller.State);
    }

#pragma warning disable CS0067 // 事件仅需存在以满足接口
    private sealed class SlowAudioPlayer : IAudioPlayer
    {
        public int PlayCalls { get; private set; }
        public int PauseCalls { get; private set; }

        public PlayerState State { get; private set; } = PlayerState.Stopped;
        public TimeSpan Position { get; set; }
        public TimeSpan Duration { get; private set; } = TimeSpan.FromSeconds(100);
        public float Volume { get; set; } = 0.8f;

        public event EventHandler<PlaybackStateChangedEventArgs>? StateChanged;
        public event EventHandler? NaturalEnded;

        public Task LoadAsync(Song song)
        {
            State = PlayerState.Stopped;
            return Task.CompletedTask;
        }

        /// <summary>带延迟：让并发进入的第二次调用落在"第一次尚未完成"的窗口内，用于验证重入守卫。</summary>
        public async Task PlayAsync()
        {
            PlayCalls++;
            await Task.Delay(80);
            State = PlayerState.Playing;
        }

        public async Task PauseAsync()
        {
            PauseCalls++;
            await Task.Delay(80);
            State = PlayerState.Paused;
        }

        public Task StopAsync()
        {
            State = PlayerState.Stopped;
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
#pragma warning restore CS0067
}
