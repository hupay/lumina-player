using MusicPlayer.Core.Data;

namespace MusicPlayer.Core.Tests;

public class CoverRepoTests
{
    private static readonly byte[] JpegBytes = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x01];
    private static readonly byte[] PngBytes = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    [Fact]
    public void Save_writes_jpg_and_get_returns_path()
    {
        using var dir = new TempDir();
        var repo = new CoverRepo(dir.Path);

        repo.Save(1, JpegBytes);

        var path = repo.Get(1);
        Assert.NotNull(path);
        Assert.EndsWith(".jpg", path);
        Assert.True(File.Exists(path));
    }

    [Fact]
    public void Save_detects_png_extension()
    {
        using var dir = new TempDir();
        var repo = new CoverRepo(dir.Path);

        repo.Save(1, PngBytes);

        Assert.EndsWith(".png", repo.Get(1));
    }

    [Fact]
    public void Get_returns_null_when_missing()
    {
        using var dir = new TempDir();
        var repo = new CoverRepo(dir.Path);

        Assert.Null(repo.Get(999));
    }

    [Fact]
    public void Save_replaces_stale_extension()
    {
        using var dir = new TempDir();
        var repo = new CoverRepo(dir.Path);

        repo.Save(1, JpegBytes);
        repo.Save(1, PngBytes);

        Assert.EndsWith(".png", repo.Get(1));
        Assert.False(File.Exists(Path.Combine(dir.Path, "1.jpg")));
    }

    [Fact]
    public void Delete_removes_file()
    {
        using var dir = new TempDir();
        var repo = new CoverRepo(dir.Path);
        repo.Save(1, JpegBytes);

        repo.Delete(1);

        Assert.Null(repo.Get(1));
    }
}
