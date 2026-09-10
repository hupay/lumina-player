namespace MusicPlayer.Core.Online;

/// <summary>
/// 在线接口共享 HttpClient 工厂。
/// <para>User-Agent 必须是「产品名/版本 + 可联系信息」：MusicBrainz **强制**要求可联系（缺失或写 none 可能被限流/封禁），
/// 带上真实版本号也便于对端识别与排障。</para>
/// </summary>
public static class OnlineHttpClient
{
    /// <summary>App 联系邮箱（与 设置→关于 页、README 一致，单一来源）。</summary>
    public const string ContactEmail = "346945297@qq.com";

    public static HttpClient Create()
    {
        var handler = new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) };
        var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(15) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(BuildUserAgent());
        return client;
    }

    /// <summary>形如 <c>MusicPlayer/1.2026.5 (+mailto:346945297@qq.com)</c>：版本自动取自程序集（Directory.Build.props 的版本自举），无需手写。</summary>
    public static string BuildUserAgent()
    {
        var version = typeof(OnlineHttpClient).Assembly.GetName().Version;
        var text = version is null ? "1" : $"{version.Major}.{version.Minor}.{version.Build}";
        return $"MusicPlayer/{text} (+mailto:{ContactEmail})";
    }
}
