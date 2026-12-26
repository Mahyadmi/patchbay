using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

namespace Patchbay.Data;

public sealed class DbException(string message) : Exception(message);

/// <summary>Where the database and uploaded files live.</summary>
public sealed record DataPaths(string Root)
{
    public string Database => Path.Combine(Root, "patchbay.db");
    public string Uploads => Path.Combine(Root, "uploads");
    public string Keys => Path.Combine(Root, "keys");
    /// <summary>The most that all uploads together may use, or null for no limit.</summary>
    public long? UploadQuota { get; init; }
}

/// <summary>
/// One SQLite connection, created per web request. Values always travel as named
/// parameters (@name), never as part of the SQL text, which prevents SQL injection.
/// </summary>
public sealed unsafe class Db : IDisposable
{
    public const string DateFormat = "yyyy-MM-dd HH:mm:ss";

    private nint _db;
    private int _depth;

    public Db(DataPaths paths)
    {
        var rc = SqliteNative.sqlite3_open_v2(paths.Database, out _db,
            SqliteNative.OpenReadWrite | SqliteNative.OpenCreate | SqliteNative.OpenFullMutex, 0);
        if (rc != SqliteNative.Ok) throw new DbException($"Could not open the database at {paths.Database}.");
        SqliteNative.sqlite3_busy_timeout(_db, 5000);
        Execute("PRAGMA foreign_keys = ON");
        Execute("PRAGMA synchronous = NORMAL");
    }

    public List<T> Query<T>(string sql, object? args = null)
    {
        var rows = new List<T>();
        Run(sql, args, stmt => rows.Add(RowMapper.Map<T>(stmt)));
        return rows;
    }

    public T? First<T>(string sql, object? args = null) => Query<T>(sql, args).FirstOrDefault();

    public long Count(string sql, object? args = null) => First<long>(sql, args);

    /// <summary>Runs a statement and returns how many rows it changed.</summary>
    public int Execute(string sql, object? args = null)
    {
        Run(sql, args, null);
        return SqliteNative.sqlite3_changes(_db);
    }

    /// <summary>Runs an INSERT and returns the new row's id.</summary>
    public long Insert(string sql, object? args = null)
    {
        Run(sql, args, null);
        return SqliteNative.sqlite3_last_insert_rowid(_db);
    }

    /// <summary>Everything inside succeeds together or is undone together.</summary>
    public T Transaction<T>(Func<T> work)
    {
        if (_depth > 0) return work(); // already inside one
        Execute("BEGIN IMMEDIATE");
        _depth++;
        try
        {
            var result = work();
            Execute("COMMIT");
            return result;
        }
        catch
        {
            Execute("ROLLBACK");
            throw;
        }
        finally { _depth--; }
    }

    public void Transaction(Action work) => Transaction(() => { work(); return 0; });

    private void Run(string sql, object? args, Action<nint>? onRow)
    {
        ObjectDisposedException.ThrowIf(_db == 0, this);
        var bytes = Encoding.UTF8.GetBytes(sql + "\0");
        fixed (byte* start = bytes)
        {
            var next = start;
            while (*next != 0) // a script may hold several statements
            {
                Check(SqliteNative.sqlite3_prepare_v2(_db, next, -1, out var stmt, out var tail));
                next = tail;
                if (stmt == 0) continue; // whitespace or a comment
                try
                {
                    Bind(stmt, args);
                    int rc;
                    while ((rc = SqliteNative.sqlite3_step(stmt)) == SqliteNative.Row) onRow?.Invoke(stmt);
                    if (rc != SqliteNative.Done) Check(rc);
                }
                finally { SqliteNative.sqlite3_finalize(stmt); }
            }
        }
    }

    private void Bind(nint stmt, object? args)
    {
        var count = SqliteNative.sqlite3_bind_parameter_count(stmt);
        for (var i = 1; i <= count; i++)
        {
            var name = Marshal.PtrToStringUTF8(SqliteNative.sqlite3_bind_parameter_name(stmt, i))![1..];
            var value = args switch
            {
                IReadOnlyDictionary<string, object?> map => map.TryGetValue(name, out var v) ? v
                    : throw new DbException($"No value was given for @{name}."),
                null => throw new DbException($"No value was given for @{name}."),
                _ => (args.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase)
                    ?? throw new DbException($"No value was given for @{name}.")).GetValue(args)
            };
            Check(BindOne(stmt, i, value));
        }
    }

    private static int BindOne(nint stmt, int i, object? value)
    {
        switch (value)
        {
            case null: return SqliteNative.sqlite3_bind_null(stmt, i);
            case bool b: return SqliteNative.sqlite3_bind_int64(stmt, i, b ? 1 : 0);
            case int n: return SqliteNative.sqlite3_bind_int64(stmt, i, n);
            case long n: return SqliteNative.sqlite3_bind_int64(stmt, i, n);
            case double d: return SqliteNative.sqlite3_bind_double(stmt, i, d);
        }
        var text = value switch
        {
            DateTime d => d.ToUniversalTime().ToString(DateFormat, CultureInfo.InvariantCulture),
            DateOnly d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            _ => value.ToString() ?? ""
        };
        var utf8 = Encoding.UTF8.GetBytes(text + "\0");
        fixed (byte* p = utf8)
            return SqliteNative.sqlite3_bind_text(stmt, i, p, utf8.Length - 1, SqliteNative.Transient);
    }

    private void Check(int rc)
    {
        if (rc is SqliteNative.Ok or SqliteNative.Row or SqliteNative.Done) return;
        throw new DbException($"SQLite error {rc}: {Marshal.PtrToStringUTF8(SqliteNative.sqlite3_errmsg(_db))}");
    }

    public void Dispose()
    {
        if (_db == 0) return;
        SqliteNative.sqlite3_close_v2(_db);
        _db = 0;
    }
}

/// <summary>Copies a database row into a C# object: column "due_at" fills property "DueAt".</summary>
internal static unsafe class RowMapper
{
    private static readonly ConcurrentDictionary<Type, Dictionary<string, PropertyInfo>> Cache = new();

    public static T Map<T>(nint stmt)
    {
        if (IsSimple(typeof(T))) return (T)Read(stmt, 0, typeof(T))!;

        var props = Cache.GetOrAdd(typeof(T), t => t.GetProperties()
            .Where(p => p.CanWrite).ToDictionary(p => p.Name, StringComparer.OrdinalIgnoreCase));
        var item = Activator.CreateInstance<T>();
        var columns = SqliteNative.sqlite3_column_count(stmt);
        for (var c = 0; c < columns; c++)
        {
            var name = Marshal.PtrToStringUTF8(SqliteNative.sqlite3_column_name(stmt, c))!.Replace("_", "");
            if (props.TryGetValue(name, out var prop)) prop.SetValue(item, Read(stmt, c, prop.PropertyType));
        }
        return item;
    }

    private static bool IsSimple(Type t)
    {
        t = Nullable.GetUnderlyingType(t) ?? t;
        return t.IsPrimitive || t.IsEnum || t == typeof(string) || t == typeof(DateTime) || t == typeof(DateOnly);
    }

    private static object? Read(nint stmt, int c, Type type)
    {
        var target = Nullable.GetUnderlyingType(type) ?? type;
        if (SqliteNative.sqlite3_column_type(stmt, c) == SqliteNative.TypeNull)
            return type == typeof(string) ? null : target == type && type.IsValueType ? Activator.CreateInstance(type) : null;

        if (target == typeof(long)) return SqliteNative.sqlite3_column_int64(stmt, c);
        if (target == typeof(int)) return (int)SqliteNative.sqlite3_column_int64(stmt, c);
        if (target == typeof(bool)) return SqliteNative.sqlite3_column_int64(stmt, c) != 0;
        if (target == typeof(double)) return SqliteNative.sqlite3_column_double(stmt, c);

        var pointer = SqliteNative.sqlite3_column_text(stmt, c);
        var text = Encoding.UTF8.GetString(pointer, SqliteNative.sqlite3_column_bytes(stmt, c));
        if (target.IsEnum) return Enum.Parse(target, text);
        if (target == typeof(DateTime))
            return DateTime.ParseExact(text, Db.DateFormat, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
        if (target == typeof(DateOnly)) return DateOnly.ParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        return text;
    }
}
