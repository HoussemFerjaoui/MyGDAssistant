using GrimDawnCompanion.Core;
using System.Text.Json;

namespace GrimDawnCompanion.Tests;

public static class McpToolTests
{
    public static void Run()
    {
        static void Check(bool ok, string reason)
        {
            if (!ok) throw new InvalidOperationException("Mcp tool regression: " + reason);
        }

        var item = new McpItem("Main hand", "dagger", "prefix", "suffix", "stone", "venom", 1);
        var bags = Enumerable.Range(1, 41).Select(n => item with
        {
            Location = $"Bag 1 · {n}", Seed = (uint)n + 2, Page = 1, GridX = (n - 1) % 12, GridY = (n - 1) / 12
        });
        var snapshot = new McpSnapshot("PRIVATE-ID", "Hero", "class", 51, 900, 1, 3, 5, 40, true,
            [item, item with { Location = "Alternate off hand", Seed = 2 }, ..bags,
             item with { Location = "Stash 2 · 4", Record = "ring", Seed = 99, Page = 2, GridX = 6, GridY = 13 }],
            [new("records/skills/attack.dbr", 4, "records/skills/devotion/proc.dbr"),
             new(@"records\skills\devotion\star.dbr", 1, "")]);
        const string prior = """
            {"Snapshot":{"Id":"PRIVATE-ID","Items":[{"Record":"stale-gear"}]},"Goal":"Dual wield","Notes":"Avoid long farms",
             "Reminders":[{"Level":55,"Detail":"Check the blade"}],"Events":[{"Kind":"Skipped","Detail":"Long farm"}]}
            """;
        var notes = McpNotes.Parse(prior, snapshot.Id);
        Check(notes != null && notes.Notes == "Avoid long farms", "restore saved notes");
        Check(McpNotes.Parse(prior, "another") == null && McpNotes.Parse("{", snapshot.Id) == null,
            "isolate history, ignore damaged records");
        var stamp = DateTimeOffset.UtcNow;
        string before = JsonSerializer.Serialize(snapshot);
        McpReply Read(string tool, string args = "{}") =>
            McpTools.Read(tool, args, snapshot, stamp, i => i.Record == "dagger" ? "Test Blade" : i.Record, "Campaign", notes);
        JsonElement Data(string tool, string args = "{}")
        {
            var result = Read(tool, args);
            Check(!result.IsError && !result.Text.Contains("PRIVATE-ID") && !result.Text.Contains("stale-gear"), "profile isolation");
            return JsonSerializer.Deserialize<JsonElement>(result.Text);
        }

        var hero = Data("read_character");
        Check(!hero.TryGetProperty("plan", out _), "no local verdict");
        Check(hero.GetProperty("inventoryEntries").GetInt32() == 41 &&
              hero.GetProperty("availablePoints").GetProperty("devotion").GetInt32() == 5, "summary");
        var equipment = Data("get_equipment");
        Check(equipment.GetProperty("items").GetArrayLength() == 2 &&
              equipment.GetProperty("alternateActive").GetBoolean(), "weapon sets");
        Check(equipment.GetProperty("items")[0].GetProperty("gridX").ValueKind == JsonValueKind.Null,
            "no fabricated position for equipment");
        var first = Data("get_inventory", """{"query":"bLaDe"}""");
        var last = Data("get_inventory", """{"query":"blade","offset":40}""");
        Check(first.GetProperty("items").GetArrayLength() == 40 && first.GetProperty("nextOffset").GetInt32() == 40
              && last.GetProperty("nextOffset").ValueKind == JsonValueKind.Null &&
              last.GetProperty("items")[0].GetProperty("seed").GetUInt32() == 43, "distinct rolls and pages");
        var endItem = last.GetProperty("items")[0];
        Check(endItem.GetProperty("page").GetInt32() == 1 && endItem.GetProperty("gridX").GetInt32() == 4 &&
              endItem.GetProperty("gridY").GetInt32() == 3, "pagination retains original grid position");
        var stash = Data("get_stash", """{"query":"VENOM"}""").GetProperty("items")[0];
        Check(stash.GetProperty("record").GetString() == "ring", "augment search restricted to personal stash");
        Check(stash.GetProperty("page").GetInt32() == 2 && stash.GetProperty("gridX").GetInt32() == 6 &&
              stash.GetProperty("gridY").GetInt32() == 13, "stash tab and grid position");
        Check(Data("get_skills").GetProperty("skills").GetArrayLength() == 2, "skill records");
        var devotion = Data("get_devotions");
        Check(devotion.GetProperty("records").GetArrayLength() == 1 &&
              devotion.GetProperty("bindings")[0].GetProperty("rank").GetInt32() == 4, "bindings and nodes");
        var log = Data("get_decisions");
        Check(!log.GetProperty("reminders")[0].GetProperty("due").GetBoolean() &&
              log.GetProperty("recentEvents")[0].GetProperty("kind").GetString() == "Skipped", "decision state");
        Check(Read("get_inventory", """{"offset":-1}""").IsError && Read("get_stash", """{"path":"x"}""").IsError &&
              Read("get_inventory", JsonSerializer.Serialize(new { query = new string('a', 101) })).IsError &&
              Read("unknown_tool").IsError, "invalid requests fail closed");
        Check(before == JsonSerializer.Serialize(snapshot), "read-only requests");
    }
}
