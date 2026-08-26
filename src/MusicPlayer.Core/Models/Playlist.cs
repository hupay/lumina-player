namespace MusicPlayer.Core.Models;

public sealed class Playlist
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public int SortOrder { get; set; }
    public DateTime CreatedAt { get; set; }
}
