namespace GrimDawnCompanion.Core;

[Flags]
public enum PoiFilter
{
    None = 0, Travel = 1, Vendors = 2, Smugglers = 4, Illusionists = 8,
    DevotionShrines = 16, MonsterShrines = 32, Chests = 64, Lore = 128,
    Npcs = 256, Other = 512, Blacksmiths = 1024, SpiritGuides = 2048,
    AscensionAltars = 4096, Landmarks = 8192, Bosses = 16384, Nemeses = 32768,
    TreasureTroves = 65536, Secrets = 131072, All = 262143
}

public static class PoiFilters
{
    // Raised when a marker type is added, so that a filter saved by an older version gains the new types.
    public const int CurrentFilterVersion = 2;
    private const PoiFilter AddedInVersion2 =
        PoiFilter.Landmarks | PoiFilter.Bosses | PoiFilter.Nemeses | PoiFilter.TreasureTroves | PoiFilter.Secrets;

    public static PoiFilter MigrateFilter(PoiFilter enabled, int savedVersion) =>
        savedVersion < 2 ? enabled | AddedInVersion2 : enabled;

    public static PoiFilter Group(string category) => category switch
    {
        "Travel Utility" or "Riftgate" => PoiFilter.Travel,
        "Vendor" => PoiFilter.Vendors,
        "Smuggler" => PoiFilter.Smugglers,
        "Illusionist" => PoiFilter.Illusionists,
        "Devotion Shrine" => PoiFilter.DevotionShrines,
        "Monster Shrine" => PoiFilter.MonsterShrines,
        "One-Shot Chest" => PoiFilter.Chests,
        "Lore Note" => PoiFilter.Lore,
        "NPC or Site" => PoiFilter.Npcs,
        "Blacksmith" => PoiFilter.Blacksmiths,
        "Spirit Guide" => PoiFilter.SpiritGuides,
        "Ascension Altar" => PoiFilter.AscensionAltars,
        "Landmark" => PoiFilter.Landmarks,
        "Boss" => PoiFilter.Bosses,
        "Nemesis Spawn" => PoiFilter.Nemeses,
        "Treasure Trove" => PoiFilter.TreasureTroves,
        "Secret" => PoiFilter.Secrets,
        _ => PoiFilter.Other
    };
    public static bool Allows(PoiFilter enabled, string category) => (enabled & Group(category)) != 0;
}
