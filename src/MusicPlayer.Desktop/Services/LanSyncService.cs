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

    /// <summary>Windows 为服务端，无"一次同步"结果事件；空实现以符合 ILanSync（在 UI 程序集订阅，此处从不触发）。</summary>
#pragma warning disable CS0067 // 事件从不触发，符合接口声明的空实现
    public event Action<bool, string>? SyncStateChanged;
#pragma warning restore CS0067

    /// <summary>可粘贴的连接地址（服务端生成，带校验 key/有效期，多 IP 每行一个）。</summary>
    public string AccessAddress => _server.GetAccessAddress();

    /// <summary>Windows 为服务端，不主动连手机；粘贴地址连接仅手机端有效。</summary>
    public bool TryConnectByAddress(string address) => false;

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
