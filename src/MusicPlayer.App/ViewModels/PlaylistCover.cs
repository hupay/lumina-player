using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace MusicPlayer.ViewModels;

/// <summary>
/// 把歌单前 4 首歌曲封面拼成固定 2×2 拼图（类似微信群头像）：
/// 第 1~4 首各占一格，无封面的格用默认占位色填充。
/// </summary>
public static class PlaylistCover
{
    private const int Size = 168;
    private static readonly IBrush Placeholder = new SolidColorBrush(Color.Parse("#26262C"));
    private static readonly IBrush BorderBrush = new SolidColorBrush(Color.Parse("#2C2C33"));

    /// <param name="coverPaths">前 4 首歌的封面路径数组，允许 null（用占位格）。</param>
    public static Bitmap? Create(IReadOnlyList<string?> coverPaths)
    {
        var bitmap = new RenderTargetBitmap(new PixelSize(Size, Size), new Vector(Size, Size));
        using var ctx = bitmap.CreateDrawingContext();

        const int cell = Size / 2;
        for (var i = 0; i < 4; i++)
        {
            var x = (i % 2) * cell;
            var y = (i / 2) * cell;
            var rect = new Rect(x, y, cell, cell);
            var path = i < coverPaths.Count ? coverPaths[i] : null;

            if (path is not null && File.Exists(path))
            {
                using var cover = new Bitmap(path);
                ctx.DrawImage(cover, new Rect(0, 0, cover.PixelSize.Width, cover.PixelSize.Height), rect);
            }
            else
            {
                ctx.FillRectangle(Placeholder, rect);
            }
            ctx.DrawRectangle(null, new Pen(BorderBrush, 0.5), rect);
        }

        return bitmap;
    }
}
