using System.Diagnostics;
using MusicPlayer.Core.Data;
using MusicPlayer.Core.Online;

namespace MusicPlayer.Desktop.Services;
/// <summary>
/// 局域网同步的 Windows 服务实现：管理入站防火墙规则（绿色软件，按需提权）。
/// UAC 拒绝后不会锁死，设置页可再次点击重新弹 UAC（每次调用都会重弹）。
/// 授权成功后同时启动 Web API 服务端 + UDP 广播发现；关闭时一起停。
/// </summary>
public sealed class LanSyncService : ILanSync
{
    private const string RuleName = "MusicPlayerLanSync";
    public const int Port = LanSyncProtocol.WebPort;

    private readonly LanSyncServer _server;
    private readonly string _dataDir;
    private readonly SongRepo _songs;

    /// <summary>Windows 为服务端，无"一次同步"结果事件；空实现以符合 ILanSync（在 UI 程序集订阅，此处从不触发）。</summary>
#pragma warning disable CS0067 // 事件从不触发，符合接口声明的空实现
    public event Action<bool, string>? SyncStateChanged;
    public event Action<string, int, int>? Progress;
#pragma warning restore CS0067

    /// <summary>可粘贴的连接地址（服务端生成，带校验 key/有效期，多 IP 每行一个）。</summary>
    public string AccessAddress => _server.GetAccessAddress();

    /// <summary>Windows 为服务端，不主动连手机；粘贴地址连接仅手机端有效。</summary>
    public bool TryConnectByAddress(string address) => false;

    /// <summary>Windows 服务端不做客户端连接，无"记忆连接"。</summary>
    public bool HasMemory => false;

    /// <summary>Windows 服务端不主动同步；由手机端发起。</summary>
    public bool TrySyncNow() => false;

    /// <summary>Windows 服务端无客户端记忆可清除。</summary>
    public void ForgetMemory() { }

    /// <summary>统计媒体库按内容 hash 的重复记录数（dry-run）。</summary>
    public DuplicatePreview PreviewDuplicates() => new(
        _songs.CountContentDuplicates(contentHasher: null),
        _songs.CountRowsWithoutContentKey());

    /// <summary>清理媒体库：按内容 hash 去重（同内容只留 1 条，转移引用）+ 把旧格式 key 补成内容 hash + 删除文件读不到的悬空记录。</summary>
    public CleanupResult CleanupDuplicateRecords(Action<int, int>? progress = null)
    {
        var dedupe = _songs.DedupeByContentKey(contentHasher: null, progress: (c, t) => { Progress?.Invoke("清理", c, t); progress?.Invoke(c, t); });
        var orphans = _songs.DeleteUnreadableSongs(fileExists: null); // PC 默认 File.Exists 判断
        return new CleanupResult(dedupe.Removed, orphans, dedupe.Rekeyed);
    }

    /// <summary>扫描 {dataDir}/sync 里内容相同的重复文件，返回待删文件名（每组保留最短名）。</summary>
    public IReadOnlyList<string> ScanSyncDuplicates()
    {
        try
        {
            var dir = Path.Combine(_dataDir, "sync");
            if (!Directory.Exists(dir)) return [];
            var items = Directory.EnumerateFiles(dir)
                .Select(f => (Name: Path.GetFileName(f), Sha: Sha256Hex(File.ReadAllBytes(f))))
                .ToList();
            return MusicPlayer.Core.MediaLibrary.DuplicateCleaner.FindLongestDuplicates(items);
        }
        catch { return []; }
    }

    /// <summary>按文件名删除 {dataDir}/sync 里的重复文件。</summary>
    public bool DeleteSyncDuplicates(IReadOnlyList<string> names)
    {
        try
        {
            var dir = Path.Combine(_dataDir, "sync");
            var n = 0;
            foreach (var name in names)
            {
                var f = Path.Combine(dir, name);
                if (File.Exists(f)) { File.Delete(f); n++; }
            }
            return n > 0;
        }
        catch { return false; }
    }

    private static string Sha256Hex(byte[] bytes)
        => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes));

    /// <summary>服务端当前/最近同步过的手机描述，供设置页"已连接"展示（"手机名（ip）"，空表示暂无）。</summary>
    public string PeerSummary
    {
        get
        {
            var clients = _server.ConnectedClients;
            return clients.Count switch
            {
                0 => "",
                1 => clients[0],
                _ => $"{clients.Count} 台手机"
            };
        }
    }

    public LanSyncService(SongRepo songs, PlaylistRepo playlists, CoverRepo covers, Database db, string dataDir)
    {
        _server = new LanSyncServer(songs, playlists, covers, db, dataDir);
        _dataDir = dataDir;
        _songs = songs;
    }

    /// <summary>应用启动时调用：若规则已放行（上次用户已授权）则自动恢复 Web API 服务端。</summary>
    public void StartServerIfAuthorized()
    {
        if (RuleExists())
        {
            _server.Start();
        }
    }

    /// <summary>当前入站规则是否已正确放行：名称存在且端口 == 当前端口。</summary>
    /// <remarks>端口曾由 50231 改为 52301，旧的同名规则会留下且端口不符，导致 52301 入站被防火墙拦截（本机可访问、手机连不上）。</remarks>
    public bool RuleExists()
    {
        try
        {
            var output = RunNetsh($"advfirewall firewall show rule name=\"{RuleName}\"");
            if (!output.Contains(RuleName)) return false;
            return RulePortMatches(output);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>尝试添加入站规则并启动服务。规则已正确放行则不重复弹 UAC；发现旧端口规则则先删再建。</summary>
    public bool TryEnable()
    {
        // 规则已正确放行：直接启动服务，不再弹 UAC（避免每次开启都授权）
        if (RuleExists())
        {
            _server.Start();
            return true;
        }

        // 先删除同名旧规则（可能是 50231 历史遗留），再按当前端口重建，否则 netsh add 会因重名/端口不符失败
        _ = RunNetshElevated($"advfirewall firewall delete rule name=\"{RuleName}\"");
        var ok = RunNetshElevated(
            $"advfirewall firewall add rule name=\"{RuleName}\" dir=in action=allow protocol=TCP localport={Port} program=\"{Environment.ProcessPath}\"");
        if (ok && RuleExists())
        {
            _server.Start(); // 授权成功即起 Web API 服务端 + UDP 广播发现
            return true;
        }
        return false;
    }

    /// <summary>执行 netsh 并返回输出（非提权，用于只读查询）。</summary>
    private static string RunNetsh(string args)
    {
        var psi = new ProcessStartInfo("netsh", args)
        {
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        using var p = Process.Start(psi)!;
        var output = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        return output;
    }

    /// <summary>以提权运行 netsh（弹 UAC）。返回 true=命令已执行（UAC 未拒绝）。</summary>
    private static bool RunNetshElevated(string args)
    {
        var psi = new ProcessStartInfo("netsh", args)
        {
            Verb = "runas",
            UseShellExecute = true
        };
        try
        {
            using var p = Process.Start(psi);
            p?.WaitForExit();
            return true;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false; // 用户点了"否"
        }
        catch
        {
            return false;
        }
    }

    /// <summary>从 netsh show rule 输出判定 LocalPort 是否等于当前端口（忽略行首空白差异）。</summary>
    private static bool RulePortMatches(string output)
    {
        var m = System.Text.RegularExpressions.Regex.Match(output, @"LocalPort:\s*(\d+)");
        return m.Success && m.Groups[1].Value == Port.ToString();
    }

    /// <summary>移除入站规则（同样提权）。</summary>
    public bool TryDisable()
    {
        var psi = new ProcessStartInfo(
            "netsh",
            $"advfirewall firewall delete rule name=\"{RuleName}\"")
        {
            Verb = "runas",
            UseShellExecute = true
        };
        try
        {
            using var p = Process.Start(psi);
            p?.WaitForExit();
            var ok = !RuleExists();
            if (ok)
            {
                _server.Stop(); // 关闭即停止 Web API 服务端 + 广播
            }
            return ok;
        }
        catch
        {
            return false;
        }
    }
}
