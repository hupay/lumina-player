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

    /// <summary>最近连过的客户端（IP → 最后心跳）；仅用于展示"已连接 N 台手机"。</summary>
    private readonly ConcurrentDictionary<string, DateTime> _clients = new();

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
    }

    public bool Running => _listener is not null;

    /// <summary>本次应用会话内连过的客户端数量（用于设置页"已连接 N 台手机"）。</summary>
    public int ConnectedClientCount => _clients.Count;

    /// <summary>连过的客户端 IP 列表（展示用）。</summary>
    public IReadOnlyList<string> ConnectedClientIps => _clients.Keys.ToList();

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
            // 记录连上来的客户端（IP 级），供设置页展示"已连接 N 台手机"
            if (client.Client.RemoteEndPoint is IPEndPoint ep)
            {
                _clients[ep.Address.ToString()] = DateTime.UtcNow;
            }

            var req = await ReadRequest(stream);
            if (req is null) return;

            var path = req.Path.Trim('/');
            if (path.StartsWith("file/"))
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
                    await WriteBytes(stream, 200, "application/json",
                        JsonSerializer.SerializeToUtf8Bytes(Merge(remote), LanJsonContext.Default.LanMergeResult));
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
        if (string.IsNullOrEmpty(key)) { await WriteText(stream, 400, "bad"); return; }

        if (action == "download")
        {
            var song = _songs.GetByAudioKey(key);
            if (song is null || !File.Exists(song.FilePath))
            {
                await WriteText(stream, 404, "missing");
                return;
            }
            var bytes = await File.ReadAllBytesAsync(song.FilePath);
            await WriteBytes(stream, 200, "application/octet-stream", bytes);
        }
        else if (action == "upload")
        {
            var dir = Path.Combine(_dataDir, "sync");
            Directory.CreateDirectory(dir);
            await File.WriteAllBytesAsync(Path.Combine(dir, key + ".audio"), req.Body);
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
        return result;
    }

    private async Task WriteText(NetworkStream stream, int status, string text)
        => await WriteBytes(stream, status, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes(text));

    private static async Task WriteBytes(NetworkStream stream, int status, string contentType, byte[] body)
    {
        var header = $"HTTP/1.1 {status} {(status == 200 ? "OK" : "Error")}\r\n" +
                     $"Content-Type: {contentType}\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n";
        var headBytes = Encoding.ASCII.GetBytes(header);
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

        var contentLength = 0;
        foreach (var line in lines.Skip(1))
        {
            if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
            {
                int.TryParse(line.Split(':')[1].Trim(), out contentLength);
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
        return new HttpRequest(method, path, pathAndQuery, body);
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
            try { await Task.Delay(3000, ct); } catch { break; }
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
    {
        try
        {
            foreach (var addr in Dns.GetHostAddresses(Dns.GetHostName()))
            {
                if (addr.AddressFamily == AddressFamily.InterNetwork) return addr.ToString();
            }
        }
        catch { }
        return "127.0.0.1";
    }

    private sealed record HttpRequest(string Method, string Path, string PathAndQuery, byte[] Body);

    public void Dispose() => Stop();
}
