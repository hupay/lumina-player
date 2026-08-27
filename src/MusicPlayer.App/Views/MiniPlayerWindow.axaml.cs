using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;

namespace MusicPlayer.Views;

public partial class MiniPlayerWindow : Window
{
    public MiniPlayerWindow()
    {
        InitializeComponent();
    }

    /// <summary>主窗口引用（用于右键菜单"打开主界面"）。</summary>
    public Window? MainWindow { get; set; }

    private void OnDragPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            BeginMoveDrag(e);
        }
    }

    private void OnOpenMain(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (MainWindow is { } main)
        {
            Dispatcher.UIThread.Post(() =>
            {
                main.Show();
                main.Activate();
            });
        }
    }

    private void OnCloseMini(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (MainWindow is { } main)
        {
            Dispatcher.UIThread.Post(() =>
            {
                main.Show(); // 退出迷你模式恢复主界面
                main.Activate();
            });
        }
        Close();
    }
}
