using System.Reflection;

namespace MusicPlayer.App;

/// <summary>读取构建版本（由根 Directory.Build.props 自举为 1.年份.计数，见 version/buildcount.txt）。</summary>
public static class VersionInfo
{
    /// <summary>当前程序集信息版本，如 "1.2026.1"；读不到回退程序集版本并从 AssemblyVersion 拼接。</summary>
    public static string Get()
    {
        try
        {
            var asm = typeof(App).Assembly;
            var info = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            if (!string.IsNullOrEmpty(info))
            {
                return info; // 一般是 "1.2026.1"（未设 VersionSuffix 时无 +sha）
            }
            var n = asm.GetName().Version;
            if (n is not null)
            {
                return $"{n.Major}.{n.Minor}.{n.Build}";
            }
        }
        catch { /* AOT/裁剪下反射失败不致命 */ }
        return "未知";
    }
}
