using System.IO;

namespace GrimDawnCompanion.Core;

/// <summary>Labels and item details share the same lazily loaded, read-only local catalog.</summary>
public sealed class McpLabels(CatalogService? catalog = null)
{
    private readonly Lazy<Index> _index = new(() => new Index(catalog ?? new CatalogService()));

    public CatalogDocument? Document => _index.Value.Document;
    internal static string Key(string record) => record.Replace('\\', '/').TrimStart('/');
    internal ItemRecord? Item(string record) => _index.Value.Items.GetValueOrDefault(Key(record));
    internal AffixCatalogRecord? Affix(string record) => _index.Value.Affixes.GetValueOrDefault(Key(record));

    private sealed class Index
    {
        public readonly CatalogDocument? Document;
        public readonly Dictionary<string, ItemRecord> Items = new(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, AffixCatalogRecord> Affixes = new(StringComparer.OrdinalIgnoreCase);

        public Index(CatalogService catalog)
        {
            // LoadAsync returns null for an absent, unreadable or incompatible cache.
            Document = catalog.LoadAsync().GetAwaiter().GetResult();
            if (Document == null) return;
            foreach (var item in Document.Items)
                if (item != null && !string.IsNullOrWhiteSpace(item.RecordPath))
                    Items[Key(item.RecordPath)] = item;
            foreach (var affix in Document.AffixRecords ?? [])
                if (affix != null && !string.IsNullOrWhiteSpace(affix.RecordPath))
                    Affixes.TryAdd(Key(affix.RecordPath), affix);
        }
    }

    private string Label(string record)
    {
        if (record.Length == 0) return "";
        if (Item(record) is { NameUnavailable: false } item && !string.IsNullOrWhiteSpace(item.Name)) return item.Name;
        if (Affix(record) is { } affix && !string.IsNullOrWhiteSpace(affix.Name)) return affix.Name;
        return Path.GetFileNameWithoutExtension(Key(record));
    }

    public string Describe(McpItem item)
    {
        var name = string.Join(" ", new[] { item.Prefix, item.Record, item.Suffix }.Select(Label).Where(s => s.Length > 0));
        return string.Join(" + ", new[] { name, Label(item.Component), Label(item.Augment) }.Where(s => s.Length > 0));
    }
}
