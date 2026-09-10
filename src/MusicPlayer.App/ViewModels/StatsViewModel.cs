using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MusicPlayer.Core.Data;
using MusicPlayer.Core.Models;

namespace MusicPlayer.ViewModels;

public sealed record CalendarDay(int Day, string Weekday, Song? TopSong, Bitmap? Cover, bool IsToday,
    bool Started = false, bool Closed = false)
{
    public string DayKey { get; init; } = "";
}

/// <summary>统计页：最爱单曲、总览、热门榜、听歌日历、启动历史。歌曲点击可播放。</summary>
public sealed partial class StatsViewModel : ObservableObject
{
    private readonly AppServices _services;
    private readonly MainViewModel _main;

    public StatsViewModel(AppServices services, MainViewModel main)
    {
        _services = services;
        _main = main;
        Reload();
    }

    public ObservableCollection<SongItem> TopSongs { get; } = [];
    public ObservableCollection<SongItem> RecentSongs { get; } = [];
    public ObservableCollection<CalendarDay> CalendarDays { get; } = [];
    public ObservableCollection<string> LaunchDays { get; } = [];

    /// <summary>最爱单曲 = 播放次数最多的那首；无播放记录则无。</summary>
    public SongItem? FavoriteSong => TopSongs.FirstOrDefault();

    /// <summary>播放统计里的歌（校验文件仍存在，播放前）。</summary>
    [RelayCommand]
    public void PlaySong(SongItem item)
    {
        if (item.Song.FilePath is { Length: > 0 } path && File.Exists(path))
        {
            _ = _main.PlaySongsAsync(new[] { item.Song }, 0, "统计");
        }
    }

    public string TotalTimeText { get; private set; } = "0 分钟";
    public string TotalPlaysText { get; private set; } = "0";
    public string PlaysWeekText { get; private set; } = "0";
    public string SongsText { get; private set; } = "0";
    public string LaunchesText { get; private set; } = "0 次";

    /// <summary>"缘分开始"块：首次启动时间。</summary>
    public string FirstLaunchText { get; private set; } = "";

    /// <summary>日历标题（含月份与范围）。</summary>
    public string CalendarTitle { get; private set; } = "";

    public bool HasTop => TopSongs.Count > 0;
    public bool HasRecent => RecentSongs.Count > 0;

    private DateTime _calMonth = new(DateTime.Today.Year, DateTime.Today.Month, 1);
    private DateTime _minMonth = new(DateTime.Today.Year, DateTime.Today.Month, 1);
    private readonly DateTime _maxMonth = new(DateTime.Today.Year, DateTime.Today.Month, 1);

    // 点击某天后的悬浮卡片详情
    public ObservableCollection<SongDayStat> DaySongs { get; } = [];
    private string _dayTitle = "";
    public string DayTitle { get => _dayTitle; private set => SetProperty(ref _dayTitle, value); }
    private string _daySummary = "";
    public string DaySummary { get => _daySummary; private set => SetProperty(ref _daySummary, value); }
    [ObservableProperty] private bool _isDayCardOpen;

    private CoverLoader _covers = null!;

    public void Reload()
    {
        _covers ??= new CoverLoader(_services.Covers);
        var o = _services.StatsQuery.GetOverview();
        TotalTimeText = FormatDuration(o.TotalPlayMs);
        TotalPlaysText = o.TotalPlays.ToString("N0");
        PlaysWeekText = o.PlaysThisWeek.ToString("N0");
        SongsText = o.DistinctSongs.ToString("N0");
        LaunchesText = _services.StatsQuery.TotalLaunches().ToString("N0");
        OnPropertyChanged(nameof(TotalTimeText));
        OnPropertyChanged(nameof(TotalPlaysText));
        OnPropertyChanged(nameof(PlaysWeekText));
        OnPropertyChanged(nameof(SongsText));
        OnPropertyChanged(nameof(LaunchesText));
        OnPropertyChanged(nameof(FirstLaunchText));
        OnPropertyChanged(nameof(HasTop));
        OnPropertyChanged(nameof(HasRecent));

        if (FirstLaunchText.Length == 0 && _services.StatsQuery.FirstLaunch() is { } fl)
        {
            FirstLaunchText = $"首次使用：{fl.ToLocalTime():yyyy-MM-dd HH:mm:ss}";
            OnPropertyChanged(nameof(FirstLaunchText));
            _minMonth = new DateTime(fl.ToLocalTime().Year, fl.ToLocalTime().Month, 1);
        }

        TopSongs.Clear();
        var idx = 1;
        foreach (var s in _services.StatsQuery.TopByPlays(10))
        {
            TopSongs.Add(new SongItem(s, _covers) { Index = idx++ });
        }

        RecentSongs.Clear();
        idx = 1;
        foreach (var s in _services.StatsQuery.RecentlyPlayed(10))
        {
            RecentSongs.Add(new SongItem(s, _covers) { Index = idx++ });
        }

        OnPropertyChanged(nameof(FavoriteSong));

        BuildCalendar();
    }

    [RelayCommand]
    private void PrevMonth()
    {
        if (_calMonth > _minMonth) { _calMonth = _calMonth.AddMonths(-1); BuildCalendar(); }
    }

    [RelayCommand]
    private void NextMonth()
    {
        if (_calMonth < _maxMonth) { _calMonth = _calMonth.AddMonths(1); BuildCalendar(); }
    }

    /// <summary>点击日历某天：弹出当天详情悬浮卡片（年月日 + 最近5首播放）。</summary>
    public void SelectDay(string day)
    {
        // "2026-08-27" -> "2026年8月27日 星期三"
        DayTitle = DayTitleFor(day);

        DaySongs.Clear();
        foreach (var s in _services.StatsQuery.DayTopSongs(day, 5))
        {
            DaySongs.Add(s);
        }

        var (songs, playMs) = _services.StatsQuery.DayPlaySummary(day);
        DaySummary = songs > 0
            ? $"共 {songs} 首 · 播放 {FormatDuration(playMs)}"
            : "这一天没有播放记录";
        IsDayCardOpen = true;
    }

    [RelayCommand]
    private void CloseDayCard() => IsDayCardOpen = false;

    private static string DayTitleFor(string day)
    {
        if (DateTime.TryParse(day, out var d))
        {
            return $"{d.Year}年{d.Month}月{d.Day}日 星期{Cn[d.DayOfWeek]}";
        }
        return day;
    }

    private void BuildCalendar()
    {
        CalendarDays.Clear();
        IsDayCardOpen = false; // 翻月时关闭悬浮卡片
        DaySongs.Clear();

        var today = DateTime.Today;
        var first = _calMonth.AddMonths(-1); // 允许翻到首启月，再往前受限
        var daysInMonth = DateTime.DaysInMonth(_calMonth.Year, _calMonth.Month);
        var monthPrefix = _calMonth.ToString("yyyy-MM");
        var perDay = _services.StatsQuery.TopSongPerDay(monthPrefix);
        var leadingBlank = ((int)_calMonth.DayOfWeek + 6) % 7; // 周一为第 1 列

        for (var i = 0; i < leadingBlank; i++)
        {
            CalendarDays.Add(new CalendarDay(0, "", null, null, false, false, false));
        }

        for (var day = 1; day <= daysInMonth; day++)
        {
            var d = new DateTime(_calMonth.Year, _calMonth.Month, day);
            var key = d.ToString("yyyy-MM-dd");
            var song = perDay.TryGetValue(key, out var s) ? s : null;
            var path = song is null ? null : _services.Covers.Get(song.Id);
            var cover = path is null ? null : BitmapDecoding.Load(path, 256);   // 日历格子里的缩略图
            var (started, closed) = _services.StatsQuery.DayEvents(key);
            CalendarDays.Add(new CalendarDay(day, Cn[d.DayOfWeek], song, cover, d == today, started, closed) { DayKey = key });
        }

        CalendarTitle = _calMonth.ToString("yyyy年M月");
        OnPropertyChanged(nameof(CalendarTitle));
    }

    private static readonly Dictionary<DayOfWeek, string> Cn = new()
    {
        [DayOfWeek.Monday] = "一", [DayOfWeek.Tuesday] = "二", [DayOfWeek.Wednesday] = "三",
        [DayOfWeek.Thursday] = "四", [DayOfWeek.Friday] = "五", [DayOfWeek.Saturday] = "六",
        [DayOfWeek.Sunday] = "日"
    };

    private static string FormatDuration(long ms)
    {
        var span = TimeSpan.FromMilliseconds(ms);
        if (span.TotalHours >= 1) return $"{span.TotalHours:F0} 小时 {span.Minutes} 分";
        if (span.TotalMinutes >= 1) return $"{span.TotalMinutes:F0} 分钟";
        return $"{Math.Max(0, span.TotalSeconds):F0} 秒"; // 不足 1 分钟显示秒，避免短播放变"0分钟"
    }
}
