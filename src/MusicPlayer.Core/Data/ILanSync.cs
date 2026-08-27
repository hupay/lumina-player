namespace MusicPlayer.Core.Data;

/// <summary>局域网同步的平台服务接口（Windows 管理防火墙规则；Android 管理广播/连接）。UI 只依赖本接口。</summary>
public interface ILanSync
{
    /// <summary>入站放行规则当前是否存在（Windows）/服务是否启用（Android）。</summary>
    bool RuleExists();

    /// <summary>尝试开启（Windows 提权添规则弹 UAC；拒绝返回 false 但不锁死，可重试）。</summary>
    bool TryEnable();

    /// <summary>关闭（删规则 / 停止广播）。</summary>
    bool TryDisable();
}
