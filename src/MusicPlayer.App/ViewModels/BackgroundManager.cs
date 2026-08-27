using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using MusicPlayer.Core.Data;
using MusicPlayer.Core.Playback;

namespace MusicPlayer.ViewModels;

/// <summary>
/// 窗口背景图源：跟随当前歌曲封面 / 自定义图片 / 无。
/// 背景在 MainWindow 中叠加模糊 + 左侧虚化渐变遮罩。
/// </summary>
public sealed partial class BackgroundManager : ObservableObject
{
    private readonly AppServices _services;
    private readonly PlayerController _player;
    private string _mode = "cover";
    private string? _path;

    public BackgroundManager(AppServices services, PlayerController player)
    {
        _services = services;
        _player = player;
        _player.CurrentSongChanged += (_, _) => Dispatcher.UIThread.Post(Refresh);
    }

    [ObservableProperty]
    private Bitmap? _image;

    public void ApplySettings(PlaybackSettings settings)
    {
        _mode = settings.BackgroundMode;
        _path = settings.BackgroundPath;
        Refresh();
    }

    public void SetSource(string mode, string? path)
    {
        _mode = mode;
        _path = path;
        Refresh();
    }

    public void Refresh()
    {
        Bitmap? bmp = _mode switch
        {
            "custom" when _path is { Length: > 0 } p && File.Exists(p) => Load(p),
            "cover" => LoadCover(),
            _ => null
        };
        Image = bmp;
    }

    private Bitmap? LoadCover()
    {
        var song = _player.CurrentSong;
        if (song is null)
        {
            return null;
        }
        var path = _services.Covers.Get(song.Id);
        return path is null ? null : Load(path);
    }

    private static Bitmap? Load(string path)
    {
        try
        {
            return new Bitmap(path);
        }
        catch
        {
            return null;
        }
    }
}
