namespace GrimDawnCompanion.Core;

// The prefix or suffix an entry asks for: the affix record that was picked, and the name it had then.
public sealed record LootWatchAffix(string RecordPath, string Name);

// One entry of the loot alarm's list: the catalogue record that was picked, and the name it had then.
// Without a prefix or suffix the entry is met by every drop of the item, whatever it rolled.
public sealed record LootWatchEntry(string RecordPath, string Name)
{
    public LootWatchAffix? Prefix { get; init; }
    public LootWatchAffix? Suffix { get; init; }
}

// The line that says what the alarm rang for: the one item, or the first three of several and how many more.
public static class LootAlarmSummary
{
    public const int NamesShown = 3;

    public static string Text(string time, IReadOnlyList<string> names)
    {
        if (names.Count == 0) return "";
        if (names.Count == 1) return $"{time}  {names[0]} dropped.";
        var more = names.Count - NamesShown;
        return $"{time}  {names.Count:N0} watched items dropped: {string.Join(", ", names.Take(NamesShown))}" +
               (more > 0 ? $" and {more:N0} more." : ".");
    }

    // One watched drop in the list under that line: what dropped, its rarity when known, and the entry of the list it met.
    public static string Line(string time, string name, string rarity, string askedFor) =>
        $"{time}  {name}{(rarity.Length > 0 ? $" ({rarity})" : "")}. On your list as: {askedFor}.";
}

// The list, resolved against the catalogue. The game has several records for one item (a version per
// level range, for example) and several for one prefix or suffix, and the player knows them by name. So
// an entry covers every item record that carries the same name as the record that was picked, and a
// prefix or suffix it asks for is met by every affix record of the same name.
public sealed class LootWatchIndex
{
    private readonly Dictionary<string, List<LootWatchEntry>> _watched = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ItemRecord> _catalogue = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _affixNames = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _affixRarity = new(StringComparer.Ordinal);
    private readonly Dictionary<LootWatchEntry, int> _versions = new();

    // Record names are compared the way the bridge reports them: lower case, forward slashes.
    public static string Normalize(string record) => record.Trim().Replace('\\', '/').ToLowerInvariant();

    public LootWatchIndex(IEnumerable<LootWatchEntry> entries, IEnumerable<ItemRecord> catalogue,
        IEnumerable<AffixCatalogRecord>? affixes = null)
    {
        foreach (var affix in affixes ?? [])
        {
            if (affix.Class != "LootRandomizer") continue;
            if (!string.IsNullOrWhiteSpace(affix.Name)) _affixNames.TryAdd(Normalize(affix.RecordPath), affix.Name);
            if (!string.IsNullOrWhiteSpace(affix.Classification)) _affixRarity.TryAdd(Normalize(affix.RecordPath), affix.Classification);
        }
        var byName = new Dictionary<string, List<ItemRecord>>(StringComparer.Ordinal);
        foreach (var item in catalogue)
        {
            _catalogue.TryAdd(Normalize(item.RecordPath), item);
            if (!HasName(item)) continue;
            if (!byName.TryGetValue(item.Name, out var same)) byName[item.Name] = same = [];
            same.Add(item);
        }
        foreach (var entry in entries)
        {
            var records = new HashSet<string>(StringComparer.Ordinal) { Normalize(entry.RecordPath) };
            if (_catalogue.TryGetValue(Normalize(entry.RecordPath), out var picked) && HasName(picked))
                foreach (var item in byName[picked.Name]) records.Add(Normalize(item.RecordPath));
            foreach (var record in records)
            {
                if (!_watched.TryGetValue(record, out var list)) _watched[record] = list = [];
                if (!list.Contains(entry)) list.Add(entry);
            }
            _versions[entry] = records.Count;
        }
    }

    // How many item records are covered by the whole list, and by one entry.
    public int RecordCount => _watched.Count;
    public int Versions(LootWatchEntry entry) => _versions.GetValueOrDefault(entry);

    // The entry a drop meets, if any: its item is covered, and a prefix or suffix the entry asks for is there.
    public LootWatchEntry? Match(LootDrop drop) => _watched.GetValueOrDefault(Normalize(drop.Record))?
        .FirstOrDefault(entry => Meets(entry.Prefix, drop.Prefix) && Meets(entry.Suffix, drop.Suffix));

    // Of the entries a drop meets, the one that says most about it: the one that asks for a prefix and a
    // suffix before one that asks for either, before one that asks for neither. The same item can be on the
    // list once for every drop and once for a certain roll, and that roll should be named as that roll.
    public LootWatchEntry? Narrowest(LootDrop drop) => _watched.GetValueOrDefault(Normalize(drop.Record))?
        .Where(entry => Meets(entry.Prefix, drop.Prefix) && Meets(entry.Suffix, drop.Suffix))
        .OrderByDescending(entry => (entry.Prefix is null ? 0 : 1) + (entry.Suffix is null ? 0 : 1))
        .FirstOrDefault();

    // The entry for exactly this choice on the catalogue page: the item, with the same prefix and suffix
    // names, where an empty record means "any".
    public LootWatchEntry? Find(string itemRecord, string prefixRecord, string suffixRecord) =>
        _watched.GetValueOrDefault(Normalize(itemRecord))?.FirstOrDefault(entry =>
            (entry.Prefix is null ? prefixRecord.Length == 0 : prefixRecord.Length > 0 && Same(entry.Prefix, prefixRecord)) &&
            (entry.Suffix is null ? suffixRecord.Length == 0 : suffixRecord.Length > 0 && Same(entry.Suffix, suffixRecord)));

    public ItemRecord? Item(string record) => _catalogue.GetValueOrDefault(Normalize(record));

    // The catalogue's name for an item record, or the record's file name when the catalogue does not know it.
    public string ItemName(string record) => Item(record) is { } item && HasName(item) ? item.Name : FileName(record);

    public string AffixName(string record) =>
        record.Length == 0 ? "" : _affixNames.GetValueOrDefault(Normalize(record)) ?? FileName(record);

    public string AffixName(LootWatchAffix? affix) => affix is null ? ""
        : _affixNames.GetValueOrDefault(Normalize(affix.RecordPath)) ?? (affix.Name.Length > 0 ? affix.Name : FileName(affix.RecordPath));

    // A drop as the game names it: prefix, item, suffix.
    public string DisplayName(LootDrop drop) =>
        string.Join(' ', new[] { AffixName(drop.Prefix), ItemName(drop.Record), AffixName(drop.Suffix) }.Where(part => part.Length > 0));

    // The item an entry is about, by its name today.
    public string ItemName(LootWatchEntry entry)
    {
        if (Item(entry.RecordPath) is { } item && HasName(item)) return item.Name;
        return entry.Name.Length > 0 ? entry.Name : FileName(entry.RecordPath);
    }

    public string DisplayName(LootWatchEntry entry) =>
        string.Join(' ', new[] { AffixName(entry.Prefix), ItemName(entry), AffixName(entry.Suffix) }.Where(part => part.Length > 0));

    // The rarity of a drop: the highest of its item, its prefix and its suffix, since a plain item with a
    // magical or rare prefix or suffix is a magical or rare item. A word that is not one of the five ranks
    // (a quest item's, or none) stands only when nothing ranked is there.
    public string Rarity(LootDrop drop)
    {
        var best = Item(drop.Record)?.Classification ?? "";
        foreach (var record in new[] { drop.Prefix, drop.Suffix })
            if (record.Length > 0 && _affixRarity.TryGetValue(Normalize(record), out var affix) && Rank(affix) > Rank(best)) best = affix;
        return best == "Magic" ? "Magical" : best;
    }

    private static int Rank(string rarity) => rarity switch
    {
        "Common" => 0, "Magical" or "Magic" => 1, "Rare" => 2, "Epic" => 3, "Legendary" => 4, _ => -1
    };

    // What an entry asks for, in words: every drop of the item, or the item narrowed to a prefix, a suffix or both.
    public string AskedFor(LootWatchEntry entry)
    {
        var name = DisplayName(entry);
        return (entry.Prefix, entry.Suffix) switch
        {
            (null, null) => "Every " + name,
            (not null, null) => name + ", any suffix",
            (null, not null) => name + ", any prefix",
            _ => name
        };
    }

    private bool Meets(LootWatchAffix? wanted, string dropped) => wanted is null || (dropped.Length > 0 && Same(wanted, dropped));

    // The same affix record, or two records that carry the same name.
    private bool Same(LootWatchAffix wanted, string record)
    {
        var key = Normalize(record);
        if (key == Normalize(wanted.RecordPath)) return true;
        var name = _affixNames.GetValueOrDefault(key);
        var wantedName = _affixNames.GetValueOrDefault(Normalize(wanted.RecordPath)) ?? wanted.Name;
        return name is not null && wantedName.Length > 0 && name == wantedName;
    }

    private static string FileName(string record)
    {
        var normalized = Normalize(record);
        var file = normalized[(normalized.LastIndexOf('/') + 1)..];
        return file.EndsWith(".dbr", StringComparison.Ordinal) ? file[..^4] : file;
    }

    private static bool HasName(ItemRecord item) => !item.NameUnavailable && !string.IsNullOrWhiteSpace(item.Name);
}
