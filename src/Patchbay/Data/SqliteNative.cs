using System.Reflection;
using System.Runtime.InteropServices;

namespace Patchbay.Data;

/// <summary>
/// The handful of SQLite C functions the app needs. SQLite already ships with macOS,
/// Windows 10/11 and most Linux systems, so the project needs no NuGet packages.
/// </summary>
internal static unsafe partial class SqliteNative
{
    private const string Lib = "patchbay_sqlite";

    public const int Ok = 0, Row = 100, Done = 101;
    public const int TypeInteger = 1, TypeFloat = 2, TypeText = 3, TypeNull = 5;
    public const int OpenReadWrite = 0x2, OpenCreate = 0x4, OpenFullMutex = 0x10000;

    /// <summary>Tells SQLite to copy the bound text before returning.</summary>
    public static readonly nint Transient = -1;

    static SqliteNative() =>
        NativeLibrary.SetDllImportResolver(typeof(SqliteNative).Assembly, Resolve);

    private static nint Resolve(string name, Assembly assembly, DllImportSearchPath? path)
    {
        if (name != Lib) return 0;

        string[] candidates =
            OperatingSystem.IsWindows() ? ["winsqlite3.dll", "sqlite3.dll"]
            : OperatingSystem.IsMacOS() ? ["/usr/lib/libsqlite3.dylib", "libsqlite3.dylib"]
            : ["libsqlite3.so.0", "libsqlite3.so"];

        foreach (var candidate in candidates)
            if (NativeLibrary.TryLoad(candidate, out var handle)) return handle;

        throw new DllNotFoundException("SQLite was not found on this computer. On Linux, install the libsqlite3-0 package.");
    }

    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)]
    public static partial int sqlite3_open_v2(string filename, out nint db, int flags, nint vfs);
    [LibraryImport(Lib)] public static partial int sqlite3_close_v2(nint db);
    [LibraryImport(Lib)] public static partial int sqlite3_busy_timeout(nint db, int ms);
    [LibraryImport(Lib)] public static partial int sqlite3_prepare_v2(nint db, byte* sql, int bytes, out nint stmt, out byte* tail);
    [LibraryImport(Lib)] public static partial int sqlite3_step(nint stmt);
    [LibraryImport(Lib)] public static partial int sqlite3_finalize(nint stmt);
    [LibraryImport(Lib)] public static partial int sqlite3_bind_parameter_count(nint stmt);
    [LibraryImport(Lib)] public static partial nint sqlite3_bind_parameter_name(nint stmt, int index);
    [LibraryImport(Lib)] public static partial int sqlite3_bind_int64(nint stmt, int index, long value);
    [LibraryImport(Lib)] public static partial int sqlite3_bind_double(nint stmt, int index, double value);
    [LibraryImport(Lib)] public static partial int sqlite3_bind_null(nint stmt, int index);
    [LibraryImport(Lib)] public static partial int sqlite3_bind_text(nint stmt, int index, byte* value, int bytes, nint destructor);
    [LibraryImport(Lib)] public static partial int sqlite3_column_count(nint stmt);
    [LibraryImport(Lib)] public static partial nint sqlite3_column_name(nint stmt, int column);
    [LibraryImport(Lib)] public static partial int sqlite3_column_type(nint stmt, int column);
    [LibraryImport(Lib)] public static partial long sqlite3_column_int64(nint stmt, int column);
    [LibraryImport(Lib)] public static partial double sqlite3_column_double(nint stmt, int column);
    [LibraryImport(Lib)] public static partial byte* sqlite3_column_text(nint stmt, int column);
    [LibraryImport(Lib)] public static partial int sqlite3_column_bytes(nint stmt, int column);
    [LibraryImport(Lib)] public static partial long sqlite3_last_insert_rowid(nint db);
    [LibraryImport(Lib)] public static partial int sqlite3_changes(nint db);
    [LibraryImport(Lib)] public static partial nint sqlite3_errmsg(nint db);
}
