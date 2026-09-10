using MusicPlayer.Core.MediaLibrary;
using MusicPlayer.Core.Metadata;
using MusicPlayer.Core.Models;
using MusicPlayer.Core.Playback;

namespace MusicPlayer.Core.Tests;

/// <summary>测试用假播放器：不连音频设备，可手动触发 NaturalEnded。</summary>
#pragma warning disable CS0067 // 事件由测试手动触发或无需触发
public sealed class FakeAudioPlayer : IAudioPlayer, IEqualizer
{
    public Song? Loaded { get; private set; }
    public PlayerState State { get; private set; } = PlayerState.Stopped;
    public TimeSpan Position { get; set; }
    public TimeSpan Duration { get; private set; }
    public float Volume { get; set; } = 0.8f;
    public float[]? LastEqGains { get; private set; }

    public event EventHandler<PlaybackStateChangedEventArgs>? StateChanged;
    public event EventHandler? NaturalEnded;

    public void SetGains(float[] gains) => LastEqGains = (float[])gains.Clone();

    public Task LoadAsync(Song song)
    {
        Loaded = song;
        Duration = TimeSpan.FromSeconds(100);
        State = PlayerState.Stopped;
        return Task.CompletedTask;
    }

    public Task PlayAsync() { State = PlayerState.Playing; return Task.CompletedTask; }
    public Task PauseAsync() { State = PlayerState.Paused; return Task.CompletedTask; }
    public Task StopAsync() { State = PlayerState.Stopped; return Task.CompletedTask; }
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    public void RaiseNaturalEnded() => NaturalEnded?.Invoke(this, EventArgs.Empty);
}
#pragma warning restore CS0067

/// <summary>测试用假标签读取器：对任何路径返回固定结果。</summary>
public sealed class FakeTagReader : ITagReader
{
    public ReadTagResult Result { get; set; } = new() { Title = "T", Artist = "A", Album = "AL", DurationMs = 1000 };

    public ReadTagResult? Read(string filePath) => Result;
}

/// <summary>测试用媒体库监听桩：记录"完全清空"是否调用了停止监听。</summary>
public sealed class FakeLibraryWatch : ILibraryWatchControl
{
    public bool Stopped { get; private set; }

    public bool IsWatching => !Stopped;

    public Task StopWatchingAsync()
    {
        Stopped = true;
        return Task.CompletedTask;
    }

    public void ResumeWatching() => Stopped = false;
}

/// <summary>按请求返回响应的 stub HTTP 处理器，用于在线接口单测。</summary>
public sealed class StubHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
{
    public List<HttpRequestMessage> Requests { get; } = [];

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add(request);
        return Task.FromResult(responder(request));
    }
}

/// <summary>一次性临时目录，用完即删。</summary>
public sealed class TempDir : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"mp_dir_{Guid.NewGuid():N}");

    public TempDir() => Directory.CreateDirectory(Path);

    public void Dispose()
    {
        try { Directory.Delete(Path, true); } catch { /* 忽略清理失败 */ }
    }
}
