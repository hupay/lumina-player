namespace MusicPlayer.Core.Online;

/// <summary>
/// 局域网同步协议常量（PC=服务端，手机=客户端）。两端与两端 UI 统一引用，
/// 避免"服务端改了端口、客户端还扫旧端口"式的不一致。
/// </summary>
public static class LanSyncProtocol
{
    /// <summary>PC 服务端 Web API 端口。50231 落在 Windows 保留端口区无法绑定，已改 52301。</summary>
    public const int WebPort = 52301;

    /// <summary>UDP 发现信标端口：服务端广播、客户端监听。</summary>
    public const int DiscoverPort = 50232;

    /// <summary>服务端广播信标消息前缀，后接 ip:port。</summary>
    public const string BroadcastPrefix = "MusicPlayer@";
}
