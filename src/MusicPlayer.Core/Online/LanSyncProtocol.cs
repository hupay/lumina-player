using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace MusicPlayer.Core.Online;

/// <summary>
/// 局域网同步协议常量与本机 IP 解析（PC=服务端，手机=客户端）。两端与两端 UI 统一引用，
/// 避免"服务端改了端口、客户端还扫旧端口"或"多网卡取错 IP"式的不一致。
/// </summary>
public static class LanSyncProtocol
{
    /// <summary>PC 服务端 Web API 端口。50231 落在 Windows 保留端口区无法绑定，已改 52301。</summary>
    public const int WebPort = 52301;

    /// <summary>UDP 发现信标端口：服务端广播、客户端监听。</summary>
    public const int DiscoverPort = 50232;

    /// <summary>服务端广播信标消息前缀，后接 ip:port。</summary>
    public const string BroadcastPrefix = "MusicPlayer@";

    /// <summary>手动连接地址校验 key 的有效时长（分钟）。</summary>
    public const int AccessKeyValidityMinutes = 30;

    /// <summary>音频内容校验响应头 / 请求头名（16 进制小写 SHA-256）。</summary>
    public const string ContentShaHeader = "X-Content-Sha256";

    /// <summary>计算音频内容 SHA-256（小写十六进制），传输两端校验完整性。</summary>
    public static string Sha256Hex(byte[] data) => Convert.ToHexStringLower(SHA256.HashData(data));

    /// <summary>
    /// audio_key + 扩展名 → 可安全落盘的文件名。key 形如 <c>c:&lt;64 位十六进制&gt;</c>，其中的冒号在 Windows 上会被当成盘符分隔符：
    /// <c>Path.Combine(dir, "c:AB….mp3")</c> 因第二段 <see cref="Path.IsPathRooted"/> 为真而**丢弃 dir**、返回 drive-relative 路径，
    /// 结果文件被写到进程当前工作目录、库里还存下依赖 CWD 解析的 FilePath（换了工作目录这首歌就失效）。
    /// 同时把对端下发的片段压成单层安全名（去掉路径分隔符），避免 <c>../</c> 之类的目录穿越。
    /// 注意：Android 的 MediaStore 允许 DisplayName 含冒号，那边不用本方法，避免已下载文件命名分裂。
    /// </summary>
    public static string ToFileName(string? audioKey, string? format)
        => $"{SanitizeSegment(audioKey, "audio")}.{SanitizeSegment(format, "audio")}";

    /// <summary>把对端下发的任意片段压成单层安全文件名片段：空 → fallback；丢弃路径分隔符与文件名非法字符。</summary>
    private static string SanitizeSegment(string? raw, string fallback)
    {
        if (string.IsNullOrWhiteSpace(raw)) return fallback;
        var invalid = Path.GetInvalidFileNameChars();
        var clean = new string(raw
            .Where(ch => ch is not (':' or '/' or '\\') && Array.IndexOf(invalid, ch) < 0)
            .ToArray());
        return clean.Length == 0 ? fallback : clean;
    }

    /// <summary>一条可粘贴的连接地址：baseUrl + 校验 key + 过期时刻。</summary>
    public sealed record LanAccessAddress(string BaseUrl, string Key, long ExpiresAt);

    /// <summary>
    /// 解析粘贴的多个连接地址（以换行/；/;/，/, 分隔）。每个须为 http(s)://ip:port?key=...&amp;exp=...。
    /// 仅返回带 key 的合法项；自动发现的裸地址不带 key，需走广播/扫描，不在此解析。
    /// </summary>
    public static IReadOnlyList<LanAccessAddress> ParseAccessAddresses(string text)
    {
        var result = new List<LanAccessAddress>();
        if (string.IsNullOrWhiteSpace(text)) return result;
        foreach (var token in text.Split('\n', '；', ';', '，', ','))
        {
            var s = token.Trim();
            if (s.Length == 0) continue;
            if (!Uri.TryCreate(s, UriKind.Absolute, out var uri)) continue;
            if (!string.Equals(uri.Scheme, "http", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(uri.Scheme, "https", StringComparison.OrdinalIgnoreCase)) continue;
            var key = Query(uri, "key");
            if (key.Length == 0) continue;
            var exp = long.TryParse(Query(uri, "exp"), out var e) ? e : 0;
            result.Add(new LanAccessAddress(uri.GetLeftPart(UriPartial.Authority), key, exp));
        }
        return result;
    }

    private static string Query(Uri uri, string name)
    {
        var q = uri.Query;
        if (q.StartsWith('?')) q = q[1..];
        foreach (var pair in q.Split('&'))
        {
            var kv = pair.Split('=', 2);
            if (kv.Length == 2 && Uri.UnescapeDataString(kv[0]) == name)
                return Uri.UnescapeDataString(kv[1]);
        }
        return "";
    }

    /// <summary>
    /// 枚举本机可用的局域网 IPv4 候选（可能多个）：排除回环 127.x、链路本地 169.254.x、IPv6、未启用/隧道网卡。
    /// 优先枚举网络接口（Android 跨端更可靠：Dns.GetHostName 常回 127.0.0.1；PC 多网卡常回 VPN/虚拟网的 172.x），兜底再试 Dns。
    /// </summary>
    public static IReadOnlyList<string> ResolveLocalIPv4All()
        => CandidateIPv4s().Select(c => c.Ip).Distinct().ToList();

    /// <summary>
    /// 选择用于扫描/广播的本机局域网 IPv4。
    /// 按"有默认网关（真实 LAN）&gt; 私有网段 &gt; 非虚拟网卡名"打分取最高，避免 WSL/Hyper-V/VPN 的 172.x 抢占真实 192.168.x。
    /// </summary>
    public static string? ResolveLocalIPv4()
    {
        var candidates = CandidateIPv4s();
        if (candidates.Count == 0) return null;
        return candidates
            .OrderByDescending(c => (c.HasGateway ? 4 : 0) + (IsPrivateLan(c.Ip) ? 2 : 0) + (IsVirtualName(c.Name) ? 0 : 1))
            .First()
            .Ip;
    }

    /// <summary>用于展示的消息：列出（已排除本地/IPv6）后的本机 IP，多个则逗号分隔。</summary>
    public static string DescribeLocalIPv4()
    {
        var all = ResolveLocalIPv4All();
        return all.Count == 0
            ? "未能获取本机 IP（网络接口未就绪或仅有回环/链路本地地址）"
            : "本机 IP " + string.Join("、", all);
    }

    private sealed record Candidate(string Ip, bool HasGateway, string Name);

    private static List<Candidate> CandidateIPv4s()
    {
        var list = new List<Candidate>();
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                var name = nic.Name ?? nic.Description ?? "";
                IReadOnlyList<IPAddress> ips = Array.Empty<IPAddress>();
                var hasGateway = false;
                // 每个网卡单独 try：Android 上个别网卡的 GetIPProperties()/GatewayAddresses 会抛异常，不能拖垮整网枚举
                try
                {
                    var props = nic.GetIPProperties();
                    try { hasGateway = props.GatewayAddresses.Count > 0; } catch { }
                    try { ips = props.UnicastAddresses.Select(u => u.Address).ToList(); } catch { }
                }
                catch { }
                foreach (var a in ips)
                {
                    if (a.AddressFamily != AddressFamily.InterNetwork) continue; // 仅 IPv4（排除 IPv6）
                    var s = a.ToString();
                    if (s.StartsWith("127.") || s.StartsWith("169.254.")) continue; // 排除回环/链路本地
                    if (!s.Contains('.')) continue;
                    list.Add(new Candidate(s, hasGateway, name));
                }
            }
        }
        catch { }
        if (list.Count == 0)
        {
            try
            {
                foreach (var addr in Dns.GetHostAddresses(Dns.GetHostName()))
                {
                    var s = addr.ToString();
                    if (addr.AddressFamily == AddressFamily.InterNetwork && !s.StartsWith("127.") && !s.StartsWith("169.254."))
                        list.Add(new Candidate(s, HasGateway: false, Name: ""));
                }
            }
            catch { }
        }
        return list;
    }

    /// <summary>疑似虚拟网卡/隧道名（WSL、Hyper-V、VPN、虚拟化、TAP 等），打分中减权。</summary>
    private static bool IsVirtualName(string name)
        => name.Contains("vEthernet", StringComparison.OrdinalIgnoreCase)
           || name.Contains("WSL", StringComparison.OrdinalIgnoreCase)
           || name.Contains("Hyper-V", StringComparison.OrdinalIgnoreCase)
           || name.Contains("VPN", StringComparison.OrdinalIgnoreCase)
           || name.Contains("WireGuard", StringComparison.OrdinalIgnoreCase)
           || name.Contains("VMware", StringComparison.OrdinalIgnoreCase)
           || name.Contains("VirtualBox", StringComparison.OrdinalIgnoreCase)
           || name.Contains("TAP", StringComparison.OrdinalIgnoreCase)
           || name.Contains("Tunnel", StringComparison.OrdinalIgnoreCase)
           || name.Contains("Loopback", StringComparison.OrdinalIgnoreCase);

    /// <summary>私有局域网网段判断（192.168.x / 10.x / 172.16~31.x）。</summary>
    private static bool IsPrivateLan(string ip)
    {
        var parts = ip.Split('.');
        if (parts.Length != 4) return false;
        return parts[0] == "192" && parts[1] == "168"
            || parts[0] == "10"
            || (parts[0] == "172" && int.TryParse(parts[1], out var b) && b is >= 16 and <= 31);
    }
}
