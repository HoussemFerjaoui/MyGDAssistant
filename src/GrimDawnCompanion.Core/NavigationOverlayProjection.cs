namespace GrimDawnCompanion.Core;

public sealed record NavigationOverlayPoint(
    WorldMarkerRecord Marker,
    double Distance,
    double HorizontalRatio,
    double VerticalRatio,
    bool IsDistant);

public static class NavigationOverlayProjection
{
    private const int MaximumQuestTargets = 64;
    private const int MaximumPoiTargets = 48;
    private const int MaximumRimTargets = 8;
    private const int MaximumNearbyTravelTargets = 8;
    private static readonly string[] RadarStaticKinds =
        ["Boss", "Nemesis Spawn", "One-Shot Chest", "Treasure Trove", "Landmark", "Secret", "Lore Note"];
    private const double PoiEdgeRatio = 0.91;
    private const double QuestEdgeRatio = 1.05;
    private const double InverseSqrtTwo = 0.7071067811865476;

    public static IReadOnlyList<NavigationOverlayPoint> Build(
        WorldPosition player,
        IEnumerable<WorldMarkerRecord> catalog,
        IReadOnlyCollection<string> activeQuestPaths,
        bool showQuests,
        bool showPointsOfInterest,
        double displayRange,
        string? currentLevelPath = null, MinimapProjection? projection = null, QuestNavigationState? questState = null,
        PoiFilter poiFilter = PoiFilter.All)
    {
        displayRange = projection?.DisplayRange ?? Math.Clamp(displayRange, 25, 100);
        var active = activeQuestPaths.Select(NormalizeQuestPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var points = catalog.Select(marker => new Candidate(marker, Distance(player, marker))).ToArray();

        Candidate[] quests = [];
        if (showQuests)
        {
            var liveQuests = points.Where(point => point.Marker.Category == "Quest Objective" && IsLive(point.Marker))
                .OrderBy(point => point.Distance)
                .ToArray();
            var catalogQuests = points.Where(point => point.Marker.Category == "Quest Objective" &&
                                                       !IsLive(point.Marker) &&
                                                       (questState is not null ? questState.Allows(point.Marker) :
                                                        point.Marker.QuestTargets is null &&
                                                        point.Marker.QuestPaths?.Any(path => QuestMatches(active, path)) == true))
                .ToArray();

            // A live minimap pass only contains quest objects loaded around the
            // player. Supplement it with installed placements from the same
            // connected map family (for example, every Region0A tile), so all
            // active objectives in the current overworld or dungeon remain as
            // rim directions even when their objects have not streamed in.
            var currentRegion = LevelRegionFamily(currentLevelPath ?? "") ??
                                FindCurrentRegionFamily(player, points, liveQuests, catalogQuests, displayRange);
            var regionalQuests = currentRegion is null
                ? []
                : catalogQuests.Where(point => string.Equals(LevelRegionFamily(point.Marker.LevelPath), currentRegion,
                        StringComparison.OrdinalIgnoreCase))
                    .OrderBy(point => point.Distance)
                    .ToArray();
            quests = MergeQuestTargets(liveQuests, regionalQuests);
        }

        var pois = showPointsOfInterest ? SelectPointsOfInterest(points, displayRange, currentLevelPath, poiFilter) : [];
        return quests.Concat(pois).Select(point => Project(player, point, displayRange, projection)).ToArray();
    }

    private static Candidate[] SelectPointsOfInterest(Candidate[] points, double displayRange,
        string? currentLevelPath, PoiFilter poiFilter)
    {
        // Keep live markers first. Catalog coordinates overlap between maps,
        // so check the same location domain as the full map before quotas.
        var region = PoiDomainFor(currentLevelPath);
        var eligible = points.Where(point => point.Marker.Category != "Quest Objective" &&
                                             PoiFilters.Allows(poiFilter, point.Marker.Category)).ToArray();
        var selected = eligible.Where(point => point.Distance <= displayRange && IsLive(point.Marker))
            .OrderBy(point => point.Distance)
            .DistinctBy(point => point.Marker.Id)
            .Take(MaximumPoiTargets)
            .ToList();

        // A boat or ferry can be missing from the live pass. Add kinds with
        // no live mapping only when we know which map we are on.
        var nearby = eligible.Where(point => point.Distance <= displayRange && !IsLive(point.Marker) &&
                (point.Marker.Category == "Travel Utility" ||
                 (region is not null && RadarStaticKinds.Contains(point.Marker.Category))) &&
                (region is null || MatchesPoiLocationDomain(region, point.Marker)))
            .OrderBy(point => point.Distance)
            .ThenBy(point => point.Marker.Id, StringComparer.Ordinal);
        var travelCount = 0;
        foreach (var point in nearby)
        {
            if (selected.Count == MaximumPoiTargets) break;
            var travel = point.Marker.Category == "Travel Utility";
            if (travel && travelCount >= MaximumNearbyTravelTargets) continue;
            if (!AddIfDistinct(point)) continue;
            if (travel) travelCount++;
        }

        // The nearest eight distinct bearings get their own budget on a
        // known map. When the level is unknown, keep the old fallback.
        var limit = region is null
            ? Math.Max(selected.Count, MaximumRimTargets)
            : Math.Min(MaximumPoiTargets, selected.Count + MaximumRimTargets);
        var distant = eligible.Where(point => point.Distance > displayRange && !IsLive(point.Marker) &&
                (region is null || MatchesPoiLocationDomain(region, point.Marker)))
            .OrderBy(point => point.Distance)
            .ThenBy(point => point.Marker.Id, StringComparer.Ordinal);
        foreach (var point in distant)
        {
            if (selected.Count == limit) break;
            AddIfDistinct(point);
        }
        return selected.ToArray();

        bool AddIfDistinct(Candidate point)
        {
            // The live minimap labels a riftgate as Travel Utility.
            var group = PoiFilters.Group(point.Marker.Category);
            if (selected.Any(existing => existing.Marker.Id == point.Marker.Id ||
                    (PoiFilters.Group(existing.Marker.Category) == group &&
                     MarkerDistance(existing.Marker, point.Marker) <= 6)))
                return false;
            selected.Add(point);
            return true;
        }
    }

    private static NavigationOverlayPoint Project(WorldPosition player, Candidate point, double displayRange, MinimapProjection? projection)
    {
        if (projection is not null)
        {
            var (x, y) = projection.Project(point.Marker.WorldX, point.Marker.WorldZ);
            var radius = Math.Sqrt(x * x + y * y);
            var scale = RimScale(radius, point.Marker.Category == "Quest Objective");
            return new NavigationOverlayPoint(point.Marker, point.Distance, x * scale, y * scale, radius > 1);
        }
        // Grim Dawn renders its two ground-plane axes diagonally. Live-frame
        // measurements confirm that +X maps down-right and +Z maps down-left.
        // The sqrt(2) normalization preserves world distance, so displayRange
        // remains the radius of the visible minimap in world units.
        var worldX = point.Marker.WorldX - player.X;
        var worldZ = point.Marker.WorldZ - player.Z;
        var dx = (worldX - worldZ) * InverseSqrtTwo;
        var dy = (worldX + worldZ) * InverseSqrtTwo;
        var length = Math.Sqrt(dx * dx + dy * dy);
        var directionScale = RimScale(length / displayRange, point.Marker.Category == "Quest Objective");
        return new NavigationOverlayPoint(
            point.Marker,
            point.Distance,
            dx * directionScale / displayRange,
            dy * directionScale / displayRange,
            point.Distance > displayRange);
    }

    // Match RadarCanvas::Project. Visible quests stay at their world location;
    // distant stars use a separate lane outside the unchanged POI rim.
    private static double RimScale(double radius, bool quest) => quest
        ? (radius > 1 ? QuestEdgeRatio / radius : 1)
        : (radius > PoiEdgeRatio ? PoiEdgeRatio / radius : 1);

    private static double Distance(WorldPosition player, WorldMarkerRecord marker)
    {
        var x = marker.WorldX - player.X;
        var z = marker.WorldZ - player.Z;
        return Math.Sqrt(x * x + z * z);
    }

    private static string NormalizeQuestPath(string value) => value.Replace('\\', '/').Trim().TrimStart('/');

    private static Candidate[] MergeQuestTargets(IEnumerable<Candidate> live, IEnumerable<Candidate> regional)
    {
        var liveTargets = live.Take(MaximumQuestTargets).ToArray();
        var regionalTargets = regional.ToArray();
        var regionalNames = regionalTargets.Select(candidate => NormalizeObjectiveName(candidate.Marker.DisplayName)).ToArray();
        var uniquelyMatchedRegional = new HashSet<int>();
        foreach (var existing in liveTargets)
        {
            var liveName = NormalizeObjectiveName(existing.Marker.DisplayName);
            var matches = Enumerable.Range(0, regionalTargets.Length)
                .Where(index => ObjectiveLabelMatches(liveName, regionalNames[index])).Take(2).ToArray();
            if (matches.Length == 1) uniquelyMatchedRegional.Add(matches[0]);
        }
        // These are verified outputs from Grim Dawn's own tracked-quest map
        // pass. Render them in the stable world-space overlay: the game may
        // clip even nearby records for some objective states, while the
        // tracked-only bridge filter prevents dormant quest stars from being
        // promoted into this set.
        var merged = new List<Candidate>(liveTargets);
        // Match objectives individually. A partial streamed map pass is not
        // evidence that arbitrary catalog targets are represented; counting
        // stars made a 2 -> 1 live transition replace unrelated objectives.
        var unmatchedRegional = regionalTargets.Where((candidate, index) => !uniquelyMatchedRegional.Contains(index) &&
            !liveTargets.Any(existing => QuestTargetsMatch(existing.Marker, candidate.Marker)))
            .ToArray();

        foreach (var candidate in unmatchedRegional)
        {
            if (merged.Count >= MaximumQuestTargets) break;
            // Corrected catalog positions share the game's world coordinates.
            if (merged.Any(existing => QuestTargetsMatch(existing.Marker, candidate.Marker))) continue;
            merged.Add(candidate);
        }
        return merged.ToArray();
    }

    private static bool QuestTargetsMatch(WorldMarkerRecord left, WorldMarkerRecord right)
    {
        var x = left.WorldX - right.WorldX;
        var z = left.WorldZ - right.WorldZ;
        return x * x + z * z <= 36;
    }

    private static bool ObjectiveLabelMatches(string? liveName, string? catalogName)
    {
        return liveName is not null && catalogName is not null &&
               (" " + liveName + " ").Contains(" " + catalogName + " ", StringComparison.Ordinal);
    }

    private static string? NormalizeObjectiveName(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) ||
            value.Equals("Active quest objective", StringComparison.OrdinalIgnoreCase)) return null;
        value = System.Text.RegularExpressions.Regex.Replace(value, @"\{\^[^}]*\}", "");
        var normalized = System.Text.RegularExpressions.Regex.Replace(value.ToLowerInvariant(), @"[^\p{L}\p{N}]+", " ").Trim();
        return normalized.Length < 3 ? null : normalized;
    }

    private static string? FindCurrentRegionFamily(WorldPosition player, IReadOnlyCollection<Candidate> points,
        IReadOnlyCollection<Candidate> liveQuests, IReadOnlyCollection<Candidate> catalogQuests, double displayRange)
    {
        // An exact live quest star can identify its compiled level even when
        // the region contains no nearby catalog POI.
        var liveMatch = liveQuests
            .SelectMany(live => catalogQuests.Select(catalog => new
            {
                Catalog = catalog,
                Distance = MarkerDistance(live.Marker, catalog.Marker)
            }))
            .Where(match => match.Distance <= Math.Max(96, displayRange * 2))
            .OrderBy(match => match.Distance)
            .FirstOrDefault();
        var matchedFamily = liveMatch is null ? null : LevelRegionFamily(liveMatch.Catalog.Marker.LevelPath);
        if (matchedFamily is not null) return matchedFamily;

        // Otherwise anchor the player to the nearest compiled marker. Include
        // vertical separation in the score to keep overlapping dungeon and
        // overworld coordinate spaces from selecting each other.
        return ResolveCurrentRegionFamily(player, points.Select(point => point.Marker), displayRange);
    }

    public static string? ResolveCurrentRegionFamily(WorldPosition player, IEnumerable<WorldMarkerRecord> catalog,
        double displayRange)
    {
        var maximumAnchorDistance = Math.Max(160, displayRange * 2.5);
        var nearest = catalog
            .Where(marker => !IsLive(marker) && LevelRegionFamily(marker.LevelPath) is not null &&
                             Distance(player, marker) <= maximumAnchorDistance && Math.Abs(marker.WorldY - player.Y) <= 80)
            // Prefer fixed navigation landmarks over generic records when
            // different maps reuse nearby X/Z coordinates.
            .OrderBy(marker => RegionAnchorPriority(marker.Category))
            .ThenBy(marker => Distance(player, marker) + Math.Abs(marker.WorldY - player.Y) * 2)
            .FirstOrDefault();
        return nearest is null ? null : LevelRegionFamily(nearest.LevelPath);
    }

    public static string? ResolveRegionFamily(string? levelPath) => LevelRegionFamily(levelPath ?? "");

    private static int RegionAnchorPriority(string category) => category switch
    {
        "Travel Utility" or "Riftgate" or "Devotion Shrine" => 0,
        "One-Shot Chest" or "Lore Note" => 1,
        "Quest Objective" => 3,
        _ => 2
    };

    private static double MarkerDistance(WorldMarkerRecord left, WorldMarkerRecord right)
    {
        var x = left.WorldX - right.WorldX;
        var z = left.WorldZ - right.WorldZ;
        return Math.Sqrt(x * x + z * z);
    }

    private static string? LevelRegionFamily(string levelPath)
    {
        if (string.IsNullOrWhiteSpace(levelPath) || levelPath.StartsWith("live://", StringComparison.OrdinalIgnoreCase))
            return null;
        var normalized = levelPath.Replace('\\', '/').Trim();
        var slash = normalized.LastIndexOf('/');
        var directory = slash >= 0 ? normalized[..slash] : "";
        var name = slash >= 0 ? normalized[(slash + 1)..] : normalized;
        if (name.EndsWith(".lvl", StringComparison.OrdinalIgnoreCase)) name = name[..^4];

        // Surface regions are numbered tiles in a connected lettered world
        // (Region0A001, Region0A010, ...). Dungeons and challenge areas use a
        // descriptive stem followed by A01/B02-style tile suffixes.
        if (name.Length >= 8 && name.StartsWith("Region0", StringComparison.OrdinalIgnoreCase) &&
            char.IsLetter(name[7]))
            name = name[..8];
        else
        {
            var end = name.EndsWith("half", StringComparison.OrdinalIgnoreCase) ? name.Length - 4 : name.Length;
            var digits = end;
            while (digits > 0 && char.IsDigit(name[digits - 1])) --digits;
            if (digits < end)
            {
                if (digits > 0 && char.IsLetter(name[digits - 1])) --digits;
                if (digits > 0 && name[digits - 1] == '_') --digits;
                name = name[..digits];
            }
        }
        return (directory.Length == 0 ? name : directory + '/' + name).ToLowerInvariant();
    }

    // What the full map shows besides the quest objectives: every catalogued landmark of the place the
    // character is in, at its true position, nearest first. Catalogue coordinates of separate maps can
    // overlap, so only markers of the same location domain are used, and without a known current level
    // nothing is returned.
    public const double MapPointRange = 4000;
    public const int MaximumMapPoints = 400;

    public static IReadOnlyList<NavigationOverlayPoint> BuildMapPoints(
        WorldPosition player,
        IEnumerable<WorldMarkerRecord> catalog,
        string? currentLevelPath,
        PoiFilter poiFilter = PoiFilter.All,
        int maximum = MaximumMapPoints)
    {
        var currentRegion = PoiDomainFor(currentLevelPath);
        if (currentRegion is null || maximum <= 0) return [];
        var selected = new List<Candidate>();
        foreach (var point in catalog
                     .Where(marker => !IsLive(marker) && marker.Category != "Quest Objective" &&
                                      PoiFilters.Allows(poiFilter, marker.Category) &&
                                      MatchesPoiLocationDomain(currentRegion, marker))
                     .Select(marker => new Candidate(marker, Distance(player, marker)))
                     .Where(candidate => candidate.Distance <= MapPointRange)
                     .OrderBy(candidate => candidate.Distance)
                     .ThenBy(candidate => candidate.Marker.Id, StringComparer.Ordinal))
        {
            // Door frames and their glow, or stacked spawn points, are one thing on a map.
            if (selected.Any(existing => existing.Marker.Category == point.Marker.Category &&
                                         MarkerDistance(existing.Marker, point.Marker) <= 6))
                continue;
            selected.Add(point);
            if (selected.Count == maximum) break;
        }
        return selected.Select(chosen => new NavigationOverlayPoint(chosen.Marker, chosen.Distance, 0, 0, false)).ToArray();
    }

    // From upstream pull request 6: the lettered surface regions form one overworld; a dungeon is its own domain.
    private static bool IsOverworldRegionFamily(string? family)
    {
        if (string.IsNullOrEmpty(family)) return false;
        var slash = family.LastIndexOf('/');
        var directory = slash >= 0 ? family[..slash] : "";
        var stem = slash >= 0 ? family[(slash + 1)..] : family;
        return stem.Length == 8 &&
               stem.StartsWith("region0", StringComparison.Ordinal) &&
               char.IsLetter(stem[7]) &&
               directory is "" or "levels" or "levels/waterregions" or "levels/sideareas";
    }

    // A sparse dungeon can require checking every catalog placement in every
    // frame. Reuse the domain of each immutable path while the catalog holds it.
    private sealed record PoiDomain(string? Family, bool Overworld);
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<string, PoiDomain> PoiDomains = new();

    private static PoiDomain? PoiDomainFor(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        var domain = PoiDomains.GetValue(path, static key =>
        {
            var family = LevelRegionFamily(key);
            return new PoiDomain(family, IsOverworldRegionFamily(family));
        });
        return domain.Family is null ? null : domain;
    }

    private static bool MatchesPoiLocationDomain(PoiDomain current, WorldMarkerRecord marker)
    {
        var other = PoiDomainFor(marker.LevelPath);
        return other is not null && (current.Overworld
            ? other.Overworld
            : string.Equals(current.Family, other.Family, StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsLive(WorldMarkerRecord marker) =>
        marker.QuestPaths?.Contains("$live", StringComparer.Ordinal) == true;

    private static bool QuestMatches(IReadOnlySet<string> active, string candidate)
    {
        candidate = NormalizeQuestPath(candidate);
        return active.Any(path => path.Equals(candidate, StringComparison.OrdinalIgnoreCase) ||
                                  path.EndsWith('/' + candidate, StringComparison.OrdinalIgnoreCase) ||
                                  candidate.EndsWith('/' + path, StringComparison.OrdinalIgnoreCase));
    }

    private sealed record Candidate(WorldMarkerRecord Marker, double Distance);
}
