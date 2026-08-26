using System.Text.Json;

namespace MusicPlayer.Core.Data;

public sealed class SettingsRepo(Database db)
{
    public string? Get(string key)
    {
        using var conn = db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT value FROM settings WHERE key=$key";
        cmd.Parameters.AddWithValue("$key", key);
        return cmd.ExecuteScalar() as string;
    }

    public void Set(string key, string value)
    {
        using var conn = db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "INSERT INTO settings(key, value) VALUES($key, $value) ON CONFLICT(key) DO UPDATE SET value=$value";
        cmd.Parameters.AddWithValue("$key", key);
        cmd.Parameters.AddWithValue("$value", value);
        cmd.ExecuteNonQuery();
    }

    public PlaybackSettings GetPlayback()
        => Get("playback") is { } raw
            ? JsonSerializer.Deserialize(raw, AppJsonContext.Default.PlaybackSettings) ?? new PlaybackSettings()
            : new PlaybackSettings();

    public void SetPlayback(PlaybackSettings settings)
        => Set("playback", JsonSerializer.Serialize(settings, AppJsonContext.Default.PlaybackSettings));
}
