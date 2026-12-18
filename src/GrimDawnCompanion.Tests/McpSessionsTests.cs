using GrimDawnCompanion.Core;

namespace GrimDawnCompanion.Tests;

public static class McpSessionsTests
{
    public static void Run()
    {
        if (!OperatingSystem.IsWindows()) return;
        static McpSession? Here() => McpSessions.Active().SingleOrDefault(s => s.ProcessId == Environment.ProcessId);
        static void Check(bool ok,string message)
        {
            if (!ok) throw new InvalidOperationException("MCP session status: " + message);
        }

        Check(Here() == null,"launch alone must not imply a connection");
        foreach (var (vision,control,notes) in new[]
            { (false,false,false), (true,false,false), (false,true,false), (false,false,true), (true,true,true) })
        {
            using (var marker = McpSessions.Announce(vision,control,notes))
            {
                Check(marker != null,"announce after handshake");
                var expected = new McpSession(Environment.ProcessId,true,vision || control,control,notes);
                Check(Here() == expected,"active settings must match the actual server");
                using var duplicate = McpSessions.Announce(!vision,!control,!notes);
                Check(duplicate == null && Here() == expected,"duplicate announcement changed the session");
            }
            Check(Here() == null,"closed STDIO session still reported as connected");
        }
    }
}
