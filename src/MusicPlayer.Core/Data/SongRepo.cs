using System.Globalization;
using Microsoft.Data.Sqlite;
using MusicPlayer.Core.Models;

namespace MusicPlayer.Core.Data;

public sealed class SongRepo(Database db)
{
    /// <summary>SELECT 列（含 id），顺序与 <see cref="ReadSong"/> 一一对应。</summary>
    public const string Columns =
        "id,path,title,artist,album,album_artist,genre,year,track,disc,duration_ms,format,size_bytes,file_modified_at,added_at,has_cover,cover_source";

    /// <summary>INSERT 列（不含自增 id），顺序与 <see cref="AddParameters"/> 一一对应。</summary>
    private const string InsertColumns =
        "path,title,artist,album,album_artist,genre,year,track,disc,duration_ms,format,size_bytes,file_modified_at,added_at,has_cover,cover_source";

    /// <summary>按 path 唯一约束 upsert，返回行 id。</summary>
    public long Upsert(Song song)
    {
        using var conn = db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"""
            INSERT INTO songs({InsertColumns})
            VALUES($path,$title,$artist,$album,$album_artist,$genre,$year,$track,$disc,$duration,$format,$size,$mtime,$added,$hasCover,$coverSource)
            ON CONFLICT(path) DO UPDATE SET
              title=$title,artist=$artist,album=$album,album_artist=$album_artist,genre=$genre,
              year=$year,track=$track,disc=$disc,duration_ms=$duration,format=$format,size_bytes=$size,
              file_modified_at=$mtime,has_cover=$hasCover,cover_source=$coverSource
            RETURNING id;
            """;
        AddParameters(cmd, song);
        return (long)(cmd.ExecuteScalar() ?? song.Id);
    }

    public Song? GetById(long id)
    {
        using var conn = db.Open();
        return Query(conn, $"SELECT {Columns} FROM songs WHERE id=$id", c => c.Parameters.AddWithValue("$id", id), ReadSong)
            .FirstOrDefault();
    }

    public Song? GetByPath(string path)
    {
        using var conn = db.Open();
        return Query(conn, $"SELECT {Columns} FROM songs WHERE path=$path", c => c.Parameters.AddWithValue("$path", path), ReadSong)
            .FirstOrDefault();
    }

    public IReadOnlyList<Song> All()
    {
        using var conn = db.Open();
        return Query(conn, $"SELECT {Columns} FROM songs ORDER BY artist, album, track, title", _ => { }, ReadSong);
    }

    /// <summary>按标题/歌手/专辑模糊搜索。</summary>
    public IReadOnlyList<Song> Search(string term)
    {
        using var conn = db.Open();
        var like = $"%{term.Trim()}%";
        return Query(
            conn,
            $"SELECT {Columns} FROM songs WHERE title LIKE $q OR artist LIKE $q OR album LIKE $q ORDER BY artist, album, track",
            c => c.Parameters.AddWithValue("$q", like),
            ReadSong);
    }

    public IReadOnlyList<Song> GetByAlbum(string album, string albumArtist)
    {
        using var conn = db.Open();
        return Query(
            conn,
            $"SELECT {Columns} FROM songs WHERE album=$album AND album_artist=$artist ORDER BY track, title",
            c =>
            {
                c.Parameters.AddWithValue("$album", album);
                c.Parameters.AddWithValue("$artist", albumArtist);
            },
            ReadSong);
    }

    public IReadOnlyList<Song> GetByArtist(string artist)
    {
        using var conn = db.Open();
        return Query(
            conn,
            $"SELECT {Columns} FROM songs WHERE artist=$artist ORDER BY album, track, title",
            c => c.Parameters.AddWithValue("$artist", artist),
            ReadSong);
    }

    public IReadOnlyList<Song> GetByPlaylist(long playlistId)
    {
        using var conn = db.Open();
        var qualified = string.Join(", ", Columns.Split(',').Select(c => "s." + c.Trim()));
        return Query(
            conn,
            $"""
            SELECT {qualified} FROM songs s
            JOIN playlist_items pi ON pi.song_id = s.id
            WHERE pi.playlist_id = $playlistId
            ORDER BY pi.position
            """,
            c => c.Parameters.AddWithValue("$playlistId", playlistId),
            ReadSong);
    }

    /// <summary>专辑聚合视图。</summary>
    public IReadOnlyList<Album> GetAlbums()
    {
        using var conn = db.Open();
        return Query(
            conn,
            """
            SELECT album, album_artist,
                   COUNT(*) AS song_count,
                   COALESCE(SUM(duration_ms), 0) AS total_duration,
                   MAX(CASE WHEN has_cover = 1 THEN id END) AS cover_song_id
            FROM songs
            GROUP BY album, album_artist
            ORDER BY album_artist, album
            """,
            _ => { },
            r => new Album
            {
                Name = r.GetString(0),
                AlbumArtist = r.GetString(1),
                SongCount = r.GetInt32(2),
                TotalDurationMs = r.GetInt64(3),
                CoverSongId = r.IsDBNull(4) ? null : r.GetInt64(4)
            });
    }

    /// <summary>歌手聚合视图。</summary>
    public IReadOnlyList<Artist> GetArtists()
    {
        using var conn = db.Open();
        return Query(
            conn,
            """
            SELECT artist, COUNT(*) AS song_count, COUNT(DISTINCT album) AS album_count
            FROM songs
            GROUP BY artist
            ORDER BY artist
            """,
            _ => { },
            r => new Artist
            {
                Name = r.GetString(0),
                SongCount = r.GetInt32(1),
                AlbumCount = r.GetInt32(2)
            });
    }

    public void Delete(long id)
    {
        using var conn = db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM songs WHERE id=$id";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.ExecuteNonQuery();
    }

    private static List<T> Query<T>(SqliteConnection conn, string sql, Action<SqliteCommand> addParams, Func<SqliteDataReader, T> map)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        addParams(cmd);
        using var reader = cmd.ExecuteReader();
        var list = new List<T>();
        while (reader.Read())
        {
            list.Add(map(reader));
        }
        return list;
    }

    private static void AddParameters(SqliteCommand cmd, Song s)
    {
        cmd.Parameters.AddWithValue("$path", s.FilePath);
        cmd.Parameters.AddWithValue("$title", s.Title ?? "");
        cmd.Parameters.AddWithValue("$artist", s.Artist ?? "");
        cmd.Parameters.AddWithValue("$album", s.Album ?? "");
        cmd.Parameters.AddWithValue("$album_artist", s.AlbumArtist ?? "");
        cmd.Parameters.AddWithValue("$genre", s.Genre ?? "");
        cmd.Parameters.AddWithValue("$year", (object?)s.Year ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$track", (object?)s.Track ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$disc", (object?)s.Disc ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$duration", (object?)s.DurationMs ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$format", s.Format ?? "");
        cmd.Parameters.AddWithValue("$size", (object?)s.SizeBytes ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$mtime", s.FileModifiedAt is { } m ? m.ToString("o", CultureInfo.InvariantCulture) : DBNull.Value);
        cmd.Parameters.AddWithValue("$added", s.AddedAt.ToString("o", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("$hasCover", s.HasCover ? 1 : 0);
        cmd.Parameters.AddWithValue("$coverSource", s.CoverSource.ToString());
    }

    private static Song ReadSong(SqliteDataReader r)
    {
        return new Song
        {
            Id = r.GetInt64(0),
            FilePath = r.GetString(1),
            Title = r.GetString(2),
            Artist = r.GetString(3),
            Album = r.GetString(4),
            AlbumArtist = r.GetString(5),
            Genre = r.GetString(6),
            Year = r.IsDBNull(7) ? null : r.GetInt32(7),
            Track = r.IsDBNull(8) ? null : r.GetInt32(8),
            Disc = r.IsDBNull(9) ? null : r.GetInt32(9),
            DurationMs = r.IsDBNull(10) ? null : r.GetInt32(10),
            Format = r.GetString(11),
            SizeBytes = r.IsDBNull(12) ? null : r.GetInt64(12),
            FileModifiedAt = r.IsDBNull(13) ? null : ParseDate(r.GetString(13)),
            AddedAt = ParseDate(r.GetString(14)),
            HasCover = r.GetInt32(15) != 0,
            CoverSource = Enum.Parse<SongCoverSource>(r.GetString(16))
        };
    }

    private static DateTime ParseDate(string iso)
        => DateTime.Parse(iso, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
}
