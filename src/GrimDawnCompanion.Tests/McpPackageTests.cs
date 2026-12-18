using GrimDawnCompanion.Core;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

namespace GrimDawnCompanion.Tests;

public static class McpPackageTests
{
    public static async Task Run(string root)
    {
        McpSetupTests.Run();
        McpTomlTests.Run();
        McpSessionsTests.Run();
        if (!OperatingSystem.IsWindows() || Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true") return;

        var packages = Directory.EnumerateDirectories(Path.Combine(root, "build"), "MyGDAssistant-*-win-x64")
            .Select(dir => Path.Combine(dir, "MyGDAssistant.exe")).Where(File.Exists).ToArray();
        if (packages.Length != 1)
            throw new InvalidOperationException($"Expected one published x64 MyGDAssistant.exe, found {packages.Length}.");

        var sdk = Path.Combine(root, ".tools", "dotnet-sdk");
        await Smoke(packages[0], sdk, extended: false);
        await Smoke(packages[0], sdk, extended: true);
        Console.WriteLine("PASS  Published MCP startup, discovery, permissions and shutdown over stdio");
    }

    private static async Task Smoke(string exe, string sdk, bool extended)
    {
        var args = extended ? "--mcp --control --notes" : "--advisor-mcp";
        var start = new ProcessStartInfo(exe, args)
        {
            WorkingDirectory = Path.GetDirectoryName(exe)!,
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8
        };
        start.Environment["DOTNET_DISABLE_GUI_ERRORS"] = "1";
        if (File.Exists(Path.Combine(sdk, "dotnet.exe")))
            start.Environment["DOTNET_ROOT_X64"] = start.Environment["DOTNET_ROOT"] = sdk;

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var child = Process.Start(start) ?? throw new InvalidOperationException($"Could not start {args}.");
        var stderr = child.StandardError.ReadToEndAsync();
        try
        {
            // Read each response before closing stdin. A host that only flushes on EOF must fail.
            if (McpSessions.Active("MyGDAssistant").Any(s => s.ProcessId == child.Id))
                throw new InvalidDataException("No MCP session should be active before negotiation.");
            await Exchange(child, extended).WaitAsync(timeout.Token);
            var marker = McpSessions.Active("MyGDAssistant").SingleOrDefault(s => s.ProcessId == child.Id);
            if (marker == null || marker.Vision != extended || marker.Control != extended || marker.Notes != extended)
                throw new InvalidDataException("The published server did not announce its actual permissions.");
            child.StandardInput.Close();
            await child.WaitForExitAsync(timeout.Token);
            if (McpSessions.Active("MyGDAssistant").Any(s => s.ProcessId == child.Id))
                throw new InvalidDataException("Closed MCP server is still visible.");
            var errors = await stderr.WaitAsync(timeout.Token);
            if (child.ExitCode != 0)
                throw new InvalidOperationException($"Exit code {child.ExitCode}. {errors}");
            if (await child.StandardOutput.ReadLineAsync().WaitAsync(timeout.Token) != null)
                throw new InvalidDataException("Unexpected trailing output on the MCP channel.");
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            throw new TimeoutException($"Published MyGDAssistant {args} did not complete the stdio check in 15 seconds.");
        }
        finally
        {
            if (!child.HasExited)
            {
                child.Kill(entireProcessTree: true);
                child.WaitForExit(3000);
            }
        }
    }

    private static async Task Exchange(Process child, bool extended)
    {
        var meta = new Dictionary<string, object>
        {
            ["io.modelcontextprotocol/protocolVersion"] = "2026-07-28",
            ["io.modelcontextprotocol/clientCapabilities"] = new { }
        };
        async Task<JsonElement> Request(int id, string method, object parameters)
        {
            var frame = JsonSerializer.Serialize(new { jsonrpc = "2.0", id, method, @params = parameters });
            await child.StandardInput.WriteLineAsync(frame);
            await child.StandardInput.FlushAsync();
            var line = await child.StandardOutput.ReadLineAsync()
                ?? throw new EndOfStreamException($"Published MCP closed stdout before answering {method}.");
            var reply = JsonSerializer.Deserialize<JsonElement>(line);
            if (reply.GetProperty("jsonrpc").GetString() != "2.0" || reply.GetProperty("id").GetInt32() != id ||
                !reply.TryGetProperty("result", out var result))
                throw new InvalidDataException($"Unexpected reply to {method}: {line}");
            return result;
        }

        if (extended)
        {
            var discovery = await Request(1, "server/discover", new { _meta = meta });
            if (!discovery.GetProperty("supportedVersions").EnumerateArray().Any(v => v.ValueEquals("2026-07-28")) ||
                !discovery.GetProperty("capabilities").TryGetProperty("tools", out _))
                throw new InvalidDataException("Modern MCP discovery did not advertise tool support.");
        }
        else
        {
            var init = await Request(1, "initialize", new
            {
                protocolVersion = "2025-11-25", capabilities = new { }, clientInfo = new { name = "ci", version = "1" }
            });
            if (!init.GetProperty("protocolVersion").ValueEquals("2025-11-25"))
                throw new InvalidDataException("Legacy MCP version negotiation failed.");
            await child.StandardInput.WriteLineAsync("""{"jsonrpc":"2.0","method":"notifications/initialized"}""");
        }

        var list = await Request(2, "tools/list", extended ? new { _meta = meta } : new { });
        var tools = list.GetProperty("tools");
        var expected = new HashSet<string>
        {
            "read_character", "get_equipment", "get_inventory", "get_stash", "get_skills", "get_devotions",
            "get_decisions", "get_changes", "inspect_items", "audit_gear", "plan_points", "find_quest"
        };
        if (extended) expected.UnionWith(["capture_game", "preview_action", "commit_action", "record_decision"]);
        if (tools.GetArrayLength() != expected.Count ||
            !expected.SetEquals(tools.EnumerateArray().Select(t => t.GetProperty("name").GetString()!)))
            throw new InvalidDataException($"Unexpected published tool set (extended={extended}).");

        if (!extended)
        {
            // Schema validation happens before dispatch. No save or running game is required.
            var invalid = await Request(3, "tools/call", new { name = "get_inventory", arguments = new { offset = -1 } });
            if (!invalid.GetProperty("isError").GetBoolean())
                throw new InvalidDataException("Invalid inventory offset was accepted.");
            await Request(4, "ping", new { });
        }
    }
}
