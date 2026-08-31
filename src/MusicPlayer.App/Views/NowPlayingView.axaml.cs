using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MusicPlayer.Core.Lyrics;
using MusicPlayer.ViewModels;

namespace MusicPlayer.Views;

public partial class NowPlayingView : UserControl
{
    private readonly DispatcherTimer _discTimer = new() { Interval = TimeSpan.FromMilliseconds(30) };
    private readonly RotateTransform _rotation = new();

    // 歌词平滑滚动
    private readonly DispatcherTimer _lyricScrollTimer = new() { Interval = TimeSpan.FromMilliseconds(20) };
    private ScrollViewer? _lyricViewer;
    private double _startScrollY;
    private double _targetScrollY;
    private DateTime _scrollStart;

    public NowPlayingView()
    {
        InitializeComponent();
        DiscImage.RenderTransform = _rotation;
        _discTimer.Tick += (_, _) => _rotation.Angle = (_rotation.Angle + 1.1) % 360;
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is NowPlayingViewModel vm)
        {
            vm.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(vm.IsPlaying))
                {
                    if (vm.IsPlaying)
                    {
                        _discTimer.Start();
                    }
                    else
                    {
                        _discTimer.Stop();
                    }
                }
            };
            if (vm.IsPlaying)
            {
                _discTimer.Start();
            }
        }
    }

    private void OnLyricsSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (sender is ListBox list && list.SelectedIndex >= 0)
        {
            ScrollLyricsSmoothly(list);
        }
    }

    /// <summary>歌词平滑滚动到当前行（居中），替代瞬移。</summary>
    private void ScrollLyricsSmoothly(ListBox list)
    {
        if (list.ItemCount == 0) return;
        var viewer = list.FindDescendantOfType<ScrollViewer>();
        if (viewer is null || viewer.Viewport.Height <= 0)
        {
            list.ScrollIntoView(list.SelectedIndex); // 不可见/未布局时直接定位
            return;
        }

        var container = list.ContainerFromIndex(list.SelectedIndex);
        if (container is null)
        {
            list.ScrollIntoView(list.SelectedIndex);
            return;
        }

        // 让当前行垂直居中：目标滚动偏移 = 行在内容中的 Y - 视口高度的一半（含行高）
        if (container.TranslatePoint(default, viewer) is not { } pt) return;
        var itemViewportY = pt.Y;
        var itemContentY = itemViewportY + viewer.Offset.Y;
        var target = Math.Max(0, itemContentY - (viewer.Viewport.Height - container.Bounds.Height) / 2);
        var current = viewer.Offset.Y;
        if (Math.Abs(target - current) < 1) return;

        _lyricViewer = viewer;
        _startScrollY = current;
        _targetScrollY = target;
        _scrollStart = DateTime.UtcNow;
        if (!_lyricScrollTimer.IsEnabled)
        {
            _lyricScrollTimer.Tick += OnLyricScrollTick;
            _lyricScrollTimer.Start();
        }
    }

    private void OnLyricScrollTick(object? sender, EventArgs e)
    {
        if (_lyricViewer is not { } viewer) { _lyricScrollTimer.Stop(); return; }
        var elapsed = (DateTime.UtcNow - _scrollStart).TotalMilliseconds;
        var t = Math.Clamp(elapsed / 260.0, 0, 1);
        t = t * t * (3 - 2 * t); // smoothstep 缓动
        var y = _startScrollY + (_targetScrollY - _startScrollY) * t;
        if (viewer.Offset.Y != y)
        {
            viewer.Offset = new Vector(viewer.Offset.X, y);
        }
        if (t >= 1) _lyricScrollTimer.Stop();
    }

    private void OnLyricLineTapped(object? sender, TappedEventArgs e)
    {
        if (sender is Control { DataContext: LrcLine line } && DataContext is NowPlayingViewModel vm)
        {
            vm.SeekToLyric(line);
        }
    }

    private void OnQueueDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (sender is ListBox { SelectedItem: QueueItem item } && DataContext is NowPlayingViewModel vm)
        {
            vm.PlayQueueItemCommand.Execute(item);
        }
    }
}
