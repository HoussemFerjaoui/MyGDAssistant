#include "LootWatchState.h"
#include <cstdio>
#include <cstdlib>
#include <string>
#include <vector>
using namespace LootWatch;
void Check(bool condition, const char* label)
{
    if (!condition) { std::fprintf(stderr, "FAIL %s\n", label); std::exit(1); }
    std::printf("PASS %s\n", label);
}
// Splits a reply at its tabs: the header first, then "item|prefix|suffix" per drop.
std::vector<std::string> Parts(const char* reply)
{
    std::vector<std::string> parts(1);
    for (const char* c = reply; *c; ++c) { if (*c == '\t') parts.emplace_back(); else parts.back() += *c; }
    return parts;
}
void Add(Ring& ring, const std::string& item, const std::string& prefix = "", const std::string& suffix = "")
{
    Drop drop;
    if (!CopyName(drop.item, item.c_str(), item.size()) || !CopyOptionalName(drop.prefix, prefix.c_str(), prefix.size()) ||
        !CopyOptionalName(drop.suffix, suffix.c_str(), suffix.size())) { std::fprintf(stderr, "FAIL test name %s\n", item.c_str()); std::exit(1); }
    ring.Add(drop);
}
int main()
{
    char name[MaxName];
    const std::string mixed = "Records\\Items\\GearWeapons\\Swords1h\\A01_Sword001.dbr";
    Check(CopyName(name, mixed.c_str(), mixed.size()) && std::string(name) == "records/items/gearweapons/swords1h/a01_sword001.dbr",
        "a record name is kept in lower case with forward slashes");
    const std::string spaced = "records/items/a b (c)'s.dbr";
    Check(CopyName(name, spaced.c_str(), spaced.size()) && std::string(name) == spaced, "spaces and punctuation of a record name are kept");
    Check(CopyName(name, "abcdef", 3) && std::string(name) == "abc", "only the stated length is copied");
    const std::string longest(MaxName - 1, 'a'), tooLong(MaxName, 'a');
    Check(CopyName(name, longest.c_str(), longest.size()) && std::strlen(name) == MaxName - 1, "the longest name that fits is kept whole");
    Check(!CopyName(name, tooLong.c_str(), tooLong.size()) && name[0] == '\0', "a name that does not fit is refused, not cut");
    Check(!CopyName(name, "", 0) && !CopyName(name, nullptr, 4) && name[0] == '\0', "an empty or missing text is refused");
    Check(!CopyName(name, "a\tb", 3) && name[0] == '\0' && !CopyName(name, "a\nb", 3) && !CopyName(name, "a\x80" "b", 3) && !CopyName(name, "a\x7F" "b", 3) &&
        !CopyName(name, "a|b", 3),
        "a tab, a line end, the separator of a drop's names or a character outside plain ASCII refuses the whole name");
    name[0] = 'x';
    Check(CopyOptionalName(name, "ignored", 0) && name[0] == '\0' && CopyOptionalName(name, nullptr, 0) &&
        CopyOptionalName(name, "Records\\Affix.dbr", 17) && std::string(name) == "records/affix.dbr" &&
        !CopyOptionalName(name, "a|b", 3) && !CopyOptionalName(name, nullptr, 3),
        "a prefix or suffix may be missing, and one that is there is held to the same rules as an item's name");

    Ring ring;
    char reply[8192];
    ring.Format(0, reply, sizeof reply);
    Check(ring.Newest() == 0 && std::string(reply) == "OK LOOT 0 0", "before the first drop there is nothing to report");
    ring.Format(7, reply, sizeof reply);
    Check(std::string(reply) == "OK LOOT 0 0", "a reader from an earlier bridge is set back to the start");

    Add(ring, "records/items/a.dbr"); Add(ring, "records/items/b.dbr"); Add(ring, "records/items/c.dbr");
    ring.Format(0, reply, sizeof reply);
    Check(ring.Newest() == 3 && Parts(reply) == std::vector<std::string>({ "OK LOOT 3 0", "records/items/a.dbr||", "records/items/b.dbr||", "records/items/c.dbr||" }),
        "all drops come back oldest first, numbered from one, each with room for a prefix and a suffix");
    ring.Format(2, reply, sizeof reply);
    Check(Parts(reply) == std::vector<std::string>({ "OK LOOT 3 0", "records/items/c.dbr||" }), "only the drops after the stated number come back");
    ring.Format(3, reply, sizeof reply);
    Check(std::string(reply) == "OK LOOT 3 0", "a reader that is up to date gets its own number back and no drop");
    ring.Format(900, reply, sizeof reply);
    Check(std::string(reply) == "OK LOOT 3 0", "a reader that is ahead is set back to the newest drop");
    Add(ring, "records/items/a.dbr");
    ring.Format(3, reply, sizeof reply);
    Check(Parts(reply) == std::vector<std::string>({ "OK LOOT 4 0", "records/items/a.dbr||" }), "the same item dropping again is a new drop");
    Add(ring, "records/items/a.dbr", "records/affixes/p.dbr", "records/affixes/s.dbr");
    Add(ring, "records/items/a.dbr", "records/affixes/p.dbr");
    Add(ring, "records/items/a.dbr", "", "records/affixes/s.dbr");
    ring.Format(4, reply, sizeof reply);
    Check(Parts(reply) == std::vector<std::string>({ "OK LOOT 7 0", "records/items/a.dbr|records/affixes/p.dbr|records/affixes/s.dbr",
            "records/items/a.dbr|records/affixes/p.dbr|", "records/items/a.dbr||records/affixes/s.dbr" }),
        "a drop carries its prefix and its suffix, each in its own place, and an empty place when it has none");

    // More drops than one reply holds: the reader goes on from the number it was given, without a gap or a repeat.
    Ring many;
    for (int i = 1; i <= 300; ++i) Add(many, "records/items/gearweapons/swords1h/item_number_" + std::to_string(i) + ".dbr", "records/affixes/prefix_of_many.dbr");
    std::vector<std::string> seen;
    unsigned long long cursor = 0;
    int replies = 0;
    for (; replies < 100 && cursor < many.Newest(); ++replies)
    {
        char small[1024];
        many.Format(cursor, small, sizeof small);
        Check(std::strlen(small) < sizeof small, "a reply stays inside its buffer");
        const auto parts = Parts(small);
        unsigned long long last = 0, lost = 0;
        Check(std::sscanf(parts[0].c_str(), "OK LOOT %llu %llu", &last, &lost) == 2 && lost == 0 && last == cursor + parts.size() - 1 && parts.size() > 1,
            "a partial reply states the number of its last drop");
        seen.insert(seen.end(), parts.begin() + 1, parts.end());
        cursor = last;
    }
    bool inOrder = seen.size() == 300;
    for (size_t i = 0; inOrder && i < seen.size(); ++i)
        inOrder = seen[i] == "records/items/gearweapons/swords1h/item_number_" + std::to_string(i + 1) + ".dbr|records/affixes/prefix_of_many.dbr|";
    Check(replies > 1 && inOrder, "several small replies together give every drop once, in order");

    // More drops than the ring keeps.
    Ring full;
    const unsigned long long total = Capacity + 40;
    for (unsigned long long i = 1; i <= total; ++i) Add(full, "r/" + std::to_string(i));
    static char large[Capacity * 16];
    full.Format(0, large, sizeof large);
    auto parts = Parts(large);
    Check(full.Newest() == total && parts[0] == "OK LOOT " + std::to_string(total) + " 40" && parts.size() == Capacity + 1 &&
        parts[1] == "r/41||" && parts.back() == "r/" + std::to_string(total) + "||",
        "a reader that fell behind gets the drops still kept and the count of those it missed");
    full.Format(39, large, sizeof large);
    parts = Parts(large);
    Check(parts[0] == "OK LOOT " + std::to_string(total) + " 1" && parts[1] == "r/41||", "one missed drop is counted as one");
    full.Format(40, large, sizeof large);
    parts = Parts(large);
    Check(parts[0] == "OK LOOT " + std::to_string(total) + " 0" && parts[1] == "r/41||" && parts.size() == Capacity + 1, "the oldest drop still kept is not counted as missed");
    char tiny[8] = "x";
    full.Format(0, tiny, sizeof tiny);
    Check(tiny[0] == '\0', "a buffer too small for the header gets an empty reply");

    unsigned long long after = 99;
    Check(Parse("WATCH\tON", after) == Request::On && after == 0 && Parse("WATCH\tOFF", after) == Request::Off && Parse("WATCH\tSTATUS", after) == Request::Status,
        "the three switch commands are recognised");
    Check(Parse("POLL\t0", after) == Request::Poll && after == 0 && Parse("POLL\t1234567890123456789", after) == Request::Poll && after == 1234567890123456789ULL,
        "a poll carries the number the reader has seen");
    Check(Parse("POLL\t", after) == Request::Invalid && Parse("POLL\t12a", after) == Request::Invalid && after == 0 &&
        Parse("POLL\t-1", after) == Request::Invalid && Parse("POLL\t12345678901234567890", after) == Request::Invalid &&
        Parse("POLL", after) == Request::Invalid && Parse("WATCH\tON ", after) == Request::Invalid && Parse("", after) == Request::Invalid &&
        Parse(nullptr, after) == Request::Invalid,
        "anything else is refused, and a number that could overflow is not read");
    std::printf("loot watch state tests passed\n");
    return 0;
}
