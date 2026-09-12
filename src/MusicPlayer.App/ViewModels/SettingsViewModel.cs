using System.Collections.ObjectModel;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MusicPlayer.Core.Data;
using MusicPlayer.Core.MediaLibrary;
using MusicPlayer.Core.Online;

namespace MusicPlayer.ViewModels;

/// <summary>设置页：扫描目录、均衡器、在线补齐开关。</summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly AppServices _services;
    private readonly LibraryViewModel _library;
    private readonly Func<Task<string?>>? _pickFolder;
    private readonly Func<Task<string?>>? _pickImage;
    private readonly Func<Task<string?>>? _pickZip;
    private readonly BackgroundManager _background;
    private string _status = "";

    public SettingsViewModel(AppServices services, LibraryViewModel library, Func<Task<string?>>? pickFolder, Func<Task<string?>>? pickImage, Func<Task<string?>>? pickZip, BackgroundManager background)
    {
        _services = services;
        _library = library;
        _pickFolder = pickFolder;
        _pickImage = pickImage;
        _pickZip = pickZip;
        _background = background;

        var saved = services.Settings.GetPlayback();
        EnableOnline = saved.EnableOnlineEnrichment;
        AccentColor = saved.AccentColor;
        var targetColor = Color.Parse(saved.AccentColor).ToUInt32();
        var accentIndex = -1;
        for (var i = 0; i < AccentPresets.Count; i++)
        {
            if (AccentPresets[i].Color.ToUInt32() == targetColor)
            {
                accentIndex = i;
                break;
            }
        }
        SelectedAccentIndex = Math.Max(0, accentIndex);
        BackgroundModeIndex = saved.BackgroundMode switch
        {
            "cover" => 1,
            "custom" => 2,
            _ => 0
        };

        // 恢复上次保存的均衡器增益（同时推送到播放器）
        var gains = saved.EqGains;
        EqBass = gains.Length > 0 ? gains[0] : 0;
        EqLowMid = gains.Length > 1 ? gains[1] : 0;
        EqMid = gains.Length > 2 ? gains[2] : 0;
        EqHighMid = gains.Length > 3 ? gains[3] : 0;
        EqTreble = gains.Length > 4 ? gains[4] : 0;

        foreach (var folder in services.Directories.All())
        {
            ScanFolders.Add(folder);
        }

        // 局域网同步真实状态（检测防火墙规则）
        RefreshLanStatus();

        // Android 客户端同步完成（成功/失败）即时刷新状态；Windows 服务端不触发（空实现）
        _services.Lan.SyncStateChanged += OnLanSyncStateChanged;
        // 同步/清理进度（后台线程触发 → marshal 到主线程更新进度条）
        _services.Lan.Progress += OnProgress;
    }

    // ============ 同步 / 清理进度（后台线程触发，UI marshal 到主线程） ============
    [ObservableProperty] private bool _syncHasProgress;
    [ObservableProperty] private string _syncProgressText = "";
    [ObservableProperty] private double _syncProgressPercent;

    [ObservableProperty] private bool _cleanHasProgress;
    [ObservableProperty] private string _cleanProgressText = "";
    [ObservableProperty] private double _cleanProgressPercent;

    private void OnProgress(string stage, int current, int total)
    {
        Dispatcher.UIThread.Post(() =>
        {
            var text = total > 0 ? $"{stage} {current}/{total}" : stage;
            var pct = total > 0 ? (double)current / total * 100 : 0;
            if (stage == "清理")
            {
                CleanHasProgress = current < total;
                CleanProgressText = text;
                CleanProgressPercent = pct;
            }
            else
            {
                SyncHasProgress = current < total;
                SyncProgressText = text;
                SyncProgressPercent = pct;
            }
        });
    }

    public ObservableCollection<string> ScanFolders { get; } = [];

    public string Status
    {
        get => _status;
        private set => SetProperty(ref _status, value);
    }

    [ObservableProperty]
    private bool _enableOnline;

    partial void OnEnableOnlineChanged(bool value)
    {
        var s = _services.Settings.GetPlayback();
        s.EnableOnlineEnrichment = value;
        _services.Settings.SetPlayback(s);
    }

    // ============ 主题色 ============
    public IReadOnlyList<SolidColorBrush> AccentPresets { get; } =
    [
        new(Color.Parse("#C9A96A")), // 香槟金
        new(Color.Parse("#D4B48F")), // 玫瑰金
        new(Color.Parse("#A8C96A")), // 松石绿
        new(Color.Parse("#6AA8C9")), // 雾蓝
        new(Color.Parse("#A86AC9")), // 香芋紫
        new(Color.Parse("#C96A6A"))  // 赭红
    ];

    [ObservableProperty]
    private string _accentColor = "#C9A96A";

    /// <summary>当前选中的色板索引（用于高亮选中态）。</summary>
    [ObservableProperty]
    private int _selectedAccentIndex = -1;

    partial void OnAccentColorChanged(string value)
    {
        ThemeService.ApplyAccent(value);
        var s = _services.Settings.GetPlayback();
        s.AccentColor = value;
        _services.Settings.SetPlayback(s);
    }

    // ============ 背景 ============
    public int BackgroundModeIndex
    {
        get => _backgroundModeIndex;
        set
        {
            if (SetProperty(ref _backgroundModeIndex, value))
            {
                var mode = value switch { 1 => "cover", 2 => "custom", _ => "none" };
                var s = _services.Settings.GetPlayback();
                s.BackgroundMode = mode;
                _services.Settings.SetPlayback(s);
                _background.SetSource(mode, s.BackgroundPath);
            }
        }
    }

    private int _backgroundModeIndex = 1;

    [ObservableProperty]
    private string? _backgroundPath;

    [RelayCommand]
    private async Task ChooseBackgroundAsync()
    {
        if (_pickImage is null)
        {
            return;
        }
        var path = await _pickImage();
        if (path is null)
        {
            return;
        }

        BackgroundPath = path;
        var s = _services.Settings.GetPlayback();
        s.BackgroundMode = "custom";
        s.BackgroundPath = path;
        _services.Settings.SetPlayback(s);
        _background.SetSource("custom", path);
        BackgroundModeIndex = 2;
    }

    // ============ 均衡器（5 段） ============
    [ObservableProperty]
    private float _eqBass;
    [ObservableProperty]
    private float _eqLowMid;
    [ObservableProperty]
    private float _eqMid;
    [ObservableProperty]
    private float _eqHighMid;
    [ObservableProperty]
    private float _eqTreble;

    partial void OnEqBassChanged(float value) => ApplyEq();
    partial void OnEqLowMidChanged(float value) => ApplyEq();
    partial void OnEqMidChanged(float value) => ApplyEq();
    partial void OnEqHighMidChanged(float value) => ApplyEq();
    partial void OnEqTrebleChanged(float value) => ApplyEq();

    /// <summary>均衡器预设（5 段 60/230/910/3600/14000 Hz 增益）。</summary>
    public sealed record EqPreset(string Name, float[] Gains);

    public IReadOnlyList<EqPreset> EqPresets { get; } =
    [
        new("流行", [-1, 2, 3, 2, -1]),
        new("古典", [0, 0, 0, 0, -2]),
        new("摇滚", [4, 3, -2, 3, 4]),
        new("爵士", [3, 2, -1, 2, 3]),
        new("电子", [5, 2, -1, 2, 5]),
        new("平直", [0, 0, 0, 0, 0])
    ];

    /// <summary>当前选中预设下标（-1 = 自定义）。应用预设时置为对应下标，手动调节时回到 -1。</summary>
    [ObservableProperty] private int _selectedEqPreset = -1;
    private bool _applyingPreset;

    partial void OnSelectedEqPresetChanged(int value)
    {
        if (value < 0 || value >= EqPresets.Count) return;
        var g = EqPresets[value].Gains;
        _applyingPreset = true;
        EqBass = g[0];
        EqLowMid = g[1];
        EqMid = g[2];
        EqHighMid = g[3];
        EqTreble = g[4];
        _applyingPreset = false;
    }

    private void ApplyEq()
    {
        if (!_applyingPreset && SelectedEqPreset != -1)
        {
            SelectedEqPreset = -1; // 手动调节即离开预设
        }
        var gains = new[] { EqBass, EqLowMid, EqMid, EqHighMid, EqTreble };
        _services.Player.SetEqualizerGains(gains);

        // 持久化到 SQLite（settings 表 playback 键）
        var saved = _services.Settings.GetPlayback();
        saved.EqGains = gains;
        _services.Settings.SetPlayback(saved);
    }

    [RelayCommand]
    private void ResetEq()
    {
        EqBass = EqLowMid = EqMid = EqHighMid = EqTreble = 0;
    }

    /// <summary>扫描目录 / 同步等耗时操作进行中（按钮禁用 + 文案提示）。</summary>
    [ObservableProperty] private bool _isBusy;

    [RelayCommand]
    private async Task AddFolderAsync()
    {
        if (_pickFolder is null)
        {
            return;
        }
        var folder = await _pickFolder();
        if (folder is null)
        {
            return;
        }

        IsBusy = true;
        Status = "正在扫描导入…";
        try
        {
            var result = await Task.Run(() => _services.Scanner.ScanFolder(folder));
            if (!ScanFolders.Contains(folder))
            {
                ScanFolders.Add(folder);
            }
            _services.LibraryWatcher.Watch(folder);
            await Dispatcher.UIThread.InvokeAsync(_library.Reload);
            Status = $"扫描完成：{result}，已加入后台监控";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void RemoveFolder(string folder)
    {
        // 一律先弹确认（点4：点击不直接删，避免误触）
        PendingRemoveFolder = folder;
        RemoveAffected = _services.Songs.All().Count(s => s.FilePath.StartsWith(folder, StringComparison.OrdinalIgnoreCase));
        IsConfirmRemove = true;
    }

    private void DoRemoveFolder(string folder)
    {
        _services.Directories.Delete(folder);
        ScanFolders.Remove(folder);
    }

    [ObservableProperty] private bool _isConfirmRemove;
    [ObservableProperty] private string? _pendingRemoveFolder;
    [ObservableProperty] private int _removeAffected;

    [RelayCommand]
    private void ConfirmRemoveFolder()
    {
        if (PendingRemoveFolder is { } f)
        {
            DoRemoveFolder(f);
        }
        CancelRemoveFolder();
        _library.Reload();
    }

    [RelayCommand]
    private void CancelRemoveFolder()
    {
        IsConfirmRemove = false;
        PendingRemoveFolder = null;
    }

    [RelayCommand]
    private void OpenDataFolder() => OpenExplorer(_services.DataFolder);

    [RelayCommand]
    private void OpenCoversFolder() => OpenExplorer(Path.Combine(_services.DataFolder, "covers"));

    [RelayCommand]
    private void OpenLogs() => OpenExplorer(Path.Combine(_services.DataFolder, "logs"));

    // ============ 迁移数据目录（防 C 盘满） ============
    [RelayCommand]
    private async Task ChangeDataDirectoryAsync()
    {
        if (_pickFolder is null)
        {
            return;
        }
        var newDir = await _pickFolder();
        if (newDir is null)
        {
            return;
        }
        Status = $"正在迁移到 {newDir} ...";
        await Task.Run(() => MusicPlayer.Core.Data.DataDirectoryStore.MigrateTo(newDir));
        Status = $"已迁移到 {newDir}，重启应用后生效";
    }

    public string CurrentDataDirectory => MusicPlayer.Core.Data.DataDirectoryStore.GetDataDir();

    // ============ 关于（版权 / 作者 / 联系） ============
    public string AboutName => "MusicPlayer · 轻奢风音乐播放器";
    public string AboutVersion => "版本 " + MusicPlayer.App.VersionInfo.Get();
    public string AboutAuthor => "作者：流沙";
    public string AboutTeam => "团队：公众号「编程之悟」";
    public string AboutContact => $"联系：{OnlineHttpClient.ContactEmail}";
    public string AboutLicense => "许可：MIT License © 2026 流沙（公众号：编程之悟）";

    // ============ 局域网同步（Windows 防火墙入站放行；绿色软件，UAC 拒绝可重试） ============
    private const int LanPort = LanSyncProtocol.WebPort; // 与 Desktop LanSyncServer.Port 一致

    public string LanSyncStatus
    {
        get
        {
            // PeerSummary：Windows=已连接的手机；Android=所连的电脑
            var peer = _services.Lan.PeerSummary;
            if (LanRulePresent && peer.Length > 0) return $"已开启 · 已连接 {peer}";
            if (LanRulePresent)
                // 平台文案区分：Windows=服务端等手机来连；Android=客户端正主动连电脑
                return MusicPlayer.App.App.IsMobile
                    ? "已开启，正在连接电脑…"
                    : $"已开启（端口 {LanPort}，等待手机连接）";
            if (peer.Length > 0) return $"已连接 {peer}";
            return "未开启";
        }
    }

    private bool _lanRulePresent;
    public bool LanRulePresent
    {
        get => _lanRulePresent;
        private set
        {
            _lanRulePresent = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(LanSyncStatus));
            OnPropertyChanged(nameof(HasLanEnabled));
            OnPropertyChanged(nameof(HasLanDeclined));
            OnPropertyChanged(nameof(ShowEnableButton));
            OnPropertyChanged(nameof(CanForgetLanMemory));
            OnPropertyChanged(nameof(HasLanMemory));
        }
    }

    public bool HasLanEnabled => LanRulePresent;
    public bool HasLanDeclined => !LanRulePresent && LanDeclinedOnce;
    /// <summary>未开启且未曾拒绝时显示"开启"（已开启时主按钮应为"断开"）。</summary>
    public bool ShowEnableButton => !LanRulePresent && !LanDeclinedOnce;

    partial void OnLanDeclinedOnceChanged(bool value) => OnPropertyChanged(nameof(ShowEnableButton));

    /// <summary>局域网同步卡片展开状态（默认收起，降低设置页信息密度）。</summary>
    [ObservableProperty] private bool _lanExpanded;

    [RelayCommand]
    private void ToggleLanExpanded() => LanExpanded = !LanExpanded;

    /// <summary>是否记住了一条可复用的连接（Android 客户端）。</summary>
    public bool HasLanMemory => _services.Lan.HasMemory;

    /// <summary>已连接且持记忆时才提供"移除记忆"。</summary>
    public bool CanForgetLanMemory => HasLanEnabled && _services.Lan.HasMemory;

    /// <summary>仅显示在「局域网同步」区的同步/连接消息（不再污染顶部通用 Status，点2）。</summary>
    [ObservableProperty] private string _lanMessage = "";

    /// <summary>最近局域网同步连接记录。</summary>
    public ObservableCollection<SyncLogEntry> LanSyncLogs { get; } = [];

    private void RefreshSyncLogs()
    {
        LanSyncLogs.Clear();
        foreach (var l in _services.SyncLog.Recent(5))
        {
            LanSyncLogs.Add(l);
        }
        OnPropertyChanged(nameof(HasSyncLogs));
    }

    public bool HasSyncLogs => LanSyncLogs.Count > 0;

    [ObservableProperty] private bool _lanDeclinedOnce;

    [RelayCommand]
    private void RefreshLanStatus()
    {
        LanRulePresent = _services.Lan.RuleExists();
        LanDeclinedOnce = _services.Settings.Get("lan_sync_declined") == "1";
        OnPropertyChanged(nameof(LanSyncStatus));
        RefreshSyncLogs();
    }

    [RelayCommand]
    private void EnableLanSync() => RunEnable();

    /// <summary>执行开启：发现方式仅 UDP 广播 + 粘贴地址（已去掉子网扫描）。</summary>
    private void RunEnable()
    {
        var ok = _services.Lan.TryEnable();
        if (ok)
        {
            LanDeclinedOnce = false;
            _services.Settings.Set("lan_sync_declined", "0");
            LanRulePresent = true;
            LanMessage = MusicPlayer.App.App.IsMobile
                ? "已开启，正在连接电脑…"
                : $"已开启（端口 {LanPort}，手机可发现连接）";
            // 开启期间周期刷新状态：手机/客户端连上后，PC 的"已连接 N 台手机"能实时更新
            _ = RefreshLanStatusLoop();
        }
        else
        {
            LanDeclinedOnce = true;
            _services.Settings.Set("lan_sync_declined", "1");
            LanMessage = "未授权（UAC 被拒绝）。可再次点击「开启局域网同步」重新授权";
        }
        OnPropertyChanged(nameof(HasLanDeclined));
    }

    /// <summary>
    /// 开启局域网同步期间周期刷新状态（停止条件：关闭同步）。
    /// 桌面端不跑 netsh 仅刷"已连接 N 台手机"实时计数；手机端回读启用状态（发现失败会回滚为 0）避免卡死"等待连接"。
    /// </summary>
    private async Task RefreshLanStatusLoop()
    {
        while (LanRulePresent)
        {
            await Task.Delay(5000);
            if (!LanRulePresent) break;
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (!MusicPlayer.App.App.IsMobile)
                {
                    OnPropertyChanged(nameof(LanSyncStatus));
                    RefreshSyncLogs(); // 服务端持续写 sync_log，桌面"最近连接"实时刷新（点9）
                }
                else
                {
                    LanRulePresent = _services.Lan.RuleExists(); // 手机端：回读 lan_sync_enabled
                    RefreshSyncLogs();
                    OnPropertyChanged(nameof(LanSyncStatus));
                }
            });
        }
    }

    /// <summary>Android 客户端同步完成回调（成功/失败均触发）：即时回读启用状态并刷新文案/日志。</summary>
    private void OnLanSyncStateChanged(bool ok, string msg)
    {
        _ = Dispatcher.UIThread.InvokeAsync(() =>
        {
            LanRulePresent = _services.Lan.RuleExists();
            LanMessage = msg; // 同步结果只显示在「局域网同步」区（点2）
            IsBusy = false; // 同步完成/失败均结束"进行中"状态
            OnPropertyChanged(nameof(LanSyncStatus));
            OnPropertyChanged(nameof(HasLanMemory));
            OnPropertyChanged(nameof(CanForgetLanMemory));
            RefreshSyncLogs();
        });
    }

    // ============ 连接地址（PC 生成可复制、带 key/有效期；手机粘贴连接） ============
    /// <summary>PC 端可复制的连接地址（含校验 key，30 分钟有效，多 IP 每行一个）；手机端为空。</summary>
    public string LanAccessAddress => _services.Lan.AccessAddress;

    [ObservableProperty] private string _pastedAddress = "";

    [RelayCommand]
    private async Task CopyAccessAddressAsync()
    {
        var addr = _services.Lan.AccessAddress;
        if (string.IsNullOrWhiteSpace(addr))
        {
            LanMessage = "请先开启局域网同步，再复制连接地址";
            return;
        }
        var lifetime = Avalonia.Application.Current?.ApplicationLifetime
            as Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime;
        var win = lifetime?.MainWindow;
        if (win is not null && Avalonia.Controls.TopLevel.GetTopLevel(win)?.Clipboard is { } cb)
        {
            await cb.SetTextAsync(addr);
        }
        LanMessage = "连接地址已复制（30 分钟内有效），到手机粘贴即可连接";
    }

    [RelayCommand]
    private void ConnectByAddress()
    {
        if (string.IsNullOrWhiteSpace(PastedAddress))
        {
            LanMessage = "请粘贴电脑端复制的连接地址";
            return;
        }
        LanMessage = "正在用粘贴地址连接…";
        _services.Lan.TryConnectByAddress(PastedAddress);
    }

    [RelayCommand]
    private void DisableLanSync()
    {
        _services.Lan.TryDisable();
        LanRulePresent = false;
        OnPropertyChanged(nameof(HasLanEnabled));
        OnPropertyChanged(nameof(HasLanDeclined));
        LanMessage = "局域网同步已关闭";
    }

    [RelayCommand]
    private void SyncNow()
    {
        if (IsBusy) return;
        IsBusy = true;
        LanMessage = "正在同步…";
        _services.Lan.TrySyncNow();
    }

    [RelayCommand]
    private void ForgetLanMemory()
    {
        _services.Lan.ForgetMemory();
        LanRulePresent = false;
        OnPropertyChanged(nameof(HasLanEnabled));
        OnPropertyChanged(nameof(HasLanDeclined));
        OnPropertyChanged(nameof(HasLanMemory));
        OnPropertyChanged(nameof(CanForgetLanMemory));
        LanMessage = "已移除记忆的连接";
    }

    // ============ 清理重复（按内容 hash：媒体库记录 + 同步下载目录文件；手动扫描→确认→清理，不自动删） ============
    [ObservableProperty] private bool _isConfirmDuplicate;
    [ObservableProperty] private IReadOnlyList<string>? _duplicateNames;
    [ObservableProperty] private int _duplicateRecordCount;

    /// <summary>尚未迁到内容 hash（旧格式 path 派生 key）的记录数：这些行不点一次清理就不会被迁移，故预览要提示。</summary>
    [ObservableProperty] private int _pendingRekeyCount;

    public int DuplicateCount => (DuplicateNames?.Count ?? 0) + DuplicateRecordCount;

    public string DuplicateSummaryText => DuplicateRecordCount > 0
        ? $"发现重复：媒体库 {DuplicateRecordCount} 条记录、下载目录 {DuplicateNames?.Count ?? 0} 个文件（同一内容多份，各保留一份）。确认清理？"
        : DuplicateNames is { Count: > 0 }
            ? $"发现 {DuplicateNames.Count} 个重复文件（同一内容多份，各保留一份）。确认清理？"
            : $"有 {PendingRekeyCount} 条记录待补齐内容标识（跨端统一身份，补齐后不会再出现同一首歌两条记录）。确认执行？";

    [RelayCommand]
    private async Task ScanDuplicatesAsync()
    {
        CleanStatus = "正在扫描重复…";
        var dups = await Task.Run(() => _services.Lan.ScanSyncDuplicates());
        var preview = await Task.Run(() => _services.Lan.PreviewDuplicates());
        DuplicateNames = dups;
        DuplicateRecordCount = preview.Duplicates;
        PendingRekeyCount = preview.PendingRekey;
        OnPropertyChanged(nameof(DuplicateCount));
        OnPropertyChanged(nameof(DuplicateSummaryText));
        if (DuplicateCount == 0 && PendingRekeyCount == 0)
        {
            CleanStatus = "未发现重复";
            return;
        }
        // 只有"旧格式内容标识"待迁移时也要弹确认：这些行不点清理就永远不会被补成内容 hash，
        // 而扫描按内容 hash 认不出它们 → 同一首歌的两条记录会一直僵在那里。
        CleanStatus = DuplicateCount > 0
            ? $"发现重复：库 {DuplicateRecordCount} 条、文件 {DuplicateNames?.Count ?? 0} 个"
              + (PendingRekeyCount > 0 ? $"，另有 {PendingRekeyCount} 条待补齐内容标识" : "")
            : $"另有 {PendingRekeyCount} 条待补齐内容标识";
        IsConfirmDuplicate = true; // 弹窗：发现 N 个，需确认才清理
    }

    /// <summary>清理进行中（后台线程跑 hash/去重，避免 ANR）。</summary>
    [ObservableProperty] private bool _isCleaning;

    /// <summary>清理卡片自己的状态文案（扫描/清理结果），不污染局域网同步区消息。</summary>
    [ObservableProperty] private string _cleanStatus = "";

    public bool HasCleanStatus => CleanStatus.Length > 0;

    partial void OnCleanStatusChanged(string value) => OnPropertyChanged(nameof(HasCleanStatus));

    [RelayCommand]
    private async Task ConfirmDeleteDuplicates()
    {
        IsConfirmDuplicate = false;
        IsCleaning = true;
        CleanStatus = "正在清理重复…";
        try
        {
            // 1) 先清理媒体库记录（同内容只留一条 + 旧格式 key 就地补成内容 hash；后台线程，避免读大文件阻塞主线程）
            var result = await Task.Run(() => _services.Lan.CleanupDuplicateRecords());
            // 2) 再扫描并删除"不被任何在库记录引用"的重复文件（在去重后进行，避免误删保留项）
            var names = await Task.Run(() => _services.Lan.ScanSyncDuplicates());
            var okFiles = names.Count > 0 && await Task.Run(() => _services.Lan.DeleteSyncDuplicates(names));
            var parts = new List<string>();
            if (result.Total > 0) parts.Add($"媒体库 {result.Total} 条重复/悬空记录");
            if (result.Rekeyed > 0) parts.Add($"补齐内容标识 {result.Rekeyed} 条");
            if (okFiles) parts.Add($"下载目录 {names.Count} 个重复文件");
            CleanStatus = parts.Count > 0 ? "已清理：" + string.Join("、", parts) : "未发现可清理的重复";
            _library.Reload(); // 记录已删，刷新媒体库
        }
        catch (Exception ex)
        {
            // 失败原因显示出来，不再静默（AsyncRelayCommand 默认会吞异常，用户看不到结果）
            CleanStatus = "清理失败：" + ex.Message;
        }
        finally
        {
            DuplicateNames = null;
            DuplicateRecordCount = 0;
            PendingRekeyCount = 0;
            CleanHasProgress = false;
            IsCleaning = false;
            OnPropertyChanged(nameof(DuplicateCount));
            OnPropertyChanged(nameof(DuplicateSummaryText));
        }
    }

    [RelayCommand]
    private void CancelDeleteDuplicates()
    {
        DuplicateNames = null;
        DuplicateRecordCount = 0;
        PendingRekeyCount = 0;
        IsConfirmDuplicate = false;
        OnPropertyChanged(nameof(DuplicateCount));
        OnPropertyChanged(nameof(DuplicateSummaryText));
    }

    // ============ 完全清空媒体库（只清应用内的库与缓存，绝不动磁盘上的音频文件） ============
    [ObservableProperty] private bool _isConfirmReset;
    [ObservableProperty] private bool _resetPreserveStats = true;
    [ObservableProperty] private string _resetSummaryText = "";
    [ObservableProperty] private bool _isResetting;

    [RelayCommand]
    private void RequestReset()
    {
        var p = _services.Reset.Preview();
        ResetSummaryText =
            $"将清空：歌曲 {p.Songs} 首、歌单 {p.Playlists} 个、歌词 {p.Lyrics} 条、扫描目录 {p.Directories} 个；"
            + $"并删除封面缓存 {p.CoverFiles} 个、歌手图 {p.ArtistFiles} 个。\n\n"
            + "只清除应用内的媒体库记录与缓存，不会删除、移动或修改你磁盘上的任何音乐文件。"
            + "清空后需重新「添加目录」导入；下载目录 sync 里的文件不在本次范围（可用「清理重复」处理）。\n"
            + "此操作不可撤销。"
            + (ResetPreserveStats && p.CarryoverSongs > 0
                ? $"\n\n其中 {p.CarryoverSongs} 首已保留播放统计，重新导入相同文件后自动恢复。"
                : "");
        IsConfirmReset = true;
    }

    [RelayCommand]
    private void CancelReset() => IsConfirmReset = false;

    [RelayCommand]
    private async Task ConfirmResetAsync()
    {
        IsConfirmReset = false;
        IsResetting = true;
        Status = "正在清空媒体库…";
        try
        {
            // 先停播并清空队列：否则播放统计落盘会写已删歌曲的 play_history 触发外键错误，UI 也会继续显示已删歌
            await _services.Player.StopAsync();
            _services.Player.Queue.SetSongs([], 0);

            var result = await _services.Reset.ResetAsync(new ResetOptions(ResetPreserveStats));

            ScanFolders.Clear();
            _services.Scanner.ResetState();       // 清掉"无内嵌歌词"记忆，避免旧 id 残留
            _services.ArtistImages.ClearCache();  // 歌手图缓存指向已删文件，必须失效
            _library.Covers.Clear();              // 封面 Bitmap 缓存同理
            await Dispatcher.UIThread.InvokeAsync(_library.Reload);

            Status = $"已清空：歌曲 {result.SongsDeleted} 首、歌单 {result.PlaylistsDeleted} 个、封面 {result.CoverFilesDeleted} 个"
                   + (result.StatsPreserved ? "；播放统计已保留，重新导入同一文件后自动恢复" : "；播放统计已一并清除");
            if (result.SongsWithoutAudioKey > 0)
            {
                Status += $"（{result.SongsWithoutAudioKey} 首无内容标识，其统计无法恢复）";
            }
            if (result.Warnings.Count > 0)
            {
                Status += $"；{result.Warnings.Count} 项缓存未删除：{result.Warnings[0]}";
            }
        }
        catch (Exception ex)
        {
            // 与清理重复一致：失败原因显示出来，不静默
            Status = "清空失败：" + ex.Message;
        }
        finally
        {
            IsResetting = false;
        }
    }

    // ============ 数据导出 / 导入（zip，仅元数据+封面，不含歌曲文件） ============
    [RelayCommand]
    private async Task ExportBackupAsync()
    {
        var backupDir = Path.Combine(_services.DataFolder, "backup");
        Directory.CreateDirectory(backupDir);
        var zip = Path.Combine(backupDir, $"musicplayer_{DateTime.Now:yyyyMMdd_HHmmss}.zip");
        _services.Backup.Export(zip);
        Status = $"已导出到 {zip}（仅数据库+封面，不含歌曲文件）";
    }

    [RelayCommand]
    private async Task ImportBackupAsync()
    {
        if (_pickZip is null)
        {
            return;
        }
        var zip = await _pickZip();
        if (zip is null)
        {
            return;
        }
        var count = await Task.Run(() => _services.Backup.Import(zip));
        _library.Reload();
        Status = $"已导入 {count} 首歌（歌单已合并；对端缺失的歌曲请重新扫描目录导入）";
    }

    private static void OpenExplorer(string path)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }
        Directory.CreateDirectory(path);
        System.Diagnostics.Process.Start("explorer.exe", path);
    }
}
