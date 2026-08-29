namespace MusicPlayer.Core.MediaLibrary;

/// <summary>
/// 重复文件清理（手动）：按内容 SHA-256 分组，同一内容的重复文件里保留文件名最短的（规范名），
/// 其余（通常为 "XXX (1)" 这类自动重命名）列为待删。供扫描→确认→删除流程使用，可单测。
/// </summary>
public static class DuplicateCleaner
{
    /// <summary>
    /// 输入 (文件名, 内容SHA-256)，返回每组重复中"应删除"的文件名（即非最短名的所有项）。
    /// 内容唯一（无重复）或组内只有一项时不在结果中。
    /// </summary>
    public static IReadOnlyList<string> FindLongestDuplicates(IEnumerable<(string Name, string Sha)> items)
    {
        var bySha = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var (name, sha) in items)
        {
            if (string.IsNullOrEmpty(sha)) continue;
            if (!bySha.TryGetValue(sha, out var list)) bySha[sha] = list = new List<string>();
            list.Add(name);
        }

        var toDelete = new List<string>();
        foreach (var group in bySha.Values)
        {
            if (group.Count <= 1) continue;
            var keep = group.OrderBy(n => n.Length).First(); // 保留最短名（规范名）
            toDelete.AddRange(group.Where(n => n != keep));
        }
        return toDelete;
    }
}
