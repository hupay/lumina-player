using MusicPlayer.Core.Data;

namespace MusicPlayer.Core.Tests;

/// <summary>每个测试用例使用独立的临时文件 SQLite 库，用完即删。</summary>
public sealed class TempDb : IDisposable
{
    public string DbPath { get; } = Path.Combine(Path.GetTempPath(), $"mp_test_{Guid.NewGuid():N}.db");
    public Database Db { get; }

    public TempDb()
    {
        Db = new Database(DbPath);
    }

    public void Dispose()
    {
        try { File.Delete(DbPath); } catch { /* 忽略清理失败 */ }
        try { File.Delete(DbPath + "-wal"); } catch { }
        try { File.Delete(DbPath + "-shm"); } catch { }
    }
}
