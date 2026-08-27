namespace MusicPlayer.Core.Data;

/// <summary>局域网同步的平台服务接口（Windows 管理防火墙规则；Android 管理广播/连接）。UI 只依赖本接口。</summary>
public interface ILanSync
{
    /// <summary>入站放行规则当前是否存在（Windows）/服务是否启用（Android）。</summary>
    bool RuleExists();

    /// <summary>
    /// 尝试开启（Windows 提权添规则弹 UAC；拒绝返回 false 但不锁死，可重试）。
    /// <paramref name="allowScan"/>：广播不可达时是否主动扫描本网段（需用户确认后由 UI 传入）。
    /// </summary>
    bool TryEnable(bool allowScan = false);

    /// <summary>对端描述（Windows=已连接的手机；Android=所连的电脑），空表示暂无，用于设置页"已连接"。</summary>
    string PeerSummary { get; }

    /// <summary>关闭（删规则 / 停止广播）。</summary>
    bool TryDisable();
}
