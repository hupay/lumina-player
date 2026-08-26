using System.Collections.ObjectModel;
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
    private string _status = "";

    public SettingsViewModel(AppServices services, LibraryViewModel library, Func<Task<string?>>? pickFolder)
    {
        _services = services;
        _library = library;
        _pickFolder = pickFolder;

        var saved = services.Settings.GetPlayback();
        EnableOnline = saved.EnableOnlineEnrichment;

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
        await Dispatcher.UIThread.InvokeAsync(_library.Reload);
        Status = $"扫描完成：{result}";
    }

    [RelayCommand]
    private async Task ScanAllAsync()
    {
        var folders = ScanFolders.ToList();
        if (folders.Count == 0)
        {
            Status = "尚未添加扫描目录";
            return;
        }

        var total = new ScanAggregate();
        foreach (var folder in folders)
        {
            var result = await Task.Run(() => _services.Scanner.ScanFolder(folder));
            total.Added += result.Added;
            total.Updated += result.Updated;
            total.Skipped += result.Skipped;
        }
        await Dispatcher.UIThread.InvokeAsync(_library.Reload);
        Status = $"全部扫描完成：新增 {total.Added}，更新 {total.Updated}，跳过 {total.Skipped}";
    }

    [RelayCommand]
    private void RemoveFolder(string folder)
    {
        _services.Directories.Delete(folder);
        ScanFolders.Remove(folder);
    }

    private sealed class ScanAggregate
    {
        public int Added { get; set; }
        public int Updated { get; set; }
        public int Skipped { get; set; }
    }
}
