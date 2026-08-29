namespace MusicPlayer.Core.IO;

/// <summary>文件条目元数据。<see cref="Path"/> 是平台文件标识符（Windows 真实路径；Android content:// URI）。</summary>
public interface IFileEntry
{
    /// <summary>平台文件标识符：Windows 为本地路径，Android 为 SAF content:// URI。</summary>
    string Path { get; }

    /// <summary>显示名（含扩展名，用于判断音频格式）。</summary>
    string Name { get; }

    /// <summary>文件字节数。</summary>
    long Length { get; }

    /// <summary>最后修改时间（UTC）。</summary>
    DateTime ModifiedUtc { get; }
}

/// <summary>
/// 平台文件访问抽象：<see cref="MediaScanner"/> 等通过它枚举目录与读取元数据，
/// 不再直接依赖 System.IO，从而支持 Android SAF 的 content:// URI 访问。
/// </summary>
public interface IFileSystem
{
    bool DirectoryExists(string folder);

    /// <summary>递归（或仅顶层）枚举目录下的全部文件（不含目录本身）。</summary>
    IEnumerable<IFileEntry> EnumerateFiles(string folder, bool recursive);

    /// <summary>按路径读全部字节（Windows 读取实路径；Android 通过 ContentResolver 读 content://），供内容 hash 计算。</summary>
    byte[] ReadAllBytes(string path);
}
