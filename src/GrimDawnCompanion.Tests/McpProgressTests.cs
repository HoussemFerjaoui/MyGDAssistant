using GrimDawnCompanion.Core;
using System.Text.Json;

namespace GrimDawnCompanion.Tests;

public static class McpProgressTests
{
    public static void Run()
    {
        static void Check(bool ok, string reason)
        {
            if (!ok) throw new InvalidOperationException("MCP progress regression: " + reason);
        }

        var at = DateTimeOffset.UnixEpoch;
        var blade = new McpItem("Main hand", "blade", "", "", "", "", 10);
        var boots = blade with { Location = "Bag 1 · 1", Record = "boots", Page = 1, GridX = 1, GridY = 4 };
        var copy = boots with { Location = "Bag 1 · 2", GridX = 5 };
        var stash = boots with { Location = "Stash 1 · 1", GridX = 2 };
        var skill = new McpSkill("attack", 3, "");
        var first = new McpSnapshot("PRIVATE-ID", "Hero", "class", 50, 800, 1, 3, 5, 40, false,
            [blade, boots, copy, stash], [skill, skill]);
        var next = first with
        {
            Level = 51, Experience = 920, SkillPoints = 2, DevotionsUnlocked = 41,
            Items = [blade with { Component = "gem" }, copy with { Location = "Bag 1 · 1" },
                     boots with { Location = "Feet", Page = null, GridX = null, GridY = null },
                     stash with { Record = "gloves" }],
            Skills = [skill with { Rank = 5, Binding = "star" }, skill]
        };
        static JsonElement Read(McpReply reply)
        {
            Check(!reply.IsError && !reply.Text.Contains("PRIVATE-ID"), "successful reply without save identifier");
            return JsonSerializer.Deserialize<JsonElement>(reply.Text);
        }
        JsonElement Changes(McpSnapshot s) =>
            Read(McpProgress.Compare(first, at, s, at.AddMinutes(5), i => i.Record));
        static int Count(JsonElement root, string name) => root.GetProperty(name).GetProperty("total").GetInt32();
        static JsonElement Entry(JsonElement root, string name) => root.GetProperty(name).GetProperty("entries")[0];
        var result = Changes(next);
        Check(result.GetProperty("level").GetProperty("delta").GetInt32() == 1 &&
            result.GetProperty("availablePoints").GetProperty("skills").GetProperty("delta").GetInt32() == -1 &&
            result.GetProperty("devotionsUnlocked").GetProperty("delta").GetInt32() == 1, "level and point deltas");
        Check(Count(result, "skills") == 1 && Entry(result, "skills").GetProperty("rank").GetProperty("delta").GetInt32() == 2
            && Entry(result, "skills").GetProperty("bindingTo").GetString() == "star", "duplicate skills and bindings");
        Check(Count(result, "equipment") == 2 && Count(result, "attachments") == 1, "new gear and component");
        Check(Count(result, "added") == 1 && Count(result, "removed") == 1 && Count(result, "moved") == 1 &&
            Entry(result, "moved").GetProperty("from").GetProperty("gridX").GetInt32() == 1 &&
            Entry(result, "added").GetProperty("id").GetString() == McpGear.Id(next.Items[3]),
            "preserve duplicate counts, prefer exact cells and return current IDs");
        var switched = Changes(first with { Alternate = true, Items = [blade with { Location = "Alternate main hand" },
            boots, copy, stash] });
        Check(Count(switched, "equipment") == 0 && Count(switched, "moved") == 0, "weapon set switched");
        Check(Count(Changes(first with { Items = [blade, boots, copy, stash with { Location = "Bag 1 · 3" }] }), "moved") == 1,
            "stash to bag");
        Check(McpProgress.Compare(first, at, next with { Id = "other" }, at, i => i.Record).IsError &&
            McpProgress.Compare(first, at, next, at.AddMinutes(-1), i => i.Record).IsError, "cross-character or older save");
        var large = Changes(first with { Items = [..first.Items, ..Enumerable.Range(100, 100)
            .Select(n => boots with { Seed = (uint)n })] });
        Check(Count(large, "added") == 100 && large.GetProperty("added").GetProperty("truncated").GetBoolean() &&
            large.GetProperty("added").GetProperty("entries").GetArrayLength() == 16, "bounded output with totals");

        McpReply Plan(string kind, params (string Target, int Points)[] costs) => McpProgress.Plan(first, at,
            JsonSerializer.SerializeToElement(new { kind, allocations = costs.Select(c => new { target = c.Target, points = c.Points }) }));
        var exact = Read(Plan("skill", ("Attack", 2), ("Mastery", 1)));
        Check(exact.GetProperty("fits").GetBoolean() && exact.GetProperty("remaining").GetInt32() == 0 &&
            exact.GetProperty("allocations")[0].GetProperty("remainingAfter").GetInt32() == 1 &&
            exact.GetProperty("warning").GetString()!.Contains("prerequisites"), "skill plan");
        var over = Read(Plan("devotion", ("Constellation", 6)));
        Check(!over.GetProperty("fits").GetBoolean() && over.GetProperty("shortfall").GetInt32() == 1 &&
            over.GetProperty("warning").GetString()!.Contains("affinities"), "devotion budget and prerequisites");
        Check(Read(Plan("attribute", ("Spirit", 1))).GetProperty("available").GetInt32() == 1, "attribute budget");
        Check(Plan("skill", ("Acid  Spray", 1), (" acid spray ", 2)).IsError && Plan("skill").IsError &&
            Plan("skill", ("Attack", 0)).IsError && Plan("unknown", ("Attack", 1)).IsError, "invalid plans");
    }
}
