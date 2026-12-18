using System.Buffers.Binary;
using System.IO;
using System.Text;
using System.Text.Json;

namespace GrimDawnCompanion.Core;

/// <summary>Search installed quest journals, cached task bindings and saved waypoints without loading the game.</summary>
public static class McpNavigation
{
    private static readonly Lazy<Index> Installed = new(Load);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private const int PageSize = 6;

    public static McpReply Search(string query, int offset)
    {
        if (!Valid(query, offset)) return Invalid();
        IReadOnlyList<PositionBookmark>? bookmarks;
        try { bookmarks = new PositionBookmarkStore().LoadAsync().GetAwaiter().GetResult(); }
        catch (Exception e) when (Unavailable(e)) { bookmarks = null; }
        return Installed.Value.Search(query, offset, bookmarks);
    }

    private static bool Valid(string query, int offset) => query is { Length: > 0 and <= 100 }
        && !query.Any(char.IsControl) && query.Any(char.IsLetterOrDigit) && offset is >= 0 and <= 10000;
    private static McpReply Invalid() => new("""{"error":"Provide a quest, objective or location up to 100 characters and an offset from 0 to 10000."}""", true);
    private static bool Unavailable(Exception e) => e is IOException or InvalidDataException or UnauthorizedAccessException
        or ArgumentException or OverflowException or JsonException or System.Security.SecurityException;

    private static Index Load()
    {
        var entries = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (GameLocator.Locate() is { } game)
                foreach (var archive in GameLocator.GetInstalledArchives(game))
                {
                    if (archive.TextPath == null) continue;
                    var path = Path.Combine(Path.GetDirectoryName(archive.TextPath)!, "Quests.arc");
                    if (!File.Exists(path)) continue;
                    try
                    {
                        string prefix = archive.Id == "base" ? "quests/" : archive.Id + "/quests/";
                        foreach (var (entry, bytes) in ArcReader.ReadEntries(path,
                            name => name.EndsWith(".qst", StringComparison.OrdinalIgnoreCase)))
                            entries[prefix + QuestNavigationIndex.Normalize(entry)] = bytes;
                    }
                    catch (Exception e) when (Unavailable(e)) { /* Other archives remain useful. */ }
                }
        }
        catch (Exception e) when (Unavailable(e)) { /* A cached catalog may still be available. */ }
        return new Index(entries, new CatalogService().LoadAsync().GetAwaiter().GetResult());
    }

    // QST2 v9 stores length-prefixed journal strings after the binary quest logic.
    // Only use the verified English table. Never execute scripts or infer a player's current stage.
    private static string[]? Journal(ReadOnlySpan<byte> data)
    {
        if (data.Length is < 24 or > 1_048_576 || !data[..8].SequenceEqual("QST2\x09\0\0\0"u8)) return null;
        int length = BinaryPrimitives.ReadInt32LittleEndian(data[8..]);
        if (length < 8 || length > data.Length - 16 ||
            !data.Slice(length + 4, 8).SequenceEqual("\x04\0\0\0enUS"u8)) return null;
        data = data[(length + 12)..];
        int count = BinaryPrimitives.ReadInt32LittleEndian(data);
        if (count is < 2 or > 1024) return null;
        data = data[4..];
        var lines = new string[count];
        for (int i = 0; i < count; i++)
        {
            if (data.Length < 4) return null;
            int size = BinaryPrimitives.ReadInt32LittleEndian(data);
            if (size < 0 || size > data.Length - 4 || size > 16384) return null;
            try { lines[i] = Utf8.GetString(data.Slice(4, size)).Replace("{^n}", " ").Trim(); }
            catch (DecoderFallbackException) { return null; }
            data = data[(4 + size)..];
        }
        return data.IsEmpty && lines[1].Length > 0 ? lines : null;
    }

    private static string Key(string text) => new(text.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
    private sealed record Target(string? Name, string Record, uint? TaskUid);
    private sealed record Entry(string Name, string TitleKey, string DetailKey, object Data);

    public sealed class Index
    {
        private readonly List<Entry> _quests = [];
        private readonly int _journalCount;
        private readonly bool _hasCatalog;

        public Index(IReadOnlyDictionary<string, byte[]> entries, CatalogDocument? catalog)
        {
            _hasCatalog = catalog != null;
            var bindings = new Dictionary<string, HashSet<Target>>(StringComparer.OrdinalIgnoreCase);
            void Bind(string? quest, Target target)
            {
                if (string.IsNullOrWhiteSpace(quest)) return;
                string path = QuestNavigationIndex.Normalize(quest);
                if (!path.Contains("quests/", StringComparison.Ordinal)) path = "quests/" + path;
                if (!bindings.TryGetValue(path, out var list)) bindings[path] = list = [];
                list.Add(target);
            }
            foreach (var record in catalog?.QuestNavigationRecords?.Values.AsEnumerable() ?? [])
                if (record != null && !string.IsNullOrWhiteSpace(record.RecordPath))
                    foreach (var task in record.Targets ?? [])
                        if (task != null) Bind(task.QuestPath, new(record.DisplayName, record.RecordPath, task.TaskUid));
            foreach (var (record, quests) in catalog?.QuestRecordAssociations ?? [])
                foreach (string path in quests ?? [])
                    if (catalog?.QuestNavigationRecords?.ContainsKey(record) != true) Bind(path, new(null, record, null));

            foreach (var (path, data) in entries)
            {
                if (Journal(data) is not { } lines) continue;
                _journalCount++;
                var key = QuestNavigationIndex.Normalize(path);
                bindings.Remove(key, out var targets);
                Add(key, lines, targets ?? []);
            }
            foreach (var (path, targets) in bindings) Add(path, null, targets);
        }

        private void Add(string path, string[]? lines, HashSet<Target> targets)
        {
            var name = lines?[1] ?? Path.GetFileNameWithoutExtension(path);
            var text = (lines ?? []).Skip(2).Where(s => s.Length > 0).Distinct().ToArray();
            var ordered = targets.OrderByDescending(t => t.TaskUid.HasValue).ThenBy(t => t.Record, StringComparer.Ordinal).ToArray();
            var details = string.Join(" ", new[] { path, lines?[0] }.Concat(text)
                .Concat(ordered.Select(t => t.Name + " " + t.Record)));
            _quests.Add(new(name, Key(name), Key(details), new
            {
                kind = "quest", name, path, category = lines?[0], journal = string.Join("\n", text).TakeText(3000),
                targets = ordered.Take(12), targetCount = ordered.Length
            }));
        }

        public McpReply Search(string query, int offset, IReadOnlyList<PositionBookmark>? bookmarks)
        {
            if (!Valid(query, offset)) return Invalid();
            var key = Key(query);
            var locations = (bookmarks ?? []).Select(b => new Entry(b.Name, Key(b.Name),
                Key(b.LocationName + " " + b.Area), new
                {
                    kind = "bookmark", name = b.Name, b.LocationName, b.Area, b.Difficulty,
                    world = b.Location.World, region = b.Location.Region,
                    position = new { b.Location.X, b.Location.Y, b.Location.Z }
                }));
            var matches = _quests.Concat(locations)
                .Where(e => e.TitleKey.Contains(key) || e.DetailKey.Contains(key))
                .OrderByDescending(e => e.TitleKey == key).ThenByDescending(e => e.TitleKey.Contains(key))
                .ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToArray();
            var end = offset + PageSize;
            return new(JsonSerializer.Serialize(new
            {
                query, offset, total = matches.Length,
                nextOffset = end < matches.Length && end <= 10000 ? (int?)end : null,
                sources = new { installedJournals = _journalCount, cachedCatalog = _hasCatalog, bookmarks = bookmarks?.Count },
                results = matches.Skip(offset).Take(PageSize).Select(e => e.Data),
                warning = "Static references include possible later or alternate objectives. Verify the current stage on screen. Only bookmarks give saved coordinates. Check the current map and mod before using them."
            }, Json));
        }
    }

    private static string TakeText(this string text, int limit) => text.Length <= limit ? text : text[..limit] + "…";
}
