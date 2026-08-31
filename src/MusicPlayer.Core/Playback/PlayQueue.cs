using MusicPlayer.Core.Models;

namespace MusicPlayer.Core.Playback;

/// <summary>
/// 播放队列与播放顺序逻辑（顺序 / 单曲循环 / 列表循环 / 随机）。纯逻辑、可注入随机源，便于单测。
/// </summary>
public sealed class PlayQueue
{
    private readonly Random _random;
    private readonly List<Song> _songs = [];
    private readonly List<int> _order = [];   // _songs 下标组成的播放顺序
    private int _position = -1;

    public PlayQueue(Random? random = null) => _random = random ?? new Random();

    public RepeatMode RepeatMode { get; set; } = RepeatMode.All;
    public bool ShuffleEnabled { get; private set; }

    public IReadOnlyList<Song> Songs => _songs;
    public int Count => _songs.Count;
    public bool HasCurrent => _position >= 0 && _position < _order.Count;
    public Song? Current => HasCurrent ? _songs[_order[_position]] : null;
    /// <summary>当前歌在 _songs 中的下标；无则 -1。</summary>
    public int CurrentIndexInQueue => HasCurrent ? _order[_position] : -1;

    /// <summary>播放顺序中的歌曲列表（队列面板展示顺序；随机模式即当前随机顺序）。</summary>
    public IReadOnlyList<Song> OrderedSongs
    {
        get
        {
            var result = new List<Song>(_order.Count);
            foreach (var i in _order) result.Add(_songs[i]);
            return result;
        }
    }

    /// <summary>当前曲在播放顺序中的下标；无则 -1。</summary>
    public int CurrentOrderIndex => HasCurrent ? _position : -1;

    /// <summary>在播放顺序中上移/下移一项（直接交换，不重建播放顺序）。</summary>
    public void MoveInOrder(int orderIndex, int delta)
    {
        if (orderIndex < 0 || orderIndex >= _order.Count) return;
        var target = orderIndex + delta;
        if (target < 0 || target >= _order.Count) return;
        (_order[orderIndex], _order[target]) = (_order[target], _order[orderIndex]);
        if (_position == orderIndex) _position = target;
        else if (_position == target) _position = orderIndex;
    }

    /// <summary>整体替换队列，并从 startIndex 指定的歌开始播放（随机模式下该歌置为顺序首位）。</summary>
    public void SetSongs(IReadOnlyList<Song> songs, int startIndex = 0)
    {
        _songs.Clear();
        _songs.AddRange(songs);
        RebuildOrder(startIndex);
    }

    /// <summary>下一首：尊重 RepeatMode。单曲循环原地重播；Off 且到末尾返回 null（停止）。</summary>
    public Song? MoveNext()
    {
        if (_songs.Count == 0) return null;
        if (RepeatMode == RepeatMode.One) return Current;
        if (_position + 1 < _order.Count)
        {
            _position++;
            return Current;
        }
        return RepeatMode == RepeatMode.All ? WrapToStart() : null;
    }

    /// <summary>手动「下一首」：忽略单曲循环，始终跳到下一条。</summary>
    public Song? MoveNextForce()
    {
        if (_songs.Count == 0) return null;
        if (_position + 1 < _order.Count)
        {
            _position++;
            return Current;
        }
        return RepeatMode == RepeatMode.All ? WrapToStart() : null;
    }

    /// <summary>上一首：尊重 RepeatMode；Off 且已在首位则停在原处。</summary>
    public Song? MovePrevious()
    {
        if (_songs.Count == 0) return null;
        if (_position - 1 >= 0)
        {
            _position--;
            return Current;
        }
        return RepeatMode switch
        {
            RepeatMode.All => MoveToEnd(),
            _ => Current
        };
    }

    public bool MoveToSong(long songId)
    {
        var index = _songs.FindIndex(s => s.Id == songId);
        if (index < 0) return false;
        RebuildOrder(index);
        return true;
    }

    public void SetShuffle(bool enabled)
    {
        if (ShuffleEnabled == enabled) return;
        ShuffleEnabled = enabled;
        RebuildOrder(CurrentIndexInQueue >= 0 ? CurrentIndexInQueue : 0);
    }

    /// <summary>循环切换：Off → One → All → Off。</summary>
    public void CycleRepeat()
    {
        RepeatMode = RepeatMode switch
        {
            RepeatMode.Off => RepeatMode.One,
            RepeatMode.One => RepeatMode.All,
            _ => RepeatMode.Off
        };
    }

    /// <summary>从队列移除歌曲；若移除的是当前曲则落到队列首。</summary>
    public void RemoveSong(long songId)
    {
        var currentId = Current?.Id;
        _songs.RemoveAll(s => s.Id == songId);
        if (_songs.Count == 0)
        {
            _order.Clear();
            _position = -1;
            return;
        }
        var startIndex = currentId is { } id ? Math.Max(0, _songs.FindIndex(s => s.Id == id)) : 0;
        RebuildOrder(startIndex);
    }

    private void RebuildOrder(int startIndex)
    {
        _order.Clear();
        if (_songs.Count == 0)
        {
            _position = -1;
            return;
        }

        startIndex = Math.Clamp(startIndex, 0, _songs.Count - 1);
        _order.Add(startIndex);
        var rest = Enumerable.Range(0, _songs.Count).Where(i => i != startIndex).ToList();
        if (ShuffleEnabled)
        {
            Shuffle(rest);
        }
        _order.AddRange(rest);
        _position = 0;
    }

    private void Shuffle(List<int> items)
    {
        for (int i = items.Count - 1; i > 0; i--)
        {
            int j = _random.Next(i + 1);
            (items[i], items[j]) = (items[j], items[i]);
        }
    }

    private Song? WrapToStart()
    {
        _position = 0;
        if (ShuffleEnabled && _order.Count > 1)
        {
            // 列表循环 + 随机：保留当前歌在首位，重洗其余
            var current = _order[0];
            var rest = _order.Skip(1).ToList();
            Shuffle(rest);
            _order.Clear();
            _order.Add(current);
            _order.AddRange(rest);
        }
        return Current;
    }

    private Song? MoveToEnd()
    {
        _position = _order.Count - 1;
        return Current;
    }
}
