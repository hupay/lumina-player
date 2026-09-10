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
        DbPath = dbPath;
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = dbPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared
        }.ToString();
    }

    /// <summary>数据库文件路径（导出 zip 用）。</summary>
    public string DbPath { get; }

    public SqliteConnection Open()
    {
        EnsureInitialized();
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        using (var pragma = connection.CreateCommand())
        {
            // busy_timeout：后台扫描/统计等并发写库时，写事务等待而非立即 "database is locked" 失败（清理去重尤其需要）
            pragma.CommandText = "PRAGMA foreign_keys = ON; PRAGMA busy_timeout = 30000;";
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

    /// <summary>
    /// 轻量迁移：v0 封面 BLOB→文件；v1 增加统计列（统计功能引入）。
    /// </summary>
    private static void Migrate(SqliteConnection connection)
    {
        using var versionCmd = connection.CreateCommand();
        versionCmd.CommandText = "PRAGMA user_version;";
        var version = Convert.ToInt32(versionCmd.ExecuteScalar());

        if (version < 1)
        {
            using (var drop = connection.CreateCommand())
            {
                drop.CommandText = "DROP TABLE IF EXISTS covers;";
                drop.ExecuteNonQuery();
            }
        }
        // 若 songs 表尚缺统计列（旧库），则补充；新库已按最新 Schema 含列，跳过避免重复列错误
        if (!HasColumn(connection, "songs", "play_count"))
        {
            using var alter = connection.CreateCommand();
            alter.CommandText =
                "ALTER TABLE songs ADD COLUMN play_count INTEGER NOT NULL DEFAULT 0;" +
                "ALTER TABLE songs ADD COLUMN total_play_ms INTEGER NOT NULL DEFAULT 0;" +
                "ALTER TABLE songs ADD COLUMN last_played_at TEXT;";
            alter.ExecuteNonQuery();
        }
        // 统计 v3：app_launches 增加 type（start/close），老库补列
        if (!HasColumn(connection, "app_launches", "type"))
        {
            using var alter2 = connection.CreateCommand();
            alter2.CommandText = "ALTER TABLE app_launches ADD COLUMN type TEXT NOT NULL DEFAULT 'start';";
            alter2.ExecuteNonQuery();
        }
        // 同步 v4：songs 增加 audio_key（跨端内容标识），老库补列
        if (!HasColumn(connection, "songs", "audio_key"))
        {
            using var alter3 = connection.CreateCommand();
            alter3.CommandText = "ALTER TABLE songs ADD COLUMN audio_key TEXT NOT NULL DEFAULT '';";
            alter3.ExecuteNonQuery();
        }

        using var setVersion = connection.CreateCommand();
        setVersion.CommandText = "PRAGMA user_version = 3;";
        setVersion.ExecuteNonQuery();
    }

    private static bool HasColumn(SqliteConnection connection, string table, string column)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = $"PRAGMA table_info({table});";
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            if (string.Equals(reader.GetString(1), column, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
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
          cover_source TEXT NOT NULL DEFAULT 'none',
          play_count INTEGER NOT NULL DEFAULT 0,
          total_play_ms INTEGER NOT NULL DEFAULT 0,
          last_played_at TEXT,
          audio_key TEXT NOT NULL DEFAULT ''
        );
        CREATE TABLE IF NOT EXISTS play_history(
          day TEXT NOT NULL,             -- YYYY-MM-DD
          song_id INTEGER NOT NULL REFERENCES songs(id) ON DELETE CASCADE,
          play_count INTEGER NOT NULL DEFAULT 0,
          play_ms INTEGER NOT NULL DEFAULT 0,
          PRIMARY KEY(day, song_id)
        );
        CREATE TABLE IF NOT EXISTS app_launches(
          id INTEGER PRIMARY KEY AUTOINCREMENT,
          launch_at TEXT NOT NULL,
          type TEXT NOT NULL DEFAULT 'start'   -- start=启动, close=关闭
        );
        CREATE TABLE IF NOT EXISTS sync_log(
          id INTEGER PRIMARY KEY AUTOINCREMENT,
          started_at TEXT NOT NULL,
          peer_name TEXT,
          peer_ip TEXT,
          peer_port INTEGER,
          peer_platform TEXT,
          result TEXT NOT NULL,    -- success | fail
          msg TEXT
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
        CREATE TABLE IF NOT EXISTS stats_carryover(
          audio_key TEXT PRIMARY KEY,          -- songs.audio_key（"c:" + 内容 SHA-256）：与 songs 解耦，清库后仍存活
          play_count INTEGER NOT NULL DEFAULT 0,
          total_play_ms INTEGER NOT NULL DEFAULT 0,
          last_played_at TEXT,
          carried_at TEXT NOT NULL
        );
        CREATE TABLE IF NOT EXISTS history_carryover(
          day TEXT NOT NULL,                   -- YYYY-MM-DD
          audio_key TEXT NOT NULL,             -- 无 FK：必须比 songs 活得久
          play_count INTEGER NOT NULL DEFAULT 0,
          play_ms INTEGER NOT NULL DEFAULT 0,
          PRIMARY KEY(day, audio_key)
        );
        CREATE INDEX IF NOT EXISTS idx_songs_artist ON songs(artist);
        CREATE INDEX IF NOT EXISTS idx_songs_album ON songs(album);
        CREATE INDEX IF NOT EXISTS idx_songs_audio_key ON songs(audio_key);
        """;
}
