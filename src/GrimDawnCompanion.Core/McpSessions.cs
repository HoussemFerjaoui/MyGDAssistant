using System.Diagnostics;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;

namespace GrimDawnCompanion.Core;

public sealed record McpSession(int ProcessId, bool SameBuild, bool Vision, bool Control, bool Notes);

// A status indicator only. Never use it to authorize a tool. Publish after the MCP
// handshake and keep the mapping open only for the lifetime of the STDIO connection.
public static class McpSessions
{
    private const int Size = 24, Signature = 0x47440100;

    private static string Prefix()
    {
        using var identity = WindowsIdentity.GetCurrent();
        string sid = identity.User?.Value ?? throw new InvalidOperationException();
        var key = SHA256.HashData(Encoding.UTF8.GetBytes(sid));
        // Local limits discovery to this Windows session. Separate users within it as well.
        return @"Local\MyGDAssistant.MCP.1." + Convert.ToHexString(key.AsSpan(0,16)) + ".";
    }

    private static Guid Fingerprint()
    {
        string exe = Environment.ProcessPath ?? throw new InvalidOperationException();
        string build = exe.ToUpperInvariant() + "\0" + typeof(McpSessions).Module.ModuleVersionId;
        return new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(build)).AsSpan(0,16));
    }

    public static IDisposable? Announce(bool vision, bool control, bool notes)
    {
        if (!OperatingSystem.IsWindows()) return null;
        MemoryMappedFile? marker = null;
        try
        {
            marker = MemoryMappedFile.CreateNew(Prefix() + Environment.ProcessId, Size);
            using var data = marker.CreateViewAccessor(0,Size,MemoryMappedFileAccess.Write);
            var build = Fingerprint();
            data.Write(8,ref build);
            // Publish the signature last so discovery ignores a partially written marker.
            data.Write(0,Signature | (vision || control ? 1 : 0) | (control ? 2 : 0) | (notes ? 4 : 0));
            return marker;
        }
        catch (Exception)
        {
            // Restricted OS accounts may not allow a named mapping. Keep serving tools.
            marker?.Dispose();
            return null;
        }
    }

    public static McpSession[] Active(string? processName = null)
    {
        if (!OperatingSystem.IsWindows()) return [];
        var results = new List<McpSession>();
        try
        {
            string prefix = Prefix();
            var build = Fingerprint();
            string name = processName ?? Path.GetFileNameWithoutExtension(Environment.ProcessPath)!;
            foreach (var process in Process.GetProcessesByName(name))
            {
                using (process)
                try
                {
                    int id = process.Id;
                    using var marker = MemoryMappedFile.OpenExisting(prefix + id,MemoryMappedFileRights.Read);
                    using var data = marker.CreateViewAccessor(0,Size,MemoryMappedFileAccess.Read);
                    int flags = data.ReadInt32(0);
                    if ((flags & ~7) != Signature) continue;
                    data.Read(8,out Guid fingerprint);
                    results.Add(new McpSession(id,build == fingerprint,(flags & 1) != 0,
                        (flags & 2) != 0,(flags & 4) != 0));
                }
                catch (Exception)
                {
                    // Desktop processes, older clients, inaccessible and just-closed sessions.
                }
            }
        }
        catch (Exception) { return []; }
        return results.OrderBy(s => s.ProcessId).ToArray();
    }
}
