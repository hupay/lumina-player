using MusicPlayer.Core.MediaLibrary;

namespace MusicPlayer.Core.Tests;

public class DuplicateCleanerTests
{
    [Fact]
    public void Keeps_shortest_name_per_content_group()
    {
        var dups = DuplicateCleaner.FindLongestDuplicates(new[]
        {
            ("song.mp3", "A"),
            ("song (1).mp3", "A"),   // 同内容 (1) 变体 → 待删
            ("other.mp3", "B")
        });

        Assert.Equal(["song (1).mp3"], dups); // 保留 song.mp3（最短），删 song (1).mp3
    }

    [Fact]
    public void Multiple_groups_and_single_items()
    {
        var dups = DuplicateCleaner.FindLongestDuplicates(new[]
        {
            ("a.mp3", "X"), ("a (1).mp3", "X"), ("a (2).mp3", "X"),
            ("b.mp3", "Y"),                        // 唯一内容，不删
            ("c.mp3", "Z"), ("c (1).mp3", "Z")
        });

        Assert.Contains("a (1).mp3", dups);
        Assert.Contains("a (2).mp3", dups);
        Assert.Contains("c (1).mp3", dups);
        Assert.DoesNotContain("b.mp3", dups);
        Assert.Equal(3, dups.Count);
    }

    [Fact]
    public void Empty_or_all_unique_returns_empty()
    {
        Assert.Empty(DuplicateCleaner.FindLongestDuplicates([]));
        Assert.Empty(DuplicateCleaner.FindLongestDuplicates([("a", "1"), ("b", "2"), ("c", "3")]));
    }
}
