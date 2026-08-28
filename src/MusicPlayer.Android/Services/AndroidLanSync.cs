using System.Globalization;
using Android.Content;
using Android.Net;
using MusicPlayer.Core.Data;
using MusicPlayer.Core.Models;
using MusicPlayer.Core.Online;

namespace MusicPlayer.Android.Services;

/// <summary>
/// 局域网同步的 Android 客户端实现：发现 PC（UDP 广播）→ 拉取/上传 manifest → 按 audio_key 双向传音频。
/// - 下载：存到应用私有 {appData}/sync（待扫描导入 SAF 目录）
/// - 上传：本地 content:// 音频用 ContentResolver 读出再上传
/// 状态持久化到 settings（lan_sync_enabled），发现失败/放行失败记为未启用。
/// </summary>
public sealed class AndroidLanSync : ILanSync
{
    private readonly Context _context;
    private readonly SongRepo _songs;
    private readonly PlaylistRepo _playlists;
    private readonly Database _db;
    private readonly SettingsRepo _settings;
    private readonly string _appData;
    private readonly LanSyncClient _client = new();

    private readonly SyncLogRepo _syncLog;

    public AndroidLanSync(Context context, SongRepo songs, PlaylistRepo playlists, Database db, SettingsRepo settings, string appData, SyncLogRepo syncLog)
    {
        _context = context;
        _songs = songs;
        _playlists = playlists;
        _db = db;
        _settings = settings;
        _appData = appData;
        _syncLog = syncLog;
    }

    public bool RuleExists() => _settings.Get("lan_sync_enabled") == "1";

    /// <summary>对端描述：所连的电脑（设置页"已连接"）。空表示本次尚未连接成功。</summary>
    public string PeerSummary => _settings.Get("lan_peer") ?? "";

    /// <summary>是否记住了一条可复用的连接（上次成功连接的电脑）。</summary>
    public bool HasMemory => _settings.Get("lan_remembered") is { Length: > 0 };

    /// <summary>立即再同步一次：优先复用记忆连接，其次广播发现。</summary>
    public bool TrySyncNow()
    {
        _ = Task.Run(async () =>
        {
            try
            {
                var baseUrl = await TryRememberedAsync();
                if (baseUrl is null)
                {
                    _client.ClearAccessKey();
                    baseUrl = await _client.DiscoverAsync(4000, allowScan: false);
                }
                if (baseUrl is null)
                {
                    SyncStateChanged?.Invoke(false, "未能连接已记住的电脑：广播也不可达，可点「粘贴连接」");
                    return;
                }
                var ok = await SyncOnce(baseUrl);
                _settings.Set("lan_sync_enabled", ok ? "1" : "0");
                SyncStateChanged?.Invoke(ok, ok ? "同步完成" : "同步失败，请重试");
            }
            catch (Exception ex)
            {
                MusicPlayer.Core.Logging.Log.Error("LanSync sync-now", ex);
                SyncStateChanged?.Invoke(false, "同步异常：" + ex.Message);
            }
        });
        return true;
    }

    /// <summary>清除记忆的连接（地址/key/对端显示名）并停用。</summary>
    public void ForgetMemory()
    {
        _settings.Set("lan_remembered", "");
        _settings.Set("lan_remembered_key", "");
        _settings.Set("lan_remembered_exp", "0");
        _settings.Set("lan_peer", "");
        _settings.Set("lan_sync_enabled", "0");
    }

    /// <summary>优先复用记忆的连接：key 未过期带 key、过期或失效则退化为无 key（服务端放行无 key），尽力直连。</summary>
    private async Task<string?> TryRememberedAsync()
    {
        var baseUrl = _settings.Get("lan_remembered");
        if (string.IsNullOrEmpty(baseUrl)) return null;
        var key = _settings.Get("lan_remembered_key") ?? "";
        var exp = long.TryParse(_settings.Get("lan_remembered_exp"), out var e) ? e : 0;
        // key 不在有效期内 → 清掉，改用无 key（服务端对无 key 一律放行，广播/扫描连接即如此）
        _client.SetAccessKey(exp > DateTimeOffset.UtcNow.ToUnixTimeSeconds() ? key : "", exp);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var (peer, _) = await _client.ProbePeerAsync(baseUrl, cts.Token);
        if (peer is null)
        {
            _client.ClearAccessKey();
            return null;
        }
        return baseUrl;
    }

    /// <summary>记录一条成功连接以便下次免广播直连（空 key 记 exp=0，表示无需校验）。</summary>
    private void RememberConnection(string baseUrl, string key, long exp, LanPeerInfo? peer)
    {
        _settings.Set("lan_remembered", baseUrl);
        _settings.Set("lan_remembered_key", key);
        _settings.Set("lan_remembered_exp", exp.ToString(CultureInfo.InvariantCulture));
        if (peer is not null)
        {
            _settings.Set("lan_peer", $"{peer.Name}（{peer.Ip}:{peer.Port}）");
        }
    }

    /// <summary>手机端不生成连接地址，只粘贴电脑端复制的地址。</summary>
    public string AccessAddress => "";

    /// <summary>同步状态发生变化时通知（UI 线程刷新设置页状态）。</summary>
    public event Action<bool, string>? SyncStateChanged;

    public bool TryEnable(bool allowScan = false)
    {
        // 后台异步执行（记忆→发现 + 同步），避免阻塞主线程导致 ANR；立即返回表示"已触发"
        _ = Task.Run(async () =>
        {
            try
            {
                var baseUrl = await TryRememberedAsync(); // 优先复用已记住的连接（未过期）
                if (baseUrl is null)
                {
                    _client.ClearAccessKey(); // 自动发现/扫描不携带手动 key
                    baseUrl = await _client.DiscoverAsync(4000, allowScan);
                }
                if (baseUrl is null)
                {
                    _settings.Set("lan_sync_enabled", "0");
                    var ipInfo = LanSyncClient.DescribeLocalIPv4(); // 展示本机 IP，便于判断是否用了对的网段
                    var msg = allowScan
                        ? $"扫描本网段未发现电脑（{ipInfo}）"
                        : $"未发现电脑（广播不可达，{ipInfo}）";
                    _syncLog.Add("", "", null, "", "fail", msg);
                    SyncStateChanged?.Invoke(false, allowScan
                        ? $"扫描后仍未发现电脑：{ipInfo}。请确认电脑已开启同步且与本机同一 WiFi"
                        : $"未发现电脑：{ipInfo}。请确认电脑端已开启同步并连同一 WiFi；仍失败可能是 AP/客户端隔离阻挡广播，可点「扫描连接」");
                    return;
                }
                var peer = await _client.GetPeerInfoAsync(baseUrl);
                var ok = await SyncOnce(baseUrl);
                // 成功才记忆：广播/扫描发现无 key → 记空 key（exp=0），下次免广播直连
                var hadKey = _client.AccessKey.Length > 0;
                RememberConnection(baseUrl, _client.AccessKey, hadKey ? _client.AccessExpiresAt : 0, peer);
                _settings.Set("lan_sync_enabled", ok ? "1" : "0");
                _syncLog.Add(peer?.Name ?? "", peer?.Ip ?? "", peer?.Port, peer?.Platform ?? "PC", ok ? "success" : "fail",
                    ok ? "同步完成" : "同步失败");
                SyncStateChanged?.Invoke(ok,
                    ok && peer is not null ? $"连接成功：{peer.Name}（{peer.Ip}:{peer.Port}），同步完成"
                    : ok ? "同步完成：已与电脑互通" : "同步失败，请重试");
            }
            catch (Exception ex)
            {
                MusicPlayer.Core.Logging.Log.Error("LanSync enable", ex);
                SyncStateChanged?.Invoke(false, "同步异常：" + ex.Message);
            }
        });
        return true;
    }

    public bool TryDisable()
    {
        _settings.Set("lan_sync_enabled", "0");
        return true;
    }

    /// <summary>
    /// 按粘贴的连接地址连接：解析多个 → 逐个 1s 超时探测 /hello（带 key）→ 取首个有效 → 同步。
    /// 丢弃无响应的地址；保存首个有效并持久化 lan_peer。
    /// </summary>
    public bool TryConnectByAddress(string address)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                var candidates = LanSyncProtocol.ParseAccessAddresses(address);
                if (candidates.Count == 0)
                {
                    _settings.Set("lan_sync_enabled", "0");
                    _syncLog.Add("", "", null, "", "fail", "粘贴地址无效：未识别到带 key 的连接地址");
                    SyncStateChanged?.Invoke(false, "粘贴的地址无效：需形如 http://ip:52301?key=..&exp=.. 且带校验 key");
                    return;
                }

                // 逐个探测（5s 超时，充分给首次连接/手写 HTTP 服务器时间），取第一个有效
                LanSyncProtocol.LanAccessAddress? valid = null;
                string? lastError = null;
                foreach (var cand in candidates)
                {
                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                    _client.SetAccessKey(cand.Key, cand.ExpiresAt);
                    var (peer, err) = await _client.ProbePeerAsync(cand.BaseUrl, cts.Token);
                    if (peer is not null) { valid = cand; break; }
                    lastError = err ?? "无响应";
                }

                if (valid is null)
                {
                    _settings.Set("lan_sync_enabled", "0");
                    _syncLog.Add("", "", null, "", "fail", $"粘贴地址均无响应：{lastError}");
                    SyncStateChanged?.Invoke(false,
                        $"粘贴的地址都连不上：{lastError}。请确认电脑端已开启局域网同步；若地址是 30 分钟前复制的需重新复制（key 会过期）");
                    return;
                }

                // 用有效地址同步（key 已设置）
                var peer2 = await _client.GetPeerInfoAsync(valid.BaseUrl);
                var ok = await SyncOnce(valid.BaseUrl);
                _settings.Set("lan_sync_enabled", ok ? "1" : "0");
                if (ok)
                {
                    RememberConnection(valid.BaseUrl, valid.Key, valid.ExpiresAt, peer2); // 记住这条有效连接
                }
                _syncLog.Add(peer2?.Name ?? "", peer2?.Ip ?? "", peer2?.Port, peer2?.Platform ?? "PC", ok ? "success" : "fail",
                    ok ? "连接成功（粘贴地址）：" + peer2?.Name : "同步失败（粘贴地址）");
                SyncStateChanged?.Invoke(ok,
                    ok && peer2 is not null ? $"连接成功：{peer2.Name}（{peer2.Ip}:{peer2.Port}），同步完成"
                    : ok ? "连接成功，已与电脑互通" : "同步失败，请重试");
            }
            catch (Exception ex)
            {
                MusicPlayer.Core.Logging.Log.Error("LanSync paste", ex);
                SyncStateChanged?.Invoke(false, "粘贴连接异常：" + ex.Message);
            }
        });
        return true;
    }

    /// <summary>完整双向同步：merge → 下载 PC 有、本地无的（HaveHere，登记进媒体库）；上传 PC 缺、本地有的（MissingHere）；再合并双向歌单。</summary>
    private async Task<bool> SyncOnce(string baseUrl)
    {
        try
        {
            var mine = BuildLocalManifest();
            var merge = await _client.MergeAsync(baseUrl, mine);

            // 拉 PC 清单（歌曲元数据 + 歌单），供下载入库与歌单合并
            var pc = await _client.GetManifestAsync(baseUrl);
            var metaByKey = pc is null
                ? new Dictionary<string, LanSongDto>()
                : pc.Songs.Where(s => s.AudioKey.Length > 0).ToDictionary(s => s.AudioKey, s => s, StringComparer.Ordinal);

            // 本地已有 audio_key（下载去重）
            var localKeys = _songs.All().Where(s => s.AudioKey.Length > 0).Select(s => s.AudioKey).ToHashSet();

            // 1) PC 有、本地没有（HaveHere）：下载音频存到公共 Download/MusicPlayer（用户可见），并登记进媒体库
            foreach (var key in merge.HaveHere)
            {
                if (localKeys.Contains(key)) continue; // 已在本地，跳过
                try
                {
                    var bytes = await _client.DownloadBytesAsync(baseUrl, key);
                    if (bytes.Length > 0)
                    {
                        var uri = SaveToPublicDownload(key + ".audio", bytes);
                        if (uri is not null)
                        {
                            metaByKey.TryGetValue(key, out var meta);
                            UpsertDownloadedSong(key, uri, meta);
                        }
                    }
                }
                catch { /* 单曲失败跳过 */ }
            }

            // 2) PC 缺、本地有（MissingHere）：上传音频文件（content:// 用 ContentResolver 读；普通文件用 File）
            foreach (var key in merge.MissingHere)
            {
                if (_songs.GetByAudioKey(key) is not { } song) continue;
                var raw = song.FilePath;
                if (raw.StartsWith("content:", StringComparison.OrdinalIgnoreCase))
                {
                    var bytes = ReadContentBytes(raw);
                    if (bytes.Length > 0) await _client.UploadBytesAsync(baseUrl, key, bytes);
                }
                else if (File.Exists(raw))
                {
                    await _client.UploadAsync(baseUrl, key, raw);
                }
            }

            // 3) 双向歌单：把 PC 歌单按名称合并到本地
            if (pc is not null)
            {
                PlaylistSync.Apply(pc, _playlists, _songs);
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    private LanManifestDto BuildLocalManifest()
    {
        var manifest = new LanManifestDto
        {
            // 带上设备名，供 PC 端"已连接"展示"手机名（ip）"
            DeviceName = DeviceName()
        };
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
        return manifest;
    }

    /// <summary>取 Android 设备名（厂商+型号），供 PC 端展示"已连接：名称(ip)"。</summary>
    private static string DeviceName()
    {
        var m = global::Android.OS.Build.Manufacturer;
        var model = global::Android.OS.Build.Model;
        var name = string.IsNullOrWhiteSpace(m) ? model : $"{m} {model}";
        return string.IsNullOrWhiteSpace(name) ? "Android 手机" : name;
    }

    /// <summary>用 MediaStore.Downloads 把音频写入公共目录 Download/MusicPlayer（Android 10+ 无需存储权限，用户可见）。返回 content:// URI（失败 null）。</summary>
    private string? SaveToPublicDownload(string fileName, byte[] bytes)
    {
        var resolver = _context.ContentResolver!;
        var values = new global::Android.Content.ContentValues();
        values.Put(global::Android.Provider.MediaStore.IMediaColumns.DisplayName, fileName);
        values.Put(global::Android.Provider.MediaStore.IMediaColumns.MimeType, "audio/*");
        values.Put(global::Android.Provider.MediaStore.IMediaColumns.RelativePath, global::Android.OS.Environment.DirectoryDownloads + "/MusicPlayer");

        var itemUri = resolver.Insert(global::Android.Provider.MediaStore.Downloads.ExternalContentUri, values);
        if (itemUri is null) return null;
        try
        {
            using var os = resolver.OpenOutputStream(itemUri)!;
            os.Write(bytes, 0, bytes.Length);
            return itemUri.ToString();
        }
        catch
        {
            resolver.Delete(itemUri, null, null); // 失败回滚
            return null;
        }
    }

    /// <summary>把下载的歌登记进媒体库（Title/Artist 用 PC 清单元数据，缺失用 audioKey 兜底），使同步后即出现在「媒体库」。</summary>
    private void UpsertDownloadedSong(string key, string contentUri, LanSongDto? meta)
    {
        if (_songs.GetByAudioKey(key) is not null) return; // 已登记
        _songs.Upsert(new Song
        {
            FilePath = contentUri,
            AudioKey = key,
            Title = string.IsNullOrWhiteSpace(meta?.Title) ? key : meta!.Title, // 无标题显示 key，避免 content:// URI 被截成乱码
            Artist = meta?.Artist ?? "",
            Album = meta?.Album ?? "",
            Format = "audio", // .audio 无真实扩展名；播放/标签读取都走 content://，不依赖扩展名
            SizeBytes = meta?.SizeBytes,
            AddedAt = DateTime.UtcNow
        });
    }

    private byte[] ReadContentBytes(string contentUri)
    {
        try
        {
            using var input = _context.ContentResolver!.OpenInputStream(global::Android.Net.Uri.Parse(contentUri)!)!;
            using var ms = new MemoryStream();
            input.CopyTo(ms);
            return ms.ToArray();
        }
        catch
        {
            return [];
        }
    }
}
