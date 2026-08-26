using CommunityToolkit.Mvvm.ComponentModel;
using MusicPlayer.Core.Models;

namespace MusicPlayer.ViewModels;

/// <summary>左侧歌单列表项（可观察名称与歌曲数，支持实时刷新）。</summary>
public sealed partial class PlaylistItem : ObservableObject
{
    public PlaylistItem(Playlist playlist)
    {
        Playlist = playlist;
        _name = playlist.Name;
    }

    public Playlist Playlist { get; }
    public long Id => Playlist.Id;

    [ObservableProperty]
    private string _name;

    [ObservableProperty]
    private int _songCount;

    public void Update(string name, int songCount)
    {
        Name = name;
        SongCount = songCount;
    }
}
