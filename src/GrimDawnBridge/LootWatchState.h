#pragma once
#include <cstddef>
#include <cstdio>
#include <cstring>
#include <initializer_list>

// The game-free part of the loot watch: the record names of the items the game dropped, each with the
// record names of its prefix and suffix, kept in a ring and read by number. Nothing in this file knows
// the game, so it is tested without one.
namespace LootWatch
{
    // A record name with its terminator. The longest item record of the 1.3.1.2 base game has 98 characters.
    constexpr size_t MaxName = 160;
    // Drops kept. A reader that fell further behind is told how many it missed.
    constexpr size_t Capacity = 512;

    // Copies a record name the way the companion compares it: lower case, forward slashes. Only printable
    // ASCII without '|' is accepted, which keeps the two separators of a reply (tab between drops, '|'
    // between the three names of a drop) out of the names. Anything else leaves an empty name and
    // returns false.
    inline bool CopyName(char (&name)[MaxName], const char* text, size_t length)
    {
        name[0] = '\0';
        if (!text || length == 0 || length >= MaxName) return false;
        for (size_t i = 0; i < length; ++i)
        {
            unsigned char c = static_cast<unsigned char>(text[i]);
            if (c == '\\') c = '/';
            else if (c >= 'A' && c <= 'Z') c = static_cast<unsigned char>(c + ('a' - 'A'));
            if (c < 32 || c > 126 || c == '|') { name[0] = '\0'; return false; }
            name[i] = static_cast<char>(c);
        }
        name[length] = '\0';
        return true;
    }

    // An item without a prefix or a suffix has an empty text there.
    inline bool CopyOptionalName(char (&name)[MaxName], const char* text, size_t length)
    {
        if (length == 0) { name[0] = '\0'; return true; }
        return CopyName(name, text, length);
    }

    // One dropped item: its own record, and the records of its prefix and suffix (empty when it has none).
    struct Drop
    {
        char item[MaxName];
        char prefix[MaxName];
        char suffix[MaxName];
    };

    class Ring
    {
    public:
        // The number of the newest drop: 1 for the first one since the bridge was loaded, 0 before it.
        unsigned long long Newest() const { return count_; }

        void Add(const Drop& drop)
        {
            drops_[count_ % Capacity] = drop;
            ++count_;
        }

        // Answers "which drops came after number `after`": "OK LOOT <last> <lost>", then per drop a tab and
        // "<item>|<prefix>|<suffix>", oldest first, as many as fit. <last> is the number of the last drop
        // in the answer, which is what the reader asks after next time; <lost> is how many drops the ring
        // no longer had. A reader that is ahead of the ring, because the bridge was loaded anew, is set
        // back to the newest.
        void Format(unsigned long long after, char* out, size_t size) const
        {
            if (!out || size < HeaderRoom) { if (out && size) out[0] = '\0'; return; }
            unsigned long long first = after + 1, lost = 0;
            if (after > count_) first = count_ + 1;
            const unsigned long long oldest = count_ > Capacity ? count_ - Capacity + 1 : 1;
            if (first < oldest) { lost = oldest - first; first = oldest; }
            // How many names fit behind the header.
            size_t used = HeaderRoom;
            unsigned long long last = first - 1;
            while (last < count_)
            {
                const size_t length = Length(drops_[last % Capacity]);
                if (used + 1 + length >= size) break;
                used += 1 + length;
                ++last;
            }
            int written = std::snprintf(out, size, "OK LOOT %llu %llu", last, lost);
            if (written < 0) { out[0] = '\0'; return; }
            size_t at = static_cast<size_t>(written);
            for (unsigned long long number = first; number <= last; ++number)
            {
                const Drop& drop = drops_[(number - 1) % Capacity];
                out[at++] = '\t';
                for (const char* name : { drop.item, drop.prefix, drop.suffix })
                {
                    if (name != drop.item) out[at++] = '|';
                    const size_t length = std::strlen(name);
                    std::memcpy(out + at, name, length);
                    at += length;
                }
            }
            out[at] = '\0';
        }

    private:
        // "OK LOOT ", two numbers of at most 20 digits, a space and the terminator.
        static constexpr size_t HeaderRoom = 8 + 20 + 1 + 20 + 1;
        // The three names and the two separators between them.
        static size_t Length(const Drop& drop) { return std::strlen(drop.item) + 1 + std::strlen(drop.prefix) + 1 + std::strlen(drop.suffix); }
        Drop drops_[Capacity]{};
        unsigned long long count_ = 0;
    };

    enum class Request { On, Off, Status, Poll, Invalid };

    // The text after "LOOT\t" in a command. For Poll, `after` is the number the reader has already seen.
    inline Request Parse(const char* argument, unsigned long long& after)
    {
        after = 0;
        if (!argument) return Request::Invalid;
        if (std::strcmp(argument, "WATCH\tON") == 0) return Request::On;
        if (std::strcmp(argument, "WATCH\tOFF") == 0) return Request::Off;
        if (std::strcmp(argument, "WATCH\tSTATUS") == 0) return Request::Status;
        if (std::strncmp(argument, "POLL\t", 5) != 0) return Request::Invalid;
        const char* digits = argument + 5;
        if (!*digits) return Request::Invalid;
        // At most 19 digits, so the number cannot overflow.
        for (size_t i = 0; digits[i]; ++i)
        {
            if (i >= 19 || digits[i] < '0' || digits[i] > '9') { after = 0; return Request::Invalid; }
            after = after * 10 + static_cast<unsigned long long>(digits[i] - '0');
        }
        return Request::Poll;
    }
}
