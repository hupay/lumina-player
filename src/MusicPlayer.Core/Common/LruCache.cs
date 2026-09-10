namespace MusicPlayer.Core.Common;

/// <summary>
/// 有容量上限的字典缓存，超出时淘汰**最久未使用**的键。
/// 只负责键的生命周期与淘汰顺序，**不负责值的 Dispose**——被淘汰的值可能仍被别处引用，交由调用方/GC 决定更安全。
/// </summary>
public sealed class LruCache<TKey, TValue> where TKey : notnull
{
    private readonly Dictionary<TKey, TValue> _map = [];
    private readonly LinkedList<TKey> _order = new();   // 队尾 = 最近使用

    public LruCache(int capacity)
    {
        if (capacity <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(capacity), capacity, "容量必须为正数");
        }
        Capacity = capacity;
    }

    public int Capacity { get; }
    public int Count => _map.Count;

    /// <summary>命中则刷新其"最近使用"位置。</summary>
    public bool TryGet(TKey key, out TValue value)
    {
        if (_map.TryGetValue(key, out value!))
        {
            Touch(key);
            return true;
        }
        value = default!;
        return false;
    }

    /// <summary>写入并刷新位置；超出容量则淘汰最久未使用的键。</summary>
    public void Set(TKey key, TValue value)
    {
        if (_map.ContainsKey(key))
        {
            _map[key] = value;
            Touch(key);
        }
        else
        {
            _map[key] = value;
            _order.AddLast(key);
        }
        Trim();
    }

    public bool Remove(TKey key)
    {
        if (!_map.Remove(key))
        {
            return false;
        }
        _order.Remove(key);
        return true;
    }

    public void Clear()
    {
        _map.Clear();
        _order.Clear();
    }

    private void Touch(TKey key)
    {
        if (_order.Remove(key))
        {
            _order.AddLast(key);
        }
    }

    private void Trim()
    {
        while (_map.Count > Capacity && _order.First is { } oldest)
        {
            _order.RemoveFirst();
            _map.Remove(oldest.Value);
        }
    }
}
