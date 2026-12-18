#include <windows.h>
#include <MinHook.h>
#include <atomic>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <limits>
#include <string>
#include <thread>
#include <vector>
// Runs the real hook, pass and command code of the live nearby list against a fake game: monsters and an
// engine with fields of the test's own, and stand-ins for the game's functions. No game or game DLL is involved.
#include "LiveNearby.h"
using namespace LiveNearby;

// A region as WorldVec3::GetWorldPosition reads it: three whole numbers at +0x3C.
struct alignas(8) FakeRegion { unsigned char unused[0x3C]; int x, y, z; unsigned char tail[0x118 - 0x48]{}; };
static_assert(offsetof(FakeRegion, x) == 0x3C && offsetof(FakeRegion, z) == 0x44, "the fake region has its offset where the game reads it");
struct FakeMonster
{
    const void* table = nullptr;
    unsigned id = 0, rank = 0, life = 2;
    bool alive = true;
    const FakeRegion* region = nullptr;
    float x = 0, y = 0, z = 0;
    const char* name = nullptr;
    unsigned char extra[0x138]{};
};
struct FakeEngine
{
    bool loading = false;
    FakeMonster* player = nullptr;
    unsigned playerId = 0;
};

// One call of the game's function, as the fake saw it, with the number of threads the bridge counted inside.
struct Call { void* self; void* entries; int inside; };
std::vector<Call> calls;
// While `hold` is set the game's function does not return, and says in `entered` that it was reached.
std::atomic<bool> hold{false}, entered{false};
// How often the fake game was asked about a monster. The classification is what the hook asks first.
int reads = 0;
void __fastcall FakeAppend(void* self, void* entries)
{
    if (hold.load()) { entered = true; while (hold.load()) Sleep(1); return; }
    calls.push_back({ self, entries, inside.load() });
}
unsigned __fastcall FakeId(const void* self) { ++reads; return static_cast<const FakeMonster*>(self)->id; }
unsigned __fastcall FakeRank(const void* self) { ++reads; return static_cast<const FakeMonster*>(self)->rank; }
unsigned __fastcall FakeLife(const void* self) { ++reads; return static_cast<const FakeMonster*>(self)->life; }
bool __fastcall FakeAlive(const void* self) { ++reads; return static_cast<const FakeMonster*>(self)->alive; }
const char* __fastcall FakeName(const void* self) { ++reads; return static_cast<const FakeMonster*>(self)->name; }
// Like Entity::GetCoords: the region, then the place inside it at +8, +0xC and +0x10.
void* __fastcall FakeCoords(const void* self, void* result)
{
    const auto monster = static_cast<const FakeMonster*>(self);
    const auto bytes = static_cast<unsigned char*>(result);
    std::memcpy(bytes, &monster->region, sizeof monster->region);
    std::memcpy(bytes + 0x08, &monster->x, 4); std::memcpy(bytes + 0x0C, &monster->y, 4); std::memcpy(bytes + 0x10, &monster->z, 4);
    return result;
}
// Like WorldVec3::GetWorldPosition: reads the region without asking whether there is one.
float* __fastcall FakePosition(const void* self, float* result)
{
    const auto bytes = static_cast<const unsigned char*>(self);
    const FakeRegion* region = nullptr;
    float local[3];
    std::memcpy(&region, bytes, sizeof region);
    std::memcpy(local, bytes + 0x08, sizeof local);
    result[0] = static_cast<float>(region->x) + local[0];
    result[1] = static_cast<float>(region->y) + local[1];
    result[2] = static_cast<float>(region->z) + local[2];
    return result;
}
// Like GameEngine::GetMainPlayer: no player while the player id is 0.
void* __fastcall FakeMainPlayer(void* engine) { const auto e = static_cast<FakeEngine*>(engine); return e->playerId ? e->player : nullptr; }
unsigned __fastcall FakePlayerId(void* engine) { return static_cast<FakeEngine*>(engine)->playerId; }
bool __fastcall FakeLoading(void* engine) { return static_cast<FakeEngine*>(engine)->loading; }

void Check(bool condition, const char* label)
{
    if (!condition) { std::fprintf(stderr, "FAIL %s\n", label); std::exit(1); }
    std::printf("PASS %s\n", label);
}
std::string Ask(const char* command)
{
    char response[8192];
    Command(command, response, sizeof response);
    return response;
}
// The age a reply states, in milliseconds.
unsigned long long Age(const std::string& reply)
{
    unsigned long long sample = 0, age = 0;
    return std::sscanf(reply.c_str(), "OK LIVE_NEARBY %llu %llu", &sample, &age) == 2 ? age : ~0ULL;
}
// A reply without its second and third number, the age and the time taken, which the test cannot foresee.
std::string Steady(const std::string& reply)
{
    size_t at = 0;
    for (int spaces = 0; at < reply.size() && spaces < 3; ++at) if (reply[at] == ' ') ++spaces;
    size_t end = at;
    for (int spaces = 0; end < reply.size() && spaces < 2; ++end) if (reply[end] == ' ') ++spaces;
    return end > at ? reply.substr(0, at) + reply.substr(end) : reply;
}
int entries = 0;
// One map pass of the game: the bridge's marks around the calls the game makes for its monsters.
void RunPass(std::vector<FakeMonster*> monsters)
{
    BeginPass();
    for (FakeMonster* monster : monsters) AppendHook(monster, &entries);
    EndPass();
}
FakeMonster Monster(unsigned id, unsigned rank, const FakeRegion* region, float x, float z, const char* name)
{
    FakeMonster monster;
    monster.id = id; monster.rank = rank; monster.region = region; monster.x = x; monster.y = 0.5f; monster.z = z; monster.name = name;
    return monster;
}
int main()
{
    FakeRegion region{}; region.x = 1000; region.y = 10; region.z = -2000;
    FakeMonster hero = Monster(501, 2, &region, 30, 40, "Records\\Creatures\\Enemies\\Hero\\Hero_A.dbr");

    // Before the bridge has verified the game.
    Check(Ask("NEARBY") == "ERROR LIVE_NEARBY_UNAVAILABLE" && Ask("ANYTHING") == "ERROR LIVE_NEARBY_UNAVAILABLE" && requestedAt.load() == 0,
        "the list cannot be asked for while the bridge has not verified the game, and such a request buys nothing");
    Verify(GetModuleHandleW(nullptr), GetModuleHandleW(nullptr));
    Initialize(true);
    Check(!verified && !available.load() && !originalAppend && !classification, "a module that is not the game's 1.3.1.2 files is left alone");

    // The checks that guard the hook: the right place and the exact code.
    const unsigned char code[] = { 0x8B, 0x41, 0x2C, 0xC3 };
    unsigned long long hash = 14695981039346656037ULL;
    for (unsigned char byte : code) hash = (hash ^ byte) * 1099511628211ULL;
    const auto module = reinterpret_cast<HMODULE>(const_cast<unsigned char*>(code));
    Check(Fingerprint(module, code, 0, sizeof code, hash) && !Fingerprint(module, code, 0, sizeof code, hash ^ 1) &&
        !Fingerprint(module, code + 1, 0, sizeof code - 1, hash) && !Fingerprint(module, nullptr, 0, sizeof code, hash),
        "the code check accepts only the stated place and the exact bytes");
    Check(Starts(code, { 0x8B, 0x41, 0x2C, 0xC3 }) && !Starts(code, { 0x8B, 0x41, 0x2D }) && !Starts(nullptr, { 0x8B }),
        "the check of a function's first bytes accepts only those bytes");

    // The fake game takes the place of the game's functions.
    FakeMonster playerCharacter = Monster(9080, 0, &region, 0, 0, "records/creatures/pc/malepc01.dbr");
    FakeEngine engine; engine.player = &playerCharacter; engine.playerId = 9080;
    void* enginePointer = &engine;
    originalAppend = &FakeAppend; objectId = &FakeId; classification = &FakeRank; lifeState = &FakeLife; isAlive = &FakeAlive;
    objectName = &FakeName; coordsOf = &FakeCoords; worldPosition = &FakePosition;
    gameEngine = &enginePointer; mainPlayer = &FakeMainPlayer; playerId = &FakePlayerId; isLoading = &FakeLoading;
    LARGE_INTEGER frequency{};
    QueryPerformanceFrequency(&frequency);
    // The test's clock runs a thousand times slower than the real one, so that two passes of the test
    // always start within one burst. A burst ends in the test when the test closes it.
    ticksPerSecond = frequency.QuadPart * 1000;

    AppendHook(&hero, &entries);
    RunPass({ &hero });
    Check(calls.size() == 2 && calls[0].self == &hero && calls[0].entries == &entries && reads == 0 && board.Sample() == 0,
        "while the list is not available the game's function gets both arguments unchanged and nothing is read");
    verified = true;
    Initialize(false);
    Check(!available.load(), "without the marks of a map pass the list stays unavailable");
    Initialize(true);
    Check(!available.load(), "a hook that cannot be put in leaves the list unavailable");
    available = true;

    // Nothing is read without a request.
    calls.clear();
    RunPass({ &hero });
    AppendHook(&hero, &entries);
    Check(calls.size() == 2 && reads == 0 && board.Sample() == 0 && passThread.load() == 0,
        "without a request a map pass is not read, and the game's function still runs for every monster");
    Check(Ask("") == "ERROR INVALID_LIVE_COMMAND" && Ask("NEARBY\t1") == "ERROR INVALID_LIVE_COMMAND" && requestedAt.load() == 0,
        "an unknown command is refused and buys nothing");
    Check(Ask("NEARBY") == "OK LIVE_NEARBY WAITING" && requestedAt.load() != 0, "the first request finds no pass yet, and buys the next burst");
    AppendHook(&hero, &entries);
    Check(reads == 0 && requestedAt.load() != 0, "a monster the game asks outside a map pass is not read, and the request keeps waiting");

    // One pass with one monster of every kind.
    FakeMonster common = Monster(502, 0, &region, 1, 1, "records/creatures/enemies/zombie_01.dbr");
    FakeMonster champion = Monster(503, 1, &region, 2, 2, "records/creatures/enemies/zombie_champion.dbr");
    FakeMonster deadBoss = Monster(504, 3, &region, -3, 4, "records/creatures/enemies/boss&quest/boss_b.dbr");
    deadBoss.life = 3; deadBoss.alive = false;
    FakeMonster questBoss = Monster(505, 4, &region, 60, -80, "records/creatures/enemies/boss&quest/quest_c.dbr");
    FakeMonster farBoss = Monster(506, 5, &region, 60, 80.5f, "records/creatures/enemies/boss&quest/far_d.dbr");
    FakeMonster pooled = Monster(507, 4, nullptr, 0, 0, "records/creatures/enemies/boss&quest/pooled_e.dbr");
    FakeMonster badName = Monster(508, 2, &region, 5, 5, "records/creatures/enemies/hero/a,b.dbr");
    FakeMonster noName = Monster(509, 2, &region, 5, 5, nullptr);
    FakeMonster noId = Monster(0, 2, &region, 5, 5, "records/creatures/enemies/hero/noid.dbr");
    FakeMonster lost = Monster(510, 2, &region, 5, 5, "records/creatures/enemies/hero/lost.dbr");
    lost.x = std::numeric_limits<float>::infinity();
    FakeMonster strange = Monster(511, 6, &region, 1, 1, "records/creatures/enemies/strange.dbr");
    FakeMonster shapeless = Monster(513, 2, &region, 5, 5, "creatures/enemies/hero/norecords.dbr");
    FakeMonster twin = Monster(9080, 2, &region, 5, 5, "records/creatures/enemies/hero/twin.dbr");
    const std::vector<FakeMonster*> everyone = { &common, &hero, &champion, &deadBoss, &questBoss, &farBoss, &pooled, &badName, &noName, &noId, &lost, &strange,
        &shapeless, &twin, &hero };
    std::vector<std::vector<unsigned char>> before;
    for (const FakeMonster* monster : everyone)
    {
        const auto bytes = reinterpret_cast<const unsigned char*>(monster);
        before.emplace_back(bytes, bytes + sizeof(FakeMonster));
    }
    calls.clear();
    RunPass(everyone);
    bool unchanged = calls.size() == everyone.size();
    for (size_t i = 0; unchanged && i < everyone.size(); ++i)
        unchanged = calls[i].self == everyone[i] && calls[i].entries == &entries && calls[i].inside == 1 &&
            std::memcmp(before[i].data(), everyone[i], sizeof(FakeMonster)) == 0;
    Check(unchanged && inside.load() == 0, "in a pass that is read the game's function still gets every call unchanged, no monster is changed, "
        "and the bridge counts the thread as inside for exactly as long as the game's function runs");
    Check(passThread.load() == 0 && requestedAt.load() == 0 && board.Sample() == 1, "the pass used up the request and was reported under the next number");
    // The player stands at 1000, 10.5, -2000. The hero is 50 away, the quest boss 100, the far boss just beyond.
    Check(Steady(Ask("NEARBY")) == "OK LIVE_NEARBY 1 9080 1000 10.5 -2000 15 7 0 3"
            "\t505,4,2,1,1060,10.5,-2080,records/creatures/enemies/boss&quest/quest_c.dbr"
            "\t501,2,2,1,1030,10.5,-1960,records/creatures/enemies/hero/hero_a.dbr"
            "\t504,3,3,0,997,10.5,-1996,records/creatures/enemies/boss&quest/boss_b.dbr",
        "the reply lists the boss-like monsters in range once each, with the game's own life state and living flag, in world coordinates; "
        "it counts every monster handed over and the seven boss-like ones that could not be read: no region, a name with a comma, no name, "
        "no id, no finite place, a name that is not a record, and the id of the player");

    // The burst the request bought goes on for the passes of the same frame, and then ends.
    hero.x = 31;
    RunPass({ &hero, &common });
    Check(board.Sample() == 1 && board.Shown().considered == 15, "a narrower pass of the same burst is read but does not replace the wider one");
    RunPass(everyone);
    Check(board.Sample() == 2 && Steady(Ask("NEARBY")).rfind("OK LIVE_NEARBY 2 9080 1000 10.5 -2000 15 7 0 3\t505,", 0) == 0 &&
        Ask("NEARBY").find("\t501,2,2,1,1031,10.5,-1960,") != std::string::npos, "a pass of the same burst that is as wide replaces it, with what the monsters are now");
    burst.Close();
    requestedAt = 0;
    reads = 0;
    RunPass(everyone);
    Check(reads == 0 && board.Sample() == 2, "after the burst has ended a pass is not read until the next request");
    requestedAt = GetTickCount64() - FreshFor - 100;
    RunPass(everyone);
    Check(reads == 0 && board.Sample() == 2 && requestedAt.load() == 0, "a request that waited too long for a map pass buys nothing and is dropped");

    // A pass inside a pass, and a pass on another thread while one is being read.
    Ask("NEARBY");
    BeginPass();
    AppendHook(&hero, &entries);
    BeginPass();
    AppendHook(&questBoss, &entries);
    EndPass();
    Check(board.Sample() == 2 && passThread.load() == GetCurrentThreadId(), "a pass inside a pass does not end the outer one");
    std::thread([&] { RunPass({ &deadBoss, &farBoss }); AppendHook(&deadBoss, &entries); }).join();
    AppendHook(&common, &entries);
    EndPass();
    Check(board.Sample() == 3 && passThread.load() == 0 && Steady(Ask("NEARBY")).rfind("OK LIVE_NEARBY 3 9080 1000 10.5 -2000 3 0 0 2\t505,", 0) == 0,
        "the outer pass is reported with the monsters of both, and what another thread's pass brought meanwhile is not mixed in");

    // No playable character.
    const auto idle = [&](const char* label)
    {
        burst.Close();
        Ask("NEARBY");
        reads = 0;
        RunPass(everyone);
        Check(Ask("NEARBY") == "OK LIVE_NEARBY IDLE" && reads == 0, label);
    };
    engine.loading = true; idle("while the game is loading the reply is idle and no monster is read");
    engine.loading = false; engine.playerId = 0; idle("without a player id, as in the main menu, the reply is idle");
    engine.playerId = 9080; engine.player = nullptr; idle("without a main player the reply is idle");
    engine.player = &playerCharacter; playerCharacter.region = nullptr; idle("a player who is in no region is not a place to measure from");
    playerCharacter.region = &region; enginePointer = nullptr; idle("without a game engine the reply is idle");
    enginePointer = &engine;
    burst.Close();
    Ask("NEARBY");
    RunPass(everyone);
    Check(board.Sample() == 4 && Steady(Ask("NEARBY")).rfind("OK LIVE_NEARBY 4 9080 ", 0) == 0, "with a character again the list is back");

    // A pass that takes long is as old as its beginning.
    burst.Close();
    Ask("NEARBY");
    BeginPass();
    AppendHook(&hero, &entries);
    Sleep(80);
    EndPass();
    Check(board.Sample() == 5 && Age(Ask("NEARBY")) >= 60 && Age(Ask("NEARBY")) <= FreshFor, "a pass that took long is reported with the age of its beginning");

    // The bridge is about to take its hooks away.
    burst.Close();
    Ask("NEARBY");
    BeginPass();
    AppendHook(&hero, &entries);
    Ask("NEARBY");
    Stop();
    reads = 0;
    calls.clear();
    AppendHook(&questBoss, &entries);
    EndPass();
    Check(reads == 0 && calls.size() == 1 && board.Sample() == 5 && passThread.load() == 0 && requestedAt.load() == 0,
        "once the bridge is unloading nothing more is read, not even in a pass that had begun; that pass is not reported, and the waiting request is dropped");
    burst.Close();
    RunPass(everyone);
    Check(reads == 0 && board.Sample() == 5 && Ask("NEARBY") == "ERROR LIVE_NEARBY_UNAVAILABLE", "no later pass is read either, and the list is unavailable");

    // Unloading waits for every thread that is inside a hook, the game's function behind it included.
    Check(inside.load() == 0 && Finish(true, 1) && !Finish(false, 1),
        "with no thread inside, the bridge may unload once its hooks are off, and not while a hook could not be switched off");
    hold = true;
    std::thread blocked([&] { AppendHook(&hero, &entries); });
    while (!entered.load()) Sleep(1);
    Check(inside.load() == 1 && !Finish(true, 3), "while a thread is inside the game's function behind the hook, the bridge stays loaded");
    hold = false;
    blocked.join();
    Check(inside.load() == 0 && Finish(true, 3), "once that thread has left, the bridge may unload");
    {
        const Inside mapPass;
        Check(inside.load() == 1 && !Finish(true, 1), "a thread inside the bridge's hook of the map pass keeps the bridge loaded in the same way");
    }
    available = true;
    burst.Close();
    Ask("NEARBY");
    BeginPass();
    Check(passThread.load() == GetCurrentThreadId() && !Finish(true, 1), "and so does a map pass that is being read");
    EndPass();
    Check(Finish(true, 1) && board.Sample() == 6, "until it has ended");

    // Radar can buy its own pass without an open desktop list. This fake build has no regional walk.
    burst.Close();
    RadarSnapshot radar{};
    const auto enabled = GetTickCount64();
    TakeRadar(radar, enabled, enabled, 3, 200);
    Check(!radar.valid && requestedAt.load() && wideRequestedAt.load(), "enabling live radar requests the next wide pass");
    Sleep(30);
    RunPass({ &deadBoss, &hero, &farBoss });
    TakeRadar(radar, GetTickCount64(), enabled, 3, 200);
    Check(radar.valid && !radar.regional && radar.count == 1 && radar.rows[0].id == farBoss.id,
        "unverified regional walk leaves a current, range-filtered map fallback");
    TakeRadar(radar, GetTickCount64(), enabled, 3, 200, [](const Row&, size_t) { return false; });
    Check(radar.valid && !radar.count, "panning away clips the full map without invalidating the shared pass");
    TakeRadar(radar, GetTickCount64(), enabled, 3, 200);
    Check(radar.valid && radar.count == 1 && radar.rows[0].id == farBoss.id,
        "the minimap can still show the same target on its rim");
    Check(Ask("NEARBY\t200").find(" 3 MAP\t") != std::string::npos &&
        Ask("NEARBY").find("far_d.dbr") == std::string::npos, "a shared pass honors each wire request's own range");
    // The map reports no monsters. A placed boss 180 units away is visible only via the loaded tree.
    {
        alignas(8) unsigned char world[0xB8]{}, level[0x5390]{}, tree[0x18]{}, node[0x50]{};
        const void* index[]{ &region };
        auto put = [](void* base, size_t offset, const void* value)
        { std::memcpy(static_cast<unsigned char*>(base) + offset, &value, sizeof value); };
        int table = 0;
        FakeMonster distant = Monster(750, 3, &region, 180, 0, "records/creatures/enemies/distant.dbr");
        distant.table = &table;
        put(&distant, 0xD8, &region);
        put(&region, 0x30, world);
        put(&region, 0x68, level);
        put(world, 0xA8, index);
        put(world, 0xB0, index + 1);
        put(level, 8, &region);
        put(level, 0x10, tree);
        level[0x538C] = 1;
        put(tree, 0x10, node);
        put(node, 0x48, &distant);
        LiveRegions::monsterClass = &table;
        regionsAvailable = true;
        auto scan = [&]
        {
            lastScan = 0;
            burst.Close();
            Ask("NEARBY\t200");
            RunPass({});
            Snapshot(board, radar, GetTickCount64(), enabled, 3, 200);
        };
        scan();
        Check(radar.valid && radar.regional && radar.count == 1 && radar.rows[0].id == 750 &&
            Ask("NEARBY\t200").find(" 1 REGIONS\t750,") != std::string::npos &&
            Ask("NEARBY").find("distant.dbr") == std::string::npos, "loaded target visible to the wide minimap and wide list only");
        distant.alive = false;
        distant.life = 3;
        scan();
        Check(radar.valid && radar.regional && !radar.count &&
            Ask("NEARBY\t200").find("750,3,3,0,") != std::string::npos, "a corpse only reaches the diagnostic list");
        distant.alive = true;
        distant.life = 2;
        put(&distant, 0xD8, nullptr);
        scan();
        Check(radar.valid && radar.regional && !radar.count, "the unplaced copy of a former target cannot reappear");
        put(&distant, 0xD8, &region);
        put(node, 0x10, node);
        scan();
        Check(radar.valid && !radar.regional && !radar.count, "failed walk drops every scratch row and falls back to the map");
        put(node, 0x10, nullptr);
        scan();
        Check(!radar.regional && retry.delay == 2000, "successful map fallback continues during walk cooldown");
        retry.until = 0;
        scan();
        Check(radar.regional && radar.count == 1 && !retry.delay, "a healthy walk resets the cooldown");
        LiveRegions::monsterClass = nullptr;
        regionsAvailable = false;
        lastScan = 0;
        put(&region, 0x30, nullptr);
        put(&region, 0x68, nullptr);
    }
    const auto beforeFault = board.Sample();

    // A monster that cannot be read: the hook stops reading for good and says so.
    FakeMonster broken = Monster(512, 4, reinterpret_cast<const FakeRegion*>(static_cast<size_t>(8)), 1, 1, "records/creatures/enemies/boss&quest/broken.dbr");
    burst.Close();
    Ask("NEARBY");
    calls.clear();
    RunPass({ &hero, &broken, &questBoss });
    Check(calls.size() == 3 && calls[2].self == &questBoss && faulted.load() && !available.load() && passThread.load() == 0 && board.Sample() == beforeFault,
        "a fault while reading a monster ends the reading, the pass is not reported, and the game's function still runs for the monsters after it");
    Check(Ask("NEARBY") == "ERROR LIVE_NEARBY_FAULT" && Ask("X") == "ERROR LIVE_NEARBY_FAULT", "after a fault every request is told so");
    reads = 0;
    RunPass(everyone);
    Check(reads == 0 && board.Sample() == beforeFault, "and nothing is read any more");
    std::printf("live nearby runtime tests passed\n");
    return 0;
}
