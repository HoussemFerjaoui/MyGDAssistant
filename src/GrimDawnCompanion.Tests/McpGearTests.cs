using System.IO;
using System.Text.Json;
using GrimDawnCompanion.Core;

namespace GrimDawnCompanion.Tests;

public static class McpGearTests
{
    public static void Run()
    {
        static void Check(bool ok, string reason)
        {
            if (!ok) throw new InvalidOperationException("MCP gear regression: " + reason);
        }
        static JsonElement Data(McpReply reply)
        {
            Check(!reply.IsError && !reply.Text.Contains("PRIVATE-ID"), "response isolation");
            return JsonSerializer.Deserialize<JsonElement>(reply.Text);
        }
        static bool Flag(JsonElement item, string flag) =>
            item.GetProperty("flags").EnumerateArray().Any(f => f.GetString() == flag);

        var directory = Directory.CreateTempSubdirectory("gd-gear-").FullName;
        var service = new CatalogService(directory);
        try
        {
            var ring = new McpItem("Bag 1 · 1", @"/Records\gearaccessories\rings\ring.dbr", "acid", "", "", "", 7)
                { Page = 1, GridX = 0, GridY = 2 };
            var blade = new McpItem("Bag 1 · 2", "blade", "", "", "stone", "augment", 8)
                { Page = 1, GridX = 1, GridY = 2 };
            var stash = ring with { Location = "Stash 2 · 1", Page = 2, GridX = 5, Record = "records/gearaccessories/rings/ring.dbr" };
            var quest = ring with { Location = "Bag 1 · 3", Record = "records/storyelements/questitems/test.dbr", GridX = 3 };
            var reserve = new McpItem("Alternate main hand", "blade", "", "", "", "", 9);
            var snapshot = new McpSnapshot("PRIVATE-ID", "Test", "class", 51, 0, 0, 0, 0, 0, true,
                [ring, blade, stash, quest, reserve, reserve with { Location = "Main hand" },
                 reserve with { Location = "Off hand" }, reserve with { Location = "Ring 1", Record = "ring1" },
                 reserve with { Location = "Ring 2", Record = "ring2" }], []);
            var stamp = DateTimeOffset.UtcNow;
            string id = McpGear.Id(ring);
            Check(id.Length == 24 && McpGear.Id(ring with { }) == id &&
                McpGear.Id(ring with { GridY = 3 }) != id && McpGear.Id(ring with { Seed = 9 }) != id &&
                McpGear.Id(ring with { Component = "stone" }) != id, "stable, distinct IDs");

            var missing = new McpLabels(service);
            var fallback = Data(McpGear.Inspect(snapshot, [id], missing.Describe));
            Check(!File.Exists(service.CachePath) && fallback.GetProperty("equipped").GetArrayLength() == 2 &&
                Flag(fallback.GetProperty("items")[0], "unknownBase") && McpGear.ProtectedSale(ring, missing.Describe),
                "no catalog rebuild, record path fallback and protection");

            var document = new CatalogDocument
            {
                Items =
                [
                    new("Ring", stash.Record, "", "Accessories", "Rare", 59, "", "ArmorJewelry_Ring"),
                    new("Blade", "blade", "", "Weapons", "Legendary", 50, "", "WeaponMelee_Sword"),
                    new("(S) Cloak", "cloak", "", "Armor", "Rare", 30, "", "ArmorProtective_Chest"),
                    new("Stone", "stone", "", "Components", "Rare", 10, "", "ItemRelic")
                ],
                AffixRecords = [new("acid", "LootRandomizer", "Corrosive", 35, "Rare", [])
                    { Description = "+5 acid damage" }]
            };
            string json = JsonSerializer.Serialize(document);
            File.WriteAllText(service.CachePath, json);
            var names = new McpLabels(service);
            Func<McpItem,string> label = names.Describe;
            var audit = Data(McpGear.Audit(snapshot, "inventory", 0, label, stamp));
            var rows = audit.GetProperty("items");
            Check(audit.GetProperty("total").GetInt32() == 3 && audit.GetProperty("savedAt").GetDateTimeOffset() == stamp &&
                rows[0].GetProperty("id").GetString() == id && rows[0].GetProperty("gridY").GetInt32() == 2,
                "filtered scope retains time and coordinates");
            Check(rows[0].GetProperty("duplicateBase").GetBoolean() && rows[0].GetProperty("sameAffixes").GetInt32() == 1 &&
                rows[0].GetProperty("otherLocations")[0].GetString() == stash.Location, "cross-scope duplicate");
            Check(Flag(rows[0], "rareAffix") && Flag(rows[0], "rareBase") && Flag(rows[1], "component") &&
                Flag(rows[1], "augment") && Flag(rows[1], "unique") && Flag(rows[2], "questOrStory"), "signals");
            var all = Data(McpGear.Audit(snapshot, "all", 0, label)).GetProperty("items");
            Check(all.GetArrayLength() == 9 && Flag(all[4], "reserveWeapon") && Flag(all[5], "equipped"),
                "all includes both sets");
            Check(Data(McpGear.Audit(snapshot, "stash", 0, label)).GetProperty("total").GetInt32() == 1,
                "personal stash only");
            var inspect = Data(McpGear.Inspect(snapshot, [id, McpGear.Id(blade)], label, stamp));
            var selected = inspect.GetProperty("items");
            Check(selected[0].GetProperty("baseRarity").GetString() == "Rare" &&
                selected[0].GetProperty("itemLevel").GetInt32() == 59 &&
                selected[0].GetProperty("prefix").GetProperty("levelRequirement").GetInt32() == 35 &&
                selected[0].GetProperty("prefix").GetProperty("baseBonuses").GetString() == "+5 acid damage" &&
                selected[1].GetProperty("component").GetProperty("name").GetString() == "Stone",
                "catalog evidence distinguishes item level and affix requirement");
            Check(inspect.GetProperty("equipped").GetArrayLength() == 4 &&
                !inspect.GetProperty("equipped").GetRawText().Contains("Alternate"), "both active hands and rings");

            var many = snapshot with { Items = Enumerable.Range(0, 41).Select(n =>
                ring with { Location = $"Bag 1 · {n + 1}", GridX = n % 12, GridY = n / 12 }).ToArray() };
            Check(Data(McpGear.Audit(many, "inventory", 0, label)).GetProperty("nextOffset").GetInt32() == 40 &&
                Data(McpGear.Audit(many, "inventory", 40, label)).GetProperty("items").GetArrayLength() == 1, "paging");
            Check(McpGear.Inspect(snapshot, [], label).IsError && McpGear.Inspect(snapshot, [id, id], label).IsError &&
                McpGear.Inspect(snapshot, [new string('0', 24)], label).IsError &&
                McpGear.Inspect(snapshot, snapshot.Items.Select(McpGear.Id).ToArray(), label).IsError &&
                McpGear.Audit(snapshot, "shared", 0, label).IsError && McpGear.Audit(snapshot, "all", -1, label).IsError,
                "invalid or stale requests");
            Check(!McpGear.ProtectedSale(ring, label), "known rare gear");
            foreach (var item in new[] { stash, quest, reserve, ring with { GridY = null }, ring with { Record = "stone" },
                ring with { Component = "stone" }, ring with { Augment = "test" }, ring with { Prefix = "unknown" },
                ring with { Record = "cloak" }, blade with { Component = "", Augment = "" } })
                Check(McpGear.ProtectedSale(item, label), "protected or unidentified gear");
            Check(File.ReadAllText(service.CachePath) == json, "catalog unchanged");
        }
        finally
        {
            File.Delete(service.CachePath);
            Directory.Delete(directory);
        }
    }
}
