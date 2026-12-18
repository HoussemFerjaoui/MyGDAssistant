using System.Text.Json;

namespace GrimDawnCompanion.Core;

/// <summary>Only project the selected snapshot. No file lookups or journal writes.</summary>
public static class McpTools
{
    private const int PageSize = 40;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static McpReply Read(string tool, string arguments, McpSnapshot s, DateTimeOffset savedAt,
        Func<McpItem, string> label, string ruleset, McpNotes? notes = null, McpDecision[]? decisions = null)
    {
        // Only return the current save and explicit fields from matching legacy notes.
        decisions ??= [];
        var equipped = s.Items.Where(i => !i.Location.StartsWith("Bag ", StringComparison.Ordinal) &&
                                          !i.Location.StartsWith("Stash ", StringComparison.Ordinal));
        var reminders = (notes?.Reminders ?? []).Where(r => r != null)
            .Select(r => new { r.At, r.Level, r.Detail, due = r.Level <= s.Level });
        var events = (notes?.Events ?? []).Where(e => e != null).Select(e => new { e.At, e.Kind, e.Detail });
        var points = new { attributes = s.Attributes, skills = s.SkillPoints, devotion = s.DevotionPoints };
        var bindings = s.Skills.Where(k => k.Binding.Length > 0);
        const string itemWarning = "Saved entries can lag. Confirm actual rolls and mod overrides on the visible tooltip.";

        McpReply Reply(object data) => new(JsonSerializer.Serialize(data, Json));
        object Item(McpItem i) => new
        {
            id = McpGear.Id(i), i.Location, i.Page, i.GridX, i.GridY, label = label(i),
            i.Record, i.Prefix, i.Suffix, i.Component, i.Augment, i.Seed
        };

        switch (tool)
        {
            case "read_character":
                return Reply(new
                {
                    character = s.Name, s.ClassTag, s.Level, s.Experience, savedAt,
                    ruleset, difficulty = notes?.Difficulty, goal = notes?.Goal, notes = notes?.Notes,
                    notesSavedAt = notes?.SavedAt,
                    availablePoints = points, s.DevotionsUnlocked, alternateActive = s.Alternate,
                    equipment = equipped.Select(i => new { id = McpGear.Id(i), i.Location, label = label(i) }),
                    inventoryEntries = s.Items.Count(i => i.Location.StartsWith("Bag ", StringComparison.Ordinal)),
                    personalStashEntries = s.Items.Count(i => i.Location.StartsWith("Stash ", StringComparison.Ordinal)),
                    decisions = decisions.Take(6), reminders = reminders.Take(10), recentEvents = events.Take(6),
                    warning = itemWarning + " Notes and difficulty are historical. Verify difficulty, buffs and resistances in game."
                });
            case "get_equipment":
                return Reply(new
                {
                    character = s.Name, s.Level, savedAt, alternateActive = s.Alternate,
                    items = equipped.Select(Item), warning = itemWarning
                });
            case "get_inventory":
            case "get_stash":
                if (!TryFilter(arguments, out var query, out int offset))
                    return Error("Use up to 100 search characters and an integer offset from 0 to 10000.");
                bool stash = tool == "get_stash";
                bool Matches(string text) => text.Contains(query, StringComparison.OrdinalIgnoreCase);
                var matches = s.Items.Where(i => i.Location.StartsWith(stash ? "Stash " : "Bag ", StringComparison.Ordinal))
                    .Where(i => query.Length == 0 || Matches(i.Location) || Matches(i.Record) ||
                        Matches(i.Prefix) || Matches(i.Suffix) || Matches(i.Component) || Matches(i.Augment) ||
                        Matches(label(i))).ToArray();
                int end = offset + PageSize;
                return Reply(new
                {
                    character = s.Name, s.Level, savedAt, source = stash ? "personal stash" : "inventory",
                    offset, total = matches.Length, nextOffset = end < matches.Length && end <= 10000 ? (int?)end : null,
                    items = matches.Skip(offset).Take(PageSize).Select(Item),
                    warning = itemWarning + " Counts include stacks. Page starts at 1" +
                        (stash ? " for the first personal tab." : " for the main bag. Page 2 is the first expansion bag.") +
                        " gridX and gridY are zero-based top-left cells. Null means unknown. The number after · is an ordinal. " +
                        "Confirm the item and live grid before acting."
                });
            case "get_skills":
                return Reply(new
                {
                    character = s.Name, s.Level, savedAt, availableSkillPoints = s.SkillPoints,
                    skills = s.Skills, warning = "Saved records include masteries and passive effects. Ranks exclude gear bonuses."
                });
            case "get_devotions":
                return Reply(new
                {
                    character = s.Name, s.Level, savedAt, availableDevotionPoints = s.DevotionPoints,
                    s.DevotionsUnlocked, bindings,
                    records = s.Skills.Where(k => k.Record.Replace('\\','/').Contains("/devotion/", StringComparison.OrdinalIgnoreCase)),
                    warning = "Unlocked points are not the cap. Verify affinities and mod limits on the devotion screen."
                });
            case "get_decisions":
                return Reply(new
                {
                    character = s.Name, s.Level, savedAt, available = notes != null || decisions.Length > 0, decisions, notesSavedAt = notes?.SavedAt,
                    goal = notes?.Goal, notes = notes?.Notes,
                    reminders = reminders.Take(100), recentEvents = events.Take(30),
                    warning = notes == null && decisions.Length == 0 ? "No readable previous notes for this character." :
                        "Historical notes only. Suggestions and reminders do not establish that a change was made."
                });
            default:
                return Error("Unknown character tool.");
        }
    }

    private static McpReply Error(string message) =>
        new(JsonSerializer.Serialize(new { error = message }), true);

    private static bool TryFilter(string arguments, out string query, out int offset)
    {
        query = "";
        offset = 0;
        try
        {
            using var doc = JsonDocument.Parse(arguments);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return false;
            foreach (var arg in doc.RootElement.EnumerateObject())
            {
                if (arg.Name == "query" && arg.Value.ValueKind == JsonValueKind.String)
                {
                    var text = arg.Value.GetString()!;
                    if (text.Length > 100) return false;
                    query = text.Trim();
                }
                else if (arg.Name == "offset" && arg.Value.ValueKind == JsonValueKind.Number &&
                         arg.Value.TryGetInt32(out offset) && offset is >= 0 and <= 10000) continue;
                else return false;
            }
            return true;
        }
        catch (JsonException) { return false; }
    }
}
