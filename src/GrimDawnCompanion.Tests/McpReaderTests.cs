using GrimDawnCompanion.Core;
using System.Text.Json;

namespace GrimDawnCompanion.Tests;

public static class McpReaderTests
{
    public static void Run()
    {
        static void Check(bool condition, string name)
        {
            if (!condition) throw new InvalidOperationException("Headless MCP regression: " + name);
        }

        var root = Directory.CreateTempSubdirectory("gd-stdio-");
        string db = Path.Combine(root.FullName, "advisor.sqlite3");
        var files = new List<string>();
        var time = DateTime.UtcNow.AddHours(-1);
        string Add(string name, int minutes)
        {
            string path = Path.Combine(root.CreateSubdirectory("_" + name).FullName, "player.gdc");
            File.WriteAllBytes(path, McpSaveTests.Fixture(name));
            File.SetLastWriteTimeUtc(path, time.AddMinutes(minutes));
            files.Add(path);
            return path;
        }

        McpReader New(string? name = null) => new(name, () => files, db, i => i.Record);
        static McpReply Call(McpReader reader, string name = "read_character", string args = "{}") =>
            reader.CallAsync(name, args, CancellationToken.None).GetAwaiter().GetResult();

        try
        {
            var session = New();
            Check(!File.Exists(db) && Call(session).IsError && !File.Exists(db), "no save or journal on startup");
            string old = Add("First", 0);
            string current = Add("Second", 1);
            var original = File.ReadAllBytes(current);
            Check(Call(session,"read_character","{\"path\":\"other\"}").IsError && !File.Exists(db),
                "no client-controlled path");
            Check(Call(session,"compare_item").IsError, "review tools removed");
            var hero = Call(session);
            Check(!hero.IsError && hero.Text.Contains("Second") && !hero.Text.Contains("First\"") &&
                !hero.Text.Contains(root.Name), "newest save only");
            var inventory = JsonSerializer.Deserialize<JsonElement>(Call(session,"get_inventory").Text);
            Check(inventory.GetProperty("items")[0].GetProperty("gridX").GetInt32() == 7, "grid exposed");
            Check(!File.Exists(db), "no journal created on a character read");
            File.WriteAllText(db, "corrupted optional notes");
            File.SetLastWriteTimeUtc(current, time.AddMinutes(2));
            var history = Call(session, "get_decisions");
            Check(!history.IsError && !JsonSerializer.Deserialize<JsonElement>(history.Text)
                .GetProperty("available").GetBoolean(), "missing or invalid notes are optional");
            Check(!Call(session).IsError && File.ReadAllText(db) == "corrupted optional notes",
                "preserve existing data and keep save reads available");
            Check(File.ReadAllBytes(current).SequenceEqual(original), "save bytes unchanged");
            File.SetLastWriteTimeUtc(old, time.AddMinutes(3));
            Check(Call(session, "get_inventory").IsError, "no silent character switch");
            Check(Call(New("Second")).Text.Contains("Second"), "pin by name");
            Check(!Call(New("First"), "get_decisions").IsError, "previous notes not required");
            Check(Call(New("Missing")).IsError, "no fallback if missing");
            File.SetLastWriteTimeUtc(old, File.GetLastWriteTimeUtc(current));
            Check(Call(New()).IsError, "ambiguous newest saves");
            File.WriteAllBytes(current, McpSaveTests.Fixture("Renamed"));
            Check(Call(session).IsError && Call(New("Second")).IsError, "detect replaced save");
            File.WriteAllBytes(current, [1, 2, 3]);
            Check(Call(New()).IsError, "corruption never falls back to an older character");
        }
        finally { root.Delete(recursive: true); }
    }
}
