#pragma once
#include <cstddef>
#include <cstdio>
#include <cstring>

// The game-free part of the live nearby list: what one map pass of the game showed of the boss-like
// monsters around the player, which pass is the one to report, and the text of the reply. Nothing in
// this file knows the game, so it is tested without one.
namespace LiveNearby
{
    // A record name with its terminator, the same bound as the loot watch uses.
    constexpr size_t MaxName = 160;
    // Boss-like monsters kept from one pass, and rows in one reply.
    constexpr size_t Capacity = 128;
    constexpr size_t MaxRows = 64;
    // The game's classifications that are listed: Hero 2, Boss 3, Quest 4, SuperBoss 5.
    constexpr unsigned MinRank = 2, MaxRank = 5, BossRank = 3;
    // How far from the player a monster is listed, measured on the ground (x and z).
    constexpr unsigned Range = 100, MaxRange = 250;

    // Only the extended client negotiates a larger radius. Keep the old wire command strictly bounded.
    inline unsigned Radius(const char* argument)
    {
        if (!argument) return 0;
        if (!std::strcmp(argument, "NEARBY")) return Range;
        if (!std::strcmp(argument, "NEARBY\t150")) return 150;
        if (!std::strcmp(argument, "NEARBY\t200")) return 200;
        if (!std::strcmp(argument, "NEARBY\t250")) return 250;
        return 0;
    }
    // A request buys the map passes of about one frame: those that start within this many microseconds
    // of the first one read after the request.
    constexpr unsigned long long BurstMicros = 8000;
    // A reported pass older than this many milliseconds is no longer reported, and a request that found
    // no map pass within this time buys nothing any more.
    constexpr unsigned long long FreshFor = 500;

    // Copies a record name the way the companion compares it: lower case, forward slashes. The text ends
    // at its terminator. Only printable ASCII without ',' and '|' is accepted, which keeps the separators
    // of a reply (tab between rows, comma between the fields of a row) out of the name, and the name must
    // have the shape of a record of the game: "records/", a path, a file name, ".dbr". Anything else, and
    // a text of MaxName characters or more, leaves an empty name and returns false.
    inline bool CopyRecord(char (&name)[MaxName], const char* text)
    {
        name[0] = '\0';
        if (!text) return false;
        size_t length = 0;
        for (; length < MaxName; ++length)
        {
            unsigned char c = static_cast<unsigned char>(text[length]);
            if (c == '\0') break;
            if (c == '\\') c = '/';
            else if (c >= 'A' && c <= 'Z') c = static_cast<unsigned char>(c + ('a' - 'A'));
            if (c < 32 || c > 126 || c == ',' || c == '|') { name[0] = '\0'; return false; }
            name[length] = static_cast<char>(c);
        }
        // "records/", at least one character of a file name that does not end the path, and ".dbr".
        if (length == MaxName || length < 8 + 1 + 4 || std::memcmp(name, "records/", 8) != 0 ||
            std::memcmp(name + length - 4, ".dbr", 4) != 0 || name[length - 5] == '/') { name[0] = '\0'; return false; }
        name[length] = '\0';
        return true;
    }

    // One boss-like monster as a pass saw it. `distance2` is the squared ground distance to the player.
    struct Row
    {
        unsigned id = 0, rank = 0, life = 0;
        bool alive = false;
        float x = 0, y = 0, z = 0, distance2 = 0;
        char record[MaxName]{};
    };

    struct Player
    {
        unsigned id = 0;
        float x = 0, y = 0, z = 0;
    };

    // None: nothing collected. Idle: the pass found no playable character. Sample: a pass with a player.
    enum class State { None, Idle, Sample };

    inline bool Before(const Row& a, const Row& b);

    // What one map pass collected.
    struct Pass
    {
        State state = State::None;
        Player player{};
        // Monsters of any rank at any distance the pass handed over, and the boss-like ones among them
        // that could not be read.
        unsigned considered = 0, unread = 0;
        // More boss-like monsters in range than there is room for.
        bool overflow = false;
        bool regional = false;
        // Microseconds the bridge's own code added to the pass.
        unsigned long long micros = 0;
        size_t count = 0;
        Row rows[Capacity];

        // Starts the pass anew. Without a player it is an idle pass and takes no rows.
        void Begin(const Player* current)
        {
            state = current ? State::Sample : State::Idle;
            player = current ? *current : Player{};
            considered = unread = 0;
            overflow = regional = false;
            micros = 0;
            count = 0;
        }

        // Copies the pass, of its rows only those that are in use.
        void CopyTo(Pass& other) const
        {
            other.state = state; other.player = player; other.considered = considered; other.unread = unread;
            other.overflow = overflow; other.regional = regional; other.micros = micros; other.count = count;
            for (size_t i = 0; i < count; ++i) other.rows[i] = rows[i];
        }

        // A monster the game hands over twice in one pass is kept once.
        void Add(const Row& row)
        {
            if (state != State::Sample) return;
            for (size_t i = 0; i < count; ++i) if (rows[i].id == row.id) return;
            if (count == Capacity)
            {
                overflow = true;
                // A flood of corpses or Heroes must not displace an incoming living boss.
                size_t worst = 0;
                for (size_t i = 1; i < count; ++i) if (Before(rows[worst], rows[i])) worst = i;
                if (Before(row, rows[worst])) rows[worst] = row;
                return;
            }
            rows[count++] = row;
        }
    };

    // Keep the ordinary map responsive if a loaded area repeatedly fails validation or the time budget.
    struct Retry
    {
        unsigned long long until = 0;
        unsigned delay = 0;
        void Miss(unsigned long long now)
        {
            delay = !delay ? 2000 : delay < 16000 ? delay * 2 : 16000;
            until = now + delay;
        }
    };

    // Whether a request made at `askedAt` (0: none) still buys a burst at `now`. Times are in milliseconds.
    // A request that waited longer was made for a map that never came, by a page that may be gone.
    inline bool StillWanted(unsigned long long askedAt, unsigned long long now)
    { return askedAt != 0 && now >= askedAt && now - askedAt <= FreshFor; }

    // Whether a pass belongs to the burst a request bought. Times are in microseconds.
    struct Burst
    {
        bool open = false;
        unsigned long long startedAt = 0;

        bool Continues(unsigned long long now) const { return open && now >= startedAt && now - startedAt <= BurstMicros; }
        void Open(unsigned long long now) { open = true; startedAt = now; }
        void Close() { open = false; }
    };

    // What a reply is written from: the reported pass, its number and when it started (milliseconds).
    struct View
    {
        Pass pass;
        unsigned long long sample = 0, startedAt = 0;
    };

    // Two passes: the one being collected and the one that is reported. The game's thread fills the first
    // and swaps the two at the end of a pass; the pipe's thread copies the second out. The caller holds a
    // lock around Publish and around Copy, and nothing slower than those two runs under it.
    class Board
    {
    public:
        Pass& Collecting() { return passes_[1 - shown_]; }
        const Pass& Shown() const { return passes_[shown_]; }
        unsigned long long Sample() const { return sample_; }
        unsigned long long StartedAt() const { return shownAt_; }

        // The collected pass becomes the reported one, unless it is a later pass of the same burst that
        // looked at fewer monsters than the reported one: with the corner minimap and the full map both
        // on screen the game runs two passes a frame, and the one that covers more is the one to keep.
        // A richer pass never outlasts its burst, an idle pass, or another character. `startedAt` is when
        // the collected pass began: a pass that took long is as old as its beginning.
        bool Publish(unsigned long long startedAt, bool firstOfBurst)
        {
            const Pass& candidate = Collecting();
            const Pass& current = Shown();
            if (candidate.state == State::None) return false;
            const bool replace = firstOfBurst || candidate.state == State::Idle || current.state != State::Sample ||
                candidate.player.id != current.player.id ||
                (candidate.regional != current.regional ? candidate.regional : candidate.considered >= current.considered);
            if (!replace) return false;
            shown_ = 1 - shown_;
            shownAt_ = startedAt;
            if (candidate.state == State::Sample) ++sample_;
            return true;
        }

        void Copy(View& view) const
        {
            Shown().CopyTo(view.pass);
            view.sample = sample_;
            view.startedAt = shownAt_;
        }

    private:
        Pass passes_[2];
        int shown_ = 0;
        unsigned long long sample_ = 0, shownAt_ = 0;
    };

    // "OK LIVE_NEARBY", three numbers of at most 20 digits, one of 10, three of at most 16 characters,
    // two of 10, one digit, three digits, ten spaces and the terminator: 163. A reply needs a buffer of
    // at least this size.
    constexpr size_t HeaderRoom = 192;
    // A tab, three numbers of at most 10 digits, one digit, three numbers of at most 16 characters,
    // seven commas, a name and the terminator: 248.
    constexpr size_t RowRoom = 256;

    // The order of the rows: living ones first, then boss and above, then the nearest.
    inline bool Before(const Row& a, const Row& b)
    {
        if (a.alive != b.alive) return a.alive;
        const bool bossA = a.rank >= BossRank, bossB = b.rank >= BossRank;
        if (bossA != bossB) return bossA;
        if (a.distance2 != b.distance2) return a.distance2 < b.distance2;
        return a.id < b.id;
    }

    // Select before truncating. Neither a Hero hidden by the filter nor a distant row consumes a slot.
    inline size_t Select(const Pass& pass, unsigned minRank, unsigned radius, bool livingOnly,
        unsigned char (&order)[Capacity])
    {
        size_t used = 0;
        const float limit = static_cast<float>(radius * radius);
        for (size_t i = 0; i < pass.count; ++i)
        {
            const Row& row = pass.rows[i];
            if (row.rank < minRank || (livingOnly && !row.alive) || !(row.distance2 <= limit)) continue;
            size_t at = used++;
            for (; at > 0 && Before(row, pass.rows[order[at - 1]]); --at) order[at] = order[at - 1];
            order[at] = static_cast<unsigned char>(i);
        }
        return used;
    }

    // Only derived, immutable values leave the board. The canvas never keeps a game pointer.
    struct RadarSnapshot
    {
        static constexpr size_t Limit = 24;
        size_t count = 0;
        bool valid = false, regional = false;
        Row rows[Limit];
    };

    // Test visibility before spending a slot. A panned map may hide all of the nearest rows.
    struct AllVisible { bool operator()(const Row&, size_t) const { return true; } };
    template<class Visible = AllVisible>
    inline void Snapshot(const Board& source, RadarSnapshot& out, unsigned long long now,
        unsigned long long since, unsigned minRank, unsigned radius, Visible visible = {})
    {
        out.count = 0;
        out.valid = out.regional = false;
        const Pass& pass = source.Shown();
        const auto start = source.StartedAt();
        if (!since || start <= since || now < start || now - start >= FreshFor ||
            pass.state != State::Sample || !pass.player.id || (minRank != 2 && minRank != 3) ||
            (radius != Range && radius != 150 && radius != 200 && radius != MaxRange)) return;
        out.valid = true;
        out.regional = pass.regional;
        unsigned char order[Capacity];
        const auto selected = Select(pass, minRank, radius, true, order);
        for (size_t i = 0; i < selected && out.count < RadarSnapshot::Limit; ++i)
        {
            const auto& row = pass.rows[order[i]];
            if (visible(row, out.count)) out.rows[out.count++] = row;
        }
    }

    // The reply to "NEARBY", written from a copy so that no lock is held meanwhile. `now` is in milliseconds.
    //   OK LIVE_NEARBY WAITING   no pass that began in the last FreshFor milliseconds is reported
    //   OK LIVE_NEARBY IDLE      the reported pass found no playable character
    //   OK LIVE_NEARBY <sample> <ageMs> <micros> <playerId> <px> <py> <pz> <considered> <unread> <truncated> <count>
    //       then per row a tab and <id>,<rank>,<life>,<alive>,<x>,<y>,<z>,<record>
    // Whole rows only, as many as fit and at most MaxRows; <truncated> is 1 when a row that qualified is
    // not in the reply.
    inline void Format(const View& view, unsigned long long now, char* out, size_t size, unsigned radius = Range)
    {
        if (!out || size == 0) return;
        out[0] = '\0';
        if (size < HeaderRoom) return;
        const Pass& pass = view.pass;
        const unsigned long long age = now > view.startedAt ? now - view.startedAt : 0;
        if (pass.state == State::None || age > FreshFor) { std::snprintf(out, size, "OK LIVE_NEARBY WAITING"); return; }
        if (pass.state == State::Idle) { std::snprintf(out, size, "OK LIVE_NEARBY IDLE"); return; }

        unsigned char order[Capacity];
        const size_t selected = Select(pass, MinRank, radius, false, order);
        // The rows are written behind the room kept for the header, then moved up against it.
        size_t used = HeaderRoom, written = 0;
        for (; written < selected && written < MaxRows; ++written)
        {
            const Row& row = pass.rows[order[written]];
            char text[RowRoom];
            const int length = std::snprintf(text, sizeof text, "\t%u,%u,%u,%d,%.9g,%.9g,%.9g,%s", row.id, row.rank, row.life,
                row.alive ? 1 : 0, row.x, row.y, row.z, row.record);
            if (length <= 0 || static_cast<size_t>(length) >= sizeof text || used + static_cast<size_t>(length) >= size) break;
            std::memcpy(out + used, text, static_cast<size_t>(length));
            used += static_cast<size_t>(length);
        }
        char header[HeaderRoom];
        const int length = std::snprintf(header, sizeof header, "OK LIVE_NEARBY %llu %llu %llu %u %.9g %.9g %.9g %u %u %d %zu%s",
            view.sample, age, pass.micros, pass.player.id, pass.player.x, pass.player.y, pass.player.z, pass.considered, pass.unread,
            pass.overflow || written < selected ? 1 : 0, written,
            radius == Range ? "" : (pass.regional ? " REGIONS" : " MAP"));
        if (length <= 0 || static_cast<size_t>(length) >= sizeof header) { out[0] = '\0'; return; }
        std::memcpy(out, header, static_cast<size_t>(length));
        std::memmove(out + length, out + HeaderRoom, used - HeaderRoom);
        out[static_cast<size_t>(length) + used - HeaderRoom] = '\0';
    }

}
