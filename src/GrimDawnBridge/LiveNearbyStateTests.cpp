#include "LiveNearbyState.h"
#include <cstdio>
#include <cstdlib>
#include <memory>
#include <string>
#include <vector>
using namespace LiveNearby;
void Check(bool condition, const char* label)
{
    if (!condition) { std::fprintf(stderr, "FAIL %s\n", label); std::exit(1); }
    std::printf("PASS %s\n", label);
}
// Splits a reply at its tabs: the header first, then one row per monster.
std::vector<std::string> Parts(const std::string& reply)
{
    std::vector<std::string> parts(1);
    for (char c : reply) { if (c == '\t') parts.emplace_back(); else parts.back() += c; }
    return parts;
}
const Player player{ 9080, 100.0f, 2.0f, 200.0f };
// A monster `east` and `south` of the player, on the ground.
Row Make(unsigned id, unsigned rank, bool alive, float east, float south, const std::string& record)
{
    Row row;
    row.id = id; row.rank = rank; row.life = alive ? 2u : 3u; row.alive = alive;
    row.x = player.x + east; row.y = 1.5f; row.z = player.z + south;
    row.distance2 = east * east + south * south;
    if (!CopyRecord(row.record, record.c_str())) { std::fprintf(stderr, "FAIL test record %s\n", record.c_str()); std::exit(1); }
    return row;
}
// The reply for a buffer of `size` characters. Nothing may be written behind the buffer.
std::string Text(const Board& board, unsigned long long now, size_t size = 8192)
{
    static View view;
    board.Copy(view);
    std::vector<char> buffer(size + 32, '#');
    Format(view, now, buffer.data(), size);
    for (size_t i = size; i < buffer.size(); ++i)
        if (buffer[i] != '#') { std::fprintf(stderr, "FAIL the reply was written past its buffer of %zu\n", size); std::exit(1); }
    if (size == 0) return "";
    return std::string(buffer.data());
}
// Collects a pass with `considered` monsters and the given rows, and offers it for reporting.
bool Offer(Board& board, const Player* who, unsigned considered, const std::vector<Row>& rows, unsigned long long now, bool firstOfBurst)
{
    Pass& pass = board.Collecting();
    pass.Begin(who);
    pass.considered = considered;
    for (const Row& row : rows) pass.Add(row);
    return board.Publish(now, firstOfBurst);
}
struct Header { unsigned long long sample = 0, age = 0, micros = 0; unsigned playerId = 0; float x = 0, y = 0, z = 0; unsigned considered = 0, unread = 0; int truncated = -1; size_t count = 0; };
bool Read(const std::string& header, Header& h)
{
    return std::sscanf(header.c_str(), "OK LIVE_NEARBY %llu %llu %llu %u %f %f %f %u %u %d %zu", &h.sample, &h.age, &h.micros, &h.playerId,
        &h.x, &h.y, &h.z, &h.considered, &h.unread, &h.truncated, &h.count) == 11;
}
int main()
{
    char name[MaxName];
    Check(CopyRecord(name, "Records\\Creatures\\Enemies\\Boss&Quest\\Viloth.dbr") && std::string(name) == "records/creatures/enemies/boss&quest/viloth.dbr",
        "a record name is kept in lower case with forward slashes");
    Check(CopyRecord(name, "records/a b (c)'s.dbr") && std::string(name) == "records/a b (c)'s.dbr", "spaces and punctuation of a record name are kept");
    const auto named = [](size_t length) { return "records/" + std::string(length - 12, 'a') + ".dbr"; };
    Check(CopyRecord(name, named(MaxName - 1).c_str()) && std::strlen(name) == MaxName - 1 && CopyRecord(name, "RECORDS/A.DBR") && std::string(name) == "records/a.dbr",
        "the longest name that fits is kept whole, and so is the shortest there can be");
    Check(!CopyRecord(name, named(MaxName).c_str()) && name[0] == '\0' && !CopyRecord(name, named(4 * MaxName).c_str()) && name[0] == '\0',
        "a name that does not fit is refused, not cut");
    Check(!CopyRecord(name, "") && !CopyRecord(name, nullptr) && name[0] == '\0', "an empty or missing text is refused");
    Check(!CopyRecord(name, "records/a,b.dbr") && name[0] == '\0' && !CopyRecord(name, "records/a|b.dbr") && !CopyRecord(name, "records/a\tb.dbr") &&
        !CopyRecord(name, "records/a\nb.dbr") && !CopyRecord(name, "records/a\x80" "b.dbr") && !CopyRecord(name, "records/a\x7F" "b.dbr") && name[0] == '\0',
        "a name with a separator of the reply, a control character or a character outside ASCII is refused");
    Check(!CopyRecord(name, "creatures/enemies/a.dbr") && name[0] == '\0' && !CopyRecord(name, "xrecords/a.dbr") && !CopyRecord(name, "records/a.txt") &&
        !CopyRecord(name, "records/a.dbr ") && !CopyRecord(name, "records/.dbr") && !CopyRecord(name, "records/creatures/.dbr") &&
        !CopyRecord(name, "records.dbr") && !CopyRecord(name, "records/") && !CopyRecord(name, ".dbr") && name[0] == '\0',
        "a text that is not shaped like a record of the game is refused: records/, a path, a file name, .dbr");

    // What one pass keeps.
    auto pass = std::make_unique<Pass>();
    pass->Begin(nullptr);
    pass->Add(Make(1, 3, true, 1, 0, "records/x.dbr"));
    Check(pass->state == State::Idle && pass->count == 0 && pass->player.id == 0, "a pass without a player is idle and takes no rows");
    pass->Begin(&player);
    pass->considered = 7; pass->unread = 2; pass->micros = 5; pass->overflow = true;
    pass->Add(Make(1, 3, true, 1, 0, "records/x.dbr"));
    pass->Add(Make(1, 3, true, 9, 9, "records/other.dbr"));
    Check(pass->state == State::Sample && pass->count == 1 && pass->rows[0].x == player.x + 1 && std::string(pass->rows[0].record) == "records/x.dbr",
        "a monster the game hands over twice in one pass is kept once, as it was first seen");
    pass->Begin(&player);
    Check(pass->count == 0 && pass->considered == 0 && pass->unread == 0 && pass->micros == 0 && !pass->overflow && pass->player.id == player.id,
        "beginning a pass forgets the pass before it");
    for (unsigned id = 1; id <= Capacity; ++id) pass->Add(Make(id, 2, true, 1, 0, "records/x.dbr"));
    Check(pass->count == Capacity && !pass->overflow, "a pass keeps as many boss-like monsters as it has room for");
    pass->Add(Make(Capacity, 2, true, 1, 0, "records/x.dbr"));
    Check(pass->count == Capacity && !pass->overflow, "a monster it already has does not count as one too many");
    pass->Add(Make(Capacity + 1, 2, true, 1, 0, "records/x.dbr"));
    Check(pass->count == Capacity && pass->overflow, "one more than there is room for is left out and remembered");

    // A request, and the burst it buys.
    Check(!StillWanted(0, 1000) && StillWanted(1000, 1000) && StillWanted(1000, 1000 + FreshFor) && !StillWanted(1000, 1001 + FreshFor) &&
        !StillWanted(1000, 999), "a request buys a burst only while it is fresh, and none was made at time 0");
    Burst burst;
    Check(!burst.Continues(0) && !burst.Continues(5000), "no burst runs before a request opened one");
    burst.Open(5000);
    Check(burst.Continues(5000) && burst.Continues(5000 + BurstMicros) && !burst.Continues(5001 + BurstMicros) && !burst.Continues(4999),
        "a burst takes the passes that start within its time, and no others");
    burst.Close();
    Check(!burst.Continues(5000), "a closed burst takes no pass");

    // Which pass is reported.
    auto board = std::make_unique<Board>();
    Check(Text(*board, 1000) == "OK LIVE_NEARBY WAITING" && board->Sample() == 0, "before any pass the reply says that it is waiting for one");
    Check(!board->Publish(1000, true) && Text(*board, 1000) == "OK LIVE_NEARBY WAITING", "a pass that was never begun is not reported");
    const std::vector<Row> four = {
        Make(11, 2, true, 10, 0, "Records/Creatures/Enemies/Hero/A.dbr"),
        Make(12, 4, true, 0, 30, "records/creatures/enemies/boss&quest/b.dbr"),
        Make(13, 3, false, 5, 0, "records/c.dbr"),
        Make(14, 2, true, 0, -4, "records/d.dbr") };
    {
        Pass& collecting = board->Collecting();
        collecting.Begin(&player);
        collecting.considered = 9; collecting.unread = 1; collecting.micros = 37;
        for (const Row& row : four) collecting.Add(row);
    }
    Check(Text(*board, 1000) == "OK LIVE_NEARBY WAITING", "a pass that is still being collected is not reported");
    Check(board->Publish(1000, true) && board->Sample() == 1, "the first pass of a burst is reported, from its beginning on, and gets the next number");
    Check(Text(*board, 1000) == "OK LIVE_NEARBY 1 0 37 9080 100 2 200 9 1 0 4"
            "\t12,4,2,1,100,1.5,230,records/creatures/enemies/boss&quest/b.dbr"
            "\t14,2,2,1,100,1.5,196,records/d.dbr"
            "\t11,2,2,1,110,1.5,200,records/creatures/enemies/hero/a.dbr"
            "\t13,3,3,0,105,1.5,200,records/c.dbr",
        "a reply names the pass, the player and every row: the living first, then boss and above, then the nearest");
    Check(Text(*board, 1250).rfind("OK LIVE_NEARBY 1 250 37 9080 ", 0) == 0 && Text(*board, 900).rfind("OK LIVE_NEARBY 1 0 37 ", 0) == 0,
        "the age of the pass is counted when the reply is written, and never below zero");
    Check(Text(*board, 1000 + FreshFor).rfind("OK LIVE_NEARBY 1 500 ", 0) == 0 && Text(*board, 1001 + FreshFor) == "OK LIVE_NEARBY WAITING",
        "a pass that is too old is not reported as if it were the state of the game");

    Check(!Offer(*board, &player, 5, { four[0] }, 1004, false) && board->Sample() == 1 && board->Shown().considered == 9 && board->Shown().count == 4,
        "a later pass of the same burst that looked at fewer monsters does not replace the wider one");
    Check(Offer(*board, &player, 9, { four[1] }, 1005, false) && board->Sample() == 2 && board->Shown().count == 1,
        "a later pass of the same burst that looked at as many monsters replaces it");
    Check(Offer(*board, &player, 12, four, 1006, false) && board->Sample() == 3 && board->Shown().considered == 12, "and so does a wider one");
    Check(Offer(*board, &player, 3, { four[2] }, 1200, true) && board->Sample() == 4 && board->Shown().considered == 3 &&
        Text(*board, 1200).rfind("OK LIVE_NEARBY 4 0 0 9080 100 2 200 3 0 0 1\t13,3,3,0,", 0) == 0,
        "the first pass of the next burst always replaces the one before it, however wide that was");
    const Player other{ 6441988, 1.0f, 2.0f, 3.0f };
    Offer(*board, &player, 50, four, 1400, true);
    Check(Offer(*board, &other, 1, {}, 1401, false) && board->Sample() == 6 && Text(*board, 1401) == "OK LIVE_NEARBY 6 0 0 6441988 1 2 3 1 0 0 0",
        "a pass of another character replaces a wider pass of the same burst, and a pass with nothing in range is a reply with no rows");
    Offer(*board, &player, 50, four, 1600, true);
    Check(Offer(*board, nullptr, 0, {}, 1601, false) && board->Sample() == 7 && Text(*board, 1601) == "OK LIVE_NEARBY IDLE",
        "an idle pass replaces a wider pass of the same burst, and takes no number");
    Check(Offer(*board, &player, 2, { four[0] }, 1602, false) && board->Sample() == 8 && Text(*board, 1602).rfind("OK LIVE_NEARBY 8 0 0 9080 ", 0) == 0,
        "after an idle pass any pass with a player is reported");
    Offer(*board, nullptr, 0, {}, 1700, true);
    Check(Text(*board, 1701 + FreshFor) == "OK LIVE_NEARBY WAITING", "an idle pass grows too old like any other");

    // What fits into a reply.
    std::vector<Row> many;
    for (unsigned id = 1; id <= 70; ++id) many.push_back(Make(id, 2, true, static_cast<float>(id), 0, "records/creatures/enemies/hero/x.dbr"));
    Offer(*board, &player, 70, many, 2000, true);
    {
        const auto parts = Parts(Text(*board, 2000));
        Header header;
        Check(Read(parts[0], header) && header.count == MaxRows && header.truncated == 1 && parts.size() == 1 + MaxRows &&
            parts[1].rfind("1,2,2,1,101,", 0) == 0 && parts[MaxRows].rfind("64,2,2,1,164,", 0) == 0,
            "a reply has at most its number of rows, the nearest ones, and says that it was cut");
    }
    many.resize(MaxRows);
    Offer(*board, &player, 64, many, 2200, true);
    {
        const auto parts = Parts(Text(*board, 2200));
        Header header;
        Check(Read(parts[0], header) && header.count == MaxRows && header.truncated == 0 && parts.size() == 1 + MaxRows, "exactly as many rows as fit are not a cut reply");
        board->Collecting().Begin(&player);
        board->Collecting().overflow = true;
        board->Collecting().Add(many[0]);
        board->Publish(2201, true);
        Header cut;
        Check(Read(Parts(Text(*board, 2201))[0], cut) && cut.count == 1 && cut.truncated == 1 && Parts(Text(*board, 2201)).size() == 2,
            "a pass that had no room for a monster says so in every reply, and no row of an earlier pass comes with it");
    }
    const std::string longName = "records/" + std::string(MaxName - 13, 'n') + ".dbr";
    std::vector<Row> wide;
    for (unsigned id = 1; id <= MaxRows; ++id) wide.push_back(Make(4000000000u + id, 5, true, -99.123456f, 0.000123456f, longName));
    Offer(*board, &player, 64, wide, 2400, true);
    for (size_t size : { size_t(8192), size_t(4096), size_t(700), size_t(450), size_t(193), size_t(192) })
    {
        const std::string reply = Text(*board, 2400, size);
        const auto parts = Parts(reply);
        Header header;
        bool whole = Read(parts[0], header) && reply.size() < size && header.count == parts.size() - 1 && header.count < MaxRows && header.truncated == 1;
        for (size_t i = 1; whole && i < parts.size(); ++i) whole = parts[i].size() > longName.size() && parts[i].compare(parts[i].size() - longName.size(), longName.size(), longName) == 0;
        char label[128];
        std::snprintf(label, sizeof label, "a reply of %zu characters holds whole rows only, as many as fit, and says that it was cut", size);
        Check(whole, label);
    }
    Check(Parts(Text(*board, 2400, 8192)).size() > 30 && Parts(Text(*board, 2400, 192)).size() == 1, "the longest rows still fit by the dozen, and a buffer with room for the header alone gets no row");
    Check(Text(*board, 2400, 191).empty() && Text(*board, 2400, 1).empty() && Text(*board, 2400, 0).empty(), "a buffer too small for the header gets an empty reply");
    {
        static View view;
        board->Copy(view);
        Format(view, 2400, nullptr, 8192);
        Check(view.sample == board->Sample() && view.startedAt == 2400 && view.pass.count == board->Shown().count && view.pass.considered == 64,
            "what a reply is written from is a copy of the reported pass, its number and its beginning");
    }

    Check(Radius("NEARBY") == 100 && Radius("NEARBY\t150") == 150 &&
        Radius("NEARBY\t200") == 200 && Radius("NEARBY\t250") == 250, "only explicit extended requests go past 100");
    Check(!Radius("nearby") && !Radius("NEARBY ") && !Radius("NEARBY\t1") && !Radius("NEARBY\t250\t") &&
        !Radius("NEARBY\t251") && !Radius("") && !Radius(nullptr), "anything else is refused");

    const std::vector<Row> targets = {
        Make(1, 2, true, 5, 0, "records/hero.dbr"), Make(2, 4, false, 8, 0, "records/corpse.dbr"),
        Make(3, 3, true, 120, 90, "records/boss.dbr"), Make(4, 5, true, 200, 0, "records/superboss.dbr"),
        Make(5, 4, true, 250, 0, "records/quest.dbr")
    };
    Offer(*board, &player, 5, targets, 3000, true);
    Retry backoff;
    backoff.Miss(1000);
    Check(backoff.until == 3000, "discarded regional scans pause for two seconds");
    for (int i = 0; i < 10; ++i) backoff.Miss(backoff.until);
    Check(backoff.delay == 16000, "a persistent failure cannot cause a walk every frame");
    RadarSnapshot radar;
    Snapshot(*board, radar, 3001, 2999, 3, 100);
    Check(radar.valid && !radar.count, "no corpse, hidden hero or out-of-range target");
    Snapshot(*board, radar, 3001, 2999, 2, 150);
    Check(radar.count == 2 && radar.rows[0].id == 3 && radar.rows[1].id == 1, "living ranked targets at inclusive horizontal range");
    Snapshot(*board, radar, 3499, 2999, 3, 200);
    Check(radar.count == 2 && radar.rows[1].id == 4, "a 499 ms old pass is visible, with heroes disabled");
    Snapshot(*board, radar, 3500, 2999, 2, 250);
    Check(!radar.valid && !radar.count, "500 ms is stale");
    Snapshot(*board, radar, 3005, 3000, 2, 250);
    Check(!radar.valid, "a renewed radar cannot replay a pre-activation pass");
    Snapshot(*board, radar, 2999, 2900, 2, 250);
    Check(!radar.valid, "future timestamps rejected");
    static View raw;
    board->Copy(raw);
    raw.pass.regional = true;
    char reply[8192];
    Format(raw, 3001, reply, sizeof reply, 200);
    Check(std::strstr(reply, " 4 REGIONS\t") && !std::strstr(reply, "quest.dbr"), "extended filtering and source on the wire");
    Format(raw, 3001, reply, sizeof reply);
    Check(std::strstr(reply, " 0 0 2\t") && !std::strstr(reply, "boss.dbr") && !std::strstr(reply, "REGIONS"),
        "a legacy request cannot receive a wider row or source field");
    auto& crowd = board->Collecting();
    crowd.Begin(&player);
    for (unsigned id = 10; id < Capacity + 10; ++id) crowd.Add(Make(id, 2, true, 10, 0, "records/hero.dbr"));
    crowd.Add(targets[2]);
    crowd.regional = true;
    board->Publish(4000, true);
    Snapshot(*board, radar, 4001, 3900, 3, 200);
    Check(radar.valid && radar.regional && radar.count == 1 && radar.rows[0].id == 3,
        "a late boss survives a full pass of filtered heroes");
    Snapshot(*board, radar, 4001, 3900, 2, 200);
    Check(radar.count == 24 && radar.rows[0].id == 3, "the canvas bounds its own draw budget");
    Snapshot(*board, radar, 4001, 3900, 2, 200, [](const Row& row, size_t) { return row.id >= 90; });
    Check(radar.valid && radar.count == 24 && radar.rows[0].id == 90 && radar.rows[23].id == 113,
        "off-screen targets on a panned map do not consume the live budget");
    Snapshot(*board, radar, 4001, 3900, 2, 200, [](const Row&, size_t) { return false; });
    Check(radar.valid && !radar.count, "a map panned away from all sightings is fresh and empty");
    Offer(*board, nullptr, 0, {}, 4002, false);
    Snapshot(*board, radar, 4003, 3900, 2, 250);
    Check(!radar.valid && !radar.count, "the menu clears live sightings immediately");
    std::printf("live nearby state tests passed\n");
    return 0;
}
