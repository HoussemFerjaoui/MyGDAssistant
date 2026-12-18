using System.IO;
using System.Text;
using System.Text.Json;
using GrimDawnCompanion.Core;

namespace GrimDawnCompanion.Tests;

public static class McpServerTests
{
    private static void Check(bool pass, string label)
    {
        if (!pass) throw new Exception("MCP regression: " + label);
    }

    private const string Init = """{"jsonrpc":"2.0","id":"hello","method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"test","version":"1"}}}""";
    private const string Ready = """{"jsonrpc":"2.0","method":"notifications/initialized"}""";
    private const string List = """{"jsonrpc":"2.0","id":0,"method":"tools/list"}""";
    private const string Read = """{"jsonrpc":"2.0","id":"read","method":"tools/call","params":{"name":"read_character"}}""";
    private const string Capture = """{"jsonrpc":"2.0","id":"vision","method":"tools/call","params":{"name":"capture_game"}}""";
    private const string Character = """{"character":"Test","level":51}""";

    private static string Modern(int id, string method, string? name = null, string version = "2026-07-28")
    {
        var parameters = new Dictionary<string, object>
        {
            ["_meta"] = new Dictionary<string, object>
            {
                ["io.modelcontextprotocol/protocolVersion"] = version,
                ["io.modelcontextprotocol/clientCapabilities"] = new { }
            }
        };
        if (name != null) parameters["name"] = name;
        return JsonSerializer.Serialize(new { jsonrpc = "2.0", id, method, @params = parameters });
    }

    private static void CheckList(JsonElement list, bool vision = false, bool control = false)
    {
        var tools = list.GetProperty("tools").EnumerateArray().ToArray();
        var names = tools.Select(t => t.GetProperty("name").GetString()!).ToHashSet();
        string[] reads = ["read_character", "get_equipment", "get_inventory", "get_stash",
            "get_skills", "get_devotions", "get_decisions"];
        Check(names.Count == tools.Length && reads.All(names.Contains), "all character reads listed once");
        Check(names.Contains("capture_game") == vision && names.Contains("commit_action") == control &&
            names.Contains("preview_action") == control, "optional tools are gated");
        foreach (var tool in tools)
        {
            var name = tool.GetProperty("name").GetString()!;
            var annotations = tool.GetProperty("annotations");
            bool readOnly = annotations.GetProperty("readOnlyHint").GetBoolean();
            bool destructive = annotations.GetProperty("destructiveHint").GetBoolean();
            Check(!annotations.GetProperty("openWorldHint").GetBoolean() && !(readOnly && destructive),
                "consistent local tool annotations");
            if (reads.Contains(name) || name == "capture_game") Check(readOnly, "read-only data tool");
            if (name == "commit_action") Check(destructive, "commit annotation");
            if (name is "record_decision" or "preview_action") Check(!readOnly, "write annotation");
            var schema = tool.GetProperty("inputSchema");
            var fields = schema.GetProperty("properties").EnumerateObject().Select(p => p.Name).ToHashSet();
            Check(schema.GetProperty("type").GetString() == "object" &&
                !schema.GetProperty("additionalProperties").GetBoolean() &&
                schema.GetProperty("required").EnumerateArray().All(k => fields.Contains(k.GetString()!)), "tool schema");
        }
    }

    public static void Run()
    {
        int calls = 0;
        var cancelled = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<McpReply> Invoke(string tool, string json, CancellationToken token)
        {
            calls++;
            switch (tool)
            {
                case "read_character": return new(Character);
                case "get_inventory": return new("équipement\n" + json);
                case "get_skills": throw new IOException("never expose the path");
                case "capture_game": return new("""{"width":320}""", Jpeg: "/9j/2Q==");
                case "get_stash":
                    try { await Task.Delay(TimeSpan.FromSeconds(2), token).ConfigureAwait(false); }
                    catch (OperationCanceledException) when (token.IsCancellationRequested) { cancelled.TrySetResult(true); throw; }
                    return new("Empty stash");
                default: throw new Exception("never expose unexpected dispatch");
            }
        }

        JsonElement[] Exchange(string frames, McpRegistry? registry = null)
        {
            using var input = new MemoryStream(Encoding.UTF8.GetBytes(frames));
            using var output = new MemoryStream();
            McpServer.ServeAsync(input, output, Invoke, CancellationToken.None, registry).GetAwaiter().GetResult();
            string raw = Encoding.UTF8.GetString(output.ToArray());
            Check(raw.StartsWith('{') && raw.EndsWith('\n') && !raw.Contains("never expose"), "stdout framing and redaction");
            return raw.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(s => JsonSerializer.Deserialize<JsonElement>(s)).ToArray();
        }

        static JsonElement Result(JsonElement response) => response.GetProperty("result");
        static int Error(JsonElement response) => response.GetProperty("error").GetProperty("code").GetInt32();
        static JsonElement ById(JsonElement[] responses, string id) => responses.Single(r => r.GetProperty("id").ToString() == id);

        var responses = Exchange(string.Join("\r\n", "\uFEFF" + Init, Ready, " \t", List,
            """{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"get_inventory","arguments":{"query":"Slicer","offset":10}}}""",
            Read,
            """{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"get_skills"}}""",
            """{"jsonrpc":"2.0","id":4,"method":"tools/call","params":{"name":"get_stash"}}""",
            """{"jsonrpc":"2.0","id":"queued","method":"tools/call","params":{"name":"read_character"}}""",
            """{"jsonrpc":"2.0","method":"notifications/cancelled","params":{"requestId":"queued"}}""",
            """{"jsonrpc":"2.0","method":"notifications/cancelled","params":{"requestId":4}}""",
            """{"jsonrpc":"2.0","id":5,"method":"ping"}"""));
        Check(cancelled.Task.IsCompletedSuccessfully, "stash handler received cancellation");
        Check(responses.Length == 6 && calls == 4 && ById(responses, "5").TryGetProperty("result", out _) &&
            responses.All(r => r.GetProperty("id").ToString() is not ("4" or "queued")),
            "silent notifications, cancelled work and final ping");
        Check(Result(ById(responses, "hello")).GetProperty("protocolVersion").GetString() == "2025-06-18", "version and string id");
        CheckList(Result(ById(responses, "0")));
        var plain = Result(ById(responses, "1"));
        Check(!plain.TryGetProperty("structuredContent", out _) &&
            plain.GetProperty("content")[0].GetProperty("text").GetString()!.Contains("équipement\n"), "UTF-8 and escaped lines");
        var structured = Result(ById(responses, "read"));
        Check(structured.GetProperty("content")[0].GetProperty("text").GetString() == Character &&
            structured.GetProperty("structuredContent").GetProperty("level").GetInt32() == 51, "structured and text results");
        Check(Result(ById(responses, "3")).GetProperty("isError").GetBoolean(), "tool error");

        int prior = calls;
        var invalid = Exchange(string.Join("\n", "{", new string('a', 65539), List,
            Init.Replace("2025-06-18", "2099-01-01"), Ready,
            """{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"get_inventory","arguments":{"offset":-1}}}""",
            """{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"read_character","arguments":{"file":"other"}}}""",
            """{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"not_a_tool"}}""",
            """{"jsonrpc":"2.0","id":4,"method":"tools/call","params":{"name":"read_character","arguments":null}}""",
            """{"jsonrpc":"2.0","id":5,"method":"tools/call","params":{"name":"get_stash","arguments":{"query":"one","query":"two"}}}""",
            Capture, new string('a', 65539)));
        Check(invalid.Length == 11 && calls == prior && Error(invalid[0]) == -32700 &&
            Error(invalid[1]) == -32700 && Error(invalid[^1]) == -32700, "bounded malformed request recovery including EOF");
        Check(Result(invalid[3]).GetProperty("protocolVersion").GetString() == "2025-11-25", "legacy fallback");
        Check(Result(invalid[4]).GetProperty("isError").GetBoolean() && Result(invalid[5]).GetProperty("isError").GetBoolean() &&
            invalid.Skip(6).Take(4).All(r => Error(r) == -32602), "schema violations, malformed arguments and disabled tools");
        Check(McpServer.ValidArguments("get_stash","{\"offset\":10000,\"query\":\"ring\"}") &&
            !McpServer.ValidArguments("get_inventory","{\"query\":\"a\\nb\"}") &&
            !McpServer.ValidArguments("get_inventory",JsonSerializer.Serialize(new { query = new string('x',101) })) &&
            !McpServer.ValidArguments("get_stash","{\"offset\":1,\"offset\":2}") &&
            !McpServer.ValidArguments("read_character","[]"), "strict tool validation");

        foreach (var version in new[] { "2024-11-05", "2025-03-26", "2025-11-25" })
        {
            var legacy = Exchange(string.Join("\n", Init.Replace("2025-06-18", version), Ready, Read, ""));
            Check(Result(legacy[0]).GetProperty("protocolVersion").GetString() == version &&
                Result(legacy[1]).TryGetProperty("structuredContent", out _) == (version == "2025-11-25"), "legacy negotiation");
        }

        var modern = Exchange(string.Join("\n",
            Modern(1, "tools/call", "read_character"), Modern(2, "server/discover"), Modern(3, "tools/list"),
            Modern(4, "tools/list", version: "2099-01-01"), Read,
            """{"jsonrpc":"2.0","id":6,"method":"server/discover","params":{"_meta":{"io.modelcontextprotocol/protocolVersion":"2026-07-28"}}}"""));
        Check(Result(modern[0]).GetProperty("resultType").GetString() == "complete" &&
            Result(modern[0]).GetProperty("structuredContent").GetProperty("level").GetInt32() == 51, "direct modern tool call");
        Check(Result(modern[1]).GetProperty("supportedVersions")[0].GetString() == "2026-07-28" &&
            Result(modern[1]).GetProperty("capabilities").TryGetProperty("tools", out _) &&
            Result(modern[2]).GetProperty("cacheScope").GetString() == "private", "modern discovery");
        CheckList(Result(modern[2]));
        Check(Error(modern[3]) == -32022 && modern[3].GetProperty("error").GetProperty("data").GetProperty("requested").GetString() == "2099-01-01" &&
            Error(modern[4]) == -32602 && Error(modern[5]) == -32602, "modern metadata is per request");

        var vision = Exchange(string.Join("\n", Init, Ready, List, Capture), new McpRegistry(vision: true));
        CheckList(Result(vision[1]), vision: true);
        var image = Result(vision[2]).GetProperty("content");
        Check(image.GetArrayLength() == 2 && image[0].GetProperty("type").GetString() == "text" &&
            image[1].GetProperty("type").GetString() == "image" && image[1].GetProperty("mimeType").GetString() == "image/jpeg" &&
            image[1].GetProperty("data").GetString() == "/9j/2Q==", "opt-in image accompanies text");
        var control = Exchange(Modern(1, "tools/list"), new McpRegistry(vision: true, control: true, notes: true));
        CheckList(Result(control[0]), vision: true, control: true);
        Console.WriteLine("PASS  MCP transport, version negotiation and tool validation");
    }
}
