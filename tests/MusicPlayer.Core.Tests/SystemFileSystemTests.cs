using MusicPlayer.Core.IO;

namespace MusicPlayer.Core.Tests;

public class SystemFileSystemTests
{
    [Fact]
    public void DirectoryExists_returns_true_for_existing()
    {
        using var dir = new TempDir();
        Assert.True(new SystemFileSystem().DirectoryExists(dir.Path));
    }

    [Fact]
    public void DirectoryExists_returns_false_for_missing()
    {
        Assert.False(new SystemFileSystem().DirectoryExists(Path.Combine(Path.GetTempPath(), "mp_no_such_dir_xyz")));
    }

    [Fact]
    public void EnumerateFiles_recursive_returns_all_files_with_metadata()
    {
        using var dir = new TempDir();
        File.WriteAllText(Path.Combine(dir.Path, "a.mp3"), "x");
        Directory.CreateDirectory(Path.Combine(dir.Path, "sub"));
        File.WriteAllText(Path.Combine(dir.Path, "sub", "b.flac"), "yy");

        var files = new SystemFileSystem().EnumerateFiles(dir.Path, recursive: true).ToList();

        Assert.Equal(2, files.Count);
        var a = files.Single(f => f.Name == "a.mp3");
        Assert.Equal(Path.Combine(dir.Path, "a.mp3"), a.Path);
        Assert.Equal(1, a.Length);
        Assert.True(a.ModifiedUtc > DateTime.UtcNow.AddMinutes(-1));

        var b = files.Single(f => f.Name == "b.flac");
        Assert.Equal(Path.Combine(dir.Path, "sub", "b.flac"), b.Path);
        Assert.Equal(2, b.Length);
    }

    [Fact]
    public void EnumerateFiles_nonRecursive_ignores_subdirectories()
    {
        using var dir = new TempDir();
        File.WriteAllText(Path.Combine(dir.Path, "a.mp3"), "x");
        Directory.CreateDirectory(Path.Combine(dir.Path, "sub"));
        File.WriteAllText(Path.Combine(dir.Path, "sub", "b.flac"), "y");

        var files = new SystemFileSystem().EnumerateFiles(dir.Path, recursive: false).ToList();

        Assert.Single(files);
        Assert.Equal("a.mp3", files[0].Name);
    }

    [Fact]
    public void OpenRead_streams_file_contents()
    {
        using var dir = new TempDir();
        var file = Path.Combine(dir.Path, "a.mp3");
        File.WriteAllText(file, "hello");

        using var s = new SystemFileSystem().OpenRead(file);
        using var reader = new StreamReader(s);

        Assert.Equal("hello", reader.ReadToEnd());
    }
}
