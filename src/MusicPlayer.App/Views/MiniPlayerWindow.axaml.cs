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

    // "打开主界面" = 恢复主界面并关闭迷你窗（合并原"退出迷你模式"，二者等价去重）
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
        Close();
    }
}
