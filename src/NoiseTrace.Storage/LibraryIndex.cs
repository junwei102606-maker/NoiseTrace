using Microsoft.Data.Sqlite;

namespace NoiseTrace.Storage;

/// <summary>One cached manifest: the JSON plus the stamp of the manifest.json it was read from.</summary>
internal readonly record struct IndexRow(Guid Id, long CreatedUtcMs, string ManifestJson, long ManifestTicks, long ManifestLength);

/// <summary>
/// library.db: a SQLite cache (WAL mode) of the manifests so that listing the library does not open every
/// session folder. It holds nothing that cannot be rebuilt from the folders. Not thread-safe: the store calls it
/// under its own lock. Any <see cref="SqliteException"/> means "throw the file away and rebuild".
/// </summary>
internal sealed class LibraryIndex : IDisposable
{
    /// <summary>
    /// Bumped whenever the table layout changes; a different number in the file triggers a rebuild. 2 has the layout of 1: files of
    /// earlier versions may still contain names and notes of deleted sessions.
    /// </summary>
    public const int SchemaVersion = 2;

    private readonly SqliteConnection _connection;

    private LibraryIndex(SqliteConnection connection) => _connection = connection;

    /// <summary>Opens or creates the index.</summary>
    /// <exception cref="SqliteException">The file is not a usable SQLite database.</exception>
    /// <exception cref="InvalidDataException">The file is a database with a different schema or failed its integrity check.</exception>
    public static LibraryIndex Open(string path)
    {
        // Pooling is off so that closing the connection really releases the file (it must be deletable for a rebuild).
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
        }.ToString());
        try
        {
            connection.Open();
            Execute(connection, "PRAGMA journal_mode=WAL;");
            Execute(connection, "PRAGMA synchronous=NORMAL;");
            Execute(connection, "PRAGMA busy_timeout=3000;");
            Execute(connection, "PRAGMA secure_delete=ON;"); // rows hold names and notes: deleting overwrites them

            var version = Convert.ToInt32(Scalar(connection, "PRAGMA user_version;"), System.Globalization.CultureInfo.InvariantCulture);
            var hasTable = Convert.ToInt64(
                Scalar(connection, "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'sessions';"),
                System.Globalization.CultureInfo.InvariantCulture) > 0;
            if (version == 0 && !hasTable)
            {
                Execute(connection,
                    """
                    CREATE TABLE sessions (
                        id TEXT NOT NULL PRIMARY KEY,
                        created_utc_ms INTEGER NOT NULL,
                        manifest_json TEXT NOT NULL,
                        manifest_ticks INTEGER NOT NULL,
                        manifest_length INTEGER NOT NULL
                    ) WITHOUT ROWID;
                    CREATE INDEX ix_sessions_created ON sessions (created_utc_ms DESC);
                    """);
                Execute(connection, $"PRAGMA user_version = {SchemaVersion};");
            }
            else if (version != SchemaVersion || !hasTable)
            {
                throw new InvalidDataException($"Index schema version {version} is not {SchemaVersion}.");
            }
            else if (Scalar(connection, "PRAGMA quick_check;") as string != "ok")
            {
                throw new InvalidDataException("The index failed its integrity check.");
            }
            return new LibraryIndex(connection);
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    /// <summary>All rows, newest session first.</summary>
    public List<IndexRow> ReadAll()
    {
        var rows = new List<IndexRow>();
        using var command = _connection.CreateCommand();
        command.CommandText =
            "SELECT id, created_utc_ms, manifest_json, manifest_ticks, manifest_length FROM sessions ORDER BY created_utc_ms DESC, id;";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            // A row whose id is not a GUID can only come from a damaged file.
            if (!Guid.TryParseExact(reader.GetString(0), "D", out var id))
                throw new InvalidDataException("The index contains a malformed session id.");
            rows.Add(new IndexRow(id, reader.GetInt64(1), reader.GetString(2), reader.GetInt64(3), reader.GetInt64(4)));
        }
        return rows;
    }

    public void Upsert(in IndexRow row)
    {
        Write(row);
        ForgetLog();
    }

    private void Write(in IndexRow row)
    {
        using var command = _connection.CreateCommand();
        command.CommandText =
            """
            INSERT INTO sessions (id, created_utc_ms, manifest_json, manifest_ticks, manifest_length)
            VALUES ($id, $created, $json, $ticks, $length)
            ON CONFLICT (id) DO UPDATE SET
                created_utc_ms = excluded.created_utc_ms,
                manifest_json = excluded.manifest_json,
                manifest_ticks = excluded.manifest_ticks,
                manifest_length = excluded.manifest_length;
            """;
        command.Parameters.AddWithValue("$id", row.Id.ToString("D"));
        command.Parameters.AddWithValue("$created", row.CreatedUtcMs);
        command.Parameters.AddWithValue("$json", row.ManifestJson);
        command.Parameters.AddWithValue("$ticks", row.ManifestTicks);
        command.Parameters.AddWithValue("$length", row.ManifestLength);
        command.ExecuteNonQuery();
    }

    public void Remove(Guid id)
    {
        Erase(id);
        ForgetLog();
    }

    /// <summary>Empties the write-ahead log, which would keep the previous content of changed pages for an unknown time.</summary>
    private void ForgetLog() => Execute(_connection, "PRAGMA wal_checkpoint(TRUNCATE);");

    private void Erase(Guid id)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = "DELETE FROM sessions WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id.ToString("D"));
        command.ExecuteNonQuery();
    }

    /// <summary>Applies a set of changes atomically (used when the index is brought in line with the folders).</summary>
    public void Apply(IReadOnlyList<IndexRow> upserts, IReadOnlyList<Guid> removals)
    {
        if (upserts.Count == 0 && removals.Count == 0) return;
        using (var transaction = _connection.BeginTransaction())
        {
            foreach (var row in upserts) Write(row);
            foreach (var id in removals) Erase(id);
            transaction.Commit();
        }
        ForgetLog();
    }

    public void Dispose() => _connection.Dispose();

    private static void Execute(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static object? Scalar(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteScalar();
    }
}
