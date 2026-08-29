using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace MusicPlayer.Core.Online;

/// <summary>一端完成一次同步的结果统计。</summary>
public sealed record SyncSummary(int Downloaded, int Uploaded, int Duplicate);

/// <summary>
/// 局域网同步客户端：发现 PC（UDP 广播）→ 拉取/上传清单 → 按 audio_key 双向传输。
/// 平台无关（Android/Windows 均可用）；文件落盘路径由调用方给（Android 走 SAF 目录）。
/// </summary>
public sealed class LanSyncClient
{
    public const int DiscoverPort = LanSyncProtocol.DiscoverPort;

    private readonly HttpClient _http;
    private string _accessParams = ""; // "key=..&exp=.."，手动粘贴地址连接时携带，其余为空
    private string _accessKey = "";
    private long _accessExpiresAt;

    public LanSyncClient() : this(handler: null) { }

    public LanSyncClient(HttpMessageHandler? handler)
        => _http = handler is null
            ? new HttpClient { Timeout = TimeSpan.FromSeconds(60) }
            : new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(60) };

    /// <summary>当前携带的校验 key（空表示无 key，如广播/扫描发现）。</summary>
    public string AccessKey => _accessKey;

    /// <summary>当前校验 key 的过期时刻（unix 秒；无 key 为 0）。</summary>
    public long AccessExpiresAt => _accessExpiresAt;

    /// <summary>设置手动连接地址携带的校验 key/过期时刻（之后所有请求自动附加）。空 key 表示无校验参数。</summary>
    public void SetAccessKey(string key, long expiresAt)
    {
        _accessKey = key;
        _accessExpiresAt = expiresAt;
        _accessParams = key.Length == 0 ? "" : $"key={Uri.EscapeDataString(key)}&exp={expiresAt}";
    }

    /// <summary>清除校验 key（自动发现/扫描路径使用，不携带手动 key）。</summary>
    public void ClearAccessKey()
    {
        _accessKey = "";
        _accessExpiresAt = 0;
        _accessParams = "";
    }

    /// <summary>把 _accessParams 追加到请求 URL（已有 query 用 &amp;，否则用 ?）。</summary>
    private string AppendAccess(string url)
        => _accessParams.Length == 0 ? url : url + (url.Contains('?') ? "&" : "?") + _accessParams;

    /// <summary>
    /// 发现 PC：默认只监听 UDP 广播（被动、不主动探测，无弹窗）；
    /// 广播不可达且 <paramref name="allowScan"/> 为 true 时才回退子网扫描（主动扫网段需用户确认后由 UI 决定）。
    /// </summary>
    public async Task<string?> DiscoverAsync(int timeoutMs = 3000, bool allowScan = false, CancellationToken ct = default)
    {
        // 1) 先试 UDP 广播发现（同网段广播可达时最快）；窗口拉长到 4s 匹配 PC 每 1s 广播，保证命中
        var fromBroadcast = await DiscoverByBroadcastAsync(Math.Min(timeoutMs, 4000), ct);
        if (fromBroadcast is not null) return fromBroadcast;

        // 2) 广播不可达 → 仅当用户明确允许扫描时才主动扫网段，否则不静默打扰/挨扫
        return allowScan ? await DiscoverByScanAsync(timeoutMs, ct) : null;
    }

    private static async Task<string?> DiscoverByBroadcastAsync(int timeoutMs, CancellationToken ct)
    {
        using var udp = new UdpClient();
        udp.Client.Bind(new IPEndPoint(IPAddress.Any, DiscoverPort));
        var end = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTime.UtcNow < end)
        {
            var token = CancellationTokenSource.CreateLinkedTokenSource(ct);
            token.CancelAfter((int)(end - DateTime.UtcNow).TotalMilliseconds + 1);
            try
            {
                var result = await udp.ReceiveAsync(token.Token);
                var msg = Encoding.UTF8.GetString(result.Buffer);
                if (msg.StartsWith(LanSyncProtocol.BroadcastPrefix))
                {
                    var hostport = msg[LanSyncProtocol.BroadcastPrefix.Length..];
                    if (hostport.Split(':') is [var ip, var port] && int.TryParse(port, out var p))
                    {
                        return $"http://{ip}:{p}";
                    }
                }
            }
            catch (OperationCanceledException) { break; }
        }
        return null;
    }

    /// <summary>
    /// 主动扫描本机 IPv4 所在 /24（254 台）找 PC /hello，响应即返回（并发扫描，快速）。
    /// 属于"扫网段"，需用户确认后由 UI 调用（勿静默触发）。
    /// </summary>
    public async Task<string?> DiscoverByScanAsync(int timeoutMs, CancellationToken ct = default)
    {
        var prefix = LocalPrefix();
        if (prefix is null) return null;

        var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeoutMs);
        var http = new HttpClient { Timeout = TimeSpan.FromMilliseconds(400) };

        var tasks = new List<Task<string?>>();
        for (var i = 1; i <= 254; i++)
        {
            var ip = $"{prefix}.{i}";
            tasks.Add(Task.Run(async () =>
            {
                try
                {
                    using var resp = await http.GetAsync($"http://{ip}:{LanSyncProtocol.WebPort}/hello", cts.Token);
                    if (resp.IsSuccessStatusCode)
                    {
                        return $"http://{ip}:{LanSyncProtocol.WebPort}";
                    }
                }
                catch { }
                return null;
            }, cts.Token));
        }

        // 任一命中即返回
        while (tasks.Count > 0)
        {
            var done = await Task.WhenAny(tasks);
            tasks.Remove(done);
            var r = await done;
            if (r is not null) return r;
        }
        return null;
    }

    /// <summary>本机 IPv4 所在 /24 前缀；拿不到则 null。</summary>
    private static string? LocalPrefix()
    {
        var ip = LanSyncProtocol.ResolveLocalIPv4();
        if (ip is null) return null;
        var parts = ip.Split('.');
        return parts.Length == 4 ? $"{parts[0]}.{parts[1]}.{parts[2]}" : null;
    }

    /// <summary>本机局域网 IPv4 候选（含排除本地/IPv6），见 <see cref="LanSyncProtocol.ResolveLocalIPv4All"/>。</summary>
    public static IReadOnlyList<string> ResolveLocalIPv4All() => LanSyncProtocol.ResolveLocalIPv4All();

    /// <summary>本机局域网 IPv4（优先私有网段），见 <see cref="LanSyncProtocol.ResolveLocalIPv4"/>。</summary>
    public static string? ResolveLocalIPv4() => LanSyncProtocol.ResolveLocalIPv4();

    /// <summary>本机 IPv4 展示文案，见 <see cref="LanSyncProtocol.DescribeLocalIPv4"/>。</summary>
    public static string DescribeLocalIPv4() => LanSyncProtocol.DescribeLocalIPv4();

    /// <summary>获取对端设备信息（名称/IP/端口/平台），用于展示"已连接：设备名(ip)"。</summary>
    public async Task<LanPeerInfo?> GetPeerInfoAsync(string baseUrl, CancellationToken ct = default)
    {
        try
        {
            var bytes = await _http.GetByteArrayAsync(AppendAccess($"{baseUrl}/hello"), ct);
            return JsonSerializer.Deserialize(bytes, LanJsonContext.Default.LanPeerInfo);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// 探测 /hello 并区分失败原因（供粘贴连接诊断：401=key 失效/过期，连接拒绝=防火墙/不可达，超时=偶发延迟）。
    /// </summary>
    public async Task<(LanPeerInfo? Peer, string? Error)> ProbePeerAsync(string baseUrl, CancellationToken ct = default)
    {
        try
        {
            var bytes = await _http.GetByteArrayAsync(AppendAccess($"{baseUrl}/hello"), ct);
            return (JsonSerializer.Deserialize(bytes, LanJsonContext.Default.LanPeerInfo), null);
        }
        catch (OperationCanceledException)
        {
            return (null, "连接超时");
        }
        catch (HttpRequestException ex)
        {
            var status = ex.StatusCode;
            if (status == HttpStatusCode.Unauthorized)
            {
                return (null, "key 已过期或与电脑当前 key 不一致");
            }
            return (null, status is null ? "PC 不可达（防火墙拦截或不在同一网络）" : $"HTTP {(int)status}");
        }
        catch (Exception ex)
        {
            return (null, ex.Message);
        }
    }

    /// <summary>拉取 PC 清单。</summary>
    public async Task<LanManifestDto?> GetManifestAsync(string baseUrl, CancellationToken ct = default)
    {
        var bytes = await _http.GetByteArrayAsync(AppendAccess($"{baseUrl}/manifest"), ct);
        return JsonSerializer.Deserialize(bytes, LanJsonContext.Default.LanManifestDto);
    }

    /// <summary>发送本机清单，交换"双方缺什么/有什么"。</summary>
    public async Task<LanMergeResult> MergeAsync(string baseUrl, LanManifestDto mine, CancellationToken ct = default)
    {
        var body = JsonSerializer.SerializeToUtf8Bytes(mine, LanJsonContext.Default.LanManifestDto);
        var resp = await _http.PostAsync(AppendAccess($"{baseUrl}/merge"), new ByteArrayContent(body), ct);
        var bytes = await resp.Content.ReadAsByteArrayAsync(ct);
        return JsonSerializer.Deserialize(bytes, LanJsonContext.Default.LanMergeResult) ?? new LanMergeResult();
    }

    /// <summary>从 PC 下载一个音频文件到目标目录，返回是否成功。</summary>
    public async Task<bool> DownloadToAsync(string baseUrl, string audioKey, string destDir, CancellationToken ct = default)
    {
        try
        {
            var bytes = await DownloadBytesAsync(baseUrl, audioKey, ct);
            if (bytes.Length == 0) return false;
            Directory.CreateDirectory(destDir);
            await File.WriteAllBytesAsync(Path.Combine(destDir, audioKey + ".audio"), bytes, ct);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// 从 PC 下载音频字节（不落盘；Android 用 MediaStore，PC 用 DownloadToAsync 落盘）。
    /// 校验服务端返回的 SHA-256 头；不匹配或中途中断（长度不足）抛异常，调用方据此丢弃不计数。
    /// </summary>
    public async Task<byte[]> DownloadBytesAsync(string baseUrl, string audioKey, CancellationToken ct = default)
    {
        using var resp = await _http.GetAsync(AppendAccess($"{baseUrl}/file?action=download&a={Uri.EscapeDataString(audioKey)}"), ct);
        resp.EnsureSuccessStatusCode();
        var bytes = await resp.Content.ReadAsByteArrayAsync(ct);
        var expected = resp.Headers.TryGetValues(LanSyncProtocol.ContentShaHeader, out var vals) ? vals.FirstOrDefault() : null;
        if (!string.IsNullOrEmpty(expected) &&
            !string.Equals(expected, LanSyncProtocol.Sha256Hex(bytes), StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("下载内容校验失败（SHA-256 不匹配）");
        }
        return bytes;
    }

    /// <summary>上传本地音频文件到 PC。</summary>
    public async Task<bool> UploadAsync(string baseUrl, string audioKey, string filePath, CancellationToken ct = default)
    {
        try
        {
            var bytes = await File.ReadAllBytesAsync(filePath, ct);
            return await UploadBytesAsync(baseUrl, audioKey, bytes, ct);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>上传字节（Android content:// 等需自读流时用，避免 File API）。携带内容 SHA-256 供服务端校验。</summary>
    public async Task<bool> UploadBytesAsync(string baseUrl, string audioKey, byte[] bytes, CancellationToken ct = default)
    {
        try
        {
            var content = new ByteArrayContent(bytes);
            content.Headers.TryAddWithoutValidation(LanSyncProtocol.ContentShaHeader, LanSyncProtocol.Sha256Hex(bytes));
            var resp = await _http.PostAsync(AppendAccess($"{baseUrl}/file?action=upload&a={Uri.EscapeDataString(audioKey)}"), content, ct);
            return resp.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }

    // ============ 封面 / 歌词 / 歌手图 双向同步（点2） ============

    /// <summary>下载某歌封面字节（无则 null）。</summary>
    public async Task<byte[]?> DownloadCoverAsync(string baseUrl, string audioKey, CancellationToken ct = default)
        => await GetBytesOrNullAsync(AppendAccess($"{baseUrl}/cover?key={Uri.EscapeDataString(audioKey)}"), ct);

    /// <summary>上传某歌封面字节（成功 true）。</summary>
    public async Task<bool> UploadCoverAsync(string baseUrl, string audioKey, byte[] bytes, CancellationToken ct = default)
        => await PostBytesAsync(AppendAccess($"{baseUrl}/cover?key={Uri.EscapeDataString(audioKey)}"), bytes, ct);

    /// <summary>下载某歌歌词（无则 null）。</summary>
    public async Task<string?> DownloadLyricsAsync(string baseUrl, string audioKey, CancellationToken ct = default)
    {
        var bytes = await GetBytesOrNullAsync(AppendAccess($"{baseUrl}/lyrics?key={Uri.EscapeDataString(audioKey)}"), ct);
        return bytes is null ? null : Encoding.UTF8.GetString(bytes);
    }

    /// <summary>上传某歌歌词（成功 true）。</summary>
    public async Task<bool> UploadLyricsAsync(string baseUrl, string audioKey, string text, CancellationToken ct = default)
        => await PostBytesAsync(AppendAccess($"{baseUrl}/lyrics?key={Uri.EscapeDataString(audioKey)}"), Encoding.UTF8.GetBytes(text), ct);

    /// <summary>下载某歌手图字节（无则 null）。</summary>
    public async Task<byte[]?> DownloadArtistImageAsync(string baseUrl, string artist, CancellationToken ct = default)
        => await GetBytesOrNullAsync(AppendAccess($"{baseUrl}/artistimg?name={Uri.EscapeDataString(artist)}"), ct);

    /// <summary>上传某歌手图字节（成功 true）。</summary>
    public async Task<bool> UploadArtistImageAsync(string baseUrl, string artist, byte[] bytes, CancellationToken ct = default)
        => await PostBytesAsync(AppendAccess($"{baseUrl}/artistimg?name={Uri.EscapeDataString(artist)}"), bytes, ct);

    private async Task<byte[]?> GetBytesOrNullAsync(string url, CancellationToken ct)
    {
        try
        {
            using var resp = await _http.GetAsync(url, ct);
            if (!resp.IsSuccessStatusCode) return null;
            return await resp.Content.ReadAsByteArrayAsync(ct);
        }
        catch { return null; }
    }

    private async Task<bool> PostBytesAsync(string url, byte[] body, CancellationToken ct)
    {
        try
        {
            var content = new ByteArrayContent(body);
            using var resp = await _http.PostAsync(url, content, ct);
            return resp.IsSuccessStatusCode;
        }
        catch { return false; }
    }

    /// <summary>完整双向同步：交换清单 → 下载 PC 有、本地无的（HaveHere）；上传 PC 缺、本地有的（MissingHere）。</summary>
    public async Task<SyncSummary> SyncAsync(
        string baseUrl,
        LanManifestDto mine,
        string mineDestDir,
        IReadOnlyDictionary<string, string> localFileByAudioKey,
        CancellationToken ct = default)
    {
        var merge = await MergeAsync(baseUrl, mine, ct);
        var downloaded = 0;
        var uploaded = 0;
        var duplicate = 0;

        // 我这边已有的 audio_key（下载去重）
        var mineKeys = mine.Songs.Where(s => s.AudioKey.Length > 0).Select(s => s.AudioKey).ToHashSet();

        // 1) PC 有、本地无（HaveHere）：下载；已在本地的计 duplicate
        foreach (var key in merge.HaveHere)
        {
            if (mineKeys.Contains(key)) { duplicate++; continue; }
            if (await DownloadToAsync(baseUrl, key, mineDestDir, ct)) downloaded++;
            else duplicate++;
        }

        // 2) PC 缺、本地有（MissingHere）：上传；无本地文件则计 duplicate
        foreach (var key in merge.MissingHere)
        {
            if (localFileByAudioKey.TryGetValue(key, out var path) && File.Exists(path))
            {
                if (await UploadAsync(baseUrl, key, path, ct)) uploaded++;
                else duplicate++;
            }
            else
            {
                duplicate++;
            }
        }
        return new SyncSummary(downloaded, uploaded, duplicate);
    }
}
