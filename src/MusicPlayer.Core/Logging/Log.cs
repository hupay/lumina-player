namespace MusicPlayer.Core.Logging;

/// <summary>
/// 轻量日志：仅 ERROR 级，追加写入 {logsDir}/app.log。线程安全、AOT 安全。
/// 由组合根 Init 指定目录；未初始化时静默不写，不产生任何 I/O。
/// </summary>
public static class Log
{
    private static readonly object Lock = new();
    private static string _dir = "";

    /// <summary>初始化日志目录（传入 {dataDir}/logs）。</summary>
    public static void Init(string logsDir)
    {
        if (string.IsNullOrEmpty(logsDir)) return;
        try
        {
            Directory.CreateDirectory(logsDir);
        }
        catch { }
        _dir = logsDir;
    }

    /// <summary>记录 ERROR 级日志（带时间戳 + 异常）；仅 ERROR，不写 info/warning。</summary>
    public static void Error(string message, Exception? ex = null)
    {
        if (_dir.Length == 0) return;
        var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [ERROR] {message}" + (ex is null ? "" : $" :: {ex}");
        lock (Lock)
        {
            try
            {
                File.AppendAllText(Path.Combine(_dir, "app.log"), line + Environment.NewLine);
            }
            catch { /* 日志失败不影响主流程 */ }
        }
    }

    /// <summary>记录 INFO 级日志（无异常时用，含局域网同步诊断）；写入 {logsDir}/app.log，未初始化静默。</summary>
    public static void Info(string message)
    {
        if (_dir.Length == 0) return;
        var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [INFO] {message}";
        lock (Lock)
        {
            try
            {
                File.AppendAllText(Path.Combine(_dir, "app.log"), line + Environment.NewLine);
            }
            catch { /* 日志失败不影响主流程 */ }
        }
    }
}
