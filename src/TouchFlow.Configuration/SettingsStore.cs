using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Data.Sqlite;
using TouchFlow.Core;

namespace TouchFlow.Configuration;

public sealed record GestureCheck(Zone Zone, GestureKind Kind, DateTime When, bool Ok);

/// <summary>Local SQLite storage. Nothing here ever leaves the machine.</summary>
public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions Json = new() { Converters = { new JsonStringEnumConverter() } };
    private readonly string _connection;
    private readonly ILog _log;

    public SettingsStore(string databasePath, ILog log)
    {
        _log = log;
        Directory.CreateDirectory(Path.GetDirectoryName(databasePath)!);
        _connection = new SqliteConnectionStringBuilder { DataSource = databasePath, Pooling = false }.ToString();
        try { CreateSchema(); }
        catch (SqliteException ex)
        {
            // A damaged file must not stop the app from starting; keep it for inspection and begin again.
            log.Error("Settings database unreadable; starting with defaults", ex);
            File.Move(databasePath, databasePath + ".damaged", overwrite: true);
            CreateSchema();
        }
    }

    private void CreateSchema()
    {
        using var db = Open();
        Execute(db, """
            CREATE TABLE IF NOT EXISTS settings(key TEXT PRIMARY KEY, json TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS profiles(id TEXT PRIMARY KEY, position INTEGER NOT NULL, json TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS checks(zone TEXT, gesture TEXT, at TEXT NOT NULL, ok INTEGER NOT NULL, PRIMARY KEY(zone, gesture));
            """);
    }

    public AppSettings LoadSettings()
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT json FROM settings WHERE key='app'";
        return Parse<AppSettings>(cmd.ExecuteScalar() as string) ?? new AppSettings();
    }

    public void SaveSettings(AppSettings settings)
    {
        using var db = Open();
        Execute(db, "INSERT INTO settings VALUES('app',$j) ON CONFLICT(key) DO UPDATE SET json=$j", ("$j", JsonSerializer.Serialize(settings, Json)));
    }

    public List<AppProfile> LoadProfiles()
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT json FROM profiles ORDER BY position";
        using var reader = cmd.ExecuteReader();
        var list = new List<AppProfile>();
        while (reader.Read()) if (Parse<AppProfile>(reader.GetString(0)) is { } p) list.Add(p);
        if (list.All(p => p.Id != DefaultProfiles.DefaultId))
        {
            list = DefaultProfiles.Create();
            reader.Close();
            SaveProfiles(list);
        }
        return list;
    }

    public void SaveProfiles(IReadOnlyList<AppProfile> profiles)
    {
        using var db = Open();
        using var tx = db.BeginTransaction();
        Execute(db, "DELETE FROM profiles");
        for (var i = 0; i < profiles.Count; i++)
            Execute(db, "INSERT INTO profiles VALUES($id,$p,$j)", ("$id", profiles[i].Id), ("$p", i), ("$j", JsonSerializer.Serialize(profiles[i], Json)));
        tx.Commit();
    }

    /// <summary>Which gestures this trackpad has really produced. Only the gesture name and time are kept.</summary>
    public void RecordCheck(GestureCheck c)
    {
        using var db = Open();
        Execute(db, "INSERT INTO checks VALUES($z,$g,$a,$o) ON CONFLICT(zone,gesture) DO UPDATE SET at=$a, ok=$o",
            ("$z", c.Zone.ToString()), ("$g", c.Kind.ToString()), ("$a", c.When.ToString("O")), ("$o", c.Ok ? 1 : 0));
    }

    public List<GestureCheck> LoadChecks()
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT zone, gesture, at, ok FROM checks";
        using var r = cmd.ExecuteReader();
        var list = new List<GestureCheck>();
        while (r.Read())
            if (Enum.TryParse<Zone>(r.GetString(0), out var z) && Enum.TryParse<GestureKind>(r.GetString(1), out var k))
                list.Add(new(z, k, DateTime.Parse(r.GetString(2), null, System.Globalization.DateTimeStyles.RoundtripKind), r.GetInt32(3) != 0));
        return list;
    }

    /// <summary>Deep copy, used to hand other threads a snapshot they can read safely.</summary>
    public static T Clone<T>(T value) => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value, Json), Json)!;

    private T? Parse<T>(string? json) where T : class
    {
        if (json is null) return null;
        try { return JsonSerializer.Deserialize<T>(json, Json); }
        catch (JsonException ex) { _log.Error($"Stored {typeof(T).Name} unreadable; using defaults", ex); return null; }
    }

    private SqliteConnection Open() { var c = new SqliteConnection(_connection); c.Open(); return c; }

    private static void Execute(SqliteConnection db, string sql, params (string Name, object Value)[] args)
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (n, v) in args) cmd.Parameters.AddWithValue(n, v);
        cmd.ExecuteNonQuery();
    }
}
