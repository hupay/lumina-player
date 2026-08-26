using System.Globalization;
using Microsoft.Data.Sqlite;
using MusicPlayer.Core.Models;

namespace MusicPlayer.Core.Data;

public sealed class PlaylistRepo(Database db)
{
    public long Create(string name)
    {
        using var conn = db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO playlists(name, sort_order, created_at)
            VALUES($name, COALESCE((SELECT MAX(sort_order) + 1 FROM playlists), 0), $now)
            RETURNING id;
            """;
        cmd.Parameters.AddWithValue("$name", name);
        cmd.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture));
        return (long)(cmd.ExecuteScalar() ?? 0);
    }

    public void Rename(long id, string name)
    {
        using var conn = db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE playlists SET name=$name WHERE id=$id";
        cmd.Parameters.AddWithValue("$name", name);
        cmd.Parameters.AddWithValue("$id", id);
        cmd.ExecuteNonQuery();
    }

    public void Delete(long id)
    {
        using var conn = db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM playlists WHERE id=$id";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.ExecuteNonQuery();
    }

    public IReadOnlyList<Playlist> All()
    {
        using var conn = db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, name, sort_order, created_at FROM playlists ORDER BY sort_order, id";
        using var reader = cmd.ExecuteReader();
        var list = new List<Playlist>();
        while (reader.Read())
        {
            list.Add(new Playlist
            {
                Id = reader.GetInt64(0),
                Name = reader.GetString(1),
                SortOrder = reader.GetInt32(2),
                CreatedAt = DateTime.Parse(reader.GetString(3), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind)
            });
        }
        return list;
    }

    /// <summary>向歌单追加一首歌（position = 当前最大 + 1）。</summary>
    public void AddSong(long playlistId, long songId)
    {
        using var conn = db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO playlist_items(playlist_id, song_id, position)
            VALUES($playlistId, $songId, COALESCE((SELECT MAX(position) + 1 FROM playlist_items WHERE playlist_id = $playlistId), 0))
            """;
        cmd.Parameters.AddWithValue("$playlistId", playlistId);
        cmd.Parameters.AddWithValue("$songId", songId);
        cmd.ExecuteNonQuery();
    }

    public void RemoveSong(long playlistId, long songId)
    {
        using var conn = db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM playlist_items WHERE playlist_id=$playlistId AND song_id=$songId";
        cmd.Parameters.AddWithValue("$playlistId", playlistId);
        cmd.Parameters.AddWithValue("$songId", songId);
        cmd.ExecuteNonQuery();
    }

    public void Clear(long playlistId)
    {
        using var conn = db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM playlist_items WHERE playlist_id=$playlistId";
        cmd.Parameters.AddWithValue("$playlistId", playlistId);
        cmd.ExecuteNonQuery();
    }

    /// <summary>按给定顺序整体替换歌单（用于拖拽重排：先清空再按序插入）。</summary>
    public void ReplaceSongs(long playlistId, IReadOnlyList<long> songIds)
    {
        using var conn = db.Open();
        using var tx = conn.BeginTransaction();
        using (var clear = conn.CreateCommand())
        {
            clear.CommandText = "DELETE FROM playlist_items WHERE playlist_id=$playlistId";
            clear.Parameters.AddWithValue("$playlistId", playlistId);
            clear.ExecuteNonQuery();
        }
        for (int i = 0; i < songIds.Count; i++)
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "INSERT INTO playlist_items(playlist_id, song_id, position) VALUES($playlistId, $songId, $position)";
            cmd.Parameters.AddWithValue("$playlistId", playlistId);
            cmd.Parameters.AddWithValue("$songId", songIds[i]);
            cmd.Parameters.AddWithValue("$position", i);
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }

    public IReadOnlyList<long> GetSongIds(long playlistId)
    {
        using var conn = db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT song_id FROM playlist_items WHERE playlist_id=$playlistId ORDER BY position";
        cmd.Parameters.AddWithValue("$playlistId", playlistId);
        using var reader = cmd.ExecuteReader();
        var ids = new List<long>();
        while (reader.Read())
        {
            ids.Add(reader.GetInt64(0));
        }
        return ids;
    }
}
