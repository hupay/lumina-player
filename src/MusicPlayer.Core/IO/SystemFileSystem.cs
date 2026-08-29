namespace MusicPlayer.Core.IO;

/// <summary>System.IO 实现（Windows / 桌面 / 测试）：按真实文件系统路径访问。</summary>
public sealed class SystemFileSystem : IFileSystem
{
    public bool DirectoryExists(string folder) => Directory.Exists(folder);

    public IEnumerable<IFileEntry> EnumerateFiles(string folder, bool recursive)
    {
        var option = recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
        foreach (var file in Directory.EnumerateFiles(folder, "*", option))
        {
            var info = new FileInfo(file);
            yield return new FileEntry(info.FullName, info.Name, info.Length, info.LastWriteTimeUtc);
        }
    }

    public byte[] ReadAllBytes(string path) => File.ReadAllBytes(path);

    private sealed record FileEntry(string Path, string Name, long Length, DateTime ModifiedUtc) : IFileEntry;
}
