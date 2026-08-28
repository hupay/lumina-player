using Android.Content;
using Android.Net;
using MusicPlayer.Core.Data;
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

    /// <summary>手机端不生成连接地址，只粘贴电脑端复制的地址。</summary>
    public string AccessAddress => "";

    /// <summary>同步状态发生变化时通知（UI 线程刷新设置页状态）。</summary>
    public event Action<bool, string>? SyncStateChanged;

    public bool TryEnable(bool allowScan = false)
    {
        // 后台异步执行（发现 + 同步），避免阻塞主线程导致 ANR；立即返回表示"已触发"
        _ = Task.Run(async () =>
        {
            try
            {
                _client.ClearAccessKey(); // 自动发现不携带手动 key
                var baseUrl = await _client.DiscoverAsync(4000, allowScan);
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
                // 拉取设备信息并持久化（设置页显示"已连接：名称(ip)"）
                var peer = await _client.GetPeerInfoAsync(baseUrl);
                if (peer is not null)
                {
                    _settings.Set("lan_peer", $"{peer.Name}（{peer.Ip}:{peer.Port}）");
                }
                var ok = await SyncOnce(baseUrl);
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

                // 逐个探测，1s 超时丢弃，取第一个有效
                LanSyncProtocol.LanAccessAddress? valid = null;
                foreach (var cand in candidates)
                {
                    try
                    {
                        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(1));
                        _client.SetAccessKey(cand.Key, cand.ExpiresAt);
                        var peer = await _client.GetPeerInfoAsync(cand.BaseUrl, cts.Token);
                        if (peer is not null) { valid = cand; break; }
                    }
                    catch { /* 超时/失败 → 丢弃该地址 */ }
                }

                if (valid is null)
                {
                    _settings.Set("lan_sync_enabled", "0");
                    _syncLog.Add("", "", null, "", "fail", "粘贴的地址均无响应");
                    SyncStateChanged?.Invoke(false, "粘贴的地址都无响应：请确认电脑端已开启局域网同步，且地址在 30 分钟内有效");
                    return;
                }

                // 用有效地址同步（key 已设置）
                var peer2 = await _client.GetPeerInfoAsync(valid.BaseUrl);
                if (peer2 is not null)
                {
                    _settings.Set("lan_peer", $"{peer2.Name}（{peer2.Ip}:{peer2.Port}）");
                }
                var ok = await SyncOnce(valid.BaseUrl);
                _settings.Set("lan_sync_enabled", ok ? "1" : "0");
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

    /// <summary>完整双向同步：拉取 PC 清单 → merge → 下载缺失音频到 sync 目录；上传 PC 缺的本地音频（content:// 读取）。</summary>
    private async Task<bool> SyncOnce(string baseUrl)
    {
        try
        {
            var mine = BuildLocalManifest();
            var merge = await _client.MergeAsync(baseUrl, mine);

            // 1) 本机缺的（PC 有）：下载音频存到公共 Download/MusicPlayer（用户可见，MediaStore 写入）
            foreach (var key in merge.MissingHere)
            {
                try
                {
                    var bytes = await _client.DownloadBytesAsync(baseUrl, key);
                    if (bytes.Length > 0)
                    {
                        SaveToPublicDownload(key + ".audio", bytes);
                    }
                }
                catch { /* 单曲失败跳过 */ }
            }

            // 2) PC 缺的（我有）：上传音频文件（content:// 用 ContentResolver 读；普通文件用 File）
            foreach (var key in merge.HaveHere)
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

    /// <summary>用 MediaStore.Downloads 把音频写入公共目录 Download/MusicPlayer（Android 10+ 无需存储权限，用户可见）。</summary>
    private void SaveToPublicDownload(string fileName, byte[] bytes)
    {
        var resolver = _context.ContentResolver!;
        var values = new global::Android.Content.ContentValues();
        values.Put(global::Android.Provider.MediaStore.IMediaColumns.DisplayName, fileName);
        values.Put(global::Android.Provider.MediaStore.IMediaColumns.MimeType, "audio/*");
        values.Put(global::Android.Provider.MediaStore.IMediaColumns.RelativePath, global::Android.OS.Environment.DirectoryDownloads + "/MusicPlayer");

        var itemUri = resolver.Insert(global::Android.Provider.MediaStore.Downloads.ExternalContentUri, values);
        if (itemUri is null) return;
        try
        {
            using var os = resolver.OpenOutputStream(itemUri)!;
            os.Write(bytes, 0, bytes.Length);
        }
        catch
        {
            resolver.Delete(itemUri, null, null); // 失败回滚
        }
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
