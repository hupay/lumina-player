using System;

namespace MusicPlayer.Core.Data;

/// <summary>
/// "清理重复"预览（dry-run，不落盘）：Duplicates = 按内容 hash 的重复记录数；
/// PendingRekey = 尚未迁到内容 hash（旧格式 path 派生 key）的记录数 —— 这些行不点一次清理就不会被迁移。
/// </summary>
public sealed record DuplicatePreview(int Duplicates, int PendingRekey);

/// <summary>
/// "清理重复"结果：Removed = 删除的重复记录数，Orphans = 删除的悬空（文件读不到）记录数，
/// Rekeyed = 补齐内容标识（audio_key 迁移为内容 hash）的行数。
/// </summary>
public sealed record CleanupResult(int Removed, int Orphans, int Rekeyed)
{
    /// <summary>本次删掉的记录总数（重复 + 悬空）。</summary>
    public int Total => Removed + Orphans;
}

/// <summary>局域网同步的平台服务接口（Windows 管理防火墙规则；Android 管理广播/连接）。UI 只依赖本接口。</summary>
public interface ILanSync
{
    /// <summary>入站放行规则当前是否存在（Windows）/服务是否启用（Android）。</summary>
    bool RuleExists();

    /// <summary>尝试开启（Windows 提权添规则弹 UAC；拒绝返回 false 但不锁死，可重试）。发现方式仅 UDP 广播 + 粘贴地址。</summary>
    bool TryEnable();

    /// <summary>对端描述（Windows=已连接的手机；Android=所连的电脑），空表示暂无，用于设置页"已连接"。</summary>
    string PeerSummary { get; }

    /// <summary>可粘贴的连接地址（Windows 服务端生成并带校验 key/有效期，多 IP 每行一个）；Android 不生成。</summary>
    string AccessAddress { get; }

    /// <summary>按粘贴地址连接（Android 解析多个、逐个 1s 超时探测、保存首个有效并同步；Windows 服务端忽略）。</summary>
    bool TryConnectByAddress(string address);

    /// <summary>同步结果事件（Android 客户端完成后触发；Windows 服务端不触发），供 UI 即时刷新状态。</summary>
    event Action<bool, string>? SyncStateChanged;

    /// <summary>长时间操作进度（阶段名, 当前, 总数；总数 0=不确定），供 UI 进度条。调用方（后台线程）触发，UI 侧需 marshal 到主线程。</summary>
    event Action<string, int, int>? Progress;

    /// <summary>本端是否持有可复用的"记忆连接"（Android 客户端；Windows 服务端恒 false）。</summary>
    bool HasMemory { get; }

    /// <summary>立即再同步一次（Android 客户端：记忆→广播→扫描；Windows 服务端空实现）。</summary>
    bool TrySyncNow();

    /// <summary>清除记忆的连接（地址/key/对端显示名）并停用（Windows 服务端空实现）。</summary>
    void ForgetMemory();

    /// <summary>统计待清理量（dry-run，不修改），供"清理重复"预览。</summary>
    DuplicatePreview PreviewDuplicates();

    /// <summary>
    /// 清理媒体库：按内容 hash 归并重复记录（同一内容只留 1 条，转移引用）+ 把旧格式 key 就地补成内容 hash
    /// + 删除文件读不到的悬空记录。
    /// </summary>
    CleanupResult CleanupDuplicateRecords(Action<int, int>? progress = null);

    /// <summary>扫描同步下载目录的重复文件（同一内容 hash 多份，跳过仍被在库歌曲引用的文件），返回应删除的文件名。</summary>
    IReadOnlyList<string> ScanSyncDuplicates();

    /// <summary>按文件名删除同步下载目录的重复文件，返回是否成功。</summary>
    bool DeleteSyncDuplicates(IReadOnlyList<string> names);

    /// <summary>关闭（删规则 / 停止广播）。</summary>
    bool TryDisable();
}
