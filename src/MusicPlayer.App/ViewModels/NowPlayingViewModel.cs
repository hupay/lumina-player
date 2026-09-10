using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MusicPlayer.Core.Lyrics;
using MusicPlayer.Core.Models;
using MusicPlayer.Core.Playback;

namespace MusicPlayer.ViewModels;

/// <summary>正在播放页：大封面 + 旋转唱片 + 频谱 + 歌词。</summary>
public sealed partial class NowPlayingViewModel : ObservableObject
{
    private readonly PlayerController _player;
    private readonly AppServices _services;
    private IReadOnlyList<LrcLine> _lyricLines = [];
    private int _lyricIndex = -1;
    private float[] _magnitudes = [];
    private Bitmap? _cover;
    private string? _plainLyric;

    public NowPlayingViewModel(PlayerController player, AppServices services)
    {
        _player = player;
        _services = services;

        _player.CurrentSongChanged += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            OnCurrentSongChanged();
            RefreshQueue();
        });
        _player.StateChanged += (_, _) => Dispatcher.UIThread.Post(() => OnPropertyChanged(nameof(IsPlaying)));
        _player.PositionChanged += (_, e) => Dispatcher.UIThread.Post(() => UpdateLyricIndex(e.Position));
        _player.SpectrumUpdated += (_, e) => Dispatcher.UIThread.Post(() => Magnitudes = e.Magnitudes);
        _player.QueueChanged += (_, _) => Dispatcher.UIThread.Post(RefreshQueue);
        _services.Covers.CoverSaved += OnCoverSaved;

        // Android Activity 重建时播放器是进程级单例（可能仍在播），立即加载当前曲目封面/歌词
        if (_player.CurrentSong is not null)
        {
            OnCurrentSongChanged();
        }
    }

    public string? Title => _player.CurrentSong?.DisplayTitle;
    public string? Artist => _player.CurrentSong?.DisplayArtist;
    public string? Album => _player.CurrentSong?.DisplayAlbum;
    public string? QueueTitle => _player.QueueTitle;
    public bool IsPlaying => _player.State == PlayerState.Playing;

    public Bitmap? Cover
    {
        get => _cover;
        private set => SetProperty(ref _cover, value);
    }

    public IReadOnlyList<LrcLine> LyricLines
    {
        get => _lyricLines;
        private set => SetProperty(ref _lyricLines, value);
    }

    /// <summary>纯文本歌词（无 [mm:ss] 时间轴，LRC 解析不出行时用）：歌词页整段静态展示，不逐行高亮/seek。</summary>
    public string? PlainLyric
    {
        get => _plainLyric;
        private set
        {
            if (SetProperty(ref _plainLyric, value))
            {
                OnPropertyChanged(nameof(HasPlainLyric));
                OnPropertyChanged(nameof(LyricListVisible));
                OnPropertyChanged(nameof(LyricTextVisible));
            }
        }
    }

    public bool HasPlainLyric => !string.IsNullOrEmpty(_plainLyric);

    /// <summary>歌词页互斥：带时间轴用逐行列表；纯文本用静态整段。</summary>
    public bool LyricListVisible => IsLyricsTab && !HasPlainLyric;
    public bool LyricTextVisible => IsLyricsTab && HasPlainLyric;

    public int LyricIndex
    {
        get => _lyricIndex;
        private set
        {
            if (SetProperty(ref _lyricIndex, value))
            {
                OnPropertyChanged(nameof(CurrentLyricText));
                OnPropertyChanged(nameof(NextLyricText));
            }
        }
    }

    /// <summary>当前应显示的歌词行（迷你模式用）；未定位到行（未开播）时不显示第一行兜底。</summary>
    public string CurrentLyricText
    {
        get
        {
            if (LyricIndex < 0 || LyricIndex >= LyricLines.Count) return "";
            return LyricLines[LyricIndex].Text;
        }
    }

    /// <summary>下一句歌词（迷你模式第二行）。</summary>
    public string NextLyricText
    {
        get
        {
            if (LyricIndex < 0) return "";
            var next = LyricIndex + 1;
            return next < LyricLines.Count ? LyricLines[next].Text : "";
        }
    }

    [RelayCommand]
    private void TogglePlayPause() => _ = _player.TogglePlayPauseAsync();

    [RelayCommand]
    private void Next() => _ = _player.NextAsync();

    [RelayCommand]
    private void Previous() => _ = _player.PreviousAsync();

    public float[] Magnitudes
    {
        get => _magnitudes;
        private set => SetProperty(ref _magnitudes, value);
    }

    // ============ 播放队列面板（歌词/队列切换） ============
    public ObservableCollection<QueueItem> QueueItems { get; } = [];

    private int _queueTab;
    public int QueueTab
    {
        get => _queueTab;
        set
        {
            if (SetProperty(ref _queueTab, value))
            {
                OnPropertyChanged(nameof(IsLyricsTab));
                OnPropertyChanged(nameof(IsQueueTab));
                OnPropertyChanged(nameof(LyricListVisible));
                OnPropertyChanged(nameof(LyricTextVisible));
                if (value == 1) RefreshQueue();
            }
        }
    }

    public bool IsLyricsTab => _queueTab == 0;
    public bool IsQueueTab => _queueTab == 1;

    public int CurrentQueueIndex => _player.Queue.CurrentOrderIndex;

    private void RefreshQueue()
    {
        var ordered = _player.Queue.OrderedSongs;
        var currentId = _player.CurrentSong?.Id;
        QueueItems.Clear();
        for (var i = 0; i < ordered.Count; i++)
        {
            QueueItems.Add(new QueueItem(ordered[i], i + 1) { IsCurrent = ordered[i].Id == currentId });
        }
        OnPropertyChanged(nameof(CurrentQueueIndex));
    }

    [RelayCommand]
    private void ShowLyrics() => QueueTab = 0;

    [RelayCommand]
    private void ShowQueue() => QueueTab = 1;

    [RelayCommand]
    private void PlayQueueItem(QueueItem? item)
    {
        if (item is null) return;
        var idx = QueueItems.IndexOf(item);
        if (idx >= 0) _ = _player.PlayAtOrderAsync(idx);
    }

    [RelayCommand]
    private void MoveQueueUp(QueueItem? item) => MoveQueueItem(item, -1);

    [RelayCommand]
    private void MoveQueueDown(QueueItem? item) => MoveQueueItem(item, +1);

    private void MoveQueueItem(QueueItem? item, int delta)
    {
        if (item is null) return;
        var idx = QueueItems.IndexOf(item);
        if (idx >= 0) _player.MoveQueueItem(idx, delta);
    }

    [RelayCommand]
    private void RemoveQueueItem(QueueItem? item)
    {
        if (item is null) return;
        var idx = QueueItems.IndexOf(item);
        if (idx >= 0) _player.RemoveQueueItem(idx);
    }

    private void OnCoverSaved(long songId)
    {
        if (_player.CurrentSong?.Id != songId)
        {
            return;
        }
        Dispatcher.UIThread.Post(() =>
        {
            var path = _services.Covers.Get(songId);
            Cover = path is null ? null : BitmapDecoding.Load(path, 512);
        });
    }

    private void OnCurrentSongChanged()
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Artist));
        OnPropertyChanged(nameof(Album));
        OnPropertyChanged(nameof(IsPlaying));
        OnPropertyChanged(nameof(QueueTitle));

        var song = _player.CurrentSong;
        if (song is null)
        {
            Cover = null;
            LyricLines = [];
            PlainLyric = null;
            LyricIndex = -1;
            return;
        }

        var coverPath = _services.Covers.Get(song.Id);
        Cover = coverPath is null ? null : BitmapDecoding.Load(coverPath, 512);

        var lrc = _services.Lyrics.Get(song.Id);
        ApplyLyrics(lrc);
        LyricIndex = -1;

        if (lrc is null || !song.HasCover)
        {
            _ = TryEnrichAsync(song);
        }
    }

    /// <summary>加载歌词文本：带 [mm:ss] 走逐行 LRC；纯文本（解析不出行）走静态整段展示。</summary>
    private void ApplyLyrics(string? lrc)
    {
        var lines = lrc is null ? [] : LrcParser.Parse(lrc);
        LyricLines = lines;
        PlainLyric = lines.Count == 0 && !string.IsNullOrWhiteSpace(lrc) ? lrc.Trim() : null;
    }

    private void UpdateLyricIndex(TimeSpan position)
    {
        if (LyricLines.Count == 0)
        {
            return;
        }
        LyricIndex = LrcParser.FindLineAt(LyricLines, position);
    }

    /// <summary>点击歌词行：回退到该行时间戳。</summary>
    public void SeekToLyric(LrcLine line)
    {
        _player.Seek(line.Time);
        LyricIndex = LrcParser.FindLineAt(LyricLines, line.Time);
    }

    private async Task TryEnrichAsync(Song song)
    {
        try
        {
            if (song.Artist.Length == 0 || song.Title.Length == 0)
            {
                return;
            }

            var result = await _services.Enrichment.EnrichAsync(song, fetchCover: !song.HasCover, fetchLyrics: true);
            if (result.LyricsFetched)
            {
                var lrc = _services.Lyrics.Get(song.Id);
                await Dispatcher.UIThread.InvokeAsync(() => ApplyLyrics(lrc));
            }
            if (result.CoverFetched)
            {
                var coverPath = _services.Covers.Get(song.Id);
                await Dispatcher.UIThread.InvokeAsync(() => Cover = coverPath is null ? null : BitmapDecoding.Load(coverPath, 512));
            }
        }
        catch
        {
            // 网络失败静默，用户可后续重新补齐
        }
    }
}
