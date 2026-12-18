using System.Text.Json;

namespace GrimDawnCompanion.Core;

/// <summary>Pure projections of saved state. The connection owns the baseline.</summary>
public static class McpProgress
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static McpReply Reply(object data) => new(JsonSerializer.Serialize(data, Json));
    private static McpReply Error(string message) => new(JsonSerializer.Serialize(new { error = message }), true);

    public static McpReply Plan(McpSnapshot s, DateTimeOffset savedAt, JsonElement args)
    {
        if (args.ValueKind != JsonValueKind.Object || !McpRegistry.Valid("plan_points", args.GetRawText()))
            return Error("Supply one point kind and 1–32 distinct targets with positive integer costs up to 100.");

        string kind = args.GetProperty("kind").GetString()!;
        int available = kind switch
        {
            "skill" => s.SkillPoints,
            "devotion" => s.DevotionPoints,
            _ => s.Attributes
        };
        var targets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var allocations = new List<object>();
        int requested = 0;
        foreach (var allocation in args.GetProperty("allocations").EnumerateArray())
        {
            string target = string.Join(" ", allocation.GetProperty("target").GetString()!
                .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            if (!targets.Add(target)) return Error("Combine repeated targets into a single allocation per target.");
            int points = allocation.GetProperty("points").GetInt32();
            requested += points;
            allocations.Add(new { target, points, remainingAfter = available - requested });
        }

        return Reply(new
        {
            character = s.Name, s.Level, savedAt, kind, available, requested, allocations,
            fits = requested <= available, remaining = available - requested, shortfall = Math.Max(0, requested - available),
            warning = "Budget only. Nothing was spent. Verify live points, target names and costs before spending. " +
                (kind switch
                {
                    "skill" => "Check mastery level, prerequisites, base ranks and rank caps in the skill tree.",
                    "devotion" => "Check affinities, constellation prerequisites and star order in the devotion tree.",
                    _ => "Check base attributes and equipment requirements in game."
                })
        });
    }

    // The parser labels the active hands as main/off, even when the second weapon set is active.
    private static string Slot(McpItem item, bool alternate) => item.Location switch
    {
        "Main hand" or "Off hand" => (alternate ? "Set 2 " : "Set 1 ") + item.Location,
        "Alternate main hand" or "Alternate off hand" => (alternate ? "Set 1 " : "Set 2 ") +
            (item.Location == "Alternate main hand" ? "Main hand" : "Off hand"),
        _ => item.Location
    };

    private static bool Equipped(McpItem item) => !item.Location.StartsWith("Bag ", StringComparison.Ordinal)
        && !item.Location.StartsWith("Stash ", StringComparison.Ordinal);

    // The number after the page in a bag/stash label is only a serialization ordinal.
    private static string Position(McpItem item, bool alternate)
    {
        if (Equipped(item)) return Slot(item, alternate);
        var parts = item.Location.Split(' ', 3);
        return $"{parts[0]} {item.Page?.ToString() ?? parts[1]}/{item.GridX}/{item.GridY}";
    }

    // Match exact entries first, then match the remaining copies by identity. Queues preserve
    // multiplicity when two copies have the same record and seed or a skill appears twice.
    private static IEnumerable<(T? Before, T? After)> Changes<T, TExact, TKey>(
        T[] before, T[] after, Func<T, TExact> oldKey, Func<T, TExact> newKey, Func<T, TKey> identity)
        where T : class where TExact : notnull where TKey : notnull
    {
        var exact = before.GroupBy(oldKey).ToDictionary(g => g.Key, g => new Queue<T>(g));
        var unmatched = after.Where(i => !exact.TryGetValue(newKey(i), out var q) || !q.TryDequeue(out _)).ToArray();
        var remaining = exact.Values.SelectMany(q => q).GroupBy(identity).ToDictionary(g => g.Key, g => new Queue<T>(g));
        foreach (var item in unmatched)
        {
            T? prior = null;
            if (remaining.TryGetValue(identity(item), out var q)) q.TryDequeue(out prior);
            yield return (prior, item);
        }
        foreach (var item in remaining.Values.SelectMany(q => q)) yield return (item, null);
    }

    private static string Short(string value) => value.Length > 160 ? value[..159] + "…" : value;
    private static object Delta(int from, int to) => new { from, to, delta = (long)to - from };
    private static object Summary<T>(IEnumerable<T> changes, Func<T, object> describe)
    {
        const int limit = 16;
        int total = 0;
        var entries = new List<object>();
        foreach (var change in changes)
            if (++total <= limit) entries.Add(describe(change));
        return new { total, entries, truncated = total > limit };
    }

    public static McpReply Compare(McpSnapshot baseline, DateTimeOffset firstAt, McpSnapshot now,
        DateTimeOffset savedAt, Func<McpItem, string> label)
    {
        if (string.IsNullOrWhiteSpace(now.Id) || baseline.Id != now.Id)
            return Error("The two saves must belong to the same character.");
        if (savedAt < firstAt) return Error("This save predates the connection baseline. Verify the selected save.");

        object? Describe(McpItem? item, bool current) => item == null ? null : new
        {
            id = current ? McpGear.Id(item) : null, label = Short(label(item)),
            item.Location, item.Page, item.GridX, item.GridY,
            component = Short(item.Component), augment = Short(item.Augment)
        };

        object? Gear(McpSnapshot s, bool current, string slot) =>
            Describe(s.Items.FirstOrDefault(i => Equipped(i) && Slot(i, s.Alternate) == slot), current);
        static (string, string, string, uint) Identity(McpItem i) => (i.Record, i.Prefix, i.Suffix, i.Seed);
        var items = Changes(baseline.Items, now.Items,
            i => (Identity(i), Position(i, baseline.Alternate), i.Component, i.Augment),
            i => (Identity(i), Position(i, now.Alternate), i.Component, i.Augment), Identity).ToArray();
        var slots = items.SelectMany(pair => new[] {
                pair.Before != null && Equipped(pair.Before) ? Slot(pair.Before, baseline.Alternate) : null,
                pair.After != null && Equipped(pair.After) ? Slot(pair.After, now.Alternate) : null
            }).OfType<string>().Distinct();
        var skills = Changes(baseline.Skills, now.Skills, k => k, k => k, k => k.Record);
        var matched = items.Where(p => p.Before != null && p.After != null)
            .Select(p => (From: p.Before!, To: p.After!)).ToArray();

        return Reply(new
        {
            character = now.Name, firstAt, savedAt,
            level = Delta(baseline.Level, now.Level), experience = Delta(baseline.Experience, now.Experience),
            availablePoints = new
            {
                attributes = Delta(baseline.Attributes, now.Attributes),
                skills = Delta(baseline.SkillPoints, now.SkillPoints),
                devotion = Delta(baseline.DevotionPoints, now.DevotionPoints)
            },
            devotionsUnlocked = Delta(baseline.DevotionsUnlocked, now.DevotionsUnlocked),
            alternateActive = new { from = baseline.Alternate, to = now.Alternate },
            equipment = Summary(slots, slot => new
            {
                slot, from = Gear(baseline, false, slot), to = Gear(now, true, slot)
            }),
            skills = Summary(skills, p => new
            {
                record = Short((p.After ?? p.Before!).Record), rank = Delta(p.Before?.Rank ?? 0, p.After?.Rank ?? 0),
                bindingFrom = Short(p.Before?.Binding ?? ""), bindingTo = Short(p.After?.Binding ?? "")
            }),
            added = Summary(items.Where(p => p.Before == null), p => Describe(p.After, true)!),
            removed = Summary(items.Where(p => p.After == null), p => Describe(p.Before, false)!),
            moved = Summary(matched.Where(p => Position(p.From, baseline.Alternate) != Position(p.To, now.Alternate)),
                p => new { from = Describe(p.From, false), to = Describe(p.To, true) }),
            attachments = Summary(matched.Where(p => p.From.Component != p.To.Component || p.From.Augment != p.To.Augment),
                p => new { from = Describe(p.From, false), to = Describe(p.To, true) }),
            warning = "Net changes since the first save read on this connection. Counts cover equipped gear, bags and " +
                "personal stash entries, excluding stack quantities. Moves are inferred and identical copies can be " +
                "ambiguous. A missing item does not prove a sale. Recheck current IDs and live positions."
        });
    }
}
