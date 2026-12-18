using GrimDawnCompanion.Core;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

internal static class MapMarkersRegression
{
    public static void Run(string root, Action<bool, string> require)
    {
        // ---- the kinds of landmark, with record names taken from the base game's world001.map
        var service = typeof(WorldMarkerCatalogService);
        var classify = service.GetMethod("Classify", BindingFlags.NonPublic | BindingFlags.Static)!;
        var pretty = service.GetMethod("PrettyName", BindingFlags.NonPublic | BindingFlags.Static)!;
        string? Kind(string record) => (string?)classify.Invoke(null, new object[] { record });
        string Name(string record) => (string)pretty.Invoke(null, new object[] { record, "FALLBACK" })!;
        require(Kind("records/ui/riftgatemap/locations/riftgateb_cronleyshideout.dbr") == "Riftgate" &&
                Kind("records/ui/mapaerial/poi/poi_dariusmineentrance.dbr") == "Landmark" &&
                Kind("records/ui/mapaerial/poi/poi_floodedpassageentrance_nomarker.dbr") is null &&
                Kind("records/proxies/boss&quest/proxy_swamp_swamptroll_king_a01.dbr") == "Boss" &&
                Kind("records/creatures/enemies/boss&quest/loghorrean_01.dbr") == "Boss" &&
                Kind("records/proxies/factionspawns/setpieceproxies/setpiece_nemesis_chthonian.dbr") == "Nemesis Spawn" &&
                Kind("records/proxies/factionspawns/outlaw_tier2_heroes.dbr") is null &&
                Kind("records/items/lootchests/chestproxies/chestproxy_treasuretrove_c01_a.dbr") == "Treasure Trove" &&
                Kind("records/items/lootchests/chestproxies/chestproxy_containersmall_b01_a.dbr") is null &&
                Kind("records/level art/doorsinterior/door_kymonsecret.dbr") == "Secret" &&
                Kind("records/level art/undergrounds/fortress/fort_wallbreakable01a_break.dbr") == "Secret" &&
                Kind("records/level art/battlegrounds/barricade01a.dbr") is null,
            "riftgates, landmarks, bosses, nemesis spawn points, treasure troves and secrets are recognised by their records");
        require(Kind("records/interactive/devotionshrinea01.dbr") == "Devotion Shrine" &&
                Kind("records/items/lootchests/oneshotchests/d01_oneshotchest_warden.dbr") == "One-Shot Chest" &&
                Kind("records/items/loreobjects/loreobject_cronley_secretroom01.dbr") == "Lore Note" &&
                Kind("records/creatures/npcs/merchants/merchanta01.dbr") == "Vendor" &&
                Kind("records/level art/undergrounds/doorobjects/ugdoor_boat01.dbr") == "Travel Utility",
            "the marker kinds that existed before keep their records");
        require(Name("records/ui/riftgatemap/locations/riftgateb_cronleyshideout.dbr") == "Cronleys Hideout" &&
                Name("records/ui/riftgatemap/locations/riftgatea_devilscrossing.dbr") == "Devils Crossing" &&
                Name("records/ui/mapaerial/poi/poi_dariusmineentrance.dbr") == "Darius Mine Entrance" &&
                Name("records/ui/mapaerial/poi/poi_genericcaveexit.dbr") == "Cave Exit" &&
                Name("records/ui/mapaerial/poi/poi_genericstairsdown.dbr") == "Stairs Down" &&
                Name("records/ui/mapaerial/poi/poi_smugglerpass_entrance.dbr") == "Smuggler Pass Entrance" &&
                Name("records/proxies/boss&quest/proxy_areab_stepsoftorment_ghost01.dbr") == "Stepsoftorment Ghost" &&
                Name("records/proxies/boss&quest/proxy_areab_arkovianfoothills_cavea01.dbr") == "Arkovian Foothills Cave" &&
                Name("records/proxies/boss&quest/proxy_witchgod_madqueen.dbr") == "Witchgod Mad Queen" &&
                Name("records/creatures/enemies/boss&quest/loghorrean_01.dbr") == "Loghorrean" &&
                Name("records/proxies/factionspawns/setpieceproxies/setpiece_nemesis_chthonian.dbr") == "Chthonian" &&
                Name("records/x/01.dbr") == "FALLBACK",
            "a readable name is made from a record name: prefixes and variant numbers go, run-together words are split");
        var catalogSource = File.ReadAllText(Path.Combine(root, "src", "GrimDawnCompanion.Core", "WorldMarkerCatalogService.cs"));
        require(catalogSource.Contains("(category is null || IsLandmarkKind(category))", StringComparison.Ordinal) &&
                catalogSource.Contains("category = \"Quest Objective\";", StringComparison.Ordinal) &&
                catalogSource.Contains("output.Add(new WorldMarkerRecord(id + \"|landmark\", landmark, recordPath, level.Name, x, y, z, null,", StringComparison.Ordinal),
            "a quest target keeps its quest marker, and its landmark is added as a second marker");

        // ---- the type filter
        var added = new[] { ("Landmark", PoiFilter.Landmarks), ("Boss", PoiFilter.Bosses), ("Nemesis Spawn", PoiFilter.Nemeses),
            ("Treasure Trove", PoiFilter.TreasureTroves), ("Secret", PoiFilter.Secrets) };
        var everyFlag = Enum.GetValues<PoiFilter>().Where(flag => flag != PoiFilter.All).Aggregate(PoiFilter.None, (all, flag) => all | flag);
        require(added.All(pair => PoiFilters.Group(pair.Item1) == pair.Item2) && everyFlag == PoiFilter.All &&
                PoiFilters.Group("Riftgate") == PoiFilter.Travel,
            "every new marker type has its own filter group and All covers every group");
        var addedFlags = added.Aggregate(PoiFilter.None, (all, pair) => all | pair.Item2);
        require(PoiFilters.MigrateFilter((PoiFilter)8191, 0) == PoiFilter.All &&
                PoiFilters.MigrateFilter(PoiFilter.Lore, 0) == (PoiFilter.Lore | addedFlags) &&
                PoiFilters.MigrateFilter(PoiFilter.Lore, PoiFilters.CurrentFilterVersion) == PoiFilter.Lore &&
                PoiFilters.MigrateFilter(PoiFilter.None, PoiFilters.CurrentFilterVersion) == PoiFilter.None,
            "a filter saved before the new types existed gains them switched on, and a current filter is left alone");

        // ---- what the full map shows
        static WorldMarkerRecord Marker(string id, string category, string level, float x, float z, string[]? quests = null) =>
            new(id, category, "records/test/" + id + ".dbr", level, x, 0, z, quests, id);
        var catalog = new[]
        {
            Marker("shrine", "Devotion Shrine", "Levels/Region0A001.lvl", 100, 0),
            Marker("boss", "Boss", "Levels/Region0B014.lvl", 0, 300),
            Marker("frame", "Landmark", "Levels/Region0A002.lvl", 50, 50),
            Marker("glow", "Landmark", "Levels/Region0A002.lvl", 53, 50),
            Marker("lore-near-frame", "Lore Note", "Levels/Region0A002.lvl", 51, 50),
            Marker("far", "Riftgate", "Levels/Region0A090.lvl", 4100, 0),
            Marker("cellar", "One-Shot Chest", "Levels/Undergrounds/RegionUG_DCPrisonCellar_A03.lvl", 10, 10),
            Marker("quest", "Quest Objective", "Levels/Region0A001.lvl", 20, 0),
            Marker("live", "Vendor", "live://current-map", 5, 5, ["$live"])
        };
        var surface = NavigationOverlayProjection.BuildMapPoints(new(0, 0, 0), catalog, "Levels/Region0A001.lvl");
        require(surface.Select(point => point.Marker.Id).SequenceEqual(new[] { "frame", "lore-near-frame", "shrine", "boss" }) &&
                surface.All(point => !point.IsDistant) && Math.Abs(surface[3].Distance - 300) < .001,
            "on the surface the full map gets every landmark of the overworld, nearest first, without quests, live markers, other maps, far ones or doubles");
        var cellar = NavigationOverlayProjection.BuildMapPoints(new(0, 0, 0), catalog, "Levels/Undergrounds/RegionUG_DCPrisonCellar_A01.lvl");
        require(cellar.Single().Marker.Id == "cellar", "inside a dungeon the full map gets only that dungeon's landmarks");
        require(NavigationOverlayProjection.BuildMapPoints(new(0, 0, 0), catalog, null).Count == 0 &&
                NavigationOverlayProjection.BuildMapPoints(new(0, 0, 0), catalog, "Levels/Region0A001.lvl", PoiFilter.Lore).Single().Marker.Id == "lore-near-frame" &&
                NavigationOverlayProjection.BuildMapPoints(new(0, 0, 0), catalog, "Levels/Region0A001.lvl", PoiFilter.All, 2).Count == 2 &&
                NavigationOverlayProjection.BuildMapPoints(new(0, 0, 0), catalog, "Levels/Region0A001.lvl", PoiFilter.All, 0).Count == 0,
            "without a known current level nothing is placed, and the type filter and the limit apply");

        // ---- minimap: a static placement survives crossing the display range
        const string level = "Levels/Region0A001.lvl";
        const string dungeon = "Levels/Undergrounds/RegionUG_DCPrisonCellar_A01.lvl";
        string[] kinds = ["Boss", "Nemesis Spawn", "One-Shot Chest", "Treasure Trove", "Landmark", "Secret", "Lore Note"];
        static IReadOnlyList<NavigationOverlayPoint> Radar(IEnumerable<WorldMarkerRecord> markers,
            string? path, PoiFilter filter = PoiFilter.All) =>
            NavigationOverlayProjection.Build(new(0, 0, 0), markers, [], false, true, 40, path, poiFilter: filter);

        foreach (var kind in kinds)
        {
            var target = Marker("target", kind, "Levels/Region0B014.lvl", 41, 0);
            foreach (var distance in new[] { 41, 40, 39, 20 })
            {
                var point = Radar([target with { WorldX = distance }], level).Single();
                var radius = Math.Sqrt(point.HorizontalRatio * point.HorizontalRatio + point.VerticalRatio * point.VerticalRatio);
                require(point.Marker.Id == "target" && point.IsDistant == (distance > 40) &&
                        Math.Abs(radius - Math.Min(.91, distance / 40.0)) < .00001,
                    $"{kind} stays visible on approach and moves inside the POI rim");
            }
        }

        var zoomed = NavigationOverlayProjection.Build(new(0, 0, 0), [Marker("boss", "Boss", level, 20, 0)],
            [], false, true, 80, level, projection: new(0, 0, 0, 0, 0, .025, -.025, 0)).Single();
        require(!zoomed.IsDistant && Math.Abs(zoomed.VerticalRatio - .5) < .00001,
            "the native camera sets the scale and rotation for a nearby boss");

        var outside = NavigationOverlayProjection.Build(new(0, 0, 0), [Marker("boss", "Boss", level, 50, 0)],
            [], false, true, 80, level, projection: new(0, 0, 0, 0, 0, .025, -.025, 0)).Single();
        require(outside.IsDistant && Math.Abs(outside.VerticalRatio - .91) < .00001,
            "a boss outside the zoomed camera range still gets a rim direction");

        var nearby = new[]
        {
            Marker("boss", "Boss", level, 15, 0), Marker("stacked", "Boss", level, 21, 0),
            Marker("chest", "One-Shot Chest", level, 15, 0), catalog[6], catalog[8],
            Marker("static-vendor", "Vendor", level, 33, 0), Marker("rift", "Riftgate", level, 32, 0),
            Marker("other-boat", "Travel Utility", dungeon, 12, 0), Marker("other-boss", "Boss", dungeon, 45, 0)
        };
        require(Radar(nearby, level).Select(p => p.Marker.Id).SequenceEqual(new[] { "live", "boss", "chest" }) &&
                Radar(nearby, level, PoiFilter.Chests).Single().Marker.Id == "chest" &&
                Radar(nearby, level, PoiFilter.None).Count == 0,
            "the minimap filters before selection, groups stacked markers by kind and skips other maps and static services");
        require(Radar(nearby, dungeon).Any(p => p.Marker.Id == "cellar") &&
                Radar(nearby, dungeon).All(p => p.Marker.Id is "cellar" or "other-boat" or "other-boss" or "live") &&
                Radar(nearby, null).Select(p => p.Marker.Id).SequenceEqual(new[] { "live", "other-boat", "other-boss" }) &&
                Radar(nearby, "live://map").All(p => p.IsDistant || p.Marker.Id is "other-boat" or "live"),
            "a dungeon uses its own tiles and an unknown level keeps the live and travel fallback");

        var sameId = Marker("same", "Boss", level, 4, 0);
        var moved = sameId with { LevelPath = dungeon };
        require(Radar([sameId], level).Count == 1 && Radar([moved], level).Count == 0 &&
                Radar([moved], dungeon).Count == 1 && Radar([sameId], dungeon).Count == 0 &&
                Radar([moved], level).Count == 0 &&
                NavigationOverlayProjection.BuildMapPoints(new(0, 0, 0), [sameId, moved], dungeon).Single().Marker == moved,
            "changing maps or replacing a placement preserves the current domain on both surfaces");

        var crossing = new[]
        {
            Marker("live-rift", "Travel Utility", "live://map", 39, 0, ["$live"]),
            Marker("gate", "Riftgate", level, 41, 0), Marker("first", "Boss", level, 42, 0),
            Marker("second", "Boss", level, 47, 0), Marker("third", "Boss", level, 49, 0)
        };
        require(Radar(crossing, level).Select(p => p.Marker.Id).SequenceEqual(new[] { "live-rift", "first", "third" }),
            "a live rift suppresses the same gate across the boundary and stacked spawns use a single rim slot");

        var town = Enumerable.Range(1, 48).Select(i => Marker("live" + i, "Vendor", "live://map", i % 20, 0, ["$live"])).ToArray();
        var bearings = Enumerable.Range(1, 10).Select(i => Marker("boss" + i, "Boss", level, 40 + i * 10, 0))
            .Append(Marker("far-chest", "One-Shot Chest", level, 1700, 0)).Reverse().ToArray();
        var busy = Radar(town.Take(8).Concat(bearings), level);
        require(busy.Count == 16 && busy.Where(p => p.IsDistant).Select(p => p.Marker.Id)
                    .SequenceEqual(Enumerable.Range(1, 8).Select(i => "boss" + i)) &&
                Radar(bearings, level, PoiFilter.Chests).Single().Marker.Id == "far-chest" &&
                Radar(town.Concat(bearings), level).Count == 48,
            "eight live icons leave eight nearest enabled directions within the bridge cap");

        // ---- the upload
        var quest = new NavigationOverlayPoint(catalog[7], 20, 0, 0, false);
        var vendor = new NavigationOverlayPoint(catalog[8], 7, 0, 0, false);
        var boat = new NavigationOverlayPoint(Marker("boat", "Travel Utility", "Levels/Region0A001.lvl", 1, 2), 3, 0, 0, false);
        static string[] Entries(IEnumerable<string> commands) =>
            commands.Skip(1).SkipLast(1).SelectMany(command => command.Split('\t').Skip(3)).ToArray();
        static int WireKind(string entry) => int.Parse(entry.Split(',')[2]);
        static string Label(string entry) => new UTF8Encoding(false, true).GetString(Convert.FromHexString(entry.Split(',')[3]));
        var old = Entries(NativeRadarFrame.Commands(9, [quest, vendor, boat, surface[3]]));
        require(old.Select(WireKind).SequenceEqual(new[] { 0, 5, 3, 1 }),
            "a bridge without full-map support is sent only the seven marker kinds it knows, without flags");
        var both = NativeRadarFrame.Commands(9, [quest, vendor, boat], surface, extended: true);
        var entries = Entries(both);
        require(both.First() == "RADAR\tCANVAS\tBEGIN\t9\t7" && both.Last() == "RADAR\tCANVAS\tCOMMIT" &&
                entries.Select(WireKind).SequenceEqual(new[] { 0, 5 + 64, 7 + 64, 11 + 32, 6 + 32, 2 + 32, 8 + 32 }),
            "with the full map open, quest objectives go to both maps, the minimap's markers to the minimap and the landmarks to the full map");
        require(Entries(NativeRadarFrame.Commands(9, [quest, boat], null, extended: true)).Select(WireKind).SequenceEqual(new[] { 0, 7 }),
            "with the full map closed, markers carry no flag");
        require(Label(entries[0]) == "quest (20m)" && Label(entries[6]) == "boss (300m)" &&
                Label(Entries(NativeRadarFrame.Commands(9, [new NavigationOverlayPoint(
                    Marker("long", "Boss", "Levels/Region0A001.lvl", 0, 0) with { DisplayName = "Boss: " + new string('x', 80) }, 1234, 0, 0, false)]))[0])
                    is { Length: 48 } shortened && shortened.EndsWith("… (1234m)", StringComparison.Ordinal),
            "a tooltip is the name and the distance, shortened to one line");
        static bool Rejected(Action action)
        {
            try { action(); return false; }
            catch (ArgumentOutOfRangeException) { return true; }
        }
        var many = Enumerable.Repeat(surface[0], NativeRadarFrame.MapMarkerLimit - 2).ToArray();
        require(Rejected(() => NativeRadarFrame.Commands(9, [quest], surface)) &&
                Rejected(() => NativeRadarFrame.Commands(9, [quest, vendor, boat], many, extended: true)) &&
                Rejected(() => NativeRadarFrame.Commands(9, Enumerable.Repeat(quest, NativeRadarFrame.MinimapMarkerLimit + 1), [], extended: true)) &&
                NativeRadarFrame.Commands(9, [quest, vendor], many, extended: true).All(command => command.Length <= 3500) &&
                NativeRadarStatus.Parse("OK RADAR_CANVAS 400 10").Drawn == 400,
            "full-map markers are never sent to an older bridge, and a frame stays within the bridge's limits");

        // ---- what is on screen
        const string minimap = "1735 43 174 174 1920 1080 100 200 0 0 .05 0 0 .05 123";
        static bool Invalid(string response)
        {
            try { NativeRadarSurfaceFrame.Parse(response); return false; }
            catch (InvalidDataException) { return true; }
        }
        require(NativeRadarSurfaceFrame.Parse("OK RADAR_FRAME HIDDEN") is null &&
                NativeRadarSurfaceFrame.Parse("OK RADAR_FRAME MAP 77") is { Minimap: null, FullMapOpen: true, RenderContext: 77 } &&
                NativeRadarSurfaceFrame.Parse("OK RADAR_FRAME MINIMAP 0 " + minimap) is { Minimap: not null, FullMapOpen: false, RenderContext: 123 } &&
                NativeRadarSurfaceFrame.Parse("OK RADAR_FRAME MINIMAP 1 " + minimap) is { Minimap: not null, FullMapOpen: true, RenderContext: 123 } &&
                new[] { "OK RADAR_FRAME MAP 0", "OK RADAR_FRAME MAP", "OK RADAR_FRAME MINIMAP 2 " + minimap, "OK RADAR_FRAME MINIMAP 1 1 2 3",
                    "OK MINIMAP_FRAME " + minimap, "ERROR RADAR_FRAME_UNAVAILABLE", "" }.All(Invalid),
            "the frame reply says which of the two maps is on screen, and anything else is refused");
        var client = new GameBridgeClient();
        try
        {
            typeof(GameBridgeClient).GetProperty(nameof(GameBridgeClient.ProtocolVersion))!.SetValue(client, 38);
            typeof(GameBridgeClient).GetProperty(nameof(GameBridgeClient.Capabilities))!.SetValue(client,
                new HashSet<string> { "MINIMAP", "MINIMAP_PROJECTION", "RADAR_CANVAS" });
            var withoutCapability = client.SupportsNativeMap;
            typeof(GameBridgeClient).GetProperty(nameof(GameBridgeClient.Capabilities))!.SetValue(client,
                new HashSet<string> { "MINIMAP", "MINIMAP_PROJECTION", "RADAR_CANVAS", "MAP_CANVAS" });
            var withCapability = client.SupportsNativeMap;
            typeof(GameBridgeClient).GetProperty(nameof(GameBridgeClient.Capabilities))!.SetValue(client, new HashSet<string> { "MAP_CANVAS" });
            require(!withoutCapability && withCapability && !client.SupportsNativeMap,
                "full-map markers need a bridge that announces them and the in-game radar they are drawn with");
        }
        finally { client.DisposeAsync().AsTask().GetAwaiter().GetResult(); }

        // ---- the bridge and the app, as source
        var bridgeDir = Path.Combine(root, "src", "GrimDawnBridge");
        var projection = File.ReadAllText(Path.Combine(bridgeDir, "MinimapProjection.h"));
        var canvas = File.ReadAllText(Path.Combine(bridgeDir, "RadarCanvas.h"));
        var state = File.ReadAllText(Path.Combine(bridgeDir, "RadarCanvasState.h"));
        var bridge = File.ReadAllText(Path.Combine(bridgeDir, "Bridge.cpp"));
        var v1312 = projection.Split("build == SupportedBuilds::Build::V1312", 2)[1].Split("supported = project", 2)[0];
        require(Regex.Matches(projection, Regex.Escape("fullMapSupported = true;")).Count == 1 &&
                v1312.Contains("fullMapSupported = true;", StringComparison.Ordinal) &&
                projection.Contains("if (!available || !currentMap || !currentOffset || (fullMap && !fullMapSupported)) return false;", StringComparison.Ordinal) &&
                projection.Contains("(Field<unsigned char>(map, 0x161) == 0) != fullMap ||", StringComparison.Ordinal) &&
                projection.Contains("Field<void*>(map, 0) != executable + mapVtableRva ||", StringComparison.Ordinal) &&
                bridge.Contains("if (RadarCanvas::available && MinimapProjection::fullMapSupported) strcat_s(capabilities, \",MAP_CANVAS\");", StringComparison.Ordinal),
            "the full map is drawn on only for the game build its flag was read from, and announced only then");
        require(canvas.Contains("if (fullMap ? !marker.onMap : !marker.onMinimap) continue;", StringComparison.Ordinal) &&
                canvas.Contains("if (fullMap && !InsideMap(x, y, mapWindow)) continue;", StringComparison.Ordinal) &&
                canvas.Contains("static_assert(std::size(kColors) == MaxMarkerKind + 1", StringComparison.Ordinal),
            "a full-map marker is drawn only inside the map window, and every kind has a colour");
        require(canvas.Contains("frame->minRank ? DrawLive(canvas, *frame, now, fullMap, mapWindow, transform,", StringComparison.Ordinal) &&
                !canvas.Contains("!fullMap && frame->minRank", StringComparison.Ordinal) &&
                canvas.Contains("ProjectLiveMap(row.x, row.z, transform, mapWindow,", StringComparison.Ordinal) &&
                canvas.Contains("ProjectLive(position, transform, points, used)", StringComparison.Ordinal),
            "either map can request live sightings and each uses its own projection");
        require(state.Contains("constexpr size_t MaxMarkers = " + NativeRadarFrame.MapMarkerLimit + ";", StringComparison.Ordinal) &&
                state.Contains("constexpr unsigned MaxMarkerKind = " + NativeRadarFrame.Kind("Secret", true) + ";", StringComparison.Ordinal) &&
                state.Contains("constexpr unsigned MapOnlyFlag = 32, MinimapOnlyFlag = 64;", StringComparison.Ordinal) &&
                new[] { "Quest Objective", "Devotion Shrine", "Riftgate", "One-Shot Chest", "Vendor", "Lore Note", "Travel Utility", "Boss",
                    "Nemesis Spawn", "Treasure Trove", "Landmark", "Secret", "anything else" }.Max(category => NativeRadarFrame.Kind(category, true)) == 12 &&
                new[] { "Travel Utility", "Boss", "Nemesis Spawn", "Treasure Trove", "Landmark", "Secret" }.All(category => NativeRadarFrame.Kind(category, false) <= 6),
            "bridge and app agree on the marker limit, the marker kinds and the two flags");
        var window = File.ReadAllText(Path.Combine(root, "src", "GrimDawnCompanion.App", "MainWindow.xaml.cs"));
        require(window.Contains("var radarFrame = await _bridge.GetRadarFrameAsync(_lifetime.Token);", StringComparison.Ordinal) &&
                window.Contains("var showsMap = radarFrame.FullMapOpen && _bridge.SupportsNativeMap;", StringComparison.Ordinal) &&
                window.Contains("await _bridge.SetNativeRadarFrameAsync(_nativeRadarContext, selected, _lifetime.Token, mapPoints, LiveOptions, IsCurrent);", StringComparison.Ordinal) &&
                window.Contains("NavigationOverlayProjection.BuildMapPoints(player, _navigationCatalog.Markers, _currentLevelPath,", StringComparison.Ordinal) &&
                window.Contains("settings.EnabledPoiTypes = PoiFilters.MigrateFilter(settings.EnabledPoiTypes, settings.PoiFilterVersion);", StringComparison.Ordinal),
            "the app asks which map is on screen, sends the landmarks only while the full map is open, and migrates the saved filter");
    }
}
