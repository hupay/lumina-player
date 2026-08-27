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

    /// <summary>服务端当前/最近连过的手机描述，供设置页"已连接"展示（空表示暂无客户端）。</summary>
    public string PeerSummary
    {
        get
        {
            var ips = _server.ConnectedClientIps;
            return ips.Count switch
            {
                0 => "",
                1 => $"1 台手机（{ips[0]}）",
                _ => $"{ips.Count} 台手机"
            };
        }
    }

    public LanSyncService(SongRepo songs, PlaylistRepo playlists, CoverRepo covers, Database db, string dataDir)
    {
        _server = new LanSyncServer(songs, playlists, covers, db, dataDir);
    }

    /// <summary>应用启动时调用：若规则已放行（上次用户已授权）则自动恢复 Web API 服务端。</summary>
    public void StartServerIfAuthorized()
    {
        if (RuleExists())
        {
            _server.Start();
        }
    }

    /// <summary>当前入站规则是否存在（幂等检测，供设置页显示真实状态）。</summary>
    public bool RuleExists()
    {
        try
        {
            var psi = new ProcessStartInfo("netsh", $"advfirewall firewall show rule name=\"{RuleName}\"")
            {
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var p = Process.Start(psi)!;
            var output = p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            return output.Contains(RuleName);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>尝试添加入站规则并启动服务。规则已存在则不重复弹 UAC；返回 true=已放行。PC 为服务端，无需扫描网段，忽略 allowScan。</summary>
    public bool TryEnable(bool allowScan = false)
    {
        // 规则已放行：直接启动服务，不再弹 UAC（避免每次开启都授权）
        if (RuleExists())
        {
            _server.Start();
            return true;
        }

        var psi = new ProcessStartInfo(
            "netsh",
            $"advfirewall firewall add rule name=\"{RuleName}\" dir=in action=allow protocol=TCP localport={Port} program=\"{Environment.ProcessPath}\"")
        {
            Verb = "runas",   // 触发 UAC 提权（拒绝则抛 Win32Exception）
            UseShellExecute = true
        };
        try
        {
            using var p = Process.Start(psi);
            p?.WaitForExit();
            var ok = RuleExists();
            if (ok)
            {
                _server.Start(); // 授权成功即起 Web API 服务端 + UDP 广播发现
            }
            return ok;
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
