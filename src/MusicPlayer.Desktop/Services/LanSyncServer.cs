using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using MusicPlayer.Core.Data;
using MusicPlayer.Core.Logging;
using MusicPlayer.Core.Online;

namespace MusicPlayer.Desktop.Services;

/// <summary>
/// PC 端局域网同步服务端：TCP 监听约定端口（普通权限可绑定，无 URL ACL）+ UDP 广播发现。
/// 用 TcpListener + 手写最小 HTTP，避免 HttpListener 需要管理员/URLACL（绿色软件原则）。
/// 双向传输：对端拉取 manifest，按 audio_key 判重，下载缺失的音频、上传对方缺失的。
/// </summary>
public sealed class LanSyncServer : IDisposable
{
    public const int Port = LanSyncProtocol.WebPort;

    private readonly SongRepo _songs;
    private readonly PlaylistRepo _playlists;
    private readonly CoverRepo _covers;
    private readonly Database _db;
    private readonly string _dataDir;
    private readonly SettingsRepo _settings;

    /// <summary>已交换信息的客户端（IP → 名称+时间）；仅"真正同步过"（/merge 换清单）才算连接，/hello 探测不算。</summary>
    private readonly ConcurrentDictionary<string, (string Name, DateTime Time)> _clients = new();

    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private UdpClient? _udp;

    public LanSyncServer(SongRepo songs, PlaylistRepo playlists, CoverRepo covers, Database db, string dataDir)
    {
        _songs = songs;
        _playlists = playlists;
        _covers = covers;
        _db = db;
        _dataDir = dataDir;
        _settings = new SettingsRepo(db);
    }

    public bool Running => _listener is not null;

    /// <summary>本次应用会话内同步过的客户端数量（用于设置页"已连接 N 台手机"；仅 /merge 换清单才算）。</summary>
    public int ConnectedClientCount => _clients.Count;

    /// <summary>同步过的客户端列表（展示用）："设备名（ip）"，无名称则仅 ip。</summary>
    public IReadOnlyList<string> ConnectedClients
        => _clients.Select(kv => kv.Value.Name.Length > 0 ? $"{kv.Value.Name}（{kv.Key}）" : kv.Key).ToList();

    private string? _accessKey;
    private string? _accessAddress;

    /// <summary>校验 key 持久化在 settings 表（key="pc_access_key"），电脑重启不变，故连接地址永久有效（无过期）。</summary>
    private const string AccessKeySetting = "pc_access_key";

    /// <summary>
    /// 返回当前可粘贴的连接地址（每行一个 http://ip:port?key=..，多个 IP 都列）。
    /// key 首次生成后存入数据库，之后（含重启）不变；手机记住后即可长期直连，无需重复粘贴。
    /// </summary>
    public string GetAccessAddress()
    {
        EnsureAccessKey();
        if (_accessAddress is null)
        {
            var ips = LanSyncProtocol.ResolveLocalIPv4All();
            _accessAddress = string.Join("\n", ips.Select(ip => $"http://{ip}:{Port}?key={_accessKey}"));
        }
        return _accessAddress;
    }

    /// <summary>从库读 key；无则生成并持久化（内存缓存，避免每次查库）。</summary>
    private void EnsureAccessKey()
    {
        if (!string.IsNullOrEmpty(_accessKey)) return;
        var saved = _settings.Get(AccessKeySetting);
        if (!string.IsNullOrEmpty(saved))
        {
            _accessKey = saved;
        }
        else
        {
            _accessKey = Guid.NewGuid().ToString("N")[..16];
            _settings.Set(AccessKeySetting, _accessKey);
        }
        _accessAddress = null; // key 可能变化（首次/重置），强制重建地址
    }

    /// <summary>校验请求 query：带 key 的必须匹配持久化的 key；不带 key（本地自动发现/扫描）一律放行。key 无过期。</summary>
    private bool ValidateAccess(string pathAndQuery)
    {
        var q = ParseQuery(pathAndQuery);
        if (!q.TryGetValue("key", out var key)) return true; // 无 key = 自动发现，放行
        EnsureAccessKey();
        return !string.IsNullOrEmpty(_accessKey) && key == _accessKey;
    }

    public void Start()
    {
        if (Running) return;
        _cts = new CancellationTokenSource();
        _listener = new TcpListener(IPAddress.Any, Port);
        _listener.Start();
        _ = Task.Run(() => AcceptLoop(_cts.Token));

        _udp = new UdpClient(AddressFamily.InterNetwork) { EnableBroadcast = true };
        _ = Task.Run(() => BroadcastLoop(_cts.Token));
    }

    public void Stop()
    {
        _cts?.Cancel();
        _udp?.Dispose();
        _listener?.Stop();
        _listener = null;
        _udp = null;
    }

    private async Task AcceptLoop(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && _listener is not null)
        {
            TcpClient client;
            try { client = await _listener.AcceptTcpClientAsync(ct); }
            catch { break; }
            _ = Task.Run(() => HandleClient(client), ct);
        }
    }

    private async Task HandleClient(TcpClient client)
    {
        try
        {
            await HandleClientInner(client);
        }
        catch (Exception ex)
        {
            Log.Error("LanSync HandleClient", ex);
        }
    }

    private async Task HandleClientInner(TcpClient client)
    {
        using (client)
        using (var stream = client.GetStream())
        {
            var req = await ReadRequest(stream);
            if (req is null) return;

            // 带校验 key 的请求（手动粘贴地址连接）必须匹配且未过期；本地自动发现不带 key 放行
            var accessOk = ValidateAccess(req.PathAndQuery);
            var clientIp = (client.Client.RemoteEndPoint as IPEndPoint)?.Address?.ToString();
            Log.Info($"LAN同步 req {req.Method} {req.Path} from {clientIp} hasKey={ParseQuery(req.PathAndQuery).TryGetValue("key", out _)} accessOk={accessOk}");
            if (!accessOk)
            {
                await WriteText(stream, 401, "key-invalid-or-expired");
                return;
            }

            var path = req.Path.Trim('/');
            if (path == "file") // 请求形如 /file?action=download&a=..，req.Path="/file"；此前 StartsWith("file/") 恒 false 导致下载全 404
            {
                await HandleFile(stream, req);
                return;
            }

            switch (path)
            {
                case "hello":
                    await WriteBytes(stream, 200, "application/json",
                        JsonSerializer.SerializeToUtf8Bytes(BuildPeerInfo(), LanJsonContext.Default.LanPeerInfo));
                    return;
                case "manifest":
                    await WriteBytes(stream, 200, "application/json",
                        JsonSerializer.SerializeToUtf8Bytes(BuildManifest(), LanJsonContext.Default.LanManifestDto));
                    return;
                case "merge":
                    var remote = JsonSerializer.Deserialize(req.Body, LanJsonContext.Default.LanManifestDto);
                    if (clientIp is not null) _clients[clientIp] = (remote?.DeviceName ?? "", DateTime.UtcNow);
                    var mergeResult = Merge(remote); // Merge 内已应用对端歌单
                    Log.Info($"LAN同步 /merge from {clientIp} device={remote?.DeviceName} songs={remote?.Songs.Count} playlists={remote?.Playlists.Count} -> haveHere={mergeResult.HaveHere.Count} missingHere={mergeResult.MissingHere.Count}");
                    await WriteBytes(stream, 200, "application/json",
                        JsonSerializer.SerializeToUtf8Bytes(mergeResult, LanJsonContext.Default.LanMergeResult));
                    return;
                default:
                    await WriteText(stream, 404, "not found");
                    return;
            }
        }
    }

    private async Task HandleFile(NetworkStream stream, HttpRequest req)
    {
        var query = ParseQuery(req.PathAndQuery);
        var key = query.TryGetValue("a", out var k) ? k : "";
        var action = query.TryGetValue("action", out var a) ? a : "";
        if (string.IsNullOrEmpty(key)) { Log.Info($"LAN同步 /file action={action} ?key -> 400 bad"); await WriteText(stream, 400, "bad"); return; }

        if (action == "download")
        {
            var song = _songs.GetByAudioKey(key);
            if (song is null || !File.Exists(song.FilePath))
            {
                Log.Info($"LAN同步 /file download key={key} -> 404 missing (song={song is not null}, fileExists={song is not null && File.Exists(song.FilePath)})");
                await WriteText(stream, 404, "missing");
                return;
            }
            var bytes = await File.ReadAllBytesAsync(song.FilePath);
            // 附带内容 SHA-256，供对端校验完整性
            Log.Info($"LAN同步 /file download key={key} title={song.DisplayTitle} bytes={bytes.Length}");
            await WriteBytes(stream, 200, "application/octet-stream", bytes,
                new Dictionary<string, string> { [LanSyncProtocol.ContentShaHeader] = LanSyncProtocol.Sha256Hex(bytes) });
        }
        else if (action == "upload")
        {
            var dir = Path.Combine(_dataDir, "sync");
            Directory.CreateDirectory(dir);
            // 服务端同样校验内容 hash：不匹配（损坏/被截断）则丢弃并报 400
            var expected = req.Headers.TryGetValue(LanSyncProtocol.ContentShaHeader, out var e) ? e : null;
            if (!string.IsNullOrEmpty(expected) &&
                !string.Equals(expected, LanSyncProtocol.Sha256Hex(req.Body), StringComparison.OrdinalIgnoreCase))
            {
                Log.Info($"LAN同步 /file upload key={key} -> 400 hash-mismatch bytes={req.Body.Length}");
                await WriteText(stream, 400, "hash-mismatch");
                return;
            }
            await File.WriteAllBytesAsync(Path.Combine(dir, key + ".audio"), req.Body);
            Log.Info($"LAN同步 /file upload key={key} bytes={req.Body.Length} -> 200 ok");
            await WriteText(stream, 200, "ok");
        }
        else
        {
            await WriteText(stream, 400, "bad");
        }
    }

    /// <summary>构建本机清单（含 audio_key 的歌曲、歌单、统计）。</summary>
    private LanManifestDto BuildManifest()
    {
        var manifest = new LanManifestDto();
        foreach (var s in _songs.All())
        {
            if (string.IsNullOrEmpty(s.AudioKey)) continue;
            manifest.Songs.Add(new LanSongDto
            {
                AudioKey = s.AudioKey, Title = s.DisplayTitle, Artist = s.DisplayArtist,
                Album = s.DisplayAlbum, SizeBytes = s.SizeBytes ?? 0
            });
        }
        foreach (var p in _playlists.All())
        {
            var item = new LanPlaylistDto { Name = p.Name };
            foreach (var song in _songs.GetByPlaylist(p.Id))
            {
                if (!string.IsNullOrEmpty(song.AudioKey)) item.AudioKeys.Add(song.AudioKey);
            }
            manifest.Playlists.Add(item);
        }
        foreach (var s in _songs.All())
        {
            if (s.AudioKey is { Length: > 0 } && s.PlayCount > 0)
            {
                manifest.Stats.Songs.Add(new LanSongStatDto
                { AudioKey = s.AudioKey, PlayCount = s.PlayCount, PlayMs = s.TotalPlayMs });
            }
        }
        return manifest;
    }

    private LanMergeResult Merge(LanManifestDto? remote)
    {
        var result = new LanMergeResult();
        if (remote is null) return result;
        var localKeys = _songs.All().Where(s => s.AudioKey.Length > 0).Select(s => s.AudioKey).ToHashSet();
        result.HaveHere = localKeys.ToList();
        foreach (var r in remote.Songs)
        {
            if (!localKeys.Contains(r.AudioKey)) result.MissingHere.Add(r.AudioKey);
        }

        // 双向歌单：把手机的歌单按名称合并进 PC（audioKey 在本机存在的才映射）
        PlaylistSync.Apply(remote, _playlists, _songs);

        return result;
    }

    private async Task WriteText(NetworkStream stream, int status, string text)
        => await WriteBytes(stream, status, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes(text));

    private static async Task WriteBytes(NetworkStream stream, int status, string contentType, byte[] body,
        IReadOnlyDictionary<string, string>? extraHeaders = null)
    {
        var head = new StringBuilder()
            .Append($"HTTP/1.1 {status} {(status == 200 ? "OK" : "Error")}\r\n")
            .Append($"Content-Type: {contentType}\r\n")
            .Append($"Content-Length: {body.Length}\r\n");
        if (extraHeaders is not null)
        {
            foreach (var kv in extraHeaders)
                head.Append($"{kv.Key}: {kv.Value}\r\n");
        }
        head.Append("Connection: close\r\n\r\n");
        var headBytes = Encoding.ASCII.GetBytes(head.ToString());
        await stream.WriteAsync(headBytes);
        if (body.Length > 0) await stream.WriteAsync(body);
        await stream.FlushAsync();
    }

    private static async Task<HttpRequest?> ReadRequest(NetworkStream stream)
    {
        using var buffer = new MemoryStream();
        var one = new byte[1];
        var headerEnd = -1;
        // 读到 \r\n\r\n 为止（请求头）
        while (buffer.Length < 64 * 1024)
        {
            var n = await stream.ReadAsync(one, 0, 1);
            if (n == 0) return null;
            buffer.WriteByte(one[0]);
            var text = Encoding.ASCII.GetString(buffer.ToArray());
            headerEnd = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
            if (headerEnd >= 0) break;
        }
        if (headerEnd < 0) return null;

        var headerText = Encoding.ASCII.GetString(buffer.ToArray(), 0, headerEnd);
        var lines = headerText.Split("\r\n");
        var requestLine = lines[0].Split(' ');
        var method = requestLine[0];
        var pathAndQuery = requestLine.Length > 1 ? requestLine[1] : "/";

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var contentLength = 0;
        foreach (var line in lines.Skip(1))
        {
            var idx = line.IndexOf(':');
            if (idx <= 0) continue;
            var name = line[..idx].Trim();
            var value = line[(idx + 1)..].Trim();
            headers[name] = value;
            if (name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
            {
                int.TryParse(value, out contentLength);
            }
        }

        // 读取 body（Content-Length 字节）
        var body = new byte[contentLength];
        var read = 0;
        while (read < contentLength)
        {
            var n = await stream.ReadAsync(body, read, contentLength - read);
            if (n == 0) break;
            read += n;
        }

        var path = pathAndQuery.Split('?')[0];
        return new HttpRequest(method, path, pathAndQuery, body, headers);
    }

    private static Dictionary<string, string> ParseQuery(string pathAndQuery)
    {
        var dict = new Dictionary<string, string>();
        var qIdx = pathAndQuery.IndexOf('?');
        if (qIdx < 0) return dict;
        foreach (var part in pathAndQuery[(qIdx + 1)..].Split('&'))
        {
            var kv = part.Split('=', 2);
            if (kv.Length == 2) dict[Uri.UnescapeDataString(kv[0])] = Uri.UnescapeDataString(kv[1]);
        }
        return dict;
    }

    private async Task BroadcastLoop(CancellationToken ct)
    {
        var localIp = GetLocalIpv4();
        var msg = Encoding.UTF8.GetBytes($"{LanSyncProtocol.BroadcastPrefix}{localIp}:{Port}");
        while (!ct.IsCancellationRequested && _udp is not null)
        {
            try { _udp.Send(msg, msg.Length, new IPEndPoint(IPAddress.Broadcast, LanSyncProtocol.DiscoverPort)); }
            catch (Exception ex) { Log.Error("LanSync Broadcast", ex); }
            try { await Task.Delay(1000, ct); } catch { break; } // 1s 广播，匹配客户端监听窗口，保证发现稳定
        }
    }

    /// <summary>构建设备信息（供对端展示"已连接：名称(ip)"）。</summary>
    private LanPeerInfo BuildPeerInfo()
        => new()
        {
            Name = Environment.MachineName,
            Ip = GetLocalIpv4(),
            Port = Port,
            Platform = "PC"
        };

    private static string GetLocalIpv4()
        // 多网卡时 Dns 常回 VPN/虚拟网的 172.x 等错误网段；用与客户端一致的"优先私有网段"解析
        => LanSyncProtocol.ResolveLocalIPv4() ?? "127.0.0.1";

    private sealed record HttpRequest(string Method, string Path, string PathAndQuery, byte[] Body, IReadOnlyDictionary<string, string> Headers);

    public void Dispose() => Stop();
}
