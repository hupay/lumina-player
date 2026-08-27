using System.Collections.ObjectModel;
using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace MusicPlayer.ViewModels;

/// <summary>设置页：扫描目录、均衡器、在线补齐开关。</summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly AppServices _services;
    private readonly LibraryViewModel _library;
    private readonly Func<Task<string?>>? _pickFolder;
    private readonly Func<Task<string?>>? _pickImage;
    private readonly BackgroundManager _background;
    private string _status = "";

    public SettingsViewModel(AppServices services, LibraryViewModel library, Func<Task<string?>>? pickFolder, Func<Task<string?>>? pickImage, BackgroundManager background)
    {
        _services = services;
        _library = library;
        _pickFolder = pickFolder;
        _pickImage = pickImage;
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

    private void ApplyEq()
    {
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

        var result = await Task.Run(() => _services.Scanner.ScanFolder(folder));
        if (!ScanFolders.Contains(folder))
        {
            ScanFolders.Add(folder);
        }
        _services.LibraryWatcher.Watch(folder);
        await Dispatcher.UIThread.InvokeAsync(_library.Reload);
        Status = $"扫描完成：{result}，已加入后台监控";
    }

    [RelayCommand]
    private void RemoveFolder(string folder)
    {
        _services.Directories.Delete(folder);
        ScanFolders.Remove(folder);
    }

    [RelayCommand]
    private void OpenDataFolder() => OpenExplorer(_services.DataFolder);

    [RelayCommand]
    private void OpenCoversFolder() => OpenExplorer(Path.Combine(_services.DataFolder, "covers"));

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
