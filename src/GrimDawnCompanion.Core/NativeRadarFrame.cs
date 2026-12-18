using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace GrimDawnCompanion.Core;

public readonly record struct LiveRadarOptions(bool IncludeHeroes, int Radius)
{
    public static bool ValidRadius(int radius) => radius is 100 or 150 or 200 or 250;

    public string WireFields()
    {
        if (!ValidRadius(Radius)) throw new ArgumentOutOfRangeException(nameof(Radius));
        return FormattableString.Invariant($"\t{(IncludeHeroes ? 2 : 3)}\t{Radius}");
    }
}

public static class NativeRadarFrame
{
    // What the corner minimap shows, and what a bridge with full-map support accepts in one frame.
    public const int MinimapMarkerLimit = 112, MapMarkerLimit = 512;
    private const int MaxTooltipChars = 48;
    private const int MaxLabelUtf8Bytes = 192;
    // Added to a marker's kind on the wire: shown on the full map only, or on the minimap only.
    private const int MapOnly = 32, MinimapOnly = 64;

    /// <summary>
    /// The commands that upload one frame of markers. Without <paramref name="mapPoints"/> every marker is
    /// shown wherever the bridge draws. With it (only for a bridge that announces MAP_CANVAS), quest
    /// objectives are shown on both maps, the other <paramref name="points"/> on the minimap only, and
    /// <paramref name="mapPoints"/> on the full map only, at their true positions.
    /// </summary>
    public static IReadOnlyList<string> Commands(ulong context, IEnumerable<NavigationOverlayPoint> points,
        IEnumerable<NavigationOverlayPoint>? mapPoints = null, bool extended = false, LiveRadarOptions? live = null)
    {
        if (context == 0) throw new ArgumentOutOfRangeException(nameof(context));
        var markers = points.ToArray();
        if (markers.Length > MinimapMarkerLimit) throw new ArgumentOutOfRangeException(nameof(points));
        var mapMarkers = mapPoints?.ToArray();
        if (mapMarkers is not null && (!extended || markers.Length + mapMarkers.Length > MapMarkerLimit))
            throw new ArgumentOutOfRangeException(nameof(mapPoints));
        var total = markers.Length + (mapMarkers?.Length ?? 0);
        var commands = new List<string> { string.Create(CultureInfo.InvariantCulture, $"RADAR\tCANVAS\tBEGIN\t{context}\t{total}{live?.WireFields()}") };
        const string prefix = "RADAR\tCANVAS\tADD";
        var batch = prefix;
        void Add(NavigationOverlayPoint point, int surface)
        {
            var marker = point.Marker;
            if (!float.IsFinite(marker.WorldX) || !float.IsFinite(marker.WorldZ) ||
                Math.Abs(marker.WorldX) > 1_000_000 || Math.Abs(marker.WorldZ) > 1_000_000)
                throw new InvalidDataException("Invalid native radar position.");
            var encoded = Convert.ToHexString(Encoding.UTF8.GetBytes(FormatLabel(point)));
            var kind = Kind(marker.Category, extended) + surface;
            var entry = string.Create(CultureInfo.InvariantCulture, $"\t{marker.WorldX:R},{marker.WorldZ:R},{kind},{encoded}");
            if (batch.Length + entry.Length > 3500) { commands.Add(batch); batch = prefix; }
            batch += entry;
        }
        foreach (var point in markers)
            Add(point, mapMarkers is null || point.Marker.Category == "Quest Objective" ? 0 : MinimapOnly);
        if (mapMarkers is not null)
            foreach (var point in mapMarkers) Add(point, MapOnly);
        if (batch.Length > prefix.Length) commands.Add(batch);
        commands.Add("RADAR\tCANVAS\tCOMMIT");
        return commands;
    }

    // The bridge colours a marker by its kind. Kinds above 6 exist only in a bridge that announces MAP_CANVAS.
    public static int Kind(string category, bool extended) => category switch
    {
        "Quest Objective" => 0,
        "Devotion Shrine" => 2,
        "Riftgate" => 3,
        "One-Shot Chest" => 4,
        "Vendor" or "Blacksmith" => 5,
        "Lore Note" => 6,
        "Travel Utility" => extended ? 7 : 3,
        "Boss" => extended ? 8 : 1,
        "Nemesis Spawn" => extended ? 9 : 1,
        "Treasure Trove" => extended ? 10 : 4,
        "Landmark" => extended ? 11 : 1,
        "Secret" => extended ? 12 : 1,
        _ => 1
    };

    // The tooltip is one line: the name, shortened if need be, then the distance. From upstream pull request 6.
    private static string FormatLabel(NavigationOverlayPoint point)
    {
        var marker = point.Marker;
        var label = Regex.Replace(marker.DisplayName ?? marker.Category, @"\{[^}]*\}|[\p{Cc}\p{Cf}]", "");
        label = label.Replace('^', ' ').Trim();
        if (label.Length == 0) label = marker.Category;
        var distanceText = double.IsFinite(point.Distance) && point.Distance >= 0 && point.Distance < 1_000_000
            ? string.Create(CultureInfo.InvariantCulture, $"{(int)Math.Round(point.Distance, MidpointRounding.AwayFromZero)}m")
            : null;
        var suffix = (marker.IsSpawnArea, distanceText) switch
        {
            (true, { } d) => $" (possible spawn area, {d})",
            (true, null) => " (possible spawn area)",
            (false, { } d) => $" ({d})",
            _ => ""
        };
        var suffixBytes = Encoding.UTF8.GetByteCount(suffix);
        if (label.Length + suffix.Length <= MaxTooltipChars &&
            Encoding.UTF8.GetByteCount(label) + suffixBytes <= MaxLabelUtf8Bytes)
            return label + suffix;

        const string ellipsis = "\u2026";
        var maxPrefixChars = Math.Max(0, MaxTooltipChars - ellipsis.Length - suffix.Length);
        var maxPrefixBytes = Math.Max(0, MaxLabelUtf8Bytes - Encoding.UTF8.GetByteCount(ellipsis) - suffixBytes);
        var bounded = new StringBuilder();
        var chars = 0;
        var bytes = 0;
        foreach (var rune in label.EnumerateRunes())
        {
            if (chars + rune.Utf16SequenceLength > maxPrefixChars ||
                bytes + rune.Utf8SequenceLength > maxPrefixBytes)
                break;
            bounded.Append(rune.ToString());
            chars += rune.Utf16SequenceLength;
            bytes += rune.Utf8SequenceLength;
        }
        return bounded.Append(ellipsis).Append(suffix).ToString();
    }
}

/// <summary>What the bridge is drawing on: the corner minimap, the full map, or both, under one context. From upstream pull request 6.</summary>
public sealed record NativeRadarSurfaceFrame(MinimapGeometry? Minimap, bool FullMapOpen, ulong RenderContext)
{
    public static NativeRadarSurfaceFrame? Parse(string response)
    {
        if (response == "OK RADAR_FRAME HIDDEN") return null;
        var parts = response.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 4 && parts[0] == "OK" && parts[1] == "RADAR_FRAME" && parts[2] == "MAP")
        {
            if (!ulong.TryParse(parts[3], NumberStyles.None, CultureInfo.InvariantCulture, out var mapContext) || mapContext == 0)
                throw new InvalidDataException("Invalid full-map render context.");
            return new(null, true, mapContext);
        }
        if (parts.Length == 19 && parts[0] == "OK" && parts[1] == "RADAR_FRAME" && parts[2] == "MINIMAP" &&
            (parts[3] == "0" || parts[3] == "1"))
        {
            var minimap = MinimapProjection.ParseFrame("OK MINIMAP_FRAME " + string.Join(" ", parts.Skip(4)))
                ?? throw new InvalidDataException("Invalid radar minimap frame.");
            if (minimap.RenderContext == 0) throw new InvalidDataException("Invalid radar render context.");
            return new(minimap, parts[3] == "1", minimap.RenderContext);
        }
        throw new InvalidDataException("Invalid native radar frame.");
    }
}

public sealed record NativeRadarStatus(int Drawn, ulong AgeMilliseconds)
{
    public int? LiveDrawn { get; init; }
    public bool Regional { get; init; }
    public bool Rendering => AgeMilliseconds < 500;
    public static NativeRadarStatus Parse(string response)
    {
        var fields = response.Split(' ');
        if (fields.Length is not (4 or 6) || fields[0] != "OK" || fields[1] != "RADAR_CANVAS" ||
            !int.TryParse(fields[2], NumberStyles.None, CultureInfo.InvariantCulture, out var count) || count < 0 ||
            !ulong.TryParse(fields[3], NumberStyles.None, CultureInfo.InvariantCulture, out var age))
            throw new InvalidDataException("Invalid native radar status.");
        if (fields.Length == 4)
        {
            if (count > NativeRadarFrame.MapMarkerLimit) throw new InvalidDataException("Invalid native radar status.");
            return new(count, age);
        }
        if (fields[4] is not ("MAP" or "REGIONS") ||
            !int.TryParse(fields[5], NumberStyles.None, CultureInfo.InvariantCulture, out var live) ||
            live is < 0 or > 24 || live > count || count - live > NativeRadarFrame.MapMarkerLimit)
            throw new InvalidDataException("Invalid live radar status.");
        return new(count, age) { LiveDrawn = live, Regional = fields[4] == "REGIONS" };
    }
}
