using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace MusicPlayer.ViewModels;

/// <summary>把歌单前几首歌曲的封面拼成 2×2 拼图作为歌单封面。</summary>
public static class PlaylistCover
{
    public static Bitmap? Create(IReadOnlyList<string?> coverPaths)
    {
        var covers = coverPaths.Where(p => p is not null).Take(4).ToList();
        if (covers.Count == 0)
        {
            return null;
        }

        const int size = 168;
        var cols = covers.Count == 1 ? 1 : 2;
        var rows = covers.Count <= 2 ? 1 : 2;

        var bitmap = new RenderTargetBitmap(new PixelSize(size, size), new Vector(size, size));
        using var ctx = bitmap.CreateDrawingContext();
        ctx.FillRectangle(new SolidColorBrush(Color.Parse("#1D1D22")), new Rect(0, 0, size, size));

        var cellW = size / cols;
        var cellH = size / rows;
        for (var i = 0; i < covers.Count; i++)
        {
            using var cover = new Bitmap(covers[i]!);
            var x = (i % cols) * cellW;
            var y = (i / cols) * cellH;
            ctx.DrawImage(cover, new Rect(0, 0, cover.PixelSize.Width, cover.PixelSize.Height), new Rect(x, y, cellW, cellH));
        }
        return bitmap;
    }
}
