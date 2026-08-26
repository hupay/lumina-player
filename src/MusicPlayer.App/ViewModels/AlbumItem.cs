using Avalonia.Media.Imaging;
using MusicPlayer.Core.Models;

namespace MusicPlayer.ViewModels;

/// <summary>专辑卡片展示包装（含封面）。</summary>
public sealed class AlbumItem(Album album, CoverLoader covers)
{
    public Album Album { get; } = album;
    public string Name => Album.Name;
    public string AlbumArtist => Album.AlbumArtist;
    public string SongCountText => $"{Album.SongCount} 首";
    public Bitmap? Cover => Album.CoverSongId is { } id ? covers.Get(id) : null;
}
