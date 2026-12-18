using GrimDawnCompanion.Core;
using System.Text.RegularExpressions;
using System.Xml.Linq;

internal static class LootAlarmRegression
{
    public static void Run(string root, Action<bool, string> require)
    {
        static string Status(string reply)
        {
            try { var status = LootWatchStatus.Parse(reply); return $"{(status.On ? "on" : "off")}/{status.Newest}/{status.Unread}"; }
            catch (InvalidOperationException failure) { return failure.Message; }
        }
        require(Status("OK LOOT_WATCH 1 12 0") == "on/12/0" && Status("OK LOOT_WATCH 0 0 3") == "off/0/3" &&
                LootWatchStatus.Command(true) == "LOOT\tWATCH\tON" && LootWatchStatus.Command(false) == "LOOT\tWATCH\tOFF" &&
                LootWatchStatus.StatusCommand == "LOOT\tWATCH\tSTATUS",
            "loot watch commands and confirmed states use the bridge's wire text");
        require(new[] { "OK LOOT_WATCH", "OK LOOT_WATCH 2 0 0", "OK LOOT_WATCH 1 0", "OK LOOT_WATCH 1 -1 0", "OK LOOT_WATCH 1 0 0 0",
                        "ok loot_watch 1 0 0", "", "OK MAP_REVEAL 1", "OK LOOT 3 0", "PONG 38 READY" }
                    .All(reply => Status(reply) == "Invalid loot watch status.") &&
                Status("ERROR LOOT_WATCH_UNAVAILABLE") == "ERROR LOOT_WATCH_UNAVAILABLE",
            "an unexpected loot watch reply is never read as on or off, and a refusal keeps the bridge's text");

        static string Poll(string reply)
        {
            try
            {
                var poll = LootPoll.Parse(reply);
                return $"{poll.Last}/{poll.Lost}/{string.Join(" & ", poll.Drops.Select(drop => $"{drop.Record}+{drop.Prefix}+{drop.Suffix}"))}";
            }
            catch (InvalidOperationException failure) { return failure.Message; }
        }
        require(Poll("OK LOOT 0 0") == "0/0/" &&
                Poll("OK LOOT 7 0\trecords/items/a.dbr||\trecords/items/b c.dbr|records/p.dbr|records/s.dbr") ==
                    "7/0/records/items/a.dbr++ & records/items/b c.dbr+records/p.dbr+records/s.dbr" &&
                Poll("OK LOOT 600 88\tr/1||s/2") == "600/88/r/1++s/2" && Poll("OK LOOT 3 0\tr/1|p/2|") == "3/0/r/1+p/2+" &&
                LootPoll.Command(0) == "LOOT\tPOLL\t0" && LootPoll.Command(1234) == "LOOT\tPOLL\t1234",
            "a loot poll carries the number already seen and reads back the drops after it, each with its prefix and suffix");
        require(new[] { "OK LOOT", "OK LOOT 1", "OK LOOT x 0", "OK LOOT 1 0 0", "OK LOOT 1 0\t", "OK LOOT 1 0\ta||\tb||", "OK LOOT -1 0",
                        "OK LOOT 1 0\ta", "OK LOOT 1 0\ta|b", "OK LOOT 1 0\ta|b|c|d", "OK LOOT 1 0\t||", "OK LOOT 1 0\t|p|s",
                        "OK LOOT_WATCH 1 0 0", "", "OK LOOT 5 0\t" + new string('a', LootPoll.MaxRecordLength + 1) + "||",
                        "OK LOOT 5 0\ta|" + new string('p', LootPoll.MaxRecordLength + 1) + "|" }
                    .All(reply => Poll(reply) == "Invalid loot watch answer.") &&
                Poll("OK LOOT 5 0\t" + new string('a', LootPoll.MaxRecordLength) + "||").StartsWith("5/0/aaa", StringComparison.Ordinal) &&
                Poll("ERROR INVALID_LOOT_COMMAND") == "ERROR INVALID_LOOT_COMMAND",
            "a loot answer that is cut, padded, without its three names per drop or not a loot answer is refused whole");

        var handshake = typeof(GameBridgeClient).GetMethod("ParseHandshake",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        var client = new GameBridgeClient();
        try
        {
            handshake.Invoke(client, new object[] { "PONG 38 READY CAPS=GAMEPLAY_ASSISTS,MAP_REVEAL,LOOT_WATCH" });
            var withoutCapability = client.SupportsLootWatch;
            handshake.Invoke(client, new object[] { "PONG 38 READY CAPS=GAMEPLAY_ASSISTS," + LootWatchStatus.Capability });
            var refused = 0;
            try { client.SetLootWatchAsync(true).GetAwaiter().GetResult(); } catch (InvalidOperationException) { refused++; }
            try { client.PollLootAsync(0).GetAwaiter().GetResult(); } catch (InvalidOperationException) { refused++; }
            try { client.GetLootWatchStatusAsync().GetAwaiter().GetResult(); } catch (InvalidOperationException) { refused++; }
            require(!withoutCapability && client.SupportsLootWatch && refused == 3 && LootWatchStatus.Capability == "LOOT_WATCH2",
                "the loot watch is offered only by a bridge that reports prefix and suffix, and nothing is sent without a connection");
        }
        finally { client.DisposeAsync().AsTask().GetAwaiter().GetResult(); }

        // What a list entry covers.
        static ItemRecord Item(string name, string record, string rarity = "Rare") =>
            new(name, record, "Base Game", "Weapons & Off-Hands", rarity, 20, "", "");
        static LootDrop Plain(string record) => new(record, "", "");
        var catalogue = new[]
        {
            Item("Warden's Mace", "records/items/gearweapons/blunt1h/b001a_mace.dbr"),
            Item("Warden's Mace", "records/items/gearweapons/blunt1h/b001b_mace.dbr"),
            Item("Warden's Mace", "Records\\Items\\GearWeapons\\Blunt1h\\B001c_Mace.dbr"),
            Item("Scrap", "records/items/questitems/scrapmetal.dbr", "Quest"),
            Item("", "records/items/misc/unnamed_a.dbr"),
            Item("", "records/items/misc/unnamed_b.dbr"),
            Item("records/items/misc/tagless_a.dbr", "records/items/misc/tagless_a.dbr") with { NameUnavailable = true },
            Item("records/items/misc/tagless_a.dbr", "records/items/misc/tagless_b.dbr") with { NameUnavailable = true }
        };
        const string maceA = "records/items/gearweapons/blunt1h/b001a_mace.dbr", maceB = "records/items/gearweapons/blunt1h/b001b_mace.dbr";
        var mace = new LootWatchEntry(maceA, "Warden's Mace");
        var unnamed = new LootWatchEntry("records/items/misc/unnamed_a.dbr", "");
        var tagless = new LootWatchEntry("records/items/misc/tagless_a.dbr", "records/items/misc/tagless_a.dbr");
        var elsewhere = new LootWatchEntry("records/items/gearaccessories/rings/x99_ring.dbr", "Ring From Another Game Version");
        var index = new LootWatchIndex([mace, unnamed, tagless, elsewhere], catalogue);
        require(index.Match(Plain(maceA)) == mace && index.Match(Plain(maceB)) == mace &&
                index.Match(Plain("records/items/gearweapons/blunt1h/b001c_mace.dbr")) == mace &&
                index.Match(Plain("RECORDS\\Items\\gearweapons/Blunt1h/B001B_MACE.dbr")) == mace && index.Versions(mace) == 3 &&
                index.Match(new LootDrop(maceB, "records/p/any.dbr", "records/s/any.dbr")) == mace,
            "a watched item covers every catalogue record with the same name, compared without case and slash direction, whatever it rolled");
        require(index.Match(Plain("records/items/questitems/scrapmetal.dbr")) is null && index.Match(Plain("records/items/misc/other.dbr")) is null &&
                index.Match(Plain("")) is null,
            "an item that is not on the list does not match");
        require(index.Match(Plain("records/items/misc/unnamed_a.dbr")) == unnamed && index.Match(Plain("records/items/misc/unnamed_b.dbr")) is null &&
                index.Versions(unnamed) == 1 &&
                index.Match(Plain("records/items/misc/tagless_a.dbr")) == tagless && index.Match(Plain("records/items/misc/tagless_b.dbr")) is null &&
                index.Versions(tagless) == 1,
            "records without a real name are never grouped: only the picked record is watched");
        require(index.Match(Plain("records/items/gearaccessories/rings/x99_ring.dbr")) == elsewhere && index.Versions(elsewhere) == 1 &&
                index.RecordCount == 6,
            "an entry the catalogue does not know still watches its own record");
        require(index.ItemName("records/items/gearweapons/blunt1h/b001b_mace.dbr") == "Warden's Mace" &&
                index.ItemName("Records\\Items\\QuestItems\\ScrapMetal.dbr") == "Scrap" &&
                index.ItemName("records/items/misc/some_thing01.dbr") == "some_thing01" &&
                index.ItemName("records/items/misc/unnamed_a.dbr") == "unnamed_a" &&
                index.ItemName("records/items/misc/tagless_b.dbr") == "tagless_b" && index.ItemName("odd") == "odd" &&
                index.ItemName(elsewhere) == "Ring From Another Game Version" && index.ItemName(unnamed) == "unnamed_a" &&
                LootWatchIndex.Normalize(" Records\\A\\B.DBR ") == "records/a/b.dbr",
            "an item is shown by its catalogue name, or by its record's file name when the catalogue has none");
        var empty = new LootWatchIndex([], catalogue);
        require(empty.RecordCount == 0 && empty.Match(Plain("records/items/questitems/scrapmetal.dbr")) is null &&
                new LootWatchIndex([mace], []).Match(Plain(mace.RecordPath)) == mace,
            "an empty list matches nothing, and a list works before the catalogue is loaded");

        // An entry can ask for a prefix, a suffix or both. Like items, they are known by name.
        static AffixCatalogRecord Affix(string name, string record, string kind = "LootRandomizer") => new(record, kind, name, 0, "Magical", new());
        const string aggressiveA = "records/items/lootaffixes/prefix/aa009a_oamod_01.dbr", aggressiveB = "records/items/lootaffixes/prefix/aa009b_oamod_01.dbr",
            alacrity1 = "records/items/lootaffixes/suffix/a014a_ch_speedattack_01_we.dbr", alacrity3 = "records/items/lootaffixes/suffix/a014a_ch_speedattack_03_we.dbr",
            readiness = "records/items/lootaffixes/suffix/a015a_ch_oa_01.dbr", stonehide = "records/items/lootaffixes/prefix/ad001a_arphysical_01.dbr",
            unknownAffix = "records/items/lootaffixes/prefix/zz_not_in_catalogue.dbr", table = "records/items/loottables/weapons/tdyn_dagger.dbr";
        var affixes = new[]
        {
            Affix("Aggressive", aggressiveA), Affix("Aggressive", "Records\\Items\\LootAffixes\\Prefix\\AA009b_OAMod_01.dbr"),
            Affix("of Alacrity", alacrity1), Affix("of Alacrity", alacrity3), Affix("of Readiness", readiness), Affix("Stonehide", stonehide),
            Affix("Aggressive", table, "LootRandomizerTable")
        };
        var exact = mace with { Prefix = new(aggressiveA, "Aggressive"), Suffix = new(alacrity1, "of Alacrity") };
        var prefixOnly = new LootWatchEntry("records/items/questitems/scrapmetal.dbr", "Scrap") { Prefix = new(stonehide, "Stonehide") };
        var only = new LootWatchIndex([exact, prefixOnly], catalogue, affixes);
        require(only.Match(new LootDrop(maceB, aggressiveB, alacrity3)) == exact && only.Match(new LootDrop(maceA, aggressiveA, alacrity1)) == exact &&
                only.Match(new LootDrop(maceB, "RECORDS\\Items\\LootAffixes\\Prefix\\AA009A_OAMod_01.dbr", alacrity3)) == exact,
            "an entry with prefix and suffix is met by any version of the item whose prefix and suffix carry those names");
        require(only.Match(new LootDrop(maceA, aggressiveA, readiness)) is null && only.Match(new LootDrop(maceA, stonehide, alacrity1)) is null &&
                only.Match(new LootDrop(maceA, aggressiveA, "")) is null && only.Match(new LootDrop(maceA, "", alacrity1)) is null &&
                only.Match(Plain(maceA)) is null && only.Match(new LootDrop(maceA, alacrity1, aggressiveA)) is null &&
                only.Match(new LootDrop(maceA, table, alacrity1)) is null,
            "another prefix, another suffix, a missing one or the two swapped does not meet it");
        require(only.Match(new LootDrop("records/items/questitems/scrapmetal.dbr", stonehide, "")) == prefixOnly &&
                only.Match(new LootDrop("records/items/questitems/scrapmetal.dbr", stonehide, readiness)) == prefixOnly &&
                only.Match(new LootDrop("records/items/questitems/scrapmetal.dbr", aggressiveA, readiness)) is null &&
                only.Match(Plain("records/items/questitems/scrapmetal.dbr")) is null,
            "an entry with only a prefix accepts any suffix or none");
        var both = new LootWatchIndex([exact, mace], catalogue, affixes);
        require(both.Match(new LootDrop(maceB, aggressiveB, alacrity3)) == exact && both.Match(Plain(maceB)) == mace &&
                both.Match(new LootDrop(maceB, stonehide, readiness)) == mace && both.Versions(exact) == 3 && both.Versions(mace) == 3 &&
                both.RecordCount == 3,
            "the same item can be on the list for a certain roll and for every drop at once");
        require(both.Find(maceB, aggressiveB, alacrity3) == exact && both.Find(maceA, "", "") == mace &&
                both.Find(maceA, aggressiveA, "") is null && both.Find(maceA, "", alacrity1) is null && both.Find(maceA, stonehide, alacrity1) is null &&
                only.Find(maceA, "", "") is null && both.Find("records/items/questitems/scrapmetal.dbr", "", "") is null,
            "the catalogue page finds the entry for exactly the chosen item, prefix and suffix, where none chosen means the entry for every drop");
        var unknown = mace with { Prefix = new(unknownAffix, "") };
        var renamed = mace with { Prefix = new("records/items/lootaffixes/prefix/gone_from_the_game.dbr", "Aggressive") };
        var odd = new LootWatchIndex([unknown], catalogue, affixes);
        require(odd.Match(new LootDrop(maceA, unknownAffix, "")) == unknown && odd.Match(new LootDrop(maceA, aggressiveA, "")) is null &&
                new LootWatchIndex([exact], catalogue, affixes).Match(new LootDrop(maceA, unknownAffix, alacrity1)) is null &&
                new LootWatchIndex([renamed], catalogue, affixes).Match(new LootDrop(maceA, aggressiveB, "")) == renamed &&
                new LootWatchIndex([exact], catalogue).Match(new LootDrop(maceA, aggressiveA, alacrity1)) == exact &&
                new LootWatchIndex([exact], catalogue).Match(new LootDrop(maceA, aggressiveB, alacrity1)) is null,
            "an affix the catalogue does not know is compared by its record, and an entry's saved affix name is used when its record is gone");
        require(only.DisplayName(new LootDrop(maceB, aggressiveB, alacrity3)) == "Aggressive Warden's Mace of Alacrity" &&
                only.DisplayName(new LootDrop(maceB, "", readiness)) == "Warden's Mace of Readiness" && only.DisplayName(Plain(maceB)) == "Warden's Mace" &&
                only.DisplayName(new LootDrop(maceB, unknownAffix, "")) == "zz_not_in_catalogue Warden's Mace" &&
                only.DisplayName(exact) == "Aggressive Warden's Mace of Alacrity" && only.DisplayName(mace) == "Warden's Mace" &&
                only.AffixName(table) == "tdyn_dagger" && only.AffixName("") == "" && only.AffixName((LootWatchAffix?)null) == "" &&
                odd.DisplayName(unknown) == "zz_not_in_catalogue Warden's Mace",
            "a drop and an entry are named the way the game names an item: prefix, item, suffix");
        var suffixOnly = mace with { Suffix = new(alacrity1, "of Alacrity") };
        require(only.AskedFor(mace) == "Every Warden's Mace" && only.AskedFor(exact) == "Aggressive Warden's Mace of Alacrity" &&
                only.AskedFor(prefixOnly) == only.DisplayName(prefixOnly) + ", any suffix" &&
                only.AskedFor(suffixOnly) == "Warden's Mace of Alacrity, any prefix",
            "an alarm says which entry of the list a drop met: every drop of the item, or the item narrowed to a prefix, a suffix or both");
        var wideFirst = new LootWatchIndex([mace, suffixOnly, exact], catalogue, affixes);
        require(wideFirst.Match(new LootDrop(maceB, aggressiveB, alacrity3)) == mace &&
                wideFirst.Narrowest(new LootDrop(maceB, aggressiveB, alacrity3)) == exact &&
                wideFirst.Narrowest(new LootDrop(maceB, stonehide, alacrity3)) == suffixOnly &&
                wideFirst.Narrowest(new LootDrop(maceB, stonehide, readiness)) == mace && wideFirst.Narrowest(Plain(maceB)) == mace &&
                wideFirst.Narrowest(Plain("records/items/misc/other.dbr")) is null &&
                new LootWatchIndex([exact, mace], catalogue, affixes).Narrowest(new LootDrop(maceA, aggressiveA, alacrity1)) == exact,
            "a drop that meets several entries is named by the most narrowed one, whatever the order of the list");
        require(LootAlarmSummary.Text("01:02:03", []) == "" &&
                LootAlarmSummary.Text("01:02:03", ["Warden's Mace"]) == "01:02:03  Warden's Mace dropped." &&
                LootAlarmSummary.Text("01:02:03", ["A", "B"]) == "01:02:03  2 watched items dropped: A, B." &&
                LootAlarmSummary.Text("01:02:03", ["A", "B", "C"]) == "01:02:03  3 watched items dropped: A, B, C." &&
                LootAlarmSummary.Text("01:02:03", ["A", "B", "C", "D", "E"]) == "01:02:03  5 watched items dropped: A, B, C and 2 more." &&
                LootAlarmSummary.Line("01:02:03", "Warden's Mace", "Rare", "Every Warden's Mace") ==
                    "01:02:03  Warden's Mace (Rare). On your list as: Every Warden's Mace." &&
                LootAlarmSummary.Line("01:02:03", "Scrap", "", "Scrap, any suffix") == "01:02:03  Scrap. On your list as: Scrap, any suffix.",
            "the line at the top names the one item that dropped, or the first three of several and how many more, and each alarm has a line with its rarity and its entry");
        const string plainSword = "records/items/gearweapons/swords1h/a01_sword.dbr", rarePrefix = "records/items/lootaffixes/prefix/b_rare_01.dbr",
            magicSuffix = "records/items/lootaffixes/suffix/a_magic_01.dbr";
        var ranked = new LootWatchIndex([], catalogue.Append(Item("Plain Sword", plainSword, "Common")),
            affixes.Append(new AffixCatalogRecord(rarePrefix, "LootRandomizer", "Thunderstruck", 0, "Rare", new()))
                .Append(new AffixCatalogRecord(magicSuffix, "LootRandomizer", "of Kings", 0, "Magic", new())));
        require(ranked.Rarity(Plain(plainSword)) == "Common" && ranked.Rarity(new LootDrop(plainSword, aggressiveA, "")) == "Magical" &&
                ranked.Rarity(new LootDrop(plainSword, "", magicSuffix)) == "Magical" &&
                ranked.Rarity(new LootDrop(plainSword, rarePrefix, magicSuffix)) == "Rare" &&
                ranked.Rarity(new LootDrop(plainSword, table, "")) == "Common" && ranked.Rarity(new LootDrop(plainSword, unknownAffix, "")) == "Common" &&
                ranked.Rarity(Plain(maceB)) == "Rare" && ranked.Rarity(new LootDrop(maceB, aggressiveB, alacrity3)) == "Rare" &&
                ranked.Rarity(Plain("records/items/questitems/scrapmetal.dbr")) == "Quest" &&
                ranked.Rarity(Plain("records/items/misc/not_in_catalogue.dbr")) == "" &&
                ranked.Rarity(new LootDrop("records/items/misc/not_in_catalogue.dbr", rarePrefix, "")) == "Rare",
            "a drop's rarity is the highest of its item, prefix and suffix, and an unknown or unranked word never hides a ranked one");

        // The alarm's sound is made in memory: a PCM wave of about a second that starts and ends in silence.
        var wave = LootAlarmSound.CreateWave();
        var text = System.Text.Encoding.ASCII;
        var dataBytes = BitConverter.ToInt32(wave, 40);
        var samples = Enumerable.Range(0, dataBytes / 2).Select(i => (int)BitConverter.ToInt16(wave, 44 + 2 * i)).ToArray();
        require(text.GetString(wave, 0, 4) == "RIFF" && text.GetString(wave, 8, 8) == "WAVEfmt " && text.GetString(wave, 36, 4) == "data" &&
                BitConverter.ToInt32(wave, 4) == wave.Length - 8 && BitConverter.ToInt32(wave, 16) == 16 &&
                BitConverter.ToInt16(wave, 20) == 1 && BitConverter.ToInt16(wave, 22) == 1 &&
                BitConverter.ToInt32(wave, 24) == LootAlarmSound.SampleRate && BitConverter.ToInt32(wave, 28) == LootAlarmSound.SampleRate * 2 &&
                BitConverter.ToInt16(wave, 32) == 2 && BitConverter.ToInt16(wave, 34) == 16 && dataBytes == wave.Length - 44,
            "the loot alarm sound is a well-formed 16-bit mono PCM wave");
        var peak = samples.Max(sample => Math.Abs(sample));
        require(samples.Length is > LootAlarmSound.SampleRate / 2 and < LootAlarmSound.SampleRate * 2 &&
                peak is > 12000 and <= short.MaxValue && samples[0] == 0 && samples[^1] == 0 &&
                samples.Take(LootAlarmSound.SampleRate / 10).Any(sample => Math.Abs(sample) > 8000),
            "the loot alarm sound lasts about a second, is clearly audible, never clips and starts without a click");

        var bridgeDir = Path.Combine(root, "src", "GrimDawnBridge");
        var watch = File.ReadAllText(Path.Combine(bridgeDir, "LootWatch.h"));
        var state = File.ReadAllText(Path.Combine(bridgeDir, "LootWatchState.h"));
        var bridge = File.ReadAllText(Path.Combine(bridgeDir, "Bridge.cpp"));
        static string Section(string source, string start, string end) => source.Split(start, 2)[1].Split(end, 2)[0];

        // The values come from the 1.3.1.2 Game.dll itself. Changing one means reading the game file again.
        require(watch.Contains("if (SupportedBuilds::Game(game) != SupportedBuilds::Build::V1312) return;", StringComparison.Ordinal) &&
                watch.Contains("!Fingerprint(game, create, 0x30F740, 0x2AE, 0x7B658E50B1450F0CULL)", StringComparison.Ordinal) &&
                watch.Contains("!Fingerprint(game, fromDescription, 0x323B40, 0xE1, 0x03AF880043D285E7ULL)", StringComparison.Ordinal) &&
                watch.Contains("!Fingerprint(game, prepare, 0x33BC60, 0x105C, 0x977D44B396853655ULL)", StringComparison.Ordinal) &&
                watch.Contains("if (!Starts(description, { 0x48, 0x8B, 0xC2, 0x48, 0x8D, 0x91, 0x38, 0x05, 0x00, 0x00, 0x48, 0x8B, 0xC8, 0xE9 })) return;", StringComparison.Ordinal) &&
                watch.Contains("reinterpret_cast<const unsigned char*>(game) + 0x75E438 || table[8] != create) return;", StringComparison.Ordinal) &&
                watch.Contains("if (!target || target != reinterpret_cast<const unsigned char*>(module) + rva) return false;", StringComparison.Ordinal) &&
                watch.Contains("?CreateItem@GameEngineInboundInterface@GAME@@UEAAXIAEBVWorldCoords@2@AEBUItemReplicaInfo@2@PEAV?$basic_string@GU?$char_traits@G@std@@V?$allocator@G@2@@std@@@Z", StringComparison.Ordinal),
            "the loot watch switches on only for the audited 1.3.1.2 Game.dll whose create-item code matches in place and in code");
        require(watch.Contains("sizeof(GameText) == 0x20 && offsetof(GameText, length) == 0x10 && offsetof(GameText, capacity) == 0x18", StringComparison.Ordinal) &&
                watch.Contains("offsetof(ItemDescription, record) == 0x08 && offsetof(ItemDescription, prefix) == 0x28 && offsetof(ItemDescription, suffix) == 0x48", StringComparison.Ordinal) &&
                watch.Contains("const char* const characters = capacity >= 16 ? text.remote : text.local;", StringComparison.Ordinal) &&
                watch.Contains("if (capacity < length) { name[0] = '\\0'; return false; }", StringComparison.Ordinal) &&
                Section(watch, "inline bool ReadDrop(", "\n    }\n") is var read &&
                read.Contains("__except (EXCEPTION_EXECUTE_HANDLER) { return false; }", StringComparison.Ordinal) &&
                read.Contains("ReadText(description->record, drop.item, false) && ReadText(description->prefix, drop.prefix, true) &&", StringComparison.Ordinal) &&
                read.Contains("ReadText(description->suffix, drop.suffix, true);", StringComparison.Ordinal),
            "the three record names are read where the game's own code reads them, all or nothing, with lengths checked and a fault caught");

        // What "it only listens" rests on.
        var hook = Section(watch, "inline void __fastcall CreateItemHook(", "\n    }\n");
        require(hook.Contains("void* self, unsigned character, const void* coords, const void* item, void* text)", StringComparison.Ordinal) &&
                hook.Contains("if (character == 0 && item && on.load(std::memory_order_acquire)) Note(item);", StringComparison.Ordinal) &&
                hook.TrimEnd().EndsWith("originalCreateItem(self, character, coords, item, text);", StringComparison.Ordinal) &&
                !hook.Contains("SRWLock", StringComparison.Ordinal) && Regex.Matches(watch, "MH_CreateHook").Count == 1,
            "the one hook passes all five arguments on unchanged, notes only items put into the world and holds no lock while the game runs");
        require(!new[] { "memset", "memcpy", "memmove", "WriteProcessMemory", "VirtualProtect", "CreateFile", "fopen", "const_cast" }
                    .Any(call => watch.Contains(call, StringComparison.Ordinal)) &&
                Section(watch, "inline void Note(const void* item)", "\n    }\n") is var note &&
                note.IndexOf("ReadDrop(item, drop)", StringComparison.Ordinal) is var readAt && readAt >= 0 &&
                readAt < note.IndexOf("AcquireSRWLockExclusive(&lock);", StringComparison.Ordinal) &&
                note.IndexOf("AcquireSRWLockExclusive(&lock);", StringComparison.Ordinal) < note.IndexOf("ring.Add(drop);", StringComparison.Ordinal) &&
                note.IndexOf("ring.Add(drop);", StringComparison.Ordinal) < note.IndexOf("ReleaseSRWLockExclusive(&lock);", StringComparison.Ordinal),
            "the loot watch writes nothing into the game: it copies names into its own ring and keeps no pointer");
        require(state.Contains("constexpr size_t MaxName = 160;", StringComparison.Ordinal) && LootPoll.MaxRecordLength == 159 &&
                state.Contains("if (c < 32 || c > 126 || c == '|') { name[0] = '\\0'; return false; }", StringComparison.Ordinal) &&
                state.Contains("if (i >= 19 || digits[i] < '0' || digits[i] > '9')", StringComparison.Ordinal),
            "bridge and app agree on the longest record name, and names and numbers are checked before use");

        var shutdown = Section(bridge, "if (strcmp(line, \"SHUTDOWN\") == 0)", "g_shutdownRequested = true;");
        var serve = Section(bridge, "void ServeClient(HANDLE pipe)", "DWORD WINAPI PipeThread");
        require(shutdown.Contains("LootWatch::Set(false);", StringComparison.Ordinal) &&
                Regex.Matches(serve, Regex.Escape("LootWatch::Set(false);")).Count == 2 &&
                serve.IndexOf("LootWatch::Set(false);", StringComparison.Ordinal) < serve.IndexOf("ReadFile(", StringComparison.Ordinal) &&
                serve.LastIndexOf("LootWatch::Set(false);", StringComparison.Ordinal) > serve.IndexOf("ReadFile(", StringComparison.Ordinal),
            "the loot watch ends when a companion connects, when it disconnects and before the bridge unloads");
        var command = Section(bridge, "if (strncmp(line, \"LOOT\\t\", 5) == 0)", "\n        }\n");
        require(bridge.Contains("if (LootWatch::available) strcat_s(capabilities, \"," + LootWatchStatus.Capability + "\");", StringComparison.Ordinal) &&
                command.Contains("if (!LootWatch::available) { Reply(pipe, \"ERROR LOOT_WATCH_UNAVAILABLE\"); return; }", StringComparison.Ordinal) &&
                command.Contains("std::array<char, kResponseSize> response{};", StringComparison.Ordinal) &&
                command.Contains("LootWatch::Command(line + 5, response.data(), response.size());", StringComparison.Ordinal) &&
                !command.Contains("SubmitAndWait", StringComparison.Ordinal) &&
                bridge.Contains("LootWatch::Initialize(game);", StringComparison.Ordinal),
            "the bridge announces the loot watch only when it is available and answers its commands without the game thread");

        var appDir = Path.Combine(root, "src", "GrimDawnCompanion.App");
        var window = File.ReadAllText(Path.Combine(appDir, "MainWindow.xaml.cs"));
        var page = File.ReadAllText(Path.Combine(appDir, "MainWindow.LootAlarm.cs"));
        XNamespace presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
        var markup = XDocument.Load(Path.Combine(appDir, "MainWindow.xaml"));
        XElement Named(string name) => markup.Descendants().Single(element => (string?)element.Attribute(xaml + "Name") == name);
        var alarmPage = Named("LootAlarmPage");
        var box = Named("LootAlarmBox");
        require(alarmPage.Name == presentation + "Grid" && (string?)alarmPage.Attribute("Visibility") == "Collapsed" &&
                box.Ancestors().Contains(alarmPage) && (string?)box.Attribute("Click") == "ToggleLootAlarm" &&
                box.Attribute("Checked") is null && box.Attribute("Unchecked") is null &&
                new[] { "LootAlarmStatusText", "LootDropsText", "LootLastAlarmText", "LootRecentAlarmsText", "LootAlarmTestButton", "LootWatchRemoveButton", "LootWatchClearButton" }
                    .All(name => Named(name).Ancestors().Contains(alarmPage)) &&
                (string?)Named("LootAlarmTestButton").Attribute("Click") == "TestLootAlarmSound" &&
                alarmPage.Descendants(presentation + "DataGrid").Select(grid => (string?)grid.Attribute("ItemsSource"))
                    .SequenceEqual(new[] { "{Binding LootWatchItems}", "{Binding LootDrops}" }) &&
                alarmPage.ToString().Contains("changes nothing in the game or in your save", StringComparison.Ordinal),
            "the Loot Alarm page holds the switch, the list, the drops seen and a sound test, and says that it only listens");
        var lastAlarm = Named("LootLastAlarmText");
        var recentAlarms = Named("LootRecentAlarmsText");
        require((string?)lastAlarm.Attribute("Visibility") == "Collapsed" && (string?)lastAlarm.Attribute("Foreground") == "{StaticResource Accent}" &&
                lastAlarm.Attribute("FontSize") is null && (string?)lastAlarm.Attribute("TextWrapping") == "Wrap" &&
                (string?)recentAlarms.Attribute("Visibility") == "Collapsed" && (string?)recentAlarms.Attribute("TextWrapping") == "Wrap" &&
                lastAlarm.Parent == box.Parent && lastAlarm.Parent!.Name == presentation + "StackPanel" &&
                lastAlarm.Parent.Parent!.Name == presentation + "ScrollViewer" &&
                lastAlarm.ElementsBeforeSelf().Select(element => (string?)element.Attribute("Text")).SequenceEqual(new[] { "Loot Alarm" }) &&
                lastAlarm.ElementsAfterSelf().First() == recentAlarms && recentAlarms.ElementsAfterSelf().Contains(box),
            "what the alarm rang for is at the top of the page's side card, which scrolls: a line in the accent colour and the latest alarms under it, both hidden until the first alarm");
        var watchButton = Named("LootWatchButton");
        var alarmNav = Named("LootAlarmNav");
        require(watchButton.Ancestors().Contains(Named("CatalogPage")) && (string?)watchButton.Attribute("Click") == "ToggleLootWatch" &&
                (string?)watchButton.Attribute("Content") == "Watch For This Drop" &&
                ((string?)Named("LootWatchHintText").Attribute("Text"))!.Contains("None means any", StringComparison.Ordinal) &&
                alarmPage.Descendants(presentation + "DataGrid").First().Descendants(presentation + "DataGridTextColumn")
                    .Select(column => (string?)column.Attribute("Header")).SequenceEqual(new[] { "ITEM", "PREFIX", "SUFFIX", "RARITY", "VERSIONS" }) &&
                (string?)alarmNav.Attribute("Click") == "ShowLootAlarm" &&
                (string?)alarmNav.ElementsBeforeSelf().Last().Attribute(xaml + "Name") == "NavigationNav" &&
                window.Contains("{ CatalogPage, NavigationPage, LootAlarmPage, UtilitiesPage, CompatibilityPage, SettingsPage }", StringComparison.Ordinal) &&
                window.Contains("{ CatalogNav, NavigationNav, LootAlarmNav, UtilitiesNav, CompatibilityNav, SettingsNav }", StringComparison.Ordinal),
            "an item is put on the list from the Item Catalog, and the Loot Alarm has its own page in the sidebar");
        var settings = window.Split("internal sealed class AppSettings", 2)[1];
        require(settings.Contains("public bool LootAlarm { get; set; } = true;\n", StringComparison.Ordinal) &&
                settings.Contains("public List<LootWatchEntry> LootWatchItems { get; set; } = [];\n", StringComparison.Ordinal) &&
                window.Contains("StartMapRevealUi();\n            StartLootAlarmUi();", StringComparison.Ordinal) &&
                Regex.Matches(window, Regex.Escape("SuspendLootAlarmUi();")).Count == 2 &&
                Regex.Matches(window, Regex.Escape("RefreshLootWatchList();")).Count == 2 &&
                window.Contains("ApplyLootAlarmSettings();", StringComparison.Ordinal),
            "the list and the switch are saved, the list follows the catalogue, and the watch starts after connecting and stops on disconnect and on close");
        require(Regex.Matches(page, Regex.Escape("_bridge.SetLootWatchAsync(")).Count == 1 &&
                Regex.Matches(page, Regex.Escape("_bridge.PollLootAsync(_lootCursor, ")).Count == 1 &&
                page.Contains("var wanted = _viewModel.IsConnected && _bridge.SupportsLootWatch && !_shutdownStarted &&\n" +
                              "                    _settings.LootAlarm && _settings.LootWatchItems.Count > 0;", StringComparison.Ordinal) &&
                page.Contains("_lootCursor = status.Newest;", StringComparison.Ordinal) &&
                page.Contains("_lootCursor = poll.Last;", StringComparison.Ordinal) &&
                page.Contains("_viewModel.IsConnected && !_bridge.SupportsLootWatch ? LootAlarmUnavailableText :", StringComparison.Ordinal),
            "the app asks the bridge to listen only while it is connected with a ticked box and a non-empty list, and reads drops by number");
        var poll = Section(page, "private async void PollLoot(", "\n    }\n");
        require(Regex.Matches(poll, Regex.Escape("PlayLootAlarm();")).Count == 1 &&
                poll.IndexOf("foreach (var drop in poll.Drops)", StringComparison.Ordinal) is var loop && loop >= 0 &&
                loop < poll.IndexOf("PlayLootAlarm();", StringComparison.Ordinal) &&
                poll.Contains("var entry = _lootIndex.Match(drop);", StringComparison.Ordinal) &&
                poll.Contains("if (entry is null) continue;", StringComparison.Ordinal) &&
                poll.Contains("lines.Add(LootAlarmSummary.Line(time, name, _lootIndex.Rarity(drop), _lootIndex.AskedFor(_lootIndex.Narrowest(drop) ?? entry)));", StringComparison.Ordinal) &&
                Regex.Matches(poll, Regex.Escape("ShowLootAlarms(time, names, lines);")).Count == 1 &&
                poll.IndexOf("PlayLootAlarm();", StringComparison.Ordinal) < poll.IndexOf("ShowLootAlarms(time, names, lines);", StringComparison.Ordinal) &&
                page.Contains("if (!Monitor.TryEnter(LootAlarmSoundLock)) return;", StringComparison.Ordinal) &&
                page.Contains("new SoundPlayer(stream)", StringComparison.Ordinal) &&
                Section(page, "private static void PlayLootAlarm()", "\n    }\n").Contains("_ = Task.Run(() =>", StringComparison.Ordinal),
            "a burst of drops sounds one alarm, played off the window's thread and never twice at once");
        var showAlarms = Section(page, "private void ShowLootAlarms(", "\n    }\n");
        var startUi = Section(page, "private void StartLootAlarmUi()", "\n    }\n");
        require(showAlarms.Contains("foreach (var line in lines) _lootAlarmLines.Insert(0, line);", StringComparison.Ordinal) &&
                showAlarms.Contains("if (_lootAlarmLines.Count > LootAlarmLineLimit)", StringComparison.Ordinal) &&
                showAlarms.Contains("LootLastAlarmText.Text = LootAlarmSummary.Text(time, names);", StringComparison.Ordinal) &&
                showAlarms.Contains("LootRecentAlarmsText.Text = string.Join(\"\\n\", _lootAlarmLines);", StringComparison.Ordinal) &&
                showAlarms.Contains("LootLastAlarmText.Visibility = LootRecentAlarmsText.Visibility = Visibility.Visible;", StringComparison.Ordinal) &&
                !showAlarms.Contains("Selected", StringComparison.Ordinal) && !poll.Contains("SelectedLootWatch", StringComparison.Ordinal) &&
                page.Contains("private const int LootAlarmLineLimit = 8;", StringComparison.Ordinal) &&
                startUi.Contains("_lootAlarmLines.Clear();", StringComparison.Ordinal) &&
                startUi.Contains("LootLastAlarmText.Visibility = LootRecentAlarmsText.Visibility = Visibility.Collapsed;", StringComparison.Ordinal),
            "an alarm names what dropped at the top, keeps the latest eight under it, newest first, selects nothing, and a new connection starts with none");
        var toggle = Section(page, "private async void ToggleLootWatch(", "\n    }\n");
        require(toggle.Contains("_lootIndex.Find(item.RecordPath, prefix.RecordPath, suffix.RecordPath)", StringComparison.Ordinal) &&
                toggle.Contains("Prefix = prefix.RecordPath.Length == 0 ? null : new LootWatchAffix(", StringComparison.Ordinal) &&
                toggle.Contains("Suffix = suffix.RecordPath.Length == 0 ? null : new LootWatchAffix(", StringComparison.Ordinal) &&
                page.Contains("nameof(MainViewModel.SelectedPrefix) or nameof(MainViewModel.SelectedSuffix)", StringComparison.Ordinal) &&
                page.Contains("new LootWatchIndex(_settings.LootWatchItems, _document?.Items ?? [], _document?.AffixRecords)", StringComparison.Ordinal),
            "the catalogue page's Prefix and Suffix narrow a watch entry, and left on None they do not");
    }
}
