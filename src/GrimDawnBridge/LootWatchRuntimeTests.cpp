#include <windows.h>
#include <MinHook.h>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <string>
#include <vector>
// Runs the real hook and command code of the loot watch against a fake game: item descriptions with the
// layout the hook reads, and a stand-in for the game's function. No game or game DLL is involved.
#include "LootWatch.h"
using namespace LootWatch;

// The start of an item description as a program built with this compiler lays it out with real texts.
struct RealDescription { unsigned id = 7; std::string record, prefix, suffix; };
static_assert(sizeof(std::string) == sizeof(GameText) && offsetof(RealDescription, record) == offsetof(ItemDescription, record) &&
    offsetof(RealDescription, prefix) == offsetof(ItemDescription, prefix) && offsetof(RealDescription, suffix) == offsetof(ItemDescription, suffix),
    "the hook's view of the three texts must have the size and place of real ones");

// One call of the game's function, as the fake saw it.
struct Call { void* self; unsigned character; const void* coords; const void* item; void* text; };
std::vector<Call> calls;
void __fastcall FakeCreateItem(void* self, unsigned character, const void* coords, const void* item, void* text)
{ calls.push_back({ self, character, coords, item, text }); }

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
void Fill(GameText& text, const char* characters, size_t length, size_t capacity)
{
    if (capacity >= 16) text.remote = characters; else std::memcpy(text.local, characters, length < 16 ? length : 15);
    text.length = length; text.capacity = capacity;
}
int main()
{
    originalCreateItem = &FakeCreateItem;
    int self = 0, coords = 0, text = 0;

    const std::string longName = "Records\\Items\\GearWeapons\\Caster\\B011c_Dagger.dbr";
    const std::string longPrefix = "Records\\Items\\LootAffixes\\Prefix\\AA009a_OAMod_01.dbr";
    const std::string longSuffix = "records/items/lootaffixes/suffix/a014a_ch_speedattack_03_we.dbr";
    RealDescription plain; plain.record = longName;                 // kept outside the object, no prefix or suffix
    RealDescription rolled; rolled.record = longName; rolled.prefix = longPrefix; rolled.suffix = longSuffix;
    RealDescription shortOne; shortOne.record = "records/x.dbr"; shortOne.suffix = "s/y.dbr";   // kept inside the object
    Check(plain.record.capacity() >= 16 && shortOne.record.capacity() < 16 && shortOne.suffix.capacity() < 16 && plain.prefix.empty(),
        "the test texts use both ways a text is stored, and an empty one");

    Check(!Set(true) && !on.load(), "the watch cannot be switched on while the bridge has not verified the game");
    CreateItemHook(&self, 0, &coords, &rolled, &text);
    Check(calls.size() == 1 && calls[0].self == &self && calls[0].character == 0 && calls[0].coords == &coords &&
        calls[0].item == &rolled && calls[0].text == &text && ring.Newest() == 0,
        "while the watch is off the game's function gets all five arguments unchanged and nothing is noted");

    available = true;
    Check(Ask("WATCH\tSTATUS") == "OK LOOT_WATCH 0 0 0", "a verified bridge starts with the watch off");
    Check(Ask("WATCH\tON") == "OK LOOT_WATCH 1 0 0" && on.load(), "the watch switches on and says where its numbering stands");

    const std::vector<unsigned char> before(reinterpret_cast<const unsigned char*>(&rolled), reinterpret_cast<const unsigned char*>(&rolled) + sizeof rolled);
    CreateItemHook(&self, 0, &coords, &rolled, &text);
    Check(calls.size() == 2 && calls[1].item == &rolled && calls[1].text == &text, "a drop still reaches the game's function");
    Check(std::memcmp(before.data(), &rolled, sizeof rolled) == 0 && rolled.record == longName && rolled.prefix == longPrefix && rolled.suffix == longSuffix,
        "the item description is byte for byte unchanged");
    Check(Ask("POLL\t0") == "OK LOOT 1 0\trecords/items/gearweapons/caster/b011c_dagger.dbr|records/items/lootaffixes/prefix/aa009a_oamod_01.dbr|"
            "records/items/lootaffixes/suffix/a014a_ch_speedattack_03_we.dbr",
        "an item put into the world is noted by its record, its prefix and its suffix, in lower case with forward slashes");

    CreateItemHook(&self, 0, &coords, &plain, &text);
    Check(Ask("POLL\t1") == "OK LOOT 2 0\trecords/items/gearweapons/caster/b011c_dagger.dbr||", "an item without prefix and suffix is noted with both places empty");
    CreateItemHook(&self, 0, &coords, &shortOne, &text);
    Check(Ask("POLL\t2") == "OK LOOT 3 0\trecords/x.dbr||s/y.dbr", "short names, stored inside the description, are read as well, each in its own place");

    CreateItemHook(&self, 1234, &coords, &rolled, &text);
    Check(calls.size() == 5 && calls[4].character == 1234 && Ask("POLL\t3") == "OK LOOT 3 0",
        "an item handed to a character is not a drop, and still reaches the game's function");

    // Descriptions the hook must not trust. Each one still reaches the game's function untouched.
    const char* const unreadableAddress = reinterpret_cast<const char*>(static_cast<size_t>(8));
    ItemDescription tooLong{}; Fill(tooLong.record, longName.c_str(), MaxName, 4096);
    ItemDescription shrunk{}; Fill(shrunk.record, longName.c_str(), 40, 20);
    ItemDescription missing{}; Fill(missing.record, nullptr, 20, 31);
    ItemDescription empty{}; empty.record.capacity = 15; empty.prefix.capacity = 15; empty.suffix.capacity = 15;
    ItemDescription strange{}; Fill(strange.record, "ab\x01" "cd", 5, 15); strange.prefix.capacity = 15; strange.suffix.capacity = 15;
    ItemDescription unreadable{}; Fill(unreadable.record, unreadableAddress, 20, 31);
    ItemDescription badPrefix{}; Fill(badPrefix.record, longName.c_str(), longName.size(), 63); Fill(badPrefix.prefix, unreadableAddress, 20, 31); badPrefix.suffix.capacity = 15;
    ItemDescription badSuffix{}; Fill(badSuffix.record, longName.c_str(), longName.size(), 63); badSuffix.prefix.capacity = 15; Fill(badSuffix.suffix, "a|b", 3, 15);
    const size_t callsBefore = calls.size();
    for (const ItemDescription* bad : { &tooLong, &shrunk, &missing, &empty, &strange, &unreadable, &badPrefix, &badSuffix }) CreateItemHook(&self, 0, &coords, bad, &text);
    Check(calls.size() == callsBefore + 8 && calls.back().item == &badSuffix, "a description that cannot be read still reaches the game's function");
    Check(Ask("POLL\t3") == "OK LOOT 3 0" && unread.load() == 8 && Ask("WATCH\tSTATUS") == "OK LOOT_WATCH 1 3 8",
        "nothing is noted for a description of which any of the three names cannot be read, and the status counts it");
    CreateItemHook(&self, 0, &coords, nullptr, &text);
    Check(calls.size() == callsBefore + 9 && unread.load() == 8, "a missing description is passed on without being read");

    Check(Ask("WATCH\tOFF") == "OK LOOT_WATCH 0 3 8" && !on.load(), "the watch switches off");
    CreateItemHook(&self, 0, &coords, &rolled, &text);
    Check(Ask("POLL\t2") == "OK LOOT 3 0\trecords/x.dbr||s/y.dbr",
        "while the watch is off drops are not noted, and what was noted before can still be read");
    Check(Ask("WATCH\tMAYBE") == "ERROR INVALID_LOOT_COMMAND" && Ask("POLL\tx") == "ERROR INVALID_LOOT_COMMAND" && Ask("") == "ERROR INVALID_LOOT_COMMAND",
        "an unknown command is refused");

    // The checks that guard the hook: the right place and the exact code.
    const unsigned char code[] = { 0x48, 0x8B, 0xC2, 0xC3 };
    unsigned long long hash = 14695981039346656037ULL;
    for (unsigned char byte : code) hash = (hash ^ byte) * 1099511628211ULL;
    const auto module = reinterpret_cast<HMODULE>(const_cast<unsigned char*>(code));
    Check(Fingerprint(module, code, 0, sizeof code, hash) && !Fingerprint(module, code, 0, sizeof code, hash ^ 1) &&
        !Fingerprint(module, code + 1, 0, sizeof code - 1, hash) && !Fingerprint(module, nullptr, 0, sizeof code, hash),
        "the code check accepts only the stated place and the exact bytes");
    Check(Starts(code, { 0x48, 0x8B, 0xC2 }) && !Starts(code, { 0x48, 0x8B, 0xC3 }) && !Starts(nullptr, { 0x48 }),
        "the check of a function's first bytes accepts only those bytes");
    Initialize(GetModuleHandleW(nullptr));
    Check(originalCreateItem == &FakeCreateItem, "a module that is not the game's 1.3.1.2 Game.dll is left alone");
    std::printf("loot watch runtime tests passed\n");
    return 0;
}
