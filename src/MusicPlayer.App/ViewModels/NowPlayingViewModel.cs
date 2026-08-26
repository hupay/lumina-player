using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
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

    public NowPlayingViewModel(PlayerController player, AppServices services)
    {
        _player = player;
        _services = services;

        _player.CurrentSongChanged += (_, _) => Dispatcher.UIThread.Post(OnCurrentSongChanged);
        _player.StateChanged += (_, _) => Dispatcher.UIThread.Post(() => OnPropertyChanged(nameof(IsPlaying)));
        _player.PositionChanged += (_, e) => Dispatcher.UIThread.Post(() => UpdateLyricIndex(e.Position));
        _player.SpectrumUpdated += (_, e) => Dispatcher.UIThread.Post(() => Magnitudes = e.Magnitudes);
    }

    public string? Title => _player.CurrentSong?.DisplayTitle;
    public string? Artist => _player.CurrentSong?.DisplayArtist;
    public string? Album => _player.CurrentSong?.DisplayAlbum;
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

    public int LyricIndex
    {
        get => _lyricIndex;
        private set => SetProperty(ref _lyricIndex, value);
    }

    public float[] Magnitudes
    {
        get => _magnitudes;
        private set => SetProperty(ref _magnitudes, value);
    }

    private void OnCurrentSongChanged()
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Artist));
        OnPropertyChanged(nameof(Album));
        OnPropertyChanged(nameof(IsPlaying));

        var song = _player.CurrentSong;
        if (song is null)
        {
            Cover = null;
            LyricLines = [];
            LyricIndex = -1;
            return;
        }

        var coverPath = _services.Covers.Get(song.Id);
        Cover = coverPath is null ? null : new Bitmap(coverPath);

        var lrc = _services.Lyrics.Get(song.Id);
        LyricLines = lrc is null ? [] : LrcParser.Parse(lrc);
        LyricIndex = -1;

        if (lrc is null || !song.HasCover)
        {
            _ = TryEnrichAsync(song);
        }
    }

    private void UpdateLyricIndex(TimeSpan position)
    {
        if (LyricLines.Count == 0)
        {
            return;
        }
        LyricIndex = LrcParser.FindLineAt(LyricLines, position);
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
                await Dispatcher.UIThread.InvokeAsync(() => LyricLines = lrc is null ? [] : LrcParser.Parse(lrc));
            }
            if (result.CoverFetched)
            {
                var coverPath = _services.Covers.Get(song.Id);
                await Dispatcher.UIThread.InvokeAsync(() => Cover = coverPath is null ? null : new Bitmap(coverPath));
            }
        }
        catch
        {
            // 网络失败静默，用户可后续重新补齐
        }
    }
}
