#pragma once
#include "SupportedBuilds.h"
#include "LiveNearbyState.h"
#include "LiveRegions.h"
#include <atomic>
#include <cmath>
#include <initializer_list>

// Read-only list of the boss-like monsters that are really near the player, for the companion's
// Live Nearby page.
//
// The bridge asks the game for nothing here. Whenever Grim Dawn draws the corner minimap or the full
// map, GameEngine::GetDetailMapData asks the world for every entity in the map's view and calls each
// one's AppendDetailMapData, so that the entity can add its own map entry. For a monster that function
// is Monster::AppendDetailMapData. The hook below lets the game's function run and then, for the passes
// a request of the companion has bought, reads from the same monster through the game's own exported
// accessors: its id, classification, life state, position and record name. It changes nothing: no
// argument, no game object, no result, and it keeps no pointer into the game.
//
// At 100 units this reads only what the game's map pass supplies. A wider request may additionally
// read the loaded spatial trees on that same thread. No map pass means no sampling in either mode.
//
// Everything below was read from the Game.dll and Engine.dll of build 1.3.1.2 (V1312). No other build's
// files were available, so the feature stays off on every other build.
namespace LiveNearby
{
    // Monster::AppendDetailMapData: this, and the list of map entries the game is filling.
    using AppendFn = void(__fastcall*)(void* self, void* entries);
    using NumberFn = unsigned(__fastcall*)(const void* self);
    using FlagFn = bool(__fastcall*)(const void* self);
    using NameFn = const char*(__fastcall*)(const void* self);
    // Entity::GetCoords and WorldVec3::GetWorldPosition return an object: for a member function of the
    // game, RCX stays `this` and RDX is the place for the result.
    using CoordsFn = void*(__fastcall*)(const void* self, void* result);
    using PositionFn = float*(__fastcall*)(const void* self, float* result);
    using PlayerFn = void*(__fastcall*)(void* engine);
    using EngineNumberFn = unsigned(__fastcall*)(void* engine);
    using EngineFlagFn = bool(__fastcall*)(void* engine);

    inline AppendFn originalAppend = nullptr;
    inline NumberFn objectId = nullptr, classification = nullptr, lifeState = nullptr;
    inline FlagFn isAlive = nullptr;
    inline NameFn objectName = nullptr;
    inline CoordsFn coordsOf = nullptr;
    inline PositionFn worldPosition = nullptr;
    inline void** gameEngine = nullptr;
    inline PlayerFn mainPlayer = nullptr;
    inline EngineNumberFn playerId = nullptr;
    inline EngineFlagFn isLoading = nullptr;
    inline void* appendTarget = nullptr;

    // The game's code is the code that was read (Verify), and the hook is in (Initialize).
    inline bool verified = false;
    inline std::atomic<bool> available{false};
    // Reading faulted once: nothing is read again until the bridge is loaded anew.
    inline std::atomic<bool> faulted{false};
    // When the request that waits for its burst was made (GetTickCount64), 0 when none waits.
    inline std::atomic<unsigned long long> requestedAt{0}, wideRequestedAt{0};
    inline std::atomic<bool> regionsAvailable{false};
    inline std::atomic<unsigned long long> radarRequestedAt{0};

    inline void RequestPass(unsigned long long now, unsigned radius)
    {
        if (radius > Range) wideRequestedAt.store(now, std::memory_order_release);
        requestedAt.store(now, std::memory_order_release);
    }
    // The thread whose map pass is being read, 0 when none is. Everything below it is touched only by
    // the thread that holds it.
    inline std::atomic<DWORD> passThread{0};
    inline unsigned passDepth = 0;
    inline bool passFirst = false;
    inline unsigned long long passStartedAt = 0;
    inline long long passTicks = 0, ticksPerSecond = 0;
    inline Burst burst;
    inline bool wideBurst = false;
    inline unsigned long long lastScan = 0;
    inline long long scanStartTicks = 0;
    inline Retry retry;
    // Private to the map pass holder. Never publish a partially walked tree.
    inline Pass regional;
    // Held for a swap of two passes by the game's thread and for a copy of one by the pipe's thread.
    inline SRWLOCK lock = SRWLOCK_INIT;
    inline Board board;
    // What the pipe's thread writes a reply from. Only that thread touches it.
    inline View reply;
    // Called only while either map is being drawn with an active live frame. A stalled desktop
    // cannot renew it. The request is for a future map pass, never for a read on the canvas thread.
    // The visibility test runs under the shared lock. Only use local geometry here.
    template<class Visible = AllVisible>
    inline void TakeRadar(RadarSnapshot& out, unsigned long long now, unsigned long long since,
        unsigned minRank, unsigned radius, Visible visible = {})
    {
        out.valid = out.regional = false;
        out.count = 0;
        if (!available.load(std::memory_order_acquire)) return;
        auto last = radarRequestedAt.load(std::memory_order_relaxed);
        if ((last < since || (now >= last && now - last >= 180)) && radarRequestedAt.compare_exchange_strong(last, now))
            RequestPass(now, radius);
        if (!TryAcquireSRWLockShared(&lock)) return;
        Snapshot(board, out, now, since, minRank, radius, visible);
        ReleaseSRWLockShared(&lock);
        if (!available.load(std::memory_order_acquire)) { out.valid = false; out.count = 0; }
    }

    // How many threads are inside the bridge's hook of GameEngine::GetDetailMapData or inside the hook
    // of this file, the game's own functions they call included. Unloading waits for it: see Finish.
    inline std::atomic<int> inside{0};

    // Counts a thread as inside for as long as the object lives.
    struct Inside
    {
        Inside() { inside.fetch_add(1, std::memory_order_acq_rel); }
        ~Inside() { inside.fetch_sub(1, std::memory_order_acq_rel); }
        Inside(const Inside&) = delete;
        Inside& operator=(const Inside&) = delete;
    };

    inline long long Ticks()
    {
        LARGE_INTEGER value{};
        QueryPerformanceCounter(&value);
        return value.QuadPart;
    }

    inline unsigned long long Micros(long long ticks)
    {
        if (ticks <= 0 || ticksPerSecond <= 0) return 0;
        const auto whole = static_cast<unsigned long long>(ticks / ticksPerSecond), rest = static_cast<unsigned long long>(ticks % ticksPerSecond);
        return whole * 1000000ULL + rest * 1000000ULL / static_cast<unsigned long long>(ticksPerSecond);
    }

    inline void Fail()
    {
        faulted.store(true, std::memory_order_release);
        available.store(false, std::memory_order_release);
    }

    // The game's world position of an entity: its place inside its region plus the region's own offset,
    // as WorldVec3::GetWorldPosition adds them. An entity without a region is not in the world.
    // Must run inside a guard: the entity belongs to the game.
    inline bool ReadPosition(const void* entity, float& x, float& y, float& z, const void** placed = nullptr)
    {
        alignas(16) unsigned char coords[0x40]{};
        coordsOf(entity, coords);
        const void* region = nullptr;
        memcpy(&region, coords, sizeof region);
        if (!region) return false;
        float world[3]{};
        worldPosition(coords, world);
        if (!std::isfinite(world[0]) || !std::isfinite(world[1]) || !std::isfinite(world[2])) return false;
        x = world[0]; y = world[1]; z = world[2];
        if (placed) *placed = region;
        return true;
    }

    // The character being played, as the game itself finds it: GameEngine::GetMainPlayer answers with
    // none while the player id is 0, which is the case in the main menu.
    inline bool ReadPlayer(Player& player, const void** placed = nullptr)
    {
        __try
        {
            void* const engine = gameEngine ? *gameEngine : nullptr;
            if (!engine || isLoading(engine)) return false;
            const void* const character = mainPlayer(engine);
            if (!character) return false;
            player.id = playerId(engine);
            return player.id != 0 && ReadPosition(character, player.x, player.y, player.z, placed);
        }
        __except (EXCEPTION_EXECUTE_HANDLER) { Fail(); return false; }
    }

    enum class Seen { Fault, Plain, Far, Unread, Listed };

    // Everything is copied while the game's call is running; no pointer into the game is kept.
    inline Seen ReadMonster(const void* monster, const Player& player, Row& row)
    {
        __try
        {
            row.rank = classification(monster);
            if (row.rank < MinRank || row.rank > MaxRank) return Seen::Plain;
            row.id = objectId(monster);
            row.life = lifeState(monster);
            row.alive = isAlive(monster);
            // No monster has the id of the character being played: a row with it would not be a monster's.
            if (row.id == 0 || row.id == player.id || !ReadPosition(monster, row.x, row.y, row.z)) return Seen::Unread;
            const float dx = row.x - player.x, dz = row.z - player.z;
            row.distance2 = dx * dx + dz * dz;
            const unsigned limit = wideBurst ? MaxRange : Range;
            if (!(row.distance2 <= limit * limit)) return Seen::Far;
            return CopyRecord(row.record, objectName(monster)) ? Seen::Listed : Seen::Unread;
        }
        __except (EXCEPTION_EXECUTE_HANDLER) { return Seen::Fault; }
    }

    // The player and the scratch rows never leave this map pass. Any structural inconsistency,
    // time overrun, or interrupted walk discards the entire optional result. Keep the map sample.
    inline bool VisitRegional(const void* monster)
    {
        if (!available.load(std::memory_order_acquire)) return false;
        ++regional.considered;
        Row row;
        const auto seen = ReadMonster(monster, regional.player, row);
        if (seen == Seen::Fault) { regionsAvailable.store(false); return false; }
        if (seen == Seen::Unread) ++regional.unread;
        if (seen == Seen::Listed) regional.Add(row);
        return true;
    }

    inline bool SamePlayer(const Player& a, const Player& b)
    { return a.id == b.id && a.x == b.x && a.y == b.y && a.z == b.z; }

    inline bool WithinScanBudget()
    { return available.load(std::memory_order_acquire) && Micros(Ticks() - scanStartTicks) < 5000; }

    inline bool ScanLoaded(Pass& map)
    {
        __try
        {
            Player player;
            const void* origin = nullptr;
            if (!ReadPlayer(player, &origin) || !SamePlayer(player, map.player)) { map.Begin(nullptr); return false; }
            regional.Begin(&player);
            const bool complete = LiveRegions::Scan(origin, &VisitRegional, &WithinScanBudget);
            const void* after = nullptr;
            if (!ReadPlayer(player, &after) || origin != after || !SamePlayer(player, map.player))
            {
                // During a transfer neither the old map nor the scratch pass is current.
                map.Begin(nullptr);
                return false;
            }
            return complete;
        }
        __except (EXCEPTION_EXECUTE_HANDLER) { regionsAvailable.store(false); return false; }
    }

    inline bool Consistent(const Pass& pass)
    {
        // Check that the new source can account for the living targets the same map pass just saw.
        // Never fuse different sets of life states, nor let an incomplete scan erase a known target.
        for (size_t i = 0; i < pass.count; ++i)
        {
            const Row& row = pass.rows[i];
            if (!row.alive) continue;
            bool matched = false;
            for (size_t j = 0; j < regional.count; ++j)
            {
                const Row& other = regional.rows[j];
                if (other.id == row.id && other.alive && other.rank == row.rank &&
                    std::strcmp(other.record, row.record) == 0) { matched = true; break; }
            }
            if (!matched) return false;
        }
        return true;
    }

    inline void ExtendPass(Pass& pass)
    {
        if (!passFirst || !wideBurst || pass.state != State::Sample || !regionsAvailable.load() ||
            passStartedAt < retry.until) return;
        lastScan = passStartedAt;
        scanStartTicks = Ticks();
        const bool ok = ScanLoaded(pass) && Consistent(pass);
        const auto elapsed = Ticks() - scanStartTicks;
        passTicks += elapsed;
        if (!ok || Micros(elapsed) >= 5000)
        {
            retry.Miss(passStartedAt);
            return;
        }
        retry = {};
        regional.regional = true;
        regional.CopyTo(pass);
    }

    // Runs on the game's thread, inside its map pass, for one monster the pass handed over.
    inline void Note(const void* monster)
    {
        const long long start = Ticks();
        Pass& pass = board.Collecting();
        // Nothing is read once the bridge is unloading or a read has faulted, not even in a pass that had begun.
        if (pass.state == State::Sample && available.load(std::memory_order_acquire))
        {
            ++pass.considered;
            Row row;
            const Seen seen = ReadMonster(monster, pass.player, row);
            if (seen == Seen::Listed) pass.Add(row);
            else if (seen == Seen::Unread) ++pass.unread;
            else if (seen == Seen::Fault) Fail();
        }
        passTicks += Ticks() - start;
    }

    inline void __fastcall AppendHook(void* self, void* entries)
    {
        const Inside counted;
        originalAppend(self, entries);
        if (self && passThread.load(std::memory_order_acquire) == GetCurrentThreadId()) Note(self);
    }

    // Called by the bridge's hook of GameEngine::GetDetailMapData, before the game's function runs.
    // A pass is read only when a fresh request is waiting for its burst, or the burst it opened is still running.
    inline void BeginPass()
    {
        if (!available.load(std::memory_order_acquire)) return;
        const DWORD thread = GetCurrentThreadId();
        if (passThread.load(std::memory_order_acquire) == thread) { ++passDepth; return; }
        DWORD none = 0;
        if (!passThread.compare_exchange_strong(none, thread, std::memory_order_acq_rel)) return;
        const long long start = Ticks();
        const unsigned long long now = Micros(start);
        passStartedAt = GetTickCount64();
        if (burst.Continues(now)) passFirst = false;
        else if (StillWanted(requestedAt.exchange(0, std::memory_order_acq_rel), passStartedAt))
        {
            wideBurst = StillWanted(wideRequestedAt.exchange(0, std::memory_order_acq_rel), passStartedAt);
            // The list and radar can both ask. Coalesce closely spaced wide requests, even if
            // their timers are out of phase. Never scan twice for a corner + full map pair.
            if (wideBurst && lastScan && passStartedAt - lastScan < 140)
            {
                burst.Close();
                passThread.store(0, std::memory_order_release);
                return;
            }
            burst.Open(now);
            passFirst = true;
        }
        else
        {
            burst.Close();
            passThread.store(0, std::memory_order_release);
            return;
        }
        passDepth = 1;
        Player player;
        board.Collecting().Begin(ReadPlayer(player) ? &player : nullptr);
        passTicks = Ticks() - start;
    }

    // Called by the same hook after the game's function has returned.
    inline void EndPass()
    {
        if (passThread.load(std::memory_order_acquire) != GetCurrentThreadId()) return;
        if (--passDepth != 0) return;
        if (available.load(std::memory_order_acquire)) ExtendPass(board.Collecting());
        // A pass during which the bridge began to unload or a read faulted is not reported.
        if (available.load(std::memory_order_acquire))
        {
            board.Collecting().micros = Micros(passTicks);
            AcquireSRWLockExclusive(&lock);
            board.Publish(passStartedAt, passFirst);
            ReleaseSRWLockExclusive(&lock);
        }
        passThread.store(0, std::memory_order_release);
    }

    // Answers the text after "LIVE\t" of a command. Runs on the pipe thread; nothing here runs in the game.
    // The request buys the next burst; the answer is the pass the request before it bought.
    inline void Command(const char* argument, char* response, size_t size)
    {
        if (faulted.load(std::memory_order_acquire)) { strcpy_s(response, size, "ERROR LIVE_NEARBY_FAULT"); return; }
        if (!available.load(std::memory_order_acquire)) { strcpy_s(response, size, "ERROR LIVE_NEARBY_UNAVAILABLE"); return; }
        const auto radius = Radius(argument);
        if (!radius) { strcpy_s(response, size, "ERROR INVALID_LIVE_COMMAND"); return; }
        const unsigned long long now = GetTickCount64();
        RequestPass(now, radius);
        AcquireSRWLockShared(&lock);
        board.Copy(reply);
        ReleaseSRWLockShared(&lock);
        Format(reply, now, response, size, radius);
    }

    // First half of unloading, before the bridge switches its hooks off: nothing is read from here on,
    // not even in a pass that had begun, and a waiting request is dropped.
    inline void Stop()
    {
        available.store(false, std::memory_order_release);
        requestedAt.store(0, std::memory_order_release);
        wideRequestedAt.store(0, std::memory_order_release);
    }

    inline bool Quiet()
    { return inside.load(std::memory_order_acquire) == 0 && passThread.load(std::memory_order_acquire) == 0; }

    // Second half, after the hooks were switched off (`hooksOff`: whether that worked): waits until no
    // thread is inside either hook any more, the game's functions they call included, for at most
    // `rounds` hundredths of a second. Returns false when the bridge must stay loaded, with its hooks'
    // code and the pieces of the game's functions they call: a thread is still inside and will come
    // back into this code, or a hook could not be switched off and may be entered again.
    inline bool Finish(bool hooksOff, int rounds = 100)
    {
        for (int i = 0; i < rounds && !Quiet(); ++i) Sleep(10);
        // For a thread between the entry of a hook and its count, or between its count and its return.
        Sleep(30);
        return hooksOff && Quiet();
    }

    // The exported function must sit at the stated place and its whole code must be the code that was read.
    inline bool Fingerprint(HMODULE module, const void* target, size_t rva, size_t length, unsigned long long expected)
    {
        if (!target || target != reinterpret_cast<const unsigned char*>(module) + rva) return false;
        unsigned long long hash = 14695981039346656037ULL;
        for (size_t i = 0; i < length; ++i) hash = (hash ^ static_cast<const unsigned char*>(target)[i]) * 1099511628211ULL;
        return hash == expected;
    }

    inline bool Starts(const void* function, std::initializer_list<unsigned char> expected)
    { return function && memcmp(function, expected.begin(), expected.size()) == 0; }

    // Checks the game's code, and hooks nothing. It must run before the bridge hooks
    // GameEngine::GetDetailMapData: a hook replaces the first bytes of that function, and the check below
    // would then no longer find the code that was read.
    inline void Verify(HMODULE engine, HMODULE game)
    {
        if (SupportedBuilds::Engine(engine) != SupportedBuilds::Build::V1312 || SupportedBuilds::Game(game) != SupportedBuilds::Build::V1312) return;
        const auto inEngine = [engine](const char* name) { return reinterpret_cast<void*>(GetProcAddress(engine, name)); };
        const auto inGame = [game](const char* name) { return reinterpret_cast<void*>(GetProcAddress(game, name)); };
        void* const append = inGame("?AppendDetailMapData@Monster@GAME@@MEAAXAEAV?$vector@UMinimapGameNugget@GAME@@@mem@@@Z");
        void* const mapData = inGame("?GetDetailMapData@GameEngine@GAME@@QEAAXAEAV?$vector@UMinimapGameNugget@GAME@@@mem@@AEBVWorldFrustum@2@@Z");
        void* const* const table = static_cast<void* const*>(inGame("??_7Monster@GAME@@6BObject@1@@"));
        void* const rank = inGame("?GetMonsterClassification@Monster@GAME@@QEBA?AW4MonsterClassification@2@XZ");
        void* const life = inGame("?GetLifeState@Character@GAME@@UEBA?BW4Character_LifeState@2@XZ");
        void* const alive = inGame("?IsAlive@Character@GAME@@UEBA_NXZ");
        void* const player = inGame("?GetMainPlayer@GameEngine@GAME@@QEBAPEAVPlayer@2@XZ");
        void* const playerNumber = inGame("?GetPlayerId@GameEngine@GAME@@QEBAIXZ");
        void* const loading = inGame("?IsGameLoading@GameEngine@GAME@@QEBA_NXZ");
        void** const gameEngineAt = static_cast<void**>(inGame("?gGameEngine@GAME@@3PEAVGameEngine@1@EA"));
        void* const id = inEngine("?GetObjectId@Object@GAME@@QEBAIXZ");
        void* const name = inEngine("?GetObjectName@Object@GAME@@QEBAPEBDXZ");
        void* const coords = inEngine("?GetCoords@Entity@GAME@@QEBA?AVWorldCoords@2@XZ");
        void* const position = inEngine("?GetWorldPosition@WorldVec3@GAME@@QEBA?AVVec3@2@XZ");
        if (!gameEngineAt) return;
        // The hooked function; the function that calls it for every entity the world's query returned;
        // and the larger functions that are called.
        if (!Fingerprint(game, append, 0x375230, 0x585, 0x029113E79124D6A5ULL) ||
            !Fingerprint(game, mapData, 0x2D45B0, 0x65B, 0x7932DD68C4BEF7A1ULL) ||
            !Fingerprint(game, player, 0x2EB420, 0x82, 0xEA9E1AA28D164D78ULL) ||
            !Fingerprint(game, playerNumber, 0x2D43D0, 0x19, 0x6689BBBD5964D6F8ULL) ||
            !Fingerprint(engine, coords, 0x7F340, 0xB3, 0x8EB6A02414058206ULL) ||
            !Fingerprint(engine, position, 0x22C490, 0x59, 0x14F633177A0EBEC8ULL)) return;
        // The game's one-line accessors, by their whole code. They are only ever called, never hooked.
        //   mov eax, [rcx + 0x4EF4]; ret       the classification
        //   mov eax, [rcx + 0x24B0]; ret       the life state
        //   cmp byte [rcx + 0x24B9], 0; je +3; xor al, al; ret; test dword [rcx + 0x24B0], 0xFFFFFFFD; sete al; ret
        //   movzx eax, byte [rcx + 0x36D48]; ret
        //   mov eax, [rcx + 0x2C]; ret         the object id
        //   cmp qword [rcx + 0x20], 0x10; lea rax, [rcx + 8]; jb +3; mov rax, [rax]; ret       the record name
        if (!Starts(rank, { 0x8B, 0x81, 0xF4, 0x4E, 0x00, 0x00, 0xC3 }) ||
            !Starts(life, { 0x8B, 0x81, 0xB0, 0x24, 0x00, 0x00, 0xC3 }) ||
            !Starts(alive, { 0x80, 0xB9, 0xB9, 0x24, 0x00, 0x00, 0x00, 0x74, 0x03, 0x32, 0xC0, 0xC3,
                0xF7, 0x81, 0xB0, 0x24, 0x00, 0x00, 0xFD, 0xFF, 0xFF, 0xFF, 0x0F, 0x94, 0xC0, 0xC3 }) ||
            !Starts(loading, { 0x0F, 0xB6, 0x81, 0x48, 0x6D, 0x03, 0x00, 0xC3 }) ||
            !Starts(id, { 0x8B, 0x41, 0x2C, 0xC3 }) ||
            !Starts(name, { 0x48, 0x83, 0x79, 0x20, 0x10, 0x48, 0x8D, 0x41, 0x08, 0x72, 0x03, 0x48, 0x8B, 0x00, 0xC3 })) return;
        // A monster's class table holds the hooked function where GetDetailMapData calls it (+0x58), and
        // the two functions of Character that are called directly, so Monster does not replace them.
        if (!table || static_cast<const void*>(table) != reinterpret_cast<const unsigned char*>(game) + 0x775C20 ||
            table[0x58 / 8] != append || table[0x440 / 8] != life || table[0x460 / 8] != alive) return;
        LARGE_INTEGER frequency{};
        if (!QueryPerformanceFrequency(&frequency) || frequency.QuadPart <= 0) return;
        ticksPerSecond = frequency.QuadPart;
        appendTarget = append;
        classification = reinterpret_cast<NumberFn>(rank);
        lifeState = reinterpret_cast<NumberFn>(life);
        isAlive = reinterpret_cast<FlagFn>(alive);
        mainPlayer = reinterpret_cast<PlayerFn>(player);
        playerId = reinterpret_cast<EngineNumberFn>(playerNumber);
        isLoading = reinterpret_cast<EngineFlagFn>(loading);
        gameEngine = gameEngineAt;
        objectId = reinterpret_cast<NumberFn>(id);
        objectName = reinterpret_cast<NameFn>(name);
        coordsOf = reinterpret_cast<CoordsFn>(coords);
        worldPosition = reinterpret_cast<PositionFn>(position);
        regionsAvailable.store(LiveRegions::Verify(engine, game));
        verified = true;
    }

    // Puts the hook in. `passesMarked`: the bridge hooked GameEngine::GetDetailMapData, which is where
    // BeginPass and EndPass are called from. Without it no pass would ever be read.
    inline void Initialize(bool passesMarked)
    {
        if (!verified || !passesMarked) return;
        if (MH_CreateHook(appendTarget, reinterpret_cast<void*>(&AppendHook), reinterpret_cast<void**>(&originalAppend)) != MH_OK) return;
        if (MH_EnableHook(appendTarget) != MH_OK) { MH_RemoveHook(appendTarget); return; }
        available.store(true, std::memory_order_release);
    }
}
