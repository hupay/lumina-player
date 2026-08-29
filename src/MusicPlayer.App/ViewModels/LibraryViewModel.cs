using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MusicPlayer.Core.Models;

namespace MusicPlayer.ViewModels;

/// <summary>媒体库页：歌曲 / 专辑 / 歌手 + 搜索 + 文件夹导入。</summary>
public sealed partial class LibraryViewModel : ObservableObject
{
    private readonly AppServices _services;
    private readonly MainViewModel _main;
    private readonly Func<Task<string?>>? _pickFolder;
    private readonly Func<Task<string?>>? _pickImage;
    private string _search = "";
    private int _tab;
    private SongItem? _selectedSong;
    private string _status = "";
    private string _newPlaylistName = "";
    private PlaylistItem? _selectedPlaylist;
    private PlaylistItem? _addToPlaylistTarget;

    public LibraryViewModel(AppServices services, MainViewModel main, Func<Task<string?>>? pickFolder, Func<Task<string?>>? pickImage)
    {
        _services = services;
        _main = main;
        _pickFolder = pickFolder;
        _pickImage = pickImage;
        Covers = new CoverLoader(services.Covers);
        SelectedSongs.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(SelectedCountText));
            OnPropertyChanged(nameof(HasSelection));
        };
        Playlists.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasPlaylists));
        // 封面保存后刷新（专辑卡片等封面来源）
        services.Covers.CoverSaved += _ => Dispatcher.UIThread.Post(Reload);
        Reload();
    }

    public ObservableCollection<SongItem> Songs { get; } = [];
    public ObservableCollection<AlbumItem> Albums { get; } = [];
    public ObservableCollection<SongItem> SelectedSongs { get; } = [];
    public ObservableCollection<PlaylistItem> Playlists { get; } = [];
    public ObservableCollection<ArtistItem> Artists { get; } = [];
    public CoverLoader Covers { get; }

    private PlaylistEditorViewModel? _editor;
    /// <summary>当前编辑的歌单（Playlists 页签右侧面板）。</summary>
    public PlaylistEditorViewModel? Editor
    {
        get => _editor;
        private set
        {
            if (SetProperty(ref _editor, value))
            {
                OnPropertyChanged(nameof(HasEditor));
            }
        }
    }

    public bool HasEditor => Editor is not null;

    public int Tab
    {
        get => _tab;
        set
        {
            if (SetProperty(ref _tab, value))
            {
                OnPropertyChanged(nameof(IsSongsTab));
                OnPropertyChanged(nameof(IsAlbumsTab));
                OnPropertyChanged(nameof(IsArtistsTab));
                OnPropertyChanged(nameof(IsPlaylistsTab));
            }
        }
    }

    public bool IsSongsTab => Tab == 0;
    public bool IsAlbumsTab => Tab == 1;
    public bool IsArtistsTab => Tab == 2;
    public bool IsPlaylistsTab => Tab == 3;

    [RelayCommand]
    private void ShowSongs() { Tab = 0; Status = ""; }

    [RelayCommand]
    private void ShowAlbums() { Tab = 1; Status = ""; }

    [RelayCommand]
    private void ShowArtists() { Tab = 2; Status = ""; }

    [RelayCommand]
    private void ShowPlaylists()
    {
        Tab = 3;
        Status = "";
        // 进入歌单页默认选中第一个（若尚未选中）
        if (SelectedPlaylist is null && Playlists.Count > 0)
        {
            SelectedPlaylist = Playlists[0];
        }
    }

    public SongItem? SelectedSong
    {
        get => _selectedSong;
        set => SetProperty(ref _selectedSong, value);
    }

    public string Status
    {
        get => _status;
        private set
        {
            if (SetProperty(ref _status, value))
            {
                OnPropertyChanged(nameof(HasStatus));
            }
        }
    }

    public bool HasStatus => _status.Length > 0;

    public string NewPlaylistName
    {
        get => _newPlaylistName;
        set => SetProperty(ref _newPlaylistName, value);
    }

    public PlaylistItem? SelectedPlaylist
    {
        get => _selectedPlaylist;
        set
        {
            if (SetProperty(ref _selectedPlaylist, value))
            {
                OnPropertyChanged(nameof(HasSelectedPlaylist));
                OpenEditor(value);
            }
        }
    }

    public bool HasSelectedPlaylist => SelectedPlaylist is not null;

    [ObservableProperty]
    private bool _isCreatingNewPlaylist;

    [ObservableProperty]
    private bool _isRenamingPlaylist;

    [ObservableProperty]
    private string _renameInput = "";

    /// <summary>「加入歌单」下拉框选中的目标歌单。</summary>
    public PlaylistItem? AddToPlaylistTarget
    {
        get => _addToPlaylistTarget;
        set => SetProperty(ref _addToPlaylistTarget, value);
    }

    private void OpenEditor(PlaylistItem? item)
    {
        if (item is null)
        {
            Editor = null;
            return;
        }

        var editor = new PlaylistEditorViewModel(_services, item.Playlist);
        editor.PlaylistChanged += () => RefreshPlaylistItem(editor);
        Editor = editor;
    }

    private void RefreshPlaylistItem(PlaylistEditorViewModel editor)
    {
        var item = Playlists.FirstOrDefault(p => p.Id == editor.Playlist.Id);
        item?.Update(editor.Playlist.Name, editor.SongCount);
    }

    public string SelectedCountText => SelectedSongs.Count > 0 ? $"已选 {SelectedSongs.Count} 首" : "";
    public bool HasSelection => SelectedSongs.Count > 0;
    public bool HasPlaylists => Playlists.Count > 0;

    [RelayCommand]
    private void SelectAllSongs()
    {
        foreach (var s in Songs) s.IsSelected = true;
    }

    [RelayCommand]
    private void ClearSelection()
    {
        foreach (var s in Songs) s.IsSelected = false;
    }

    public string SearchText
    {
        get => _search;
        set
        {
            if (SetProperty(ref _search, value))
            {
                Reload();
            }
        }
    }

    /// <summary>刷新媒体库数据（歌曲/专辑/歌手）。</summary>
    public void Reload()
    {
        var songs = string.IsNullOrWhiteSpace(_search)
            ? _services.Songs.All()
            : _services.Songs.Search(_search);

        Songs.Clear();
        var index = 1;
        foreach (var song in songs)
        {
            var item = new SongItem(song) { Index = index++ };
            item.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(SongItem.IsSelected))
                {
                    if (item.IsSelected)
                    {
                        if (!SelectedSongs.Contains(item))
                        {
                            SelectedSongs.Add(item);
                        }
                    }
                    else
                    {
                        SelectedSongs.Remove(item);
                    }
                }
            };
            Songs.Add(item);
        }

        Albums.Clear();
        foreach (var album in _services.Songs.GetAlbums())
        {
            Albums.Add(new AlbumItem(album, Covers));
        }

        Artists.Clear();
        foreach (var artist in _services.Songs.GetArtists())
        {
            Artists.Add(new ArtistItem(artist, _services.ArtistImages));
        }

        Playlists.Clear();
        foreach (var playlist in _services.Playlists.All())
        {
            var item = new PlaylistItem(playlist);
            item.SongCount = _services.Playlists.GetSongIds(playlist.Id).Count;
            Playlists.Add(item);
        }

        // 歌单页默认选中第一个歌单，便于直接浏览
        if (Tab == 3 && SelectedPlaylist is null && Playlists.Count > 0)
        {
            SelectedPlaylist = Playlists[0];
        }
    }

    /// <summary>从媒体库第 index 首开始播放。</summary>
    public void PlayFromIndex(int index)
    {
        if (index < 0 || index >= Songs.Count)
        {
            return;
        }
        var songs = Songs.Select(s => s.Song).ToList();
        _ = _main.PlaySongsAsync(songs, index, "媒体库", "all");
    }

    public void PlaySong(SongItem item)
    {
        var index = Songs.IndexOf(item);
        if (index >= 0)
        {
            PlayFromIndex(index);
        }
    }

    public void PlayAlbum(AlbumItem album)
    {
        var songs = _services.Songs.GetByAlbum(album.Name, album.AlbumArtist);
        if (songs.Count > 0)
        {
            _ = _main.PlaySongsAsync(songs, 0, $"专辑：{album.Name}", "album", $"{album.Name}|{album.AlbumArtist}");
        }
    }

    public void PlayArtist(ArtistItem artist)
    {
        var songs = _services.Songs.GetByArtist(artist.Name);
        if (songs.Count > 0)
        {
            _ = _main.PlaySongsAsync(songs, 0, $"歌手：{artist.Name}", "artist", artist.Name);
        }
    }

    [RelayCommand]
    private async Task ImportFolderAsync()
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
        await Dispatcher.UIThread.InvokeAsync(Reload);
        Status = $"已导入：新增 {result.Added}，更新 {result.Updated}，跳过 {result.Skipped}";
    }

    // ============ 更换封面（用户手动设置，之后不再依赖网络采集） ============
    [RelayCommand]
    public async Task ChangeCoverAsync(SongItem? item)
    {
        if (item is null || _pickImage is null)
        {
            return;
        }
        var path = await _pickImage();
        if (path is null)
        {
            return;
        }

        var bytes = await File.ReadAllBytesAsync(path);
        if (bytes.Length == 0)
        {
            return;
        }

        // 保存封面文件并以"已具备封面"标记，此后在线补齐会跳过该歌
        _services.Covers.Save(item.Id, bytes);
        var song = _services.Songs.GetById(item.Id);
        if (song is not null)
        {
            song.HasCover = true;
            song.CoverSource = SongCoverSource.Embedded;
            _services.Songs.Upsert(song);
        }

        Covers.Invalidate(item.Id);
        await Dispatcher.UIThread.InvokeAsync(Reload);
    }

    // ============ 编辑歌曲信息（标题/歌手/专辑等，点8） ============
    [ObservableProperty] private bool _isEditingSong;
    [ObservableProperty] private long _editSongId;
    [ObservableProperty] private string _editTitle = "";
    [ObservableProperty] private string _editArtist = "";
    [ObservableProperty] private string _editAlbum = "";
    [ObservableProperty] private string _editAlbumArtist = "";
    [ObservableProperty] private string _editGenre = "";

    [RelayCommand]
    private void BeginEditSong(SongItem? item)
    {
        if (item?.Song is not { } s) return;
        EditSongId = s.Id;
        EditTitle = s.Title;
        EditArtist = s.Artist;
        EditAlbum = s.Album;
        EditAlbumArtist = s.AlbumArtist;
        EditGenre = s.Genre;
        IsEditingSong = true;
    }

    [RelayCommand]
    private void ApplyEditSong()
    {
        var song = _services.Songs.GetById(EditSongId);
        if (song is not null)
        {
            song.Title = EditTitle;
            song.Artist = EditArtist;
            song.Album = EditAlbum;
            song.AlbumArtist = EditAlbumArtist;
            song.Genre = EditGenre;
            _services.Songs.Upsert(song);
        }
        IsEditingSong = false;
        Reload();
    }

    [RelayCommand]
    private void CancelEditSong() => IsEditingSong = false;

    // ============ 从媒体库移除歌曲 ============
    [RelayCommand]
    public void DeleteSong(SongItem? item)
    {
        if (item is null) return;
        _services.Songs.Delete(item.Id);
        _services.Covers.Delete(item.Id);
        Covers.Invalidate(item.Id);

        // 若正播放这首歌，跳过（移除后队列重建或停止交由 Player 处理）
        if (_main.Player.CurrentSong?.Id == item.Id)
        {
            _main.Player.Queue.RemoveSong(item.Id);
        }

        Reload();
    }

    // ============ 歌单管理 ============

    [RelayCommand]
    private void BeginCreatePlaylist() => IsCreatingNewPlaylist = true;

    [RelayCommand]
    private void CancelCreatePlaylist()
    {
        NewPlaylistName = "";
        IsCreatingNewPlaylist = false;
    }

    [RelayCommand]
    private void CreatePlaylist()
    {
        var name = NewPlaylistName.Trim();
        if (name.Length == 0)
        {
            return;
        }

        var id = _services.Playlists.Create(name);
        NewPlaylistName = "";
        IsCreatingNewPlaylist = false;
        Reload();
        SelectedPlaylist = Playlists.FirstOrDefault(p => p.Id == id);
        Tab = 3;
    }

    [RelayCommand]
    private void BeginRename()
    {
        if (Editor is null)
        {
            return;
        }
        RenameInput = Editor.Name;
        IsRenamingPlaylist = true;
    }

    [RelayCommand]
    private void CancelRename()
    {
        RenameInput = "";
        IsRenamingPlaylist = false;
    }

    [RelayCommand]
    private void ApplyRename()
    {
        if (Editor is null)
        {
            return;
        }
        var name = RenameInput.Trim();
        if (name.Length > 0)
        {
            Editor.Name = name;
            Editor.RenameCommand.Execute(null); // Editor.Rename 内部持久化并刷新
        }
        RenameInput = "";
        IsRenamingPlaylist = false;
    }

    [RelayCommand]
    private void DeleteSelectedPlaylist()
    {
        if (SelectedPlaylist is not { } playlist)
        {
            return;
        }

        _services.Playlists.Delete(playlist.Id);
        SelectedPlaylist = null;
        Reload();
        Status = $"已删除歌单「{playlist.Name}」";
    }

    [RelayCommand]
    private void AddSelectedToPlaylist()
    {
        if (AddToPlaylistTarget is not { } target || SelectedSongs.Count == 0)
        {
            Status = "请先选择歌曲和目标歌单";
            return;
        }

        foreach (var item in SelectedSongs)
        {
            _services.Playlists.AddSong(target.Id, item.Id);
        }
        target.SongCount += SelectedSongs.Count;
        Status = $"已将 {SelectedSongs.Count} 首加入「{target.Name}」";
        SelectedSongs.Clear();
        if (Editor?.Playlist.Id == target.Id)
        {
            OpenEditor(target); // 重新打开编辑器以反映新增成员
        }
    }

    [RelayCommand]
    private void PlayCurrentPlaylist()
    {
        if (SelectedPlaylist is not { } playlist)
        {
            return;
        }

        var songs = _services.Songs.GetByPlaylist(playlist.Playlist.Id);
        if (songs.Count > 0)
        {
            _ = _main.PlaySongsAsync(songs, 0, $"歌单：{playlist.Name}", "playlist", playlist.Id.ToString());
        }
    }

}
