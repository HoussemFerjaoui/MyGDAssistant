using System.Globalization;

namespace GrimDawnCompanion.Core;

// The loot watch is read-only: the bridge notes every item Grim Dawn drops into the world, by the record names
// of the item, its prefix and its suffix, and numbers the drops from 1 since it was loaded. Every switch command
// is answered with the state: "OK LOOT_WATCH <0|1> <number of the newest drop> <drops that could not be read>".
public sealed record LootWatchStatus(bool On, ulong Newest, ulong Unread)
{
    // The first loot watch (capability LOOT_WATCH, one build on 2026-12-16) reported the item only. A bridge
    // of that kind left loaded in the game is treated as having no loot watch.
    public const string Capability = "LOOT_WATCH2";

    public static string Command(bool on) => on ? "LOOT\tWATCH\tON" : "LOOT\tWATCH\tOFF";
    public const string StatusCommand = "LOOT\tWATCH\tSTATUS";

    public static LootWatchStatus Parse(string response)
    {
        var parts = response.Split(' ');
        if (parts.Length == 5 && parts[0] == "OK" && parts[1] == "LOOT_WATCH" && parts[2] is "0" or "1" &&
            LootPoll.Number(parts[3], out var newest) && LootPoll.Number(parts[4], out var unread))
            return new(parts[2] == "1", newest, unread);
        throw new InvalidOperationException(response.StartsWith("ERROR", StringComparison.Ordinal) ? response : "Invalid loot watch status.");
    }
}

// One dropped item: its record, and the records of its prefix and suffix, each empty when it has none.
public sealed record LootDrop(string Record, string Prefix, string Suffix);

// The answer to "which drops came after number N": "OK LOOT <last> <lost>", then per drop a tab and
// "<item>|<prefix>|<suffix>", oldest first. <last> is the number to ask after next time. <lost> counts drops
// the bridge no longer had, which only happens when the companion did not ask for a long time.
public sealed record LootPoll(ulong Last, ulong Lost, IReadOnlyList<LootDrop> Drops)
{
    public const int MaxRecordLength = 159;

    public static string Command(ulong after) => "LOOT\tPOLL\t" + after.ToString(CultureInfo.InvariantCulture);

    public static LootPoll Parse(string response)
    {
        var parts = response.Split('\t');
        var header = parts[0].Split(' ');
        if (header.Length == 4 && header[0] == "OK" && header[1] == "LOOT" && Number(header[2], out var last) && Number(header[3], out var lost))
        {
            var drops = parts.Skip(1).Select(part => part.Split('|')).ToArray();
            if ((ulong)drops.Length <= last && drops.All(names => names.Length == 3 && names[0].Length > 0 &&
                    names.All(name => name.Length <= MaxRecordLength)))
                return new(last, lost, drops.Select(names => new LootDrop(names[0], names[1], names[2])).ToArray());
        }
        throw new InvalidOperationException(response.StartsWith("ERROR", StringComparison.Ordinal) ? response : "Invalid loot watch answer.");
    }

    internal static bool Number(string text, out ulong value) =>
        ulong.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);
}

public sealed partial class GameBridgeClient
{
    // Announced only by a bridge that found the code it expects in the installed Game.dll.
    public bool SupportsLootWatch => Capabilities.Contains(LootWatchStatus.Capability);

    // Returns the state the bridge confirmed. The bridge switches the watch off by itself when the companion disconnects.
    public async Task<LootWatchStatus> SetLootWatchAsync(bool on, CancellationToken cancellationToken = default)
    {
        if (!IsConnected || !SupportsLootWatch)
            throw new InvalidOperationException("The loot alarm needs Grim Dawn 1.3.1.2 and the bridge from this package. Disconnect, restart the game and connect again.");
        return LootWatchStatus.Parse(await SendAsync(LootWatchStatus.Command(on), cancellationToken));
    }

    public async Task<LootWatchStatus> GetLootWatchStatusAsync(CancellationToken cancellationToken = default)
    {
        if (!IsConnected || !SupportsLootWatch) throw new InvalidOperationException("The loot alarm is not available on this connection.");
        return LootWatchStatus.Parse(await SendAsync(LootWatchStatus.StatusCommand, cancellationToken));
    }

    // The drops after number `after`. The bridge answers from its own notes; the game is not asked.
    public async Task<LootPoll> PollLootAsync(ulong after, CancellationToken cancellationToken = default)
    {
        if (!IsConnected || !SupportsLootWatch) throw new InvalidOperationException("The loot alarm is not available on this connection.");
        return LootPoll.Parse(await SendAsync(LootPoll.Command(after), cancellationToken));
    }
}
