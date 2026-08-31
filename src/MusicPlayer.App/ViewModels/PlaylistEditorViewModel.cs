using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MusicPlayer.Core.Models;

namespace MusicPlayer.ViewModels;

public enum PlaylistMembershipFilter
{
    All,
    InPlaylist,
    OutsidePlaylist
}

/// <summary>
/// 歌单编辑器：列出全部歌曲，支持搜索 / 歌手 / 歌单内外筛选，
/// 勾选即加入歌单、取消即移出（自动重新应用筛选），可重命名，封面取前 4 首拼图。
/// </summary>
public sealed partial class PlaylistEditorViewModel : ObservableObject
{
    private readonly AppServices _services;
    private readonly List<EditableSongItem> _allItems = [];
    private readonly HashSet<long> _playlistSongIds;
    private readonly HashSet<long> _initialIds;
    private bool _suppressChanges;

    public PlaylistEditorViewModel(AppServices services, Playlist playlist)
    {
        _services = services;
        Playlist = playlist;
        _playlistSongIds = services.Playlists.GetSongIds(playlist.Id).ToHashSet();
        _initialIds = [.. _playlistSongIds]; // 进入编辑器时的快照，撤销全部改动以此为准
        _name = playlist.Name;
        ReloadAll();
    }

    public Playlist Playlist { get; }

    /// <summary>歌单名称/成员变化时通知外部刷新列表。</summary>
    public event Action? PlaylistChanged;

    public ObservableCollection<string> Artists { get; } = [];
    public ObservableCollection<EditableSongItem> Songs { get; } = [];

    [ObservableProperty]
    private string _name = "";

    [ObservableProperty]
    private string _search = "";

    [ObservableProperty]
    private string? _artistFilter;

    partial void OnSearchChanged(string value) => ApplyFilter();
    partial void OnArtistFilterChanged(string? value) => ApplyFilter();

    private PlaylistMembershipFilter _membershipFilter;
    public int MembershipFilterIndex
    {
        get => (int)_membershipFilter;
        set
        {
            _membershipFilter = (PlaylistMembershipFilter)value;
            OnPropertyChanged();
            ApplyFilter();
        }
    }

    private Bitmap? _cover;
    public Bitmap? Cover
    {
        get => _cover;
        private set => SetProperty(ref _cover, value);
    }

    public int SongCount => _playlistSongIds.Count;

    private void ReloadAll()
    {
        Artists.Clear();
        _allItems.Clear();

        foreach (var song in _services.Songs.All())
        {
            var item = new EditableSongItem(song, _playlistSongIds.Contains(song.Id));
            item.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(EditableSongItem.InPlaylist))
                {
                    OnMembershipChanged(item);
                }
            };
            _allItems.Add(item);
        }

        foreach (var artist in _allItems.Select(i => i.Artist).Distinct().OrderBy(a => a))
        {
            Artists.Add(artist);
        }

        RefreshCover();
        ApplyFilter();
    }

    private void OnMembershipChanged(EditableSongItem item)
    {
        if (_suppressChanges) return;

        if (item.InPlaylist)
        {
            _services.Playlists.AddSong(Playlist.Id, item.Id);
            _playlistSongIds.Add(item.Id);
        }
        else
        {
            _services.Playlists.RemoveSong(Playlist.Id, item.Id);
            _playlistSongIds.Remove(item.Id);
        }

        OnPropertyChanged(nameof(SongCount));
        RaiseChangeSummary();
        RefreshCover();
        ApplyFilter(); // 勾选/取消后自动重新应用筛选
        PlaylistChanged?.Invoke();
    }

    // ============ 改动保护：本次会话改动计数 + 撤销全部（防误触无挽回） ============
    /// <summary>相对进入时快照净新增数量。</summary>
    public int AddedCount => _playlistSongIds.Count(id => !_initialIds.Contains(id));
    /// <summary>相对进入时快照净移除数量。</summary>
    public int RemovedCount => _initialIds.Count(id => !_playlistSongIds.Contains(id));
    public bool HasChanges => AddedCount > 0 || RemovedCount > 0;
    public string ChangeSummaryText => HasChanges ? $"本次改动：+{AddedCount} −{RemovedCount}" : "";

    private void RaiseChangeSummary()
    {
        OnPropertyChanged(nameof(AddedCount));
        OnPropertyChanged(nameof(RemovedCount));
        OnPropertyChanged(nameof(HasChanges));
        OnPropertyChanged(nameof(ChangeSummaryText));
    }

    /// <summary>恢复进入编辑器时的快照（撤销本次全部改动）。</summary>
    [RelayCommand]
    private void UndoAll()
    {
        if (!HasChanges) return;

        // 反向应用净改动（DB）
        foreach (var id in _playlistSongIds.ToList())
        {
            if (!_initialIds.Contains(id)) _services.Playlists.RemoveSong(Playlist.Id, id);
        }
        foreach (var id in _initialIds)
        {
            if (!_playlistSongIds.Contains(id)) _services.Playlists.AddSong(Playlist.Id, id);
        }

        // 恢复内存态与 UI（静默，避免再次触发写入）
        _suppressChanges = true;
        _playlistSongIds.Clear();
        foreach (var id in _initialIds) _playlistSongIds.Add(id);
        foreach (var item in _allItems)
        {
            item.InPlaylist = _playlistSongIds.Contains(item.Id);
        }
        _suppressChanges = false;

        OnPropertyChanged(nameof(SongCount));
        RaiseChangeSummary();
        RefreshCover();
        ApplyFilter();
        PlaylistChanged?.Invoke();
    }

    private void ApplyFilter()
    {
        var q = Search.Trim();
        Songs.Clear();
        foreach (var item in _allItems)
        {
            if (q.Length > 0
                && !item.Title.Contains(q, StringComparison.OrdinalIgnoreCase)
                && !item.Artist.Contains(q, StringComparison.OrdinalIgnoreCase)
                && !item.Album.Contains(q, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            if (ArtistFilter is { Length: > 0 } artist && item.Artist != artist)
            {
                continue;
            }
            if (_membershipFilter == PlaylistMembershipFilter.InPlaylist && !item.InPlaylist)
            {
                continue;
            }
            if (_membershipFilter == PlaylistMembershipFilter.OutsidePlaylist && item.InPlaylist)
            {
                continue;
            }
            Songs.Add(item);
        }
    }

    /// <summary>把当前显示列表（含搜索/筛选）全部加入歌单（点5：批量全选）。</summary>
    [RelayCommand]
    private void SelectAll()
    {
        foreach (var item in Songs)
        {
            if (!item.InPlaylist) item.InPlaylist = true;
        }
        ApplyFilter(); // 勾选后按 InPlaylist 筛选可能影响显示
    }

    /// <summary>把当前显示列表移出歌单。</summary>
    [RelayCommand]
    private void ClearAll()
    {
        foreach (var item in Songs)
        {
            if (item.InPlaylist) item.InPlaylist = false;
        }
        ApplyFilter();
    }

    [RelayCommand]
    private void Rename()
    {
        var name = Name.Trim();
        if (name.Length == 0 || name == Playlist.Name)
        {
            Name = Playlist.Name;
            return;
        }

        _services.Playlists.Rename(Playlist.Id, name);
        Playlist.Name = name;
        PlaylistChanged?.Invoke();
    }

    private void RefreshCover()
    {
        // 取歌单前 4 首（允许无封面 → 占位格），保持歌曲顺序拼成 2×2
        var paths = _playlistSongIds
            .Take(4)
            .Select(id => _services.Covers.Get(id))
            .ToList();
        Cover = PlaylistCover.Create(paths);
    }
}
