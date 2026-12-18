#pragma once
#include "SupportedBuilds.h"
#include "LootWatchState.h"
#include <atomic>
#include <initializer_list>

// Read-only watch on the items Grim Dawn drops into the world, for the companion's loot alarm.
//
// Every loot source of the game (a monster's death, a chest, a breakable, a shrine) ends in one function,
// GameEngineInboundInterface::CreateItem, which gets the description of the item (an ItemReplicaInfo) and
// either hands the item to a character or, when no character is named, puts it into the world. While the
// watch is on, the hook below copies three record names out of that description (the item, its prefix
// and its suffix), for the second case only, and then lets the game go on. It changes nothing: no
// argument, no game object, no result.
//
// Everything below was read from the Game.dll of build 1.3.1.2 (V1312). No other build's file was
// available, so the feature stays off on every other build.
namespace LootWatch
{
    // this, the character to hand the item to (0: none, the item goes into the world), where, the item's
    // description, and a text the game fills in for a character.
    using CreateItemFn = void(__fastcall*)(void* self, unsigned character, const void* coords, const void* item, void* text);

    inline CreateItemFn originalCreateItem = nullptr;
    inline std::atomic<bool> available{false};
    // Read without the lock on every created item.
    inline std::atomic<bool> on{false};
    // Drops whose record name could not be read. It stays 0 unless the game is not what was read.
    inline std::atomic<unsigned long long> unread{0};
    inline SRWLOCK lock = SRWLOCK_INIT;
    inline Ring ring;

    // A text of the game (an MSVC std::string): up to 15 characters in place, otherwise a pointer, then
    // the length and the capacity. The description starts with a number and three texts:
    //   +0x08  the item's record name: Item::CreateItem creates the item from exactly that text;
    //   +0x28  the prefix's record name, +0x48 the suffix's: an item keeps a copy of its description at
    //          +0x538 (Item::GetItemReplicaInfo), and ItemEquipment::InitializeItem loads the table it
    //          passes to SetPrefixClassification from item+0x560 and the one for SetSuffixClassification
    //          from item+0x580.
    // The code of those three functions is checked below.
    struct GameText
    {
        union { char local[16]; const char* remote; };
        size_t length;
        size_t capacity;
    };
    struct ItemDescription
    {
        unsigned id;
        unsigned unused;
        GameText record;
        GameText prefix;
        GameText suffix;
    };
    static_assert(sizeof(GameText) == 0x20 && offsetof(GameText, length) == 0x10 && offsetof(GameText, capacity) == 0x18 &&
        offsetof(ItemDescription, record) == 0x08 && offsetof(ItemDescription, prefix) == 0x28 && offsetof(ItemDescription, suffix) == 0x48,
        "the item description must match what Item::CreateItem and ItemEquipment::InitializeItem read");

    // Must run inside ReadDrop's guard: the text points into the game.
    inline bool ReadText(const GameText& text, char (&name)[MaxName], bool optional)
    {
        const size_t length = text.length, capacity = text.capacity;
        if (capacity < length) { name[0] = '\0'; return false; }
        const char* const characters = capacity >= 16 ? text.remote : text.local;
        return optional ? CopyOptionalName(name, characters, length) : CopyName(name, characters, length);
    }

    // All three names or nothing: a drop whose prefix or suffix cannot be read is not reported as if it had none.
    inline bool ReadDrop(const void* item, Drop& drop)
    {
        __try
        {
            const auto description = static_cast<const ItemDescription*>(item);
            return ReadText(description->record, drop.item, false) && ReadText(description->prefix, drop.prefix, true) &&
                ReadText(description->suffix, drop.suffix, true);
        }
        __except (EXCEPTION_EXECUTE_HANDLER) { return false; }
    }

    // The names are copied while the game's call is running; no pointer into the game is kept, and the
    // lock is not held while the game runs.
    inline void Note(const void* item)
    {
        Drop drop;
        if (!ReadDrop(item, drop)) { unread.fetch_add(1, std::memory_order_relaxed); return; }
        AcquireSRWLockExclusive(&lock);
        ring.Add(drop);
        ReleaseSRWLockExclusive(&lock);
    }

    inline void __fastcall CreateItemHook(void* self, unsigned character, const void* coords, const void* item, void* text)
    {
        if (character == 0 && item && on.load(std::memory_order_acquire)) Note(item);
        originalCreateItem(self, character, coords, item, text);
    }

    inline bool Set(bool value)
    {
        if (!available) return false;
        on.store(value, std::memory_order_release);
        return true;
    }

    // Answers the text after "LOOT\t" of a command. Runs on the pipe thread; nothing here runs in the game.
    inline void Command(const char* argument, char* response, size_t size)
    {
        unsigned long long after = 0;
        const Request request = Parse(argument, after);
        if (request == Request::Invalid) { strcpy_s(response, size, "ERROR INVALID_LOOT_COMMAND"); return; }
        if (request == Request::On) Set(true);
        else if (request == Request::Off) Set(false);
        AcquireSRWLockShared(&lock);
        if (request == Request::Poll) ring.Format(after, response, size);
        else sprintf_s(response, size, "OK LOOT_WATCH %d %llu %llu", on.load() ? 1 : 0, ring.Newest(), unread.load());
        ReleaseSRWLockShared(&lock);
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

    inline void Initialize(HMODULE game)
    {
        if (SupportedBuilds::Game(game) != SupportedBuilds::Build::V1312) return;
        const auto find = [game](const char* name) { return reinterpret_cast<void*>(GetProcAddress(game, name)); };
        void* const create = find("?CreateItem@GameEngineInboundInterface@GAME@@UEAAXIAEBVWorldCoords@2@AEBUItemReplicaInfo@2@PEAV?$basic_string@GU?$char_traits@G@std@@V?$allocator@G@2@@std@@@Z");
        void* const fromDescription = find("?CreateItem@Item@GAME@@SAPEAV12@AEBUItemReplicaInfo@2@@Z");
        void* const* const table = static_cast<void* const*>(find("??_7GameEngineInboundInterface@GAME@@6B@"));
        void* const prepare = find("?InitializeItem@ItemEquipment@GAME@@UEAAXXZ");
        void* const description = find("?GetItemReplicaInfo@Item@GAME@@UEBAXAEAUItemReplicaInfo@2@@Z");
        // The hooked function, and the functions that state where the three record names are. Those are only checked.
        if (!Fingerprint(game, create, 0x30F740, 0x2AE, 0x7B658E50B1450F0CULL) ||
            !Fingerprint(game, fromDescription, 0x323B40, 0xE1, 0x03AF880043D285E7ULL) ||
            !Fingerprint(game, prepare, 0x33BC60, 0x105C, 0x977D44B396853655ULL)) return;
        // "mov rax, rdx; lea rdx, [rcx + 0x538]; mov rcx, rax; jmp <copy>": an item's own description is at +0x538.
        if (!Starts(description, { 0x48, 0x8B, 0xC2, 0x48, 0x8D, 0x91, 0x38, 0x05, 0x00, 0x00, 0x48, 0x8B, 0xC8, 0xE9 })) return;
        // The game reaches the function through this table, at the place its callers use.
        if (!table || static_cast<const void*>(table) != reinterpret_cast<const unsigned char*>(game) + 0x75E438 || table[8] != create) return;
        if (MH_CreateHook(create, reinterpret_cast<void*>(&CreateItemHook), reinterpret_cast<void**>(&originalCreateItem)) != MH_OK) return;
        if (MH_EnableHook(create) != MH_OK) { MH_RemoveHook(create); return; }
        available = true;
    }
}
