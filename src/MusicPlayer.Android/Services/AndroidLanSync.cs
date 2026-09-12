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
    private int _syncing; // 0=空闲，1=同步中（防重复触发，点2：同步中不再执行）
    private readonly LyricsRepo _lyrics;
    private readonly CoverRepo _covers;

    private readonly SyncLogRepo _syncLog;

    public AndroidLanSync(Context context, SongRepo songs, PlaylistRepo playlists, Database db, SettingsRepo settings, string appData, SyncLogRepo syncLog, LyricsRepo lyrics, CoverRepo covers)
    {
        _context = context;
        _songs = songs;
        _playlists = playlists;
        _db = db;
        _settings = settings;
        _appData = appData;
        _syncLog = syncLog;
        _lyrics = lyrics;
        _covers = covers;
    }

    public bool RuleExists() => _settings.Get("lan_sync_enabled") == "1";

    /// <summary>对端描述：所连的电脑（设置页"已连接"）。空表示本次尚未连接成功。</summary>
    public string PeerSummary => _settings.Get("lan_peer") ?? "";

    /// <summary>是否记住了一条可复用的连接（上次成功连接的电脑）。</summary>
    public bool HasMemory => _settings.Get("lan_remembered") is { Length: > 0 };

    /// <summary>立即再同步一次：优先复用记忆连接，其次广播发现。</summary>
    public bool TrySyncNow()
    {
        if (!TryBeginSync())
        {
            SyncStateChanged?.Invoke(false, "正在同步中，请稍候…");
            return true; // 防重复（点2）
        }
        _ = Task.Run(async () =>
        {
            try
            {
                var baseUrl = await TryRememberedAsync();
                if (baseUrl is null)
                {
                    _client.ClearAccessKey();
                    baseUrl = await _client.DiscoverAsync(4000);
                }
                if (baseUrl is null)
                {
                    SyncStateChanged?.Invoke(false, "未能连接已记住的电脑：广播也不可达，可点「粘贴连接」");
                    return;
                }
                var (ok, summary) = await SyncOnce(baseUrl);
                _settings.Set("lan_sync_enabled", ok ? "1" : "0");
                SyncStateChanged?.Invoke(ok, ok ? summary : "同步失败，请重试");
            }
            catch (Exception ex)
            {
                MusicPlayer.Core.Logging.Log.Error("LanSync sync-now", ex);
                SyncStateChanged?.Invoke(false, "同步异常：" + ex.Message);
            }
            finally { EndSync(); }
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

    /// <summary>优先复用记忆的连接：key 已持久化、永久有效，记住即带 key 直连；不可达返回 null。</summary>
    private async Task<string?> TryRememberedAsync()
    {
        var baseUrl = _settings.Get("lan_remembered");
        if (string.IsNullOrEmpty(baseUrl)) return null;
        var key = _settings.Get("lan_remembered_key") ?? "";
        // 服务端 key 已持久化（无过期），只要记住就带 key；空 key 走无 key（广播发现）——服务端对无 key 也放行
        _client.SetAccessKey(key, 0);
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

    /// <summary>同步/清理进度（阶段名, 当前, 总数），供 UI 进度条；在后台线程触发，UI 侧 marshal。</summary>
    public event Action<string, int, int>? Progress;

    private void ReportProgress(string stage, int current, int total) => Progress?.Invoke(stage, current, total);

    /// <summary>尝试进入同步：仅当空闲时返回 true（防止同步中重复执行，点2）。</summary>
    private bool TryBeginSync() => Interlocked.CompareExchange(ref _syncing, 1, 0) == 0;

    /// <summary>结束同步，释放占用。</summary>
    private void EndSync() => Interlocked.Exchange(ref _syncing, 0);

    public bool TryEnable()
    {
        if (!TryBeginSync())
        {
            SyncStateChanged?.Invoke(false, "正在同步中，请稍候…");
            return true; // 已触发过，勿重复执行（点2）
        }
        // 后台异步执行（记忆→广播发现 + 同步），避免阻塞主线程导致 ANR；立即返回表示"已触发"
        _ = Task.Run(async () =>
        {
            try
            {
                var baseUrl = await TryRememberedAsync(); // 优先复用已记住的连接（未过期）
                if (baseUrl is null)
                {
                    _client.ClearAccessKey(); // 自动广播发现不携带手动 key
                    baseUrl = await _client.DiscoverAsync(4000);
                }
                if (baseUrl is null)
                {
                    _settings.Set("lan_sync_enabled", "0");
                    var ipInfo = LanSyncClient.DescribeLocalIPv4(); // 展示本机 IP，便于判断是否用了对的网段
                    var msg = $"未发现电脑（广播不可达，{ipInfo}）";
                    _syncLog.Add("", "", null, "", "fail", msg);
                    SyncStateChanged?.Invoke(false,
                        $"未发现电脑：{ipInfo}。请确认电脑端已开启同步并连同一 WiFi；广播不可达（AP/客户端隔离）时请在电脑端复制连接地址，粘贴到下方连接");
                    return;
                }
                var peer = await _client.GetPeerInfoAsync(baseUrl);
                var (ok, summary) = await SyncOnce(baseUrl);
                // 成功才记忆：广播/扫描发现无 key → 记空 key（exp=0），下次免广播直连
                var hadKey = _client.AccessKey.Length > 0;
                RememberConnection(baseUrl, _client.AccessKey, hadKey ? _client.AccessExpiresAt : 0, peer);
                _settings.Set("lan_sync_enabled", ok ? "1" : "0");
                _syncLog.Add(peer?.Name ?? "", peer?.Ip ?? "", peer?.Port, peer?.Platform ?? "PC", ok ? "success" : "fail",
                    ok ? summary : "同步失败");
                SyncStateChanged?.Invoke(ok,
                    ok && peer is not null ? $"连接成功：{peer.Name}（{peer.Ip}:{peer.Port}），{summary}"
                    : ok ? summary : "同步失败，请重试");
            }
            catch (Exception ex)
            {
                MusicPlayer.Core.Logging.Log.Error("LanSync enable", ex);
                SyncStateChanged?.Invoke(false, "同步异常：" + ex.Message);
            }
            finally { EndSync(); }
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
        if (!TryBeginSync())
        {
            SyncStateChanged?.Invoke(false, "正在同步中，请稍候…");
            return true; // 防重复（点2）
        }
        _ = Task.Run(async () =>
        {
            try
            {
                var candidates = LanSyncProtocol.ParseAccessAddresses(address);
                if (candidates.Count == 0)
                {
                    _settings.Set("lan_sync_enabled", "0");
                    _syncLog.Add("", "", null, "", "fail", "粘贴地址无效：未识别到带 key 的连接地址");
                    SyncStateChanged?.Invoke(false, "粘贴的地址无效：需形如 http://ip:52301?key=.. 且带校验 key");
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
                        $"粘贴的地址都连不上：{lastError}。请确认电脑端已开启局域网同步（key 已持久化，复制一次可长期使用）");
                    return;
                }

                // 用有效地址同步（key 已设置）
                var peer2 = await _client.GetPeerInfoAsync(valid.BaseUrl);
                var (ok, summary) = await SyncOnce(valid.BaseUrl);
                _settings.Set("lan_sync_enabled", ok ? "1" : "0");
                if (ok)
                {
                    RememberConnection(valid.BaseUrl, valid.Key, valid.ExpiresAt, peer2); // 记住这条有效连接
                }
                _syncLog.Add(peer2?.Name ?? "", peer2?.Ip ?? "", peer2?.Port, peer2?.Platform ?? "PC", ok ? "success" : "fail",
                    ok ? $"连接成功（粘贴地址）：{peer2?.Name}，{summary}" : "同步失败（粘贴地址）");
                SyncStateChanged?.Invoke(ok,
                    ok && peer2 is not null ? $"连接成功：{peer2.Name}（{peer2.Ip}:{peer2.Port}），{summary}"
                    : ok ? summary : "同步失败，请重试");
            }
            catch (Exception ex)
            {
                MusicPlayer.Core.Logging.Log.Error("LanSync paste", ex);
                SyncStateChanged?.Invoke(false, "粘贴连接异常：" + ex.Message);
            }
            finally { EndSync(); }
        });
        return true;
    }

    /// <summary>完整双向同步：merge → 下载 PC 有、本地无的（HaveHere，登记进媒体库）；上传 PC 缺、本地有的（MissingHere）；再合并双向歌单。返回 (成功, 概略)。</summary>
    private async Task<(bool ok, string summary)> SyncOnce(string baseUrl)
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

            // 本地已有内容 hash（下载去重；c: 内容 hash 跨端一致）
            var localKeys = _songs.All().Where(s => s.AudioKey.Length > 0).Select(s => s.AudioKey).ToHashSet(StringComparer.Ordinal);

            // 记录本次涉及的歌曲，供封面/歌词交换
            var downloadedKeys = new List<string>();
            var uploadedKeys = new List<string>();

            // 1) PC 有、本地没有（HaveHere）：下载音频存到公共 Download/MusicPlayer（用户可见），并登记进媒体库。
            //    以"真实内容 hash"为身份：PC 下发的 key 可能是旧格式（path+size+mtime 派生，跨端对不上导致每次重下），
            //    下载字节后重算内容 hash → 已入库同内容则丢弃不写盘；文件也按内容 hash 命名 → 去重收敛、不产生重复文件。
            var haveTotal = merge.HaveHere.Count;
            var haveDone = 0;
            foreach (var key in merge.HaveHere)
            {
                try
                {
                    var bytes = await _client.DownloadBytesAsync(baseUrl, key);
                    if (bytes.Length == 0) continue;
                    var realKey = AudioKeyGen.FromContent(bytes); // 真实内容 hash（c: 前缀）
                    if (localKeys.Contains(realKey)) continue;     // 同内容已入库，丢弃不写盘
                    metaByKey.TryGetValue(key, out var meta);
                    var fmt = string.IsNullOrWhiteSpace(meta?.Format) ? "audio" : meta!.Format;
                    var uri = SaveToPublicDownload($"{realKey}.{fmt}", bytes);
                    if (uri is not null)
                    {
                        UpsertDownloadedSong(realKey, uri, meta);
                        localKeys.Add(realKey); // 本次同步内不再重复下载同内容
                        downloadedKeys.Add(realKey);
                    }
                }
                catch { /* 单曲失败跳过 */ }
                ReportProgress("下载", ++haveDone, haveTotal);
            }

            // 2) PC 缺、本地有（MissingHere）：上传音频文件（content:// 用 ContentResolver 读；普通文件用 File）。
            //    按 key 去重：同 key 多行只传一次，避免 "key (1).ext" 重复行又同步回 PC（点3）
            var uploadedSet = new HashSet<string>(StringComparer.Ordinal);
            var missTotal = merge.MissingHere.Count;
            var missDone = 0;
            foreach (var key in merge.MissingHere)
            {
                if (!uploadedSet.Add(key)) continue;
                if (_songs.GetByAudioKey(key) is not { } song) continue;
                var raw = song.FilePath;
                if (raw.StartsWith("content:", StringComparison.OrdinalIgnoreCase))
                {
                    var bytes = ReadContentBytes(raw);
                    if (bytes.Length > 0) { await _client.UploadBytesAsync(baseUrl, key, bytes); uploadedKeys.Add(key); }
                }
                else if (File.Exists(raw))
                {
                    await _client.UploadAsync(baseUrl, key, raw);
                    uploadedKeys.Add(key);
                }
                ReportProgress("上传", ++missDone, missTotal);
            }

            // 2.5) 封面/歌词双向：下载端对端有而本地缺则拉；上传端本地有则推（减少重复调在线服务，点2）
            await SyncCoversLyricsAsync(baseUrl, downloadedKeys, uploadedKeys, metaByKey);

            // 3) 二次 merge：此时 PC 库已含刚上传的歌，再合并一次让手机歌单能映射到 PC 里存在的歌（点1：手机歌单同步到 PC）
            _ = await _client.MergeAsync(baseUrl, mine);

            // 4) 双向歌单 + 歌曲元数据：PC 歌单按名称合并到本地、同 audioKey 的歌用 PC 元数据覆盖（编辑后同步覆盖）
            var playlistApplied = 0;
            if (pc is not null)
            {
                playlistApplied = PlaylistSync.Apply(pc, _playlists, _songs);
                MetadataSync.Apply(pc, _songs);
            }
            var summary = BuildSyncSummary(downloadedKeys.Count, uploadedKeys.Count, playlistApplied);
            return (true, summary);
        }
        catch
        {
            return (false, "同步失败");
        }
    }

    /// <summary>概略：下载 X 首、上传 Y 首、歌单 P（点3，只显示在局域网设置一处）。</summary>
    private static string BuildSyncSummary(int downloaded, int uploaded, int playlists)
        => $"同步完成：下载 {downloaded} 首、上传 {uploaded} 首" +
           (playlists > 0 ? $"，歌单 {playlists} 个" : "");

    /// <summary>封面/歌词双向交换：下载端对端有而本地缺则拉；上传端本地有则推。单曲失败跳过。</summary>
    private async Task SyncCoversLyricsAsync(string baseUrl, List<string> downloadedKeys, List<string> uploadedKeys, Dictionary<string, LanSongDto> metaByKey)
    {
        // 拉：对端有封面/歌词、本地缺
        foreach (var key in downloadedKeys)
        {
            if (!metaByKey.TryGetValue(key, out var meta)) continue;
            var local = _songs.GetByAudioKey(key);
            if (local is null) continue;
            try
            {
                if (meta.HasCover && !local.HasCover)
                {
                    var cover = await _client.DownloadCoverAsync(baseUrl, key);
                    if (cover is { Length: > 0 })
                    {
                        _covers.Save(local.Id, cover);
                        local.HasCover = true; local.CoverSource = SongCoverSource.Sync;
                        _songs.Upsert(local);
                    }
                }
                if (meta.HasLyrics && !_lyrics.Has(local.Id))
                {
                    var text = await _client.DownloadLyricsAsync(baseUrl, key);
                    if (!string.IsNullOrWhiteSpace(text)) _lyrics.Upsert(local.Id, text, "sync");
                }
            }
            catch { }
        }

        // 推：本地有封面/歌词、对端缺（把清单里该歌 hasCover/hasLyrics 视为对端"有"，否则尝试推）
        foreach (var key in uploadedKeys)
        {
            var local = _songs.GetByAudioKey(key);
            if (local is null) continue;
            try
            {
                if (_covers.Get(local.Id) is { } coverPath)
                {
                    await _client.UploadCoverAsync(baseUrl, key, await File.ReadAllBytesAsync(coverPath));
                }
                if (_lyrics.Get(local.Id) is { } lyric)
                {
                    await _client.UploadLyricsAsync(baseUrl, key, lyric);
                }
            }
            catch { }
        }
    }

    private LanManifestDto BuildLocalManifest()
    {
        var manifest = new LanManifestDto
        {
            // 带上设备名，供 PC 端"已连接"展示"手机名（ip）"
            DeviceName = DeviceName()
        };
        var seenKeys = new HashSet<string>(StringComparer.Ordinal); // 同 key 只入清单一次（防 "key (1)" 重复行再上报，点3）
        foreach (var s in _songs.All())
        {
            if (string.IsNullOrEmpty(s.AudioKey)) continue;
            if (!seenKeys.Add(s.AudioKey)) continue;
            manifest.Songs.Add(new LanSongDto
            {
                AudioKey = s.AudioKey, Title = s.DisplayTitle, Artist = s.DisplayArtist,
                Album = s.DisplayAlbum, SizeBytes = s.SizeBytes ?? 0,
                DurationMs = s.DurationMs, // 带时长上报，PC 端登记时不至于永远显示 "-:--"
                Format = s.Format, HasCover = s.HasCover, HasLyrics = _lyrics.Has(s.Id)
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

    /// <summary>统计待清理量（dry-run；content:// 经 ContentResolver 读字节算 hash）。</summary>
    public DuplicatePreview PreviewDuplicates() => new(
        _songs.CountContentDuplicates(HashContentUri),
        _songs.CountRowsWithoutContentKey());

    /// <summary>清理媒体库：按内容 hash 去重 + 把旧格式 key 补成内容 hash + 删悬空记录（content:// 经 ContentResolver 读流算 hash）。</summary>
    public CleanupResult CleanupDuplicateRecords(Action<int, int>? progress = null)
    {
        _hashFailCount = 0;
        global::Android.Util.Log.Info("MusicPlayerSync", "cleanup-start");
        try
        {
            // 1) 按内容 hash 去重 + 顺带把旧格式 key 补成内容 hash（同一轮哈希，含只有单行的组）
            var dedupe = _songs.DedupeByContentKey(HashContentUri, progress: (c, t) =>
            {
                if (c % 25 == 0 || c == t) global::Android.Util.Log.Info("MusicPlayerSync", $"cleanup {c}/{t}");
                ReportProgress("清理", c, t);
                progress?.Invoke(c, t);
            });
            // 2) 删除"文件读不到"的悬空记录（MediaStore 条目消失/路径失效），连同其歌单/历史/歌词引用
            var orphans = _songs.DeleteUnreadableSongs(FileReadable);
            global::Android.Util.Log.Info("MusicPlayerSync",
                $"cleanup-done dedup={dedupe.Removed} orphans={orphans} rekeyed={dedupe.Rekeyed} hashFail={_hashFailCount}");
            return new CleanupResult(dedupe.Removed, orphans, dedupe.Rekeyed);
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Error("MusicPlayerSync", $"cleanup-exception {ex.GetType().Name}: {ex.Message}");
            throw; // 由 UI 捕获显示失败原因
        }
    }

    /// <summary>路径对应文件是否可读（content:// 尝试打开流，普通路径 File.Exists），供清理悬空记录用。</summary>
    private bool FileReadable(string path)
    {
        try
        {
            if (path.StartsWith("content:", StringComparison.OrdinalIgnoreCase))
            {
                using var input = _context.ContentResolver!.OpenInputStream(global::Android.Net.Uri.Parse(path)!);
                return input is not null;
            }
            return System.IO.File.Exists(path);
        }
        catch { return false; }
    }

    /// <summary>hash 失败/超时计数（诊断：看清理有多少文件算不出内容 hash → 无法归组去重）。</summary>
    private int _hashFailCount;

    /// <summary>文件可读则返回内容 hash（流式计算；content:// 经 ContentResolver 读流，单文件超时防卡），不可读返回 null。</summary>
    private string? HashContentUri(string path)
    {
        try
        {
            if (string.IsNullOrEmpty(path)) return null;
            if (path.StartsWith("content:", StringComparison.OrdinalIgnoreCase))
            {
                return HashContentStream(path, TimeSpan.FromSeconds(5));
            }
            return HashFileStream(path);
        }
        catch { return null; }
    }

    /// <summary>content:// 流式计算内容 hash；单文件读取超时（某些 MediaStore 流无响应）则跳过，避免整体清理卡死。</summary>
    private string? HashContentStream(string contentUri, TimeSpan timeout)
    {
        var t = Task.Run(() =>
        {
            try
            {
                using var input = _context.ContentResolver!.OpenInputStream(global::Android.Net.Uri.Parse(contentUri)!)!;
                return AudioKeyGen.FromStream(input);
            }
            catch (Exception ex)
            {
                Interlocked.Increment(ref _hashFailCount);
                global::Android.Util.Log.Warn("MusicPlayerSync", $"hash-fail {contentUri} :: {ex.GetType().Name}:{ex.Message}");
                return null;
            }
        });
        // 超时即放弃等待（该任务留在后台直到结束，不再阻塞清理）
        var done = Task.WhenAny(t, Task.Delay(timeout)).GetAwaiter().GetResult() == t;
        if (!done)
        {
            Interlocked.Increment(ref _hashFailCount);
            global::Android.Util.Log.Warn("MusicPlayerSync", $"hash-timeout {contentUri}");
            return null;
        }
        return t.Result; // t 抛异常时此处抛 AggregateException，由 HashContentUri 外层 catch 兜住
    }

    /// <summary>普通文件流式计算内容 hash。</summary>
    private static string? HashFileStream(string path)
    {
        if (!System.IO.File.Exists(path)) return null;
        using var s = System.IO.File.OpenRead(path);
        return AudioKeyGen.FromStream(s);
    }

    /// <summary>手动扫描 Download/MusicPlayer 的重复文件（按内容 hash）：
    /// 同内容多份时，**跳过仍被在库歌曲引用的文件**（避免清理后库引用悬空），其余未引用的重复文件列为待删。</summary>
    public IReadOnlyList<string> ScanSyncDuplicates()
    {
        try
        {
            var resolver = _context.ContentResolver!;
            var uri = global::Android.Provider.MediaStore.Downloads.ExternalContentUri;
            // 在库歌曲引用的 content:// URI（不删被引用的文件）
            // 被在库引用的**内容 hash**（AudioKey c: 前缀 = 内容 hash）：关联文件不依赖 URI/id
            // （MediaStore 重建/清理后 downloads id 可能失效，URI 精确匹配会误判未引用 → 误删被引用文件）
            var referencedKeys = _songs.All()
                .Where(s => s.AudioKey.StartsWith("c:", StringComparison.Ordinal))
                .Select(s => s.AudioKey)
                .ToHashSet(StringComparer.Ordinal);

            var projection = new string[] { global::Android.Provider.IBaseColumns.Id, global::Android.Provider.MediaStore.IMediaColumns.DisplayName };
            var selection = global::Android.Provider.MediaStore.IMediaColumns.RelativePath + "=?";
            using var cursor = resolver.Query(uri, projection, selection, new string[] { "Download/MusicPlayer/" }, null);
            if (cursor is null)
            {
                global::Android.Util.Log.Info("MusicPlayerSync", "scan cursor-null");
                return [];
            }
            var items = new List<(string Name, string Sha, bool Referenced)>();
            while (cursor.MoveToNext())
            {
                var id = cursor.GetLong(0);
                var name = cursor.IsNull(1) ? "" : cursor.GetString(1)!;
                if (name.Length == 0) continue;
                var fileUri = global::Android.Content.ContentUris.WithAppendedId(uri, id).ToString() ?? "";
                // 流式计算内容 hash（单文件超时防卡），不再全量读入内存
                var sha = HashContentStream(fileUri, TimeSpan.FromSeconds(15)) ?? "";
                if (sha.Length == 0) continue;
                items.Add((name, sha, referencedKeys.Contains(sha)));
            }
            global::Android.Util.Log.Info("MusicPlayerSync",
                $"scan items={items.Count} referenced={items.Count(x => x.Referenced)} refKeys={referencedKeys.Count}");
            if (items.Count == 0) return [];

            var toDelete = new List<string>();
            foreach (var g in items.GroupBy(x => x.Sha))
            {
                if (g.Count() <= 1) continue;
                var refd = g.Where(x => x.Referenced).ToList();
                if (refd.Count > 0)
                {
                    // 有被在库引用的文件 → 删**所有**未被引用的重复文件（保留被引用的；原逻辑把唯一未引用当 keep 漏删）
                    toDelete.AddRange(g.Where(x => !x.Referenced).Select(x => x.Name));
                }
                else
                {
                    // 全部未被引用 → 保留最短名兜底，删其余
                    var keep = g.OrderBy(x => x.Name.Length).First();
                    toDelete.AddRange(g.Where(x => x.Name != keep.Name).Select(x => x.Name));
                }
            }
            global::Android.Util.Log.Info("MusicPlayerSync", $"scan toDelete={toDelete.Count} [{string.Join(",", toDelete.Take(8))}]");
            return toDelete;
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Error("MusicPlayerSync", $"scan-exception {ex.GetType().Name}: {ex.Message}");
            return [];
        }
    }

    /// <summary>按文件名删除 Download/MusicPlayer 里的重复文件，返回是否删了至少一个。</summary>
    public bool DeleteSyncDuplicates(IReadOnlyList<string> names)
    {
        try
        {
            var resolver = _context.ContentResolver!;
            var uri = global::Android.Provider.MediaStore.Downloads.ExternalContentUri;
            var n = 0;
            foreach (var name in names)
            {
                var projection = new string[] { global::Android.Provider.BaseColumns.Id };
                var selection = global::Android.Provider.MediaStore.IMediaColumns.RelativePath + "=? AND " + global::Android.Provider.MediaStore.IMediaColumns.DisplayName + "=?";
                using var cursor = resolver.Query(uri, projection, selection, new string[] { "Download/MusicPlayer/", name }, null);
                var found = cursor is not null && cursor.MoveToNext();
                global::Android.Util.Log.Info("MusicPlayerSync", $"delete {name} found={found}");
                if (!found) { try { cursor?.Close(); } catch { } continue; }
                try
                {
                    resolver.Delete(global::Android.Content.ContentUris.WithAppendedId(uri, cursor.GetLong(0)), null, null);
                    n++;
                }
                catch (Exception ex) { global::Android.Util.Log.Error("MusicPlayerSync", $"delete-fail {name} :: {ex.GetType().Name}:{ex.Message}"); }
            }
            global::Android.Util.Log.Info("MusicPlayerSync", $"delete-done n={n}");
            return n > 0;
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Error("MusicPlayerSync", $"delete-exception {ex.GetType().Name}: {ex.Message}");
            return false;
        }
    }

    /// <summary>读 MediaStore URI 指定项的全部字节。</summary>
    private byte[] ReadContentFromUri(global::Android.Net.Uri collection, long id)
    {
        try
        {
            using var input = _context.ContentResolver!.OpenInputStream(global::Android.Content.ContentUris.WithAppendedId(collection, id))!;
            using var ms = new MemoryStream();
            input.CopyTo(ms);
            return ms.ToArray();
        }
        catch { return []; }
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
            Format = string.IsNullOrWhiteSpace(meta?.Format) ? "audio" : meta!.Format,
            SizeBytes = meta?.SizeBytes,
            DurationMs = meta is { DurationMs: > 0 } m ? m.DurationMs : null, // 有则写入，避免列表显示 "-:--"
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
