using MusicPlayer.Core.Common;

namespace MusicPlayer.Core.Tests;

public class LruCacheTests
{
    [Fact]
    public void Capacity_must_be_positive()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new LruCache<int, string>(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new LruCache<int, string>(-1));
    }

    [Fact]
    public void Set_evicts_least_recently_used_when_over_capacity()
    {
        var cache = new LruCache<int, string>(2);

        cache.Set(1, "a");
        cache.Set(2, "b");
        cache.Set(3, "c");   // 超容量 → 淘汰最久未用的 1

        Assert.False(cache.TryGet(1, out _));
        Assert.True(cache.TryGet(2, out _));
        Assert.True(cache.TryGet(3, out _));
        Assert.Equal(2, cache.Count);
    }

    [Fact]
    public void TryGet_refreshes_recency_so_hot_entry_survives()
    {
        var cache = new LruCache<int, string>(2);
        cache.Set(1, "a");
        cache.Set(2, "b");

        Assert.True(cache.TryGet(1, out _));   // 1 变成最近使用
        cache.Set(3, "c");                     // 应淘汰 2 而不是 1

        Assert.True(cache.TryGet(1, out _));
        Assert.False(cache.TryGet(2, out _));
    }

    [Fact]
    public void Set_existing_key_updates_value_and_recency()
    {
        var cache = new LruCache<int, string>(2);
        cache.Set(1, "a");
        cache.Set(2, "b");

        cache.Set(1, "a2");                    // 更新并刷新位置
        cache.Set(3, "c");                     // 淘汰 2

        Assert.True(cache.TryGet(1, out var v));
        Assert.Equal("a2", v);
        Assert.False(cache.TryGet(2, out _));
    }

    [Fact]
    public void Remove_and_Clear_drop_entries()
    {
        var cache = new LruCache<int, string>(3);
        cache.Set(1, "a");
        cache.Set(2, "b");

        Assert.True(cache.Remove(1));
        Assert.False(cache.Remove(1));         // 已不存在
        Assert.Equal(1, cache.Count);

        cache.Clear();
        Assert.Equal(0, cache.Count);
        Assert.False(cache.TryGet(2, out _));
    }

    /// <summary>淘汰后仍可写入新键（不因 LinkedList 与字典不同步而卡死）。</summary>
    [Fact]
    public void Reinsert_after_eviction_works()
    {
        var cache = new LruCache<int, string>(1);
        cache.Set(1, "a");
        cache.Set(2, "b");                     // 淘汰 1
        cache.Set(1, "a-again");               // 重新插入

        Assert.True(cache.TryGet(1, out var v));
        Assert.Equal("a-again", v);
        Assert.Equal(1, cache.Count);
    }
}
