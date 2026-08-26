using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MusicPlayer.Core.Models;
using MusicPlayer.Core.Playback;

namespace MusicPlayer.ViewModels;

public sealed partial class MainViewModel : ObservableObject
{
    private object? _currentPage;

    public MainViewModel(AppServices services, Func<Task<string?>>? pickFolder)
    {
        Player = services.Player;
        PlayerBar = new PlayerBarViewModel(Player, services.Settings, services.Covers, GoNowPlaying);
        Library = new LibraryViewModel(services, this, pickFolder);
        NowPlaying = new NowPlayingViewModel(Player, services);
        Settings = new SettingsViewModel(services, Library, pickFolder);
        CurrentPage = Library;
    }

    public PlayerController Player { get; }
    public PlayerBarViewModel PlayerBar { get; }
    public LibraryViewModel Library { get; }
    public NowPlayingViewModel NowPlaying { get; }
    public SettingsViewModel Settings { get; }

    public object? CurrentPage
    {
        get => _currentPage;
        set => SetProperty(ref _currentPage, value);
    }

    [ObservableProperty]
    private bool _isLibraryPage = true;
    [ObservableProperty]
    private bool _isNowPlayingPage;
    [ObservableProperty]
    private bool _isSettingsPage;

    [RelayCommand]
    private void GoLibrary()
    {
        CurrentPage = Library;
        IsLibraryPage = true;
        IsNowPlayingPage = false;
        IsSettingsPage = false;
    }

    [RelayCommand]
    private void GoNowPlaying()
    {
        CurrentPage = NowPlaying;
        IsLibraryPage = false;
        IsNowPlayingPage = true;
        IsSettingsPage = false;
    }

    [RelayCommand]
    private void GoSettings()
    {
        CurrentPage = Settings;
        IsLibraryPage = false;
        IsNowPlayingPage = false;
        IsSettingsPage = true;
    }

    public async Task PlaySongsAsync(IReadOnlyList<Song> songs, int startIndex)
    {
        await Player.PlaySongsAsync(songs, startIndex);
        GoNowPlaying();
    }
}
