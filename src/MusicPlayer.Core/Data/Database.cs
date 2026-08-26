using Microsoft.Data.Sqlite;

namespace MusicPlayer.Core.Data;

/// <summary>SQLite 连接工厂，惰性初始化 Schema（线程安全）。</summary>
public sealed class Database
{
    private readonly object _initLock = new();
    private readonly string _connectionString;
    private bool _initialized;

    public Database(string dbPath)
    {
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = dbPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared
        }.ToString();
    }

    public SqliteConnection Open()
    {
        EnsureInitialized();
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        using (var pragma = connection.CreateCommand())
        {
            pragma.CommandText = "PRAGMA foreign_keys = ON;";
            pragma.ExecuteNonQuery();
        }
        return connection;
    }

    private void EnsureInitialized()
    {
        if (_initialized) return;
        lock (_initLock)
        {
            if (_initialized) return;
            using var connection = new SqliteConnection(_connectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = Schema;
            command.ExecuteNonQuery();
            Migrate(connection);
            _initialized = true;
        }
    }

    /// <summary>轻量迁移：封面从 BLOB 改为文件存储，移除旧的 covers 表。</summary>
    private static void Migrate(SqliteConnection connection)
    {
        using var versionCmd = connection.CreateCommand();
        versionCmd.CommandText = "PRAGMA user_version;";
        var version = Convert.ToInt32(versionCmd.ExecuteScalar());
        if (version >= 1)
        {
            return;
        }

        using (var drop = connection.CreateCommand())
        {
            drop.CommandText = "DROP TABLE IF EXISTS covers;";
            drop.ExecuteNonQuery();
        }
        using var setVersion = connection.CreateCommand();
        setVersion.CommandText = "PRAGMA user_version = 1;";
        setVersion.ExecuteNonQuery();
    }

    public const string Schema = """
        CREATE TABLE IF NOT EXISTS directories(
          id INTEGER PRIMARY KEY AUTOINCREMENT,
          path TEXT NOT NULL UNIQUE,
          last_scanned_at TEXT
        );
        CREATE TABLE IF NOT EXISTS songs(
          id INTEGER PRIMARY KEY AUTOINCREMENT,
          path TEXT NOT NULL UNIQUE,
          title TEXT NOT NULL DEFAULT '',
          artist TEXT NOT NULL DEFAULT '',
          album TEXT NOT NULL DEFAULT '',
          album_artist TEXT NOT NULL DEFAULT '',
          genre TEXT NOT NULL DEFAULT '',
          year INTEGER,
          track INTEGER,
          disc INTEGER,
          duration_ms INTEGER,
          format TEXT NOT NULL DEFAULT '',
          size_bytes INTEGER,
          file_modified_at TEXT,
          added_at TEXT NOT NULL DEFAULT (datetime('now')),
          has_cover INTEGER NOT NULL DEFAULT 0,
          cover_source TEXT NOT NULL DEFAULT 'none'
        );
        CREATE TABLE IF NOT EXISTS playlists(
          id INTEGER PRIMARY KEY AUTOINCREMENT,
          name TEXT NOT NULL,
          sort_order INTEGER NOT NULL DEFAULT 0,
          created_at TEXT NOT NULL DEFAULT (datetime('now'))
        );
        CREATE TABLE IF NOT EXISTS playlist_items(
          id INTEGER PRIMARY KEY AUTOINCREMENT,
          playlist_id INTEGER NOT NULL REFERENCES playlists(id) ON DELETE CASCADE,
          song_id INTEGER NOT NULL REFERENCES songs(id),
          position INTEGER NOT NULL,
          added_at TEXT NOT NULL DEFAULT (datetime('now'))
        );
        CREATE TABLE IF NOT EXISTS lyrics(
          song_id INTEGER PRIMARY KEY REFERENCES songs(id) ON DELETE CASCADE,
          source TEXT NOT NULL,
          content TEXT NOT NULL
        );
        CREATE TABLE IF NOT EXISTS settings(
          key TEXT PRIMARY KEY,
          value TEXT NOT NULL
        );
        CREATE INDEX IF NOT EXISTS idx_songs_artist ON songs(artist);
        CREATE INDEX IF NOT EXISTS idx_songs_album ON songs(album);
        """;
}
