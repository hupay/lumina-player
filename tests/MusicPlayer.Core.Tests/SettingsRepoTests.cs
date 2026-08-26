using MusicPlayer.Core.Data;
using MusicPlayer.Core.Models;

namespace MusicPlayer.Core.Tests;

public class SettingsRepoTests
{
    [Fact]
    public void Set_and_get_string_roundtrip()
    {
        using var temp = new TempDb();
        var repo = new SettingsRepo(temp.Db);

        repo.Set("theme", "champagne");
        Assert.Equal("champagne", repo.Get("theme"));
    }

    [Fact]
    public void GetPlayback_returns_defaults_when_absent()
    {
        using var temp = new TempDb();
        var repo = new SettingsRepo(temp.Db);

        var settings = repo.GetPlayback();

        Assert.Equal(0.8f, settings.Volume);
        Assert.Equal(RepeatMode.All, settings.RepeatMode);
        Assert.True(settings.EnableOnlineEnrichment);
    }

    [Fact]
    public void SetPlayback_roundtrip()
    {
        using var temp = new TempDb();
        var repo = new SettingsRepo(temp.Db);

        repo.SetPlayback(new PlaybackSettings
        {
            Volume = 0.5f,
            RepeatMode = RepeatMode.One,
            ShuffleMode = ShuffleMode.On,
            EnableOnlineEnrichment = false
        });

        var loaded = repo.GetPlayback();
        Assert.Equal(0.5f, loaded.Volume);
        Assert.Equal(RepeatMode.One, loaded.RepeatMode);
        Assert.Equal(ShuffleMode.On, loaded.ShuffleMode);
        Assert.False(loaded.EnableOnlineEnrichment);
    }

    [Fact]
    public void EqGains_roundtrip()
    {
        using var temp = new TempDb();
        var repo = new SettingsRepo(temp.Db);

        repo.SetPlayback(new PlaybackSettings { EqGains = [1f, 2f, 3f, 4f, 5f] });

        Assert.Equal(new[] { 1f, 2f, 3f, 4f, 5f }, repo.GetPlayback().EqGains);
    }
}
