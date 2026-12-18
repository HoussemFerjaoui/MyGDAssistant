using System.IO;
using System.Text;
using System.Text.Json;
using GrimDawnCompanion.Core;

namespace GrimDawnCompanion.Tests;

public static class McpNavigationTests
{
    public static void Run()
    {
        static void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("MCP navigation: " + message);
        }
        static JsonElement Read(McpReply reply) => JsonSerializer.Deserialize<JsonElement>(reply.Text);
        var entries = new Dictionary<string, byte[]>
        {
            ["quests/test.qst"] = Journal("Sample", "The Miller’s Path", "Check {^n}north of Reed Bank", "Speak to Rowan"),
            ["quests/truncated.qst"] = Journal("Sample", "Truncated")[..^1],
            ["quests/unsupported.qst"] = [1, 2, 3]
        };
        var archive = new McpNavigation.Index(entries, null);
        var item = Read(archive.Search("millers path", 0, []));
        Check(item.GetProperty("sources").GetProperty("installedJournals").GetInt32() == 1, "reject damaged tables");
        Check(item.GetProperty("results")[0].GetProperty("journal").GetString()!.Contains("Reed Bank"), "journal text");
        Check(Read(archive.Search("reed bank", 0, [])).GetProperty("total").GetInt32() == 1, "location in objective");
        Check(archive.Search("", 0, []).IsError && archive.Search("quest", -1, []).IsError, "argument limits");

        var catalog = new CatalogDocument();
        catalog.QuestNavigationRecords["records/target.dbr"] = new("records/target.dbr", "The ferryman",
            [new(@"QUESTS\TEST.qst", 16)], [], null);
        var index = new McpNavigation.Index(entries, catalog);
        var quest = Read(index.Search("ferryman", 0, []));
        Check(quest.GetProperty("results")[0].GetProperty("name").GetString() == "The Miller’s Path"
            && quest.GetProperty("results")[0].GetProperty("targets")[0].GetProperty("taskUid").GetInt32() == 16,
            "task binding and normalized path");
        Check(Read(new McpNavigation.Index(new Dictionary<string, byte[]>(), catalog).Search("ferryman", 0, []))
            .GetProperty("total").GetInt32() == 1, "catalog-only fallback");

        var bookmarks = Enumerable.Range(0, 8).Select(i =>
            new PositionBookmark(Guid.NewGuid(), $"Waypoint {i}", DateTimeOffset.Now,
                new(new string('0', 32), "PRIVATE HERO", 1, false, "world.map", "area.lvl", i, 2, 3),
                new string('a', 64)) { LocationName = "Ancient Harbor" }).ToArray();
        var page = index.Search("ancient harbor", 0, bookmarks);
        var next = Read(page).GetProperty("nextOffset").GetInt32();
        var rest = Read(index.Search("ancient harbor", next, bookmarks));
        Check(next + rest.GetProperty("results").GetArrayLength() == 8 &&
            rest.GetProperty("nextOffset").ValueKind == JsonValueKind.Null, "paging");
        Check(!page.Text.Contains("PRIVATE HERO") && rest.GetProperty("results")[0].GetProperty("position")
            .GetProperty("x").GetInt32() == next, "bookmark coordinates without character identity");
    }

    private static byte[] Journal(params string[] lines)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write("QST2"u8);
        writer.Write(9);
        writer.Write(8);
        writer.Write(4);
        writer.Write("enUS"u8);
        writer.Write(lines.Length);
        foreach (var text in lines)
        {
            var bytes = Encoding.UTF8.GetBytes(text);
            writer.Write(bytes.Length);
            writer.Write(bytes);
        }
        return stream.ToArray();
    }
}
