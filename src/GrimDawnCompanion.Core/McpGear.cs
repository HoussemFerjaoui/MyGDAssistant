using System.Security.Cryptography;
using System.Text.Json;

namespace GrimDawnCompanion.Core;

/// <summary>Read-only evidence for comparisons across a single character snapshot.</summary>
public static class McpGear
{
    private const int PageSize = 40;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private const string Warning =
        "Saved state can lag. Page 1 is the main bag or first personal stash tab. gridX/gridY are zero-based " +
        "top-left cells. Recheck live positions and refresh IDs after moves. Catalog itemLevel is not required " +
        "level. Verify rolls, mod changes, set membership and requirements on tooltips. Flags are incomplete.";

    // A seed alone can occur on multiple entries. Include the saved location and attachments,
    // never a localized display name, the save path, or a per-process hash code.
    public static string Id(McpItem item) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(item)).AsSpan(0, 12));

    private static McpReply Reply(object data) => new(JsonSerializer.Serialize(data, Json));
    private static McpReply Error(string message) => new(JsonSerializer.Serialize(new { error = message }), true);

    private static string Area(McpItem i) =>
        i.Location.StartsWith("Bag ", StringComparison.Ordinal) ? "inventory" :
        i.Location.StartsWith("Stash ", StringComparison.Ordinal) ? "stash" : "equipment";

    private static string? Slot(McpItem i, ItemRecord? item)
    {
        if (Area(i) == "equipment") return i.Location switch
        {
            "Ring 1" or "Ring 2" => "Ring",
            "Main hand" or "Off hand" or "Alternate main hand" or "Alternate off hand" => "Weapon",
            _ => i.Location
        };

        // DBR classes are preferable to localized names. Use recognized record directories
        // when an installed mod or missing catalog leaves the class unknown.
        string? slot = item?.InternalClass switch
        {
            "ArmorProtective_Chest" => "Chest",
            "ArmorProtective_Hands" => "Hands",
            "ArmorProtective_Head" => "Head",
            "ArmorProtective_Feet" => "Feet",
            "ArmorProtective_Legs" => "Legs",
            "ArmorProtective_Shoulders" => "Shoulders",
            "ArmorProtective_Waist" => "Waist",
            "ArmorJewelry_Ring" => "Ring",
            "ArmorJewelry_Amulet" => "Neck",
            "ArmorJewelry_Medal" => "Medal",
            "ItemArtifact" => "Relic",
            "WeaponArmor_Offhand" or "WeaponArmor_Shield" => "Off hand",
            string c when c.StartsWith("Weapon", StringComparison.Ordinal) => "Weapon",
            _ => null
        };
        if (slot != null) return slot;
        var path = McpLabels.Key(i.Record).ToLowerInvariant();
        if (path.Contains("/gearhead/")) return "Head";
        if (path.Contains("/gearfeet/")) return "Feet";
        if (path.Contains("/gearhands/")) return "Hands";
        if (path.Contains("/gearlegs/")) return "Legs";
        if (path.Contains("/geartorso/")) return "Chest";
        if (path.Contains("/gearshoulders/")) return "Shoulders";
        if (path.Contains("/gearaccessories/waist/")) return "Waist";
        if (path.Contains("/gearaccessories/rings/")) return "Ring";
        if (path.Contains("/gearaccessories/amulets/")) return "Neck";
        if (path.Contains("/gearaccessories/medals/")) return "Medal";
        if (path.Contains("/gearweapons/shields/") || path.Contains("/gearweapons/offhands/")) return "Off hand";
        return path.Contains("/gearweapons/") ? "Weapon" : null;
    }

    private static IEnumerable<string> Flags(McpItem i, ItemRecord? item, McpLabels? catalog)
    {
        if (Area(i) == "equipment")
            yield return i.Location.StartsWith("Alternate ", StringComparison.Ordinal) ? "reserveWeapon" : "equipped";
        else if (i.GridX == null || i.GridY == null) yield return "unknownPosition";
        if (i.Component.Length > 0) yield return "component";
        if (i.Augment.Length > 0) yield return "augment";
        if (item == null) yield return "unknownBase";
        string path = McpLabels.Key(i.Record).ToLowerInvariant();
        if (item?.Classification == "Quest" || item?.Category == "Quest Items" ||
            path.Contains("/questitems/") || path.Contains("/storyelements/")) yield return "questOrStory";
        if (item?.Category is "Components" or "Blueprints" || item?.InternalClass is "ItemRelic" or "ItemEnchantment")
            yield return "materialOrRecipe";
        if (item?.Classification is "Epic" or "Legendary" or "Unique") yield return "unique";
        if (item?.Classification == "Rare") yield return "rareBase";
        if (item?.Classification == "Set" || item?.Name?.StartsWith("(S) ", StringComparison.Ordinal) == true ||
            path.Contains("/gearsets/")) yield return "set";
        foreach (var record in new[] { i.Prefix, i.Suffix }.Where(p => p.Length > 0))
        {
            var affix = catalog?.Affix(record);
            if (affix == null) yield return "unknownAffix";
            else if (affix.Classification == "Rare") yield return "rareAffix";
        }
    }

    // This guard only excludes categories. A false result is never approval to sell.
    public static bool ProtectedSale(McpItem item, Func<McpItem,string> label)
    {
        if (label.Target is not McpLabels catalog || Area(item) != "inventory" ||
            item.Page is not > 0 || item.GridX is not >= 0 || item.GridY is not >= 0 ||
            catalog.Item(item.Record) is not { NameUnavailable: false } gear ||
            string.IsNullOrWhiteSpace(gear.Name) || string.IsNullOrWhiteSpace(gear.InternalClass))
            return true;
        static bool Ordinary(string? rarity) => rarity is "Common" or "Magical" or "Magic" or "Rare";
        if (!Ordinary(gear.Classification) || Slot(item, gear) == null ||
            !(gear.InternalClass.StartsWith("ArmorProtective_", StringComparison.Ordinal) ||
              gear.InternalClass.StartsWith("ArmorJewelry_", StringComparison.Ordinal) ||
              gear.InternalClass.StartsWith("Weapon", StringComparison.Ordinal))) return true;
        foreach (string record in new[] { item.Prefix, item.Suffix })
            if (record.Length != 0 && (catalog.Affix(record) is not { Class: "LootRandomizer" } affix ||
                !Ordinary(affix.Classification) || string.IsNullOrWhiteSpace(affix.Name))) return true;
        return Flags(item, gear, catalog).Any(flag => flag is not ("rareBase" or "rareAffix"));
    }

    public static McpReply Inspect(McpSnapshot s, string[] ids, Func<McpItem,string> label,
        DateTimeOffset? savedAt = null)
    {
        if (ids is not { Length: >= 1 and <= 8 } || ids.Any(id => id is not { Length: 24 }) ||
            ids.Distinct(StringComparer.OrdinalIgnoreCase).Count() != ids.Length)
            return Error("Supply 1 to 8 distinct item IDs from the current character.");
        var byId = s.Items.ToLookup(Id, StringComparer.OrdinalIgnoreCase);
        if (ids.Any(id => byId[id].Count() != 1))
            return Error("Missing or ambiguous item ID. Refresh the inventory, equipment or stash first.");
        var selected = ids.Select(id => byId[id].Single()).ToArray();
        var catalog = label.Target as McpLabels;
        object? Affix(string record)
        {
            if (record.Length == 0) return null;
            var a = catalog?.Affix(record);
            return new
            {
                record, name = a?.Name, rarity = a?.Classification,
                levelRequirement = a is { Level: > 0 } ? a.Level : (int?)null,
                baseBonuses = a?.Description
            };
        }
        object? Attachment(string record) => record.Length == 0 ? null :
            new { record, name = catalog?.Item(record)?.Name ?? catalog?.Affix(record)?.Name };
        object Detail(McpItem i)
        {
            var item = catalog?.Item(i.Record);
            return new
            {
                id = Id(i), label = label(i), i.Location, i.Page, i.GridX, i.GridY, i.Seed, i.Record,
                slot = Slot(i, item), type = item?.InternalClass, category = item?.Category,
                baseRarity = item?.Classification, itemLevel = item is { ItemLevel: > 0 } ? item.ItemLevel : (int?)null,
                prefix = Affix(i.Prefix), suffix = Affix(i.Suffix),
                component = Attachment(i.Component), augment = Attachment(i.Augment),
                flags = Flags(i, item, catalog).Distinct()
            };
        }
        var slots = selected.Select(i => Slot(i, catalog?.Item(i.Record))).OfType<string>().ToHashSet();
        if (slots.Remove("Ring")) slots.UnionWith(["Ring 1", "Ring 2"]);
        if (slots.Remove("Weapon")) slots.UnionWith(["Main hand", "Off hand"]);
        return Reply(new
        {
            character = s.Name, s.Level, savedAt, alternateActive = s.Alternate,
            items = selected.Select(Detail),
            equipped = s.Items.Where(i => slots.Contains(i.Location)).Select(Detail),
            warning = Warning + " Affix bonuses are base values. Equipped entries cover matching active slots, " +
                "including both rings or hands where relevant. Slot matches do not establish equip eligibility."
        });
    }

    public static McpReply Audit(McpSnapshot s, string scope, int offset, Func<McpItem,string> label,
        DateTimeOffset? savedAt = null)
    {
        if (scope is not ("inventory" or "stash" or "all") || offset is < 0 or > 10000)
            return Error("Use inventory, stash or all with an offset between 0 and 10000.");
        var catalog = label.Target as McpLabels;
        var groups = s.Items.ToLookup(i => McpLabels.Key(i.Record), StringComparer.OrdinalIgnoreCase);
        var entries = s.Items.Where(i => scope == "all" || Area(i) == scope).ToArray();
        static bool Same(string a, string b) => string.Equals(McpLabels.Key(a), McpLabels.Key(b),
            StringComparison.OrdinalIgnoreCase);
        object Summary(McpItem i)
        {
            var item = catalog?.Item(i.Record);
            var others = groups[McpLabels.Key(i.Record)].Where(o => !ReferenceEquals(i, o)).ToArray();
            return new
            {
                id = Id(i), label = label(i), i.Location, i.Page, i.GridX, i.GridY,
                slot = Slot(i, item), baseRarity = item?.Classification,
                itemLevel = item is { ItemLevel: > 0 } ? item.ItemLevel : (int?)null,
                duplicateBase = others.Length > 0,
                sameAffixes = others.Count(o => Same(i.Prefix, o.Prefix) && Same(i.Suffix, o.Suffix)),
                otherLocations = others.Take(4).Select(o => o.Location),
                flags = Flags(i, item, catalog).Distinct()
            };
        }
        int end = offset + PageSize;
        return Reply(new
        {
            character = s.Name, s.Level, savedAt, alternateActive = s.Alternate,
            scope, offset, total = entries.Length, nextOffset = end < entries.Length && end <= 10000 ? (int?)end : null,
            items = entries.Skip(offset).Take(PageSize).Select(Summary),
            warning = Warning + " Duplicates match base records across bags, personal stash and equipment. " +
                "Up to four other locations are shown. Matching affixes can still have different rolls or attachments. " +
                "Counts are entries, not stack quantities. Shared storage is excluded."
        });
    }
}
