using MusicPlayer.Core.Data;

namespace MusicPlayer.Android.Services;

/// <summary>
/// 局域网同步的 Android 实现（客户端：mDNS/SSDP 发现 PC + 主动连接）。
/// 占位：当前未启用（§8.2 Android 客户端待实现），返回 false 即可让设置页展示"未启用"。
/// </summary>
public sealed class AndroidLanSync : ILanSync
{
    public bool RuleExists() => false;
    public bool TryEnable() => false;
    public bool TryDisable() => false;
}
