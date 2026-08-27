using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using MusicPlayer.ViewModels;
using AppType = MusicPlayer.App.App;

namespace MusicPlayer.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        DataContext = new MainViewModel(AppType.Services!, PickFolderAsync, PickImageAsync, PickZipAsync);
    }

    public MiniPlayerWindow? Mini { get; private set; }

    public void ShowMini()
    {
        if (Mini is { IsVisible: true })
        {
            Mini.Activate();
            Hide(); // 已开则再隐藏主界面
            return;
        }

        Mini = new MiniPlayerWindow
        {
            DataContext = (DataContext as MainViewModel)?.NowPlaying,
            MainWindow = this
        };
        Mini.Closed += (_, _) => Mini = null;
        Mini.Show();
        Hide(); // 进入迷你模式即隐藏主界面
    }

    private async Task<string?> PickFolderAsync()
    {
        var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "选择音乐文件夹",
            AllowMultiple = false
        });
        return picked.FirstOrDefault()?.TryGetLocalPath();
    }

    private async Task<string?> PickImageAsync()
    {
        var picked = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "选择背景图片",
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType("图片") { Patterns = ["*.jpg", "*.jpeg", "*.png", "*.webp", "*.bmp"] }
            ]
        });
        return picked.FirstOrDefault()?.TryGetLocalPath();
    }

    private async Task<string?> PickZipAsync()
    {
        var picked = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "选择数据备份包",
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("备份") { Patterns = ["*.zip"] }]
        });
        return picked.FirstOrDefault()?.TryGetLocalPath();
    }

    private void OnTitleBarPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            BeginMoveDrag(e);
        }
    }

    private void OnOpenMini(object? sender, RoutedEventArgs e) => ShowMini();
    private void OnMinimize(object? sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void OnMaximize(object? sender, RoutedEventArgs e)
        => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    // 关闭按钮 = 隐藏到托盘（窗口对象存活，托盘可重新显示）；真正退出走托盘菜单
    private void OnClose(object? sender, RoutedEventArgs e) => Hide();
}
