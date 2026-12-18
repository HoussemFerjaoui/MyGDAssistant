using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;

namespace GrimDawnCompanion.Core;

/// <summary>Optional read-only access to the matching notes from earlier test builds.</summary>
public sealed record McpNotes(string? Goal, string? Notes, string? Difficulty, DateTimeOffset? SavedAt,
    McpNote[]? Reminders, McpNote[]? Events)
{
    public static McpNotes? Read(string path, string id)
    {
        if (!File.Exists(path) || path.StartsWith(@"\\", StringComparison.Ordinal)
            || id.Length != 64 || !id.All(Uri.IsHexDigit)) return null;
        const int readOnly = 1, sqliteRow = 100, maxBytes = 8 * 1024 * 1024;
        const string query = "SELECT payload FROM advisor_profiles WHERE id = ?1";
        int result = Native.sqlite3_open_v2(path, out var db, readOnly, IntPtr.Zero);
        using (db)
        {
            if (result != 0) return null;
            Native.sqlite3_limit(db, 0, maxBytes + 4096);
            if (Native.sqlite3_prepare_v2(db, query, -1, out var statement, IntPtr.Zero) != 0) return null;
            try
            {
                if (Native.sqlite3_bind_text(statement, 1, id, -1, new IntPtr(-1)) != 0 ||
                    Native.sqlite3_step(statement) != sqliteRow) return null;
                var ptr = Native.sqlite3_column_text(statement, 0);
                int bytes = Native.sqlite3_column_bytes(statement, 0);
                if (ptr == IntPtr.Zero || bytes is <= 0 or > maxBytes) return null;
                return Parse(Marshal.PtrToStringUTF8(ptr, bytes)!, id);
            }
            finally { Native.sqlite3_finalize(statement); }
        }
    }

    // Keep the legacy equipment snapshot out of the response, even if its timestamp is newer.
    public static McpNotes? Parse(string json, string id)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("Snapshot", out var snapshot)
                || snapshot.ValueKind != JsonValueKind.Object || !snapshot.TryGetProperty("Id", out var key)
                || key.ValueKind != JsonValueKind.String || key.GetString() != id) return null;
            return root.Deserialize<McpNotes>();
        }
        catch (JsonException) { return null; }
    }

    private sealed class Database : SafeHandleZeroOrMinusOneIsInvalid
    {
        public Database() : base(true) { }
        protected override bool ReleaseHandle() => Native.sqlite3_close_v2(handle) == 0;
    }

    // Windows ships SQLite. Restrict DLL resolution to System32, including in a portable install.
    private static class Native
    {
        private const string Lib = "winsqlite3.dll";
        private const CallingConvention C = CallingConvention.Cdecl;

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport(Lib, CallingConvention = C)]
        internal static extern int sqlite3_open_v2([MarshalAs(UnmanagedType.LPUTF8Str)] string path, out Database db, int flags, IntPtr vfs);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport(Lib, CallingConvention = C)]
        internal static extern int sqlite3_close_v2(IntPtr db);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport(Lib, CallingConvention = C)]
        internal static extern int sqlite3_limit(Database db, int category, int limit);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport(Lib, CallingConvention = C)]
        internal static extern int sqlite3_prepare_v2(Database db, [MarshalAs(UnmanagedType.LPUTF8Str)] string sql, int length, out IntPtr statement, IntPtr tail);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport(Lib, CallingConvention = C)]
        internal static extern int sqlite3_bind_text(IntPtr statement, int index, [MarshalAs(UnmanagedType.LPUTF8Str)] string text, int length, IntPtr destructor);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport(Lib, CallingConvention = C)]
        internal static extern int sqlite3_step(IntPtr statement);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport(Lib, CallingConvention = C)]
        internal static extern IntPtr sqlite3_column_text(IntPtr statement, int column);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport(Lib, CallingConvention = C)]
        internal static extern int sqlite3_column_bytes(IntPtr statement, int column);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport(Lib, CallingConvention = C)]
        internal static extern int sqlite3_finalize(IntPtr statement);
    }
}

public sealed record McpNote(DateTimeOffset At, string Kind, string Detail, int? Level = null);
