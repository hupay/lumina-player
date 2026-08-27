using System.Net;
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
    public const int DiscoverPort = 50232;

    private readonly HttpClient _http;

    public LanSyncClient() : this(handler: null) { }

    public LanSyncClient(HttpMessageHandler? handler)
        => _http = handler is null
            ? new HttpClient { Timeout = TimeSpan.FromSeconds(60) }
            : new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(60) };

    /// <summary>发现 PC：监听 UDP 广播（50232），收到 "MusicPlayer@ip:port" 即返回 baseUrl。</summary>
    public async Task<string?> DiscoverAsync(int timeoutMs = 3000, CancellationToken ct = default)
    {
        using var udp = new UdpClient();
        udp.Client.Bind(new IPEndPoint(IPAddress.Any, DiscoverPort));
        var end = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTime.UtcNow < end)
        {
            var remaining = (int)(end - DateTime.UtcNow).TotalMilliseconds;
            if (remaining <= 0) break;
            var token = CancellationTokenSource.CreateLinkedTokenSource(ct);
            token.CancelAfter(remaining);
            try
            {
                var result = await udp.ReceiveAsync(token.Token);
                var msg = Encoding.UTF8.GetString(result.Buffer);
                if (msg.StartsWith("MusicPlayer@"))
                {
                    var hostport = msg["MusicPlayer@".Length..];
                    if (hostport.Split(':') is [var ip, var port] && int.TryParse(port, out var p))
                    {
                        return $"http://{ip}:{p}";
                    }
                }
            }
            catch (OperationCanceledException)
            {
                break; // 超时
            }
        }
        return null;
    }

    /// <summary>获取对端设备信息（名称/IP/端口/平台），用于展示"已连接：设备名(ip)"。</summary>
    public async Task<LanPeerInfo?> GetPeerInfoAsync(string baseUrl, CancellationToken ct = default)
    {
        try
        {
            var bytes = await _http.GetByteArrayAsync($"{baseUrl}/hello", ct);
            return JsonSerializer.Deserialize(bytes, LanJsonContext.Default.LanPeerInfo);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>拉取 PC 清单。</summary>
    public async Task<LanManifestDto?> GetManifestAsync(string baseUrl, CancellationToken ct = default)
    {
        var bytes = await _http.GetByteArrayAsync($"{baseUrl}/manifest", ct);
        return JsonSerializer.Deserialize(bytes, LanJsonContext.Default.LanManifestDto);
    }

    /// <summary>发送本机清单，交换"双方缺什么/有什么"。</summary>
    public async Task<LanMergeResult> MergeAsync(string baseUrl, LanManifestDto mine, CancellationToken ct = default)
    {
        var body = JsonSerializer.SerializeToUtf8Bytes(mine, LanJsonContext.Default.LanManifestDto);
        var resp = await _http.PostAsync($"{baseUrl}/merge", new ByteArrayContent(body), ct);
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

    /// <summary>从 PC 下载音频字节（不落盘；Android 用 MediaStore 写公共目录，PC 用 DownloadToAsync 落盘）。</summary>
    public async Task<byte[]> DownloadBytesAsync(string baseUrl, string audioKey, CancellationToken ct = default)
        => await _http.GetByteArrayAsync($"{baseUrl}/file?action=download&a={Uri.EscapeDataString(audioKey)}", ct);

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

    /// <summary>上传字节（Android content:// 等需自读流时用，避免 File API）。</summary>
    public async Task<bool> UploadBytesAsync(string baseUrl, string audioKey, byte[] bytes, CancellationToken ct = default)
    {
        try
        {
            var resp = await _http.PostAsync($"{baseUrl}/file?action=upload&a={Uri.EscapeDataString(audioKey)}", new ByteArrayContent(bytes), ct);
            return resp.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>完整双向同步：交换清单 → 下载 PC 缺我这边的（存储到 mineDest）；上传 PC 缺的（@audio→FilePath）。</summary>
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

        // 1) 我缺的（PC 有、本地无）：下载
        foreach (var key in merge.MissingHere)
        {
            if (await DownloadToAsync(baseUrl, key, mineDestDir, ct)) downloaded++;
        }

        // 2) PC 缺的（我有、对方没有）：上传音频文件
        foreach (var key in merge.HaveHere)
        {
            if (localFileByAudioKey.TryGetValue(key, out var path) && File.Exists(path))
            {
                if (await UploadAsync(baseUrl, key, path, ct)) uploaded++;
            }
            else
            {
                duplicate++; // 元数据一致，无需传文件
            }
        }
        return new SyncSummary(downloaded, uploaded, duplicate);
    }
}
