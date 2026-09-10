using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using MusicPlayer.Core.Models;
using MusicPlayer.Core.Online;

namespace MusicPlayer.ViewModels;

/// <summary>歌手卡片：图片在上、名字在下；图片缺失时在线拉取缓存。</summary>
public sealed partial class ArtistItem : ObservableObject
{
    private readonly ArtistImageService _service;

    public ArtistItem(Artist artist, ArtistImageService service)
    {
        Artist = artist;
        _service = service;
        if (service.GetLocalPath(artist.Name) is { } local)
        {
            Cover = BitmapDecoding.Load(local, 256);   // 头像位远小于原图，按 256px 解码省内存
        }
        else
        {
            _ = FetchAsync();
        }
    }

    public Artist Artist { get; }
    public string Name => Artist.Name;
    public string SongCountText => $"{Artist.SongCount} 首";

    private Bitmap? _cover;
    public Bitmap? Cover
    {
        get => _cover;
        private set => SetProperty(ref _cover, value);
    }

    private async Task FetchAsync()
    {
        var path = await _service.FetchAsync(Artist.Name);
        if (path is not null)
        {
            Cover = BitmapDecoding.Load(path, 256); // 在 UI 线程恢复（从 UI 线程发起）
        }
    }

    /// <summary>对缺图项再试一次（进入歌手页时调用；服务端有失败冷却，重复调用不会撞对端限流）。</summary>
    public async Task EnsureCoverAsync()
    {
        if (Cover is not null)
        {
            return;
        }
        var path = await _service.FetchAsync(Artist.Name);
        if (path is not null)
        {
            Cover = BitmapDecoding.Load(path, 256);
        }
    }
}
