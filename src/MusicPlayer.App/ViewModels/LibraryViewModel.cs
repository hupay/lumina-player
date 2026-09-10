using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MusicPlayer.Core.MediaLibrary;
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
                NotifyPanels();
            }
        }
    }

    public bool IsSongsTab => Tab == 0;
    public bool IsAlbumsTab => Tab == 1;
    public bool IsArtistsTab => Tab == 2;
    public bool IsPlaylistsTab => Tab == 3;

    // 面板显隐 = 选中该 tab 且不在详情页。详情页是浮层且左栏透明，
    // 若底层 tab 内容仍可见就会"没彻底遮罩"透出来（专辑墙/歌曲列表穿到详情页上）。
    public bool ShowSongsPanel => IsSongsTab && !IsDetail;
    public bool ShowAlbumsPanel => IsAlbumsTab && !IsDetail;
    public bool ShowArtistsPanel => IsArtistsTab && !IsDetail;
    public bool ShowPlaylistsPanel => IsPlaylistsTab && !IsDetail;

    private void NotifyPanels()
    {
        OnPropertyChanged(nameof(ShowSongsPanel));
        OnPropertyChanged(nameof(ShowAlbumsPanel));
        OnPropertyChanged(nameof(ShowArtistsPanel));
        OnPropertyChanged(nameof(ShowPlaylistsPanel));
    }

    // 切 tab = 顶层导航：若正处在专辑/歌手详情浮层，先退出。
    // 否则详情会继续盖在新 tab 上（表现为"切了歌手，但二栏结构还在"）。
    private void ExitDetail()
    {
        if (!IsDetail)
        {
            return;
        }
        _detailTab = -1;
        OnPropertyChanged(nameof(IsDetail));
        OnPropertyChanged(nameof(IsAlbumDetail));
        OnPropertyChanged(nameof(IsArtistDetail));
        DetailSongs.Clear();
        NotifyPanels();
    }

    [RelayCommand]
    private void ShowSongs() { ExitDetail(); Tab = 0; Status = ""; }

    [RelayCommand]
    private void ShowAlbums() { ExitDetail(); Tab = 1; Status = ""; }

    [RelayCommand]
    private void ShowArtists()
    {
        ExitDetail();
        Tab = 2;
        Status = "";
        // 进歌手页时给缺图项补拉一次：此前失败会连同"无图"一起缓存，导致图片永远不出现
        foreach (var artist in Artists)
        {
            _ = artist.EnsureCoverAsync();
        }
    }

    [RelayCommand]
    private void ShowPlaylists()
    {
        ExitDetail();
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

    private CancellationTokenSource? _searchDebounce;

    public string SearchText
    {
        get => _search;
        set
        {
            if (SetProperty(ref _search, value))
            {
                // 300ms 防抖，避免逐字全库查询
                _searchDebounce?.Cancel();
                var cts = _searchDebounce = new CancellationTokenSource();
                _ = Task.Run(async () =>
                {
                    try
                    {
                        await Task.Delay(300, cts.Token);
                        await Dispatcher.UIThread.InvokeAsync(Reload);
                    }
                    catch (TaskCanceledException)
                    {
                        // 被更新的输入取消
                    }
                });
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

    // ============ 专辑/歌手详情页（点卡片进详情，不再直接播放） ============
    private int _detailTab = -1; // -1 无详情，0 专辑，1 歌手

    public bool IsDetail => _detailTab >= 0;
    public bool IsAlbumDetail => _detailTab == 0;
    public bool IsArtistDetail => _detailTab == 1;
    public string DetailTitle { get; private set; } = "";
    public string DetailSubtitle { get; private set; } = "";
    public string DetailSongCountText { get; private set; } = "";
    public Avalonia.Media.Imaging.Bitmap? DetailCover { get; private set; }
    public ObservableCollection<SongItem> DetailSongs { get; } = [];

    public void OpenAlbumDetail(AlbumItem album)
    {
        var songs = _services.Songs.GetByAlbum(album.Name, album.AlbumArtist);
        SetDetail(0, album.Name, album.AlbumArtist, album.Cover, songs);
    }

    public void OpenArtistDetail(ArtistItem artist)
    {
        var songs = _services.Songs.GetByArtist(artist.Name);
        SetDetail(1, artist.Name, $"共 {artist.SongCountText}", artist.Cover, songs);
    }

    private void SetDetail(int tab, string title, string subtitle, Avalonia.Media.Imaging.Bitmap? cover, IReadOnlyList<Song> songs)
    {
        _detailTab = tab;
        OnPropertyChanged(nameof(IsDetail));
        OnPropertyChanged(nameof(IsAlbumDetail));
        OnPropertyChanged(nameof(IsArtistDetail));
        NotifyPanels();
        DetailTitle = title;
        DetailSubtitle = subtitle;
        DetailCover = cover;
        DetailSongCountText = $"{songs.Count} 首";
        OnPropertyChanged(nameof(DetailTitle));
        OnPropertyChanged(nameof(DetailSubtitle));
        OnPropertyChanged(nameof(DetailCover));
        OnPropertyChanged(nameof(DetailSongCountText));
        DetailSongs.Clear();
        var index = 1;
        foreach (var s in songs)
        {
            DetailSongs.Add(new SongItem(s, Covers) { Index = index++ });
        }
    }

    [RelayCommand]
    private void BackFromDetail()
    {
        ExitDetail();
        Reload();
    }

    [RelayCommand]
    private void PlayDetailAll()
    {
        if (DetailSongs.Count == 0) return;
        PlayDetailFromIndex(0);
    }

    public void PlayDetailFromIndex(int index)
    {
        if (index < 0 || index >= DetailSongs.Count) return;
        var songs = DetailSongs.Select(s => s.Song).ToList();
        var (kind, arg, title) = _detailTab == 0
            ? ("album", $"{DetailTitle}|{DetailSubtitle}", $"专辑：{DetailTitle}")
            : ("artist", DetailTitle, $"歌手：{DetailTitle}");
        _ = _main.PlaySongsAsync(songs, index, title, kind, arg);
    }

    [ObservableProperty] private bool _isImporting;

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

        IsImporting = true;
        Status = "正在扫描导入…";
        try
        {
            var result = await Task.Run(() => _services.Scanner.ScanFolder(folder));
            await Dispatcher.UIThread.InvokeAsync(Reload);
            Status = $"已导入：新增 {result.Added}，更新 {result.Updated}，跳过 {result.Skipped}";
        }
        finally
        {
            IsImporting = false;
        }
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

    // ============ 在资源管理器中显示（仅 Windows） ============
    [RelayCommand]
    private void RevealInExplorer(SongItem? item)
    {
        if (item?.Song.FilePath is not { Length: > 0 } path || !OperatingSystem.IsWindows()) return;
        if (File.Exists(path))
        {
            System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{path}\"");
        }
        else if (Path.GetDirectoryName(path) is { } dir && Directory.Exists(dir))
        {
            // 文件已不存在时打开所在目录
            System.Diagnostics.Process.Start("explorer.exe", dir);
        }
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

    // ============ 从媒体库移除歌曲（带二次确认，与删目录/清重复一致） ============
    [ObservableProperty] private bool _isConfirmDeleteSong;
    [ObservableProperty] private SongItem? _pendingDeleteSong;

    public string DeleteSongConfirmText => PendingDeleteSong is { } s
        ? $"将从媒体库移除「{s.Title} - {s.Artist}」，并清理其在歌单、播放历史、歌词中的关联（文件本身不会删除）。确认移除？"
        : "";

    [RelayCommand]
    public void DeleteSong(SongItem? item)
    {
        if (item is null) return;
        PendingDeleteSong = item;
        IsConfirmDeleteSong = true;
    }

    [RelayCommand]
    private void ConfirmDeleteSong()
    {
        if (PendingDeleteSong is not { } item) return;
        _services.Songs.Delete(item.Id);
        _services.Covers.Delete(item.Id);
        Covers.Invalidate(item.Id);

        // 若正播放这首歌，跳过（移除后队列重建或停止交由 Player 处理）
        if (_main.Player.CurrentSong?.Id == item.Id)
        {
            _main.Player.Queue.RemoveSong(item.Id);
        }

        PendingDeleteSong = null;
        IsConfirmDeleteSong = false;
        Reload();
    }

    [RelayCommand]
    private void CancelDeleteSong()
    {
        PendingDeleteSong = null;
        IsConfirmDeleteSong = false;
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

    // ============ 删除歌单（带二次确认） ============
    [ObservableProperty] private bool _isConfirmDeletePlaylist;
    [ObservableProperty] private PlaylistItem? _pendingDeletePlaylist;

    public string DeletePlaylistConfirmText => PendingDeletePlaylist is { } p
        ? $"将删除歌单「{p.Name}」（含 {p.SongCount} 首歌的关联），歌曲文件不受影响。确认删除？"
        : "";

    [RelayCommand]
    private void DeleteSelectedPlaylist()
    {
        if (SelectedPlaylist is not { } playlist)
        {
            return;
        }

        PendingDeletePlaylist = playlist;
        IsConfirmDeletePlaylist = true;
    }

    [RelayCommand]
    private void ConfirmDeletePlaylist()
    {
        if (PendingDeletePlaylist is not { } playlist)
        {
            return;
        }

        _services.Playlists.Delete(playlist.Id);
        SelectedPlaylist = null;
        PendingDeletePlaylist = null;
        IsConfirmDeletePlaylist = false;
        Reload();
        Status = $"已删除歌单「{playlist.Name}」";
    }

    [RelayCommand]
    private void CancelDeletePlaylist()
    {
        PendingDeletePlaylist = null;
        IsConfirmDeletePlaylist = false;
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

    /// <summary>从歌单里点击的那首开始播放（沿用当前播放模式：顺序/单曲/列表循环/随机）。
    /// 只有歌单成员行可播——编辑器列的是全库歌曲，非成员不属于该歌单。</summary>
    public void PlayCurrentPlaylistFrom(EditableSongItem? item)
    {
        if (SelectedPlaylist is not { } playlist || item is null)
        {
            return;
        }

        if (!item.InPlaylist)
        {
            // 编辑器列的是全库歌曲，非成员不属于该歌单：明确提示，别静默无反应
            Status = $"「{item.Title}」不在该歌单内，勾选加入后可双击播放";
            return;
        }

        var songs = _services.Songs.GetByPlaylist(playlist.Playlist.Id);
        var index = PlaylistPlayback.IndexOf(songs, item.Id);
        if (index >= 0)
        {
            _ = _main.PlaySongsAsync(songs, index, $"歌单：{playlist.Name}", "playlist", playlist.Id.ToString());
        }
    }

}
