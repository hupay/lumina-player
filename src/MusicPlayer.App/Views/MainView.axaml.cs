using Avalonia.Controls;
using MusicPlayer.ViewModels;
using AppType = MusicPlayer.App.App;

namespace MusicPlayer.Views;

/// <summary>移动端（Android）根视图：顶部栏 + 内容区 + 紧凑播放条 + 底部导航。复用 <see cref="MainViewModel"/>。</summary>
public partial class MainView : UserControl
{
    public MainView()
    {
        InitializeComponent();
        // picker 由平台头注入（Android = SAF）；Desktop 不经过本视图（用 MainWindow + StorageProvider）
        DataContext = new MainViewModel(AppType.Services!, AppType.PickFolder, AppType.PickImage);
        AppType.BackRequested = HandleBack;
    }

    /// <summary>Android 返回键：关遮罩 → 回退媒体库 → 结束 Activity。</summary>
    private void HandleBack()
    {
        if (DataContext is not MainViewModel vm)
        {
            return;
        }
        if (vm.Library.IsCreatingNewPlaylist)
        {
            vm.Library.CancelCreatePlaylistCommand.Execute(null);
        }
        else if (vm.Library.IsRenamingPlaylist)
        {
            vm.Library.CancelRenameCommand.Execute(null);
        }
        else if (vm.Settings.IsConfirmRemove)
        {
            vm.Settings.CancelRemoveFolderCommand.Execute(null);
        }
        else if (!vm.IsLibraryPage)
        {
            vm.GoLibraryCommand.Execute(null);
        }
        else
        {
            AppType.ExitRequested?.Invoke();
        }
    }
}
