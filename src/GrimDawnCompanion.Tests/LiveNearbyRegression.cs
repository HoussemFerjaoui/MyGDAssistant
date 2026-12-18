using GrimDawnCompanion.Core;
using System.Globalization;

internal static class LiveNearbyRegression
{
    public static void CheckIntegration(string root, Action<bool, string> require)
    {
        var folder = Path.Combine(root, "src", "GrimDawnBridge");
        var bridge = File.ReadAllText(Path.Combine(folder, "Bridge.cpp"));
        var nearby = File.ReadAllText(Path.Combine(folder, "LiveNearby.h"));
        var verify = bridge.IndexOf("LiveNearby::Verify(engine, game);", StringComparison.Ordinal);
        var resolve = bridge.IndexOf("ResolveGameApi(engine, game);", StringComparison.Ordinal);
        var initialize = bridge.IndexOf("LiveNearby::Initialize((g_capabilities.load() & 8) != 0);", StringComparison.Ordinal);
        require(verify >= 0 && verify < resolve && resolve < initialize,
            "Live Nearby checks the original map code before navigation hooks and requires successful installation");

        static bool Counted(string source, string function, string guard)
        {
            int start = source.IndexOf(function, StringComparison.Ordinal);
            if (start < 0) return false;
            int brace = source.IndexOf('{', start);
            return brace >= 0 && source[(brace + 1)..].Split('\n').Select(s => s.Trim())
                .FirstOrDefault(s => s.Length != 0 && !s.StartsWith("//", StringComparison.Ordinal)) == guard;
        }
        require(Counted(bridge, "void __fastcall HookedGetDetailMapData(", "const LiveNearby::Inside counted;") &&
                Counted(nearby, "void __fastcall AppendHook(", "const Inside counted;"),
            "Live Nearby counts both map and monster callbacks from their first statement");
        var panel = bridge.IndexOf("if (!Overlay::Finish(hooksOff) || !hooksOff) return 1;", StringComparison.Ordinal);
        var drain = bridge.IndexOf("if (!LiveNearby::Finish(hooksOff)) return 1;", StringComparison.Ordinal);
        var remove = bridge.IndexOf("MH_RemoveHook(MH_ALL_HOOKS);", StringComparison.Ordinal);
        require(panel >= 0 && panel < drain && drain < remove,
            "Live Nearby must finish both callbacks before the bridge removes its hooks");
    }

    public static void Run(Action<bool, string> require)
    {
        const string empty = "OK LIVE_NEARBY 10 50 23 15 10.5 20 -7.25 18 0 0 0";
        const string one = "OK LIVE_NEARBY 11 0 40 15 10.5 20 -7.25 1 0 0 1";
        const string quest = "42,4,2,1,13.5,99,-3.25,records/boss&quest/target_01.dbr";
        const string valid = one + "\t" + quest;
        const string idle = "OK LIVE_NEARBY IDLE";
        var previousCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            var none = LiveNearbyReply.Parse(empty).Sample!;
            require(none.Entries.Count == 0 && none.Considered == 18 && none.PlayerId == 15 &&
                LiveNearbyReply.Parse(idle) is { Sample: null, WaitingForMap: false } &&
                LiveNearbyReply.Parse("OK LIVE_NEARBY WAITING") is { Sample: null, WaitingForMap: true },
                "Live Nearby distinguishes a real empty sample, loading and no recent map pass");
            var sample = LiveNearbySample.Parse(valid);
            var wide = one + " REGIONS\t" + quest.Replace("13.5", "180.5");
            require(LiveNearbyReply.Parse(wide, 200).Sample is { Regional: true } expanded &&
                expanded.Entries.Single().DistanceFrom(expanded.Player) > 150 &&
                LiveNearbySample.Parse(wide.Replace("REGIONS", "MAP"), 250) is { Regional: false },
                "explicit wide views accept only the named sources and requested radius");
            foreach (var badRange in new[] { (wide, 100), (wide, 150), (wide, 251), (valid, 200),
                (wide.Replace("REGIONS", "OTHER"), 200) })
            {
                try { LiveNearbySample.Parse(badRange.Item1, badRange.Item2); require(false, "Accepted invalid extended reply"); }
                catch (InvalidDataException) { }
            }
            // Same mixed frame as LiveNearbyStateTests.cpp, including names with punctuation.
            var mixed = LiveNearbySample.Parse("OK LIVE_NEARBY 1 0 37 9080 100 2 200 9 1 0 4" +
                "\t12,4,2,1,100,1.5,230,records/creatures/enemies/boss&quest/b.dbr" +
                "\t14,2,2,1,100,1.5,196,records/d.dbr" +
                "\t11,2,2,1,110,1.5,200,records/creatures/enemies/hero/a.dbr" +
                "\t13,3,3,0,105,1.5,200,records/c.dbr");
            require(mixed.Entries.Select(e => e.Id).SequenceEqual(new uint[] { 12, 14, 11, 13 }) &&
                mixed.Entries.Count(e => e.Alive) == 3 && mixed.Unread == 1 && mixed.Entries[0].Name == "b",
                "Live Nearby reads the native mixed frame without reordering or merging IDs");
            var target = sample.Entries.Single();
            require(target.Id == 42 && target.Alive && target.Life == 2 && target.Rank == 4 &&
                target.DistanceFrom(sample.Player) == 5 && target.Record == "records/boss&quest/target_01.dbr",
                "Live Nearby uses the same sample's XZ plane and invariant game coordinates");
            var death = LiveNearbySample.Parse("OK LIVE_NEARBY 12 50 30 15 10.5 20 -7.25 5 1 1 2\t" +
                quest.Replace(",2,1,", ",3,0,") + "\t43,2,2,0,13.5,99,-3.25,records/hero.dbr");
            require(death.Entries.Count == 2 && death.Entries[0].Id == target.Id && death.Entries[0].Life == 3 &&
                death.Entries[1].Life == 2 && death.Entries.All(e => !e.Alive) && death.Unread == 1 &&
                death.Truncated && death.Micros == 30, "Live Nearby keeps colocated IDs, the alive flag, life and partial results");
            string Many(int n) => $"OK LIVE_NEARBY 4 1 20 100 0 0 0 {n} 0 0 {n}" +
                string.Concat(Enumerable.Range(1, n).Select(i => $"\t{i},5,2,1,1e2,0,0,records/b.dbr"));
            require(LiveNearbySample.Parse(Many(64)).Entries.Count == 64, "Live Nearby accepts a full frame at the radius boundary");
            string[] invalid =
            [
                "", idle + "\t" + quest, "OK LIVE_NEARBY", one, valid + "\t", empty + " 0",
                valid.Replace(" 11 ", " 0 "), valid.Replace(" 15 ", " 0 "), valid.Replace(" 40 ", " -1 "),
                valid.Replace(" 10.5 ", " NaN "), valid.Replace(" 1 0 0 1", " 1 1 0 1"),
                valid.Replace(" 1 0 0 1", " 1 4294967295 0 1"), valid.Replace(" 1 0 0 1", " 1 0 2 1"),
                valid.Replace(" 1 0 0 1", " 2 0 0 2") + "\t" + quest, Many(65),
                valid.Replace("42,", "15,"), valid.Replace("42,", "0,"), valid.Replace("42,", "4294967296,"),
                valid.Replace(",4,", ",1,"), valid.Replace(",4,", ",6,"), valid.Replace(",2,1,", ",2,"),
                valid.Replace(",2,1,", ",2,2,"), valid.Replace("13.5", "111"), valid.Replace("13.5", "1e100"),
                valid.Replace("99", "NaN"), valid.Replace("records/", "RECORDS/"), valid.Replace("target", "x|y"),
                valid.Replace("target", "x,y"), valid.Replace(".dbr", ".txt"), valid.Replace("target", new string('x', 160)),
                valid.Replace("target_01", ""), valid + new string('x', 8193)
            ];
            foreach (var bad in invalid)
            {
                try { LiveNearbySample.Parse(bad); require(false, "Accepted malformed Live Nearby frame"); }
                catch (InvalidDataException) { }
            }
            require(true, "Live Nearby rejects invalid framing, counts, flags, IDs, ranks, range and records");
            try { LiveNearbySample.Parse("ERROR LIVE_NEARBY_FAULT"); require(false, "Live Nearby swallowed a fault"); }
            catch (InvalidOperationException ex) { require(ex.Message == "ERROR LIVE_NEARBY_FAULT", "A live fault is never an empty frame"); }

            var feed = new LiveNearbyFeed();
            require(feed.Accept(none, 100, 120) && feed.Accept(sample, 200, 202) && feed.Current == sample,
                "Live Nearby replaces the whole frame when a new sample arrives");
            require(!feed.Accept(sample, 400, 409) && !feed.Expire(699) && feed.Expire(700) &&
                !feed.Accept(sample, 1300, 1301) && feed.Current is null,
                "A cached sample never extends freshness or revives expired rows");
            require(feed.Accept(death, 1500, 1520) && feed.Current == death &&
                !feed.Expire(1949) && feed.Expire(1950), "Live Nearby budgets source age and the entire round trip");
            require(!feed.Accept(death with { Sequence = 13 }, 3000, 3450) &&
                !feed.Accept(death with { Sequence = 14, AgeMs = ulong.MaxValue }, 4000, 4001) &&
                feed.Current is null, "A delayed or over-age reply cannot show stale enemies");
            require(feed.Accept(sample with { Sequence = 15 }, 5000, 5020) &&
                !feed.Accept(death, 5100, 5101) && feed.Current is null, "Out-of-order samples clear the live list");
            var nextPlayer = sample with { Sequence = 16, PlayerId = 16 };
            require(feed.Accept(nextPlayer, 5400, 5401), "A new player can supply a new frame");
            feed.Clear();
            require(!feed.Accept(nextPlayer, 5500, 5501) && feed.Current is null,
                "Clearing on idle, errors or tab exit cannot resurrect the previous frame");
            feed.Begin(6000);
            require(!feed.Accept(sample with { Sequence = 17, AgeMs = 220 }, 6200, 6202) &&
                feed.Accept(sample with { Sequence = 18, AgeMs = 5 }, 6400, 6402),
                "Live Nearby ignores samples taken before tracking was turned back on");

            var observations = new LiveNearbyFeed();
            observations.Accept(sample, 100, 110);
            observations.Accept(death, 300, 305);
            require(observations.LastChange is { Id: 42, From: 2, To: 3, Sequence: 12 },
                "A matching live and inactive pair leaves a diagnostic after the live row is gone");
            observations.Clear();
            require(observations.LastChange is null, "A gap clears the previous observed change");
            foreach (var other in new[]
            {
                death with { Entries = [] },
                death with { PlayerId = 99 },
                death with { Entries = [death.Entries[0] with { Id = 80 }] },
                death with { Entries = [death.Entries[0] with { Record = "records/other.dbr" }] },
                death with { Entries = [death.Entries[0] with { Rank = 3 }] }
            })
            {
                var pair = new LiveNearbyFeed();
                pair.Accept(sample, 100, 105);
                pair.Accept(other, 250, 255);
                require(pair.LastChange is null, "Absence, reused IDs and character changes cannot establish a transition");
            }
        }
        finally { CultureInfo.CurrentCulture = previousCulture; }
    }
}
