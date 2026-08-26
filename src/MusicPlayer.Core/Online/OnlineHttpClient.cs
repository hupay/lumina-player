namespace MusicPlayer.Core.Online;

/// <summary>在线接口共享 HttpClient 工厂（MusicBrainz 强制要求 User-Agent）。</summary>
public static class OnlineHttpClient
{
    public static HttpClient Create()
    {
        var handler = new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) };
        var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(15) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("MusicPlayer/1.0 (local desktop app; contact: none)");
        return client;
    }
}
