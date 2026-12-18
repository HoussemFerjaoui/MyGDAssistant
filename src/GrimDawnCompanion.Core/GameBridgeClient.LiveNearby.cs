using System.Globalization;

namespace GrimDawnCompanion.Core;

public sealed partial class GameBridgeClient
{
    public bool SupportsLiveNearby => Capabilities.Contains("LIVE_NEARBY");

    public async Task<LiveNearbyReply> GetLiveNearbyAsync(CancellationToken cancellationToken, CancellationToken previewWait = default, int radius = 100)
    {
        EnsureCapability("LIVE_NEARBY");
        if (!LiveRadarOptions.ValidRadius(radius)) throw new ArgumentOutOfRangeException(nameof(radius));
        if (radius > 100 && !SupportsLiveRadar) throw new InvalidOperationException("Extended tracking is unavailable.");
        string command = radius == 100 ? "LIVE\tNEARBY" : FormattableString.Invariant($"LIVE\tNEARBY\t{radius}");
        return LiveNearbyReply.Parse(await SendAsync(command, cancellationToken, previewWait), radius);
    }
}

// No map pass, no active character and a valid frame with zero rows are three different states.
public sealed record LiveNearbyReply(LiveNearbySample? Sample, bool WaitingForMap)
{
    public static LiveNearbyReply Parse(string response, int radius = 100) => response switch
    {
        "OK LIVE_NEARBY WAITING" => new(null, true),
        "OK LIVE_NEARBY IDLE" => new(null, false),
        _ => new(LiveNearbySample.Parse(response, radius), false)
    };
}

public sealed record LiveNearbyEntry(uint Id, uint Rank, uint Life, bool Alive, WorldPosition Position, string Record)
{
    public string Name => Record[(Record.LastIndexOf('/') + 1)..^4].Replace('_', ' ');

    public double DistanceFrom(WorldPosition player)
    {
        double x = (double)Position.X - player.X, z = (double)Position.Z - player.Z;
        return Math.Sqrt(x * x + z * z);
    }
}

public sealed record LiveNearbySample(ulong Sequence, ulong AgeMs, ulong Micros, uint PlayerId,
    WorldPosition Player, uint Considered, uint Unread, bool Truncated, IReadOnlyList<LiveNearbyEntry> Entries)
{
    public bool Regional { get; init; }

    public static LiveNearbySample Parse(string response, int radius = 100)
    {
        if (!LiveRadarOptions.ValidRadius(radius)) throw Invalid();
        if (response.Length > 8192) throw Invalid();
        if (response.StartsWith("ERROR ", StringComparison.Ordinal)) throw new InvalidOperationException(response);
        var rows = response.Split('\t');
        var header = rows[0].Split(' ');
        if (header.Length != (radius == 100 ? 13 : 14) || header[0] != "OK" || header[1] != "LIVE_NEARBY" ||
            (radius > 100 && header[13] is not ("MAP" or "REGIONS"))) throw Invalid();
        var sequence = Number(header[2]);
        var playerId = UInt(header[5]);
        var player = Position(header, 6);
        var considered = UInt(header[9]);
        var unread = UInt(header[10]);
        var truncated = Flag(header[11]);
        var count = UInt(header[12]);
        if (sequence == 0 || playerId == 0 || count > 64 || count != rows.Length - 1 ||
            unread > considered || count > considered - unread) throw Invalid();

        var entries = new List<LiveNearbyEntry>((int)count);
        var ids = new HashSet<uint> { playerId };
        foreach (var row in rows.Skip(1))
        {
            var fields = row.Split(',');
            if (fields.Length != 8) throw Invalid();
            var id = UInt(fields[0]);
            var rank = UInt(fields[1]);
            var record = fields[7];
            if (id == 0 || !ids.Add(id) || rank is < 2 or > 5 ||
                record.Length > 159 || !record.StartsWith("records/", StringComparison.Ordinal) ||
                !record.EndsWith(".dbr", StringComparison.Ordinal) || record.EndsWith("/.dbr", StringComparison.Ordinal) ||
                record.Any(c => c is < ' ' or > '~' or '|' or '\\' or >= 'A' and <= 'Z')) throw Invalid();
            var entry = new LiveNearbyEntry(id, rank, UInt(fields[2]), Flag(fields[3]), Position(fields, 4), record);
            if (entry.DistanceFrom(player) > radius + 0.01) throw Invalid();
            entries.Add(entry);
        }
        return new(sequence, Number(header[3]), Number(header[4]), playerId, player, considered, unread,
            truncated, entries) { Regional = radius > 100 && header[13] == "REGIONS" };
    }

    private static InvalidDataException Invalid() => new("Invalid Live Nearby sample.");
    private static ulong Number(string value) =>
        ulong.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : throw Invalid();
    private static uint UInt(string value) =>
        uint.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : throw Invalid();
    private static bool Flag(string value) => value switch { "0" => false, "1" => true, _ => throw Invalid() };
    private static WorldPosition Position(string[] fields, int i) =>
        new(Coordinate(fields[i]), Coordinate(fields[i+1]), Coordinate(fields[i+2]));
    private static float Coordinate(string value) =>
        float.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent,
            CultureInfo.InvariantCulture, out var n) && float.IsFinite(n) ? n : throw Invalid();
}

public sealed record LiveNearbyChange(ulong Sequence, uint Id, string Name, uint From, uint To);

// Keep the high-water mark across idle, errors and tab changes. Only a new bridge resets it.
// Use the source's age plus the entire round trip as a conservative upper bound on age.
public sealed class LiveNearbyFeed
{
    private const long LifetimeMs = 500;
    private long _enabledAt;
    private ulong _sequence;
    private long _expires;

    public LiveNearbySample? Current { get; private set; }
    public LiveNearbyChange? LastChange { get; private set; }
    public void Clear()
    {
        Current = null;
        LastChange = null;
    }

    public void Begin(long now)
    {
        Clear();
        _enabledAt = now;
    }

    public bool Expire(long now)
    {
        if (Current is null || now < _expires) return false;
        Clear();
        return true;
    }

    public bool Accept(LiveNearbySample sample, long requested, long now)
    {
        Expire(now);
        if (sample.Sequence < _sequence) { Clear(); return false; }
        var repeated = sample.Sequence == _sequence;
        _sequence = sample.Sequence;
        if (now < requested || sample.AgeMs >= LifetimeMs || requested - (long)sample.AgeMs < _enabledAt ||
            now - requested >= LifetimeMs - (long)sample.AgeMs)
        {
            Clear();
            return false;
        }
        var expires = requested + LifetimeMs - (long)sample.AgeMs;
        if (repeated)
        {
            if (Current?.PlayerId != sample.PlayerId) Clear();
            _expires = Math.Min(_expires, expires);
            return false;
        }
        // Keep just one observed transition for the player to inspect after switching back
        // to the desktop. Never infer one from a missing row, a changed identity or a gap.
        if (Current?.PlayerId != sample.PlayerId) Clear();
        else
        {
            foreach (var after in sample.Entries)
            {
                if (after.Alive) continue;
                var before = Current.Entries.FirstOrDefault(e => e.Id == after.Id);
                if (before is not { Alive: true } || before.Record != after.Record || before.Rank != after.Rank) continue;
                LastChange = new(sample.Sequence, after.Id, after.Name, before.Life, after.Life);
                break;
            }
        }
        _expires = expires;
        Current = sample;
        return true;
    }
}
