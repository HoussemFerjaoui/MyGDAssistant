#pragma once
#include <atomic>
#include <cstddef>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <memory>
#include <string>
#include <vector>

// The game-free part of the in-game panel. The companion describes what its own window shows as a list
// of records (texts, buttons, boxes, lists, tabs), and reads back what the player did with them. Nothing
// in this file knows the game, Windows or the drawing library, so it is tested without them.
//
// A description is text: records separated by RecordSeparator, the fields of a record by FieldSeparator.
// The first field of a record is one character, its kind. Inside a field, "\n" stands for a line break
// and "\\" for a backslash. The records, with their fields after the kind:
//
//   W  title, subtitle                                     the page's heading
//   T  style, text                                         style: 0 plain, 1 heading, 2 strong, 3 dim
//   B  id, enabled, style, label, tooltip                  a button; style 1 is the page's main button
//   C  id, enabled, checked, label, tooltip                a tick box
//   E  id, enabled, maximum length, text, hint             a line of text to edit
//   O  id, enabled, selected, tooltip, item...             a drop-down list
//   S  id, enabled, minimum, maximum, step, value, tooltip a slider of whole numbers
//   P  percent                                             a progress bar
//   G  id, enabled, total, selected, first, share, columns, rows, mark of the selected row (0: none),
//      then per column its heading and weight, then per row its key and its cells
//                                                          a list; the rows are first .. first+rows-1. A
//                                                          row's key is not shown: it tells the row from
//                                                          another one that shows the same texts.
//   D  id, caption, text, default, escape, then per button its label and result
//                                                          a question that must be answered first
//   -                                                      a line
//   [ ]   a row of things side by side          < >   the same, wrapping at the edge
//   ( )   things kept together                  { id  }   a card
//   N  id, weight...   | (next column)   n      columns
//   A  id, selected, label...   a               tabs; only the selected tab's content follows
//   X  id, label   x                            a part that folds away
namespace Overlay
{
    constexpr char FieldSeparator = '\x1F';
    constexpr char RecordSeparator = '\x1E';
    // Limits on one description. A page of the companion is a few kilobytes and a few hundred records.
    constexpr size_t MaxDescription = 1 << 20;
    constexpr size_t MaxNodes = 20000;
    constexpr size_t MaxDepth = 32;
    constexpr size_t MaxEvents = 256;
    constexpr size_t MaxEventText = 512;

    struct Node
    {
        char kind = 0;
        std::vector<std::string> fields;
        // For a record that opens something: the place of the record that closes it.
        size_t end = 0;

        const std::string& Text(size_t index) const
        {
            static const std::string empty;
            return index < fields.size() ? fields[index] : empty;
        }
        long long Number(size_t index, long long fallback = 0) const
        {
            if (index >= fields.size() || fields[index].empty()) return fallback;
            char* stop = nullptr;
            const long long value = std::strtoll(fields[index].c_str(), &stop, 10);
            return stop && *stop == '\0' ? value : fallback;
        }
        bool Flag(size_t index) const { return Number(index) != 0; }
    };

    struct Model
    {
        // How many of the player's actions the companion had handled when it wrote this description.
        unsigned long long ack = 0;
        std::vector<Node> nodes;
    };

    inline char Closing(char kind)
    {
        switch (kind)
        {
        case '[': return ']';
        case '<': return '>';
        case '(': return ')';
        case '{': return '}';
        case 'N': return 'n';
        case 'A': return 'a';
        case 'X': return 'x';
        default: return 0;
        }
    }
    inline bool IsClosing(char kind) { return kind == ']' || kind == '>' || kind == ')' || kind == '}' || kind == 'n' || kind == 'a' || kind == 'x'; }

    // The fewest fields a record of this kind may have; -1 for a kind that does not exist.
    inline int MinimumFields(char kind)
    {
        switch (kind)
        {
        case 'W': return 2;
        case 'T': return 2;
        case 'B': case 'C': case 'E': return 5;
        case 'O': return 4;
        case 'S': return 7;
        case 'P': return 1;
        case 'G': return 9;
        case 'D': return 7;
        case 'N': return 2;
        case 'A': return 3;
        case 'X': return 2;
        case '{': return 1;
        case '-': case '|': case '[': case '<': case '(':
        case ']': case '>': case ')': case '}': case 'n': case 'a': case 'x': return 0;
        default: return -1;
        }
    }

    inline bool ReadNumber(const std::string& text, long long minimum, long long maximum, long long& value)
    {
        if (text.empty() || text.size() > 18) return false;
        char* stop = nullptr;
        value = std::strtoll(text.c_str(), &stop, 10);
        return stop && *stop == '\0' && value >= minimum && value <= maximum;
    }

    // Turns a description into records. Anything that is not exactly a description gives nothing: the
    // panel then keeps showing what it showed before.
    inline std::shared_ptr<const Model> ParseDescription(const std::string& text, unsigned long long ack)
    {
        auto model = std::make_shared<Model>();
        model->ack = ack;
        std::vector<size_t> open;
        size_t at = 0;
        while (at < text.size())
        {
            size_t stop = text.find(RecordSeparator, at);
            if (stop == std::string::npos) stop = text.size();
            if (stop > at)
            {
                if (model->nodes.size() >= MaxNodes) return nullptr;
                Node node;
                size_t field = at;
                bool first = true;
                while (field <= stop)
                {
                    size_t fieldEnd = text.find(FieldSeparator, field);
                    if (fieldEnd == std::string::npos || fieldEnd > stop) fieldEnd = stop;
                    if (first)
                    {
                        if (fieldEnd - field != 1) return nullptr;
                        node.kind = text[field];
                        first = false;
                    }
                    else
                    {
                        std::string value;
                        value.reserve(fieldEnd - field);
                        for (size_t i = field; i < fieldEnd; ++i)
                        {
                            const char c = text[i];
                            if (c == '\\' && i + 1 < fieldEnd)
                            {
                                const char next = text[++i];
                                value.push_back(next == 'n' ? '\n' : next);
                            }
                            else if (static_cast<unsigned char>(c) < 0x20) return nullptr;
                            else value.push_back(c);
                        }
                        node.fields.push_back(std::move(value));
                    }
                    field = fieldEnd + 1;
                }
                const int minimum = MinimumFields(node.kind);
                if (minimum < 0 || node.fields.size() < static_cast<size_t>(minimum)) return nullptr;
                long long columns = 0, rows = 0, number = 0;
                if (node.kind == 'G')
                {
                    // A list says how many columns and rows follow, and exactly that many must follow.
                    if (!ReadNumber(node.fields[6], 1, 16, columns) || !ReadNumber(node.fields[7], 0, 500, rows) ||
                        !ReadNumber(node.fields[2], 0, 100000000, number) || rows > number ||
                        !ReadNumber(node.fields[4], 0, number - rows, number) ||
                        node.fields.size() != static_cast<size_t>(9 + 2 * columns + rows * (columns + 1))) return nullptr;
                }
                else if (node.kind == 'D')
                {
                    const size_t buttons = (node.fields.size() - 5) / 2;
                    if ((node.fields.size() - 5) % 2 != 0 || buttons == 0 || buttons > 4 ||
                        !ReadNumber(node.fields[3], 0, static_cast<long long>(buttons) - 1, number) ||
                        !ReadNumber(node.fields[4], 0, static_cast<long long>(buttons) - 1, number)) return nullptr;
                }
                else if (node.kind == 'A')
                {
                    if (!ReadNumber(node.fields[1], 0, static_cast<long long>(node.fields.size()) - 3, number)) return nullptr;
                }
                else if (node.kind == 'O')
                {
                    // -1: nothing is selected.
                    if (!ReadNumber(node.fields[2], -1, static_cast<long long>(node.fields.size()) - 5, number)) return nullptr;
                }
                else if (node.kind == 'N' && node.fields.size() > 9) return nullptr;
                // An id names a thing on screen and comes back in the player's actions: keep it plain.
                if (node.kind == 'B' || node.kind == 'C' || node.kind == 'E' || node.kind == 'O' || node.kind == 'S' || node.kind == 'G' ||
                    node.kind == 'D' || node.kind == 'N' || node.kind == 'A' || node.kind == 'X' || node.kind == '{')
                {
                    const std::string& id = node.fields[0];
                    if (id.empty() || id.size() > 120) return nullptr;
                    for (const char c : id)
                        if (!((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '.' || c == '_' || c == '-')) return nullptr;
                }
                const size_t index = model->nodes.size();
                if (Closing(node.kind))
                {
                    if (open.size() >= MaxDepth) return nullptr;
                    open.push_back(index);
                }
                else if (IsClosing(node.kind))
                {
                    if (open.empty() || Closing(model->nodes[open.back()].kind) != node.kind) return nullptr;
                    model->nodes[open.back()].end = index;
                    open.pop_back();
                }
                else if (node.kind == '|' && (open.empty() || model->nodes[open.back()].kind != 'N')) return nullptr;
                model->nodes.push_back(std::move(node));
            }
            at = stop + 1;
        }
        return open.empty() ? model : nullptr;
    }

    // A description arrives in pieces, because one command of the bridge is short.
    class Stage
    {
    public:
        void Begin() { text_.clear(); open_ = true; }
        bool Add(const char* piece)
        {
            const size_t length = piece ? std::strlen(piece) : 0;
            if (!open_ || text_.size() + length > MaxDescription) { Clear(); return false; }
            text_.append(piece, length);
            return true;
        }
        std::shared_ptr<const Model> Commit(unsigned long long ack)
        {
            if (!open_) return nullptr;
            auto model = ParseDescription(text_, ack);
            Clear();
            return model;
        }
        void Clear() { text_.clear(); text_.shrink_to_fit(); open_ = false; }
    private:
        std::string text_;
        bool open_ = false;
    };

    // What the player did: which thing, what kind of action, and its value.
    //   c  a button was pressed          k  a box was ticked (1) or unticked (0)   t  a text was edited
    //   o  an item of a list was chosen  s  a slider was moved                      g  a row was chosen
    //      (o and g: "<number>:<mark of what it showed>"; for a row that is its key and its cells)
    //   a  a tab was chosen              d  a question was answered                 v  rows from this one are on screen
    struct Event
    {
        std::string id;
        char action = 0;
        std::string value;
    };

    // A short check value of a text (32-bit FNV-1a). A chosen row or list item is sent as its number and
    // the mark of what it showed, so that the companion can tell whether that is still what is there:
    // a list may have changed between the picture the player saw and the moment the choice arrives.
    inline unsigned Mark(const std::string& text)
    {
        unsigned mark = 2166136261u;
        for (const char c : text) mark = (mark ^ static_cast<unsigned char>(c)) * 16777619u;
        return mark;
    }

    // Letters, digits and plain punctuation only, so that an action can travel in one line of a reply.
    inline std::string Plain(const std::string& text, size_t limit)
    {
        std::string plain;
        plain.reserve(text.size() < limit ? text.size() : limit);
        for (const char c : text)
        {
            if (plain.size() >= limit) break;
            const auto u = static_cast<unsigned char>(c);
            plain.push_back(u < 0x20 || u == 0x7F ? ' ' : c);
        }
        return plain;
    }

    class Events
    {
    public:
        unsigned long long Newest() const { return count_; }

        // Returns the number of the action. Typing and dragging give many actions for one thing: while
        // the companion has not read the last one, a new one of the same kind replaces it.
        unsigned long long Add(const std::string& id, char action, const std::string& value)
        {
            if (count_ > read_ && (action == 't' || action == 's' || action == 'v'))
            {
                Event& last = events_[(count_ - 1) % MaxEvents];
                if (last.action == action && last.id == id) { last.value = Plain(value, MaxEventText); return count_; }
            }
            Event& event = events_[count_ % MaxEvents];
            event.id = Plain(id, 120);
            event.action = action;
            event.value = Plain(value, MaxEventText);
            return ++count_;
        }

        // Answers "what happened after action number `after`": "OK UI <state> <last> <lost> <opening>",
        // then per action a tab and "<id>FS<action>FS<value>", oldest first, as many as fit. <state> is 1
        // while the panel is open, plus 2 while it has the keyboard (a text box in use, or a question
        // open). <last> is what the reader asks after next time; <lost> is how many actions were no
        // longer kept; <opening> is the number of the panel's newest opening (see Openings).
        void Format(unsigned long long after, int state, unsigned long long opening, char* out, size_t size)
        {
            if (!out || size < HeaderRoom) { if (out && size) out[0] = '\0'; return; }
            unsigned long long first = after + 1, lost = 0;
            if (after > count_) first = count_ + 1;
            const unsigned long long oldest = count_ > MaxEvents ? count_ - MaxEvents + 1 : 1;
            if (first < oldest) { lost = oldest - first; first = oldest; }
            size_t used = HeaderRoom;
            unsigned long long last = first - 1;
            while (last < count_)
            {
                const Event& event = events_[last % MaxEvents];
                const size_t length = event.id.size() + event.value.size() + 4;
                if (used + length >= size) break;
                used += length;
                ++last;
            }
            const int written = std::snprintf(out, size, "OK UI %d %llu %llu %llu", state & 3, last, lost, opening);
            if (written < 0) { out[0] = '\0'; return; }
            size_t at = static_cast<size_t>(written);
            for (unsigned long long number = first; number <= last; ++number)
            {
                const Event& event = events_[(number - 1) % MaxEvents];
                out[at++] = '\t';
                std::memcpy(out + at, event.id.data(), event.id.size()); at += event.id.size();
                out[at++] = FieldSeparator;
                out[at++] = event.action;
                out[at++] = FieldSeparator;
                std::memcpy(out + at, event.value.data(), event.value.size()); at += event.value.size();
            }
            out[at] = '\0';
            if (last > read_) read_ = last;
        }

    private:
        // "OK UI 1 ", three numbers of at most 20 digits, two spaces and the terminator.
        static constexpr size_t HeaderRoom = 8 + 20 + 1 + 20 + 1 + 20 + 1;
        Event events_[MaxEvents];
        unsigned long long count_ = 0, read_ = 0;
    };

    // Each time the panel is opened it gets the next number, and the companion says with every
    // description which opening it wrote it for. A panel that was just opened still shows what the
    // companion wrote before it knew of that opening, so nothing on it can be pressed until a
    // description for this very opening has arrived. A description for an earlier opening, still on its
    // way when the panel was hidden and shown again, does not count.
    class Openings
    {
    public:
        unsigned long long Open() { return count_.fetch_add(1, std::memory_order_acq_rel) + 1; }
        unsigned long long Current() const { return count_.load(std::memory_order_acquire); }
        void Described(unsigned long long opening) { described_.store(opening, std::memory_order_release); }
        bool Stale() const { return described_.load(std::memory_order_acquire) != count_.load(std::memory_order_acquire); }
    private:
        std::atomic<unsigned long long> count_{0}, described_{0};
    };

    // Whether a key, with these keys held (Alt 1, Ctrl 2, Shift 4), puts a character into a text box:
    // a letter, a digit or a numpad digit, without Alt or Ctrl.
    inline bool TypesText(int key, int held)
    { return (held & 3) == 0 && ((key >= 'A' && key <= 'Z') || (key >= '0' && key <= '9') || (key >= 0x60 && key <= 0x69)); }

    // Whether a key press shows or hides the panel. `wanted` and `with`: the panel's key and the keys
    // that must be held with it (more may be held). A key that is held down repeats; only its first
    // press counts. While the player types in one of the panel's boxes, a key that types a character is
    // a character and nothing else: a panel on the D key must not close at the first "d" of a search.
    inline bool HotkeyToggles(int wanted, int with, int key, int held, bool repeated, bool typing)
    { return wanted != 0 && key == wanted && !repeated && (held & with) == with && !(typing && TypesText(key, held)); }

    // Counts the threads that are inside one of the panel's hooks in the game. Each hook function begins
    // by making an Inside and so is counted until it returns. The bridge may be unloaded only while none
    // is inside: a thread that is inside returns into this code. The few instructions of a hook before
    // its Inside exists, and after it is gone, cannot be counted by anything; unloading waits a moment
    // more for those.
    class Callbacks
    {
    public:
        class Inside
        {
        public:
            explicit Inside(Callbacks& callbacks) : callbacks_(callbacks) { callbacks_.count_.fetch_add(1, std::memory_order_acq_rel); }
            ~Inside() { callbacks_.count_.fetch_sub(1, std::memory_order_acq_rel); }
            Inside(const Inside&) = delete;
            Inside& operator=(const Inside&) = delete;
        private:
            Callbacks& callbacks_;
        };

        bool Idle() const { return count_.load(std::memory_order_acquire) == 0; }

        // Waits until no thread is inside, for at most `rounds` pauses. Returns whether none is.
        template <typename Pause> bool Drain(int rounds, Pause pause) const
        {
            for (int i = 0; i < rounds && !Idle(); ++i) pause();
            return Idle();
        }

    private:
        std::atomic<int> count_{0};
    };

    // Whether the bridge may be unloaded as far as the panel is concerned: every hook was switched off,
    // Windows confirmed that the listener is gone, and no thread is inside a hook. If any of the three
    // cannot be said, the bridge stays loaded: code that may still be entered must not be taken away.
    inline bool MayUnload(bool hooksOff, bool listenerGone, const Callbacks& callbacks) { return hooksOff && listenerGone && callbacks.Idle(); }

    enum class Request { Begin, Add, Commit, Poll, Show, Key, Scale, Status, Invalid };

    struct Parsed
    {
        Request request = Request::Invalid;
        unsigned long long number = 0, second = 0;
        const char* text = "";
    };

    inline bool ReadUnsigned(const char* digits, unsigned long long maximum, unsigned long long& value)
    {
        value = 0;
        if (!digits || !*digits) return false;
        // At most 19 digits, so the number cannot overflow.
        for (size_t i = 0; digits[i]; ++i)
        {
            if (i >= 19 || digits[i] < '0' || digits[i] > '9') return false;
            value = value * 10 + static_cast<unsigned long long>(digits[i] - '0');
        }
        return value <= maximum;
    }

    // The text after "UI\t" in a command.
    inline Parsed Parse(const char* argument)
    {
        Parsed parsed;
        if (!argument) return parsed;
        constexpr unsigned long long any = 9999999999999999999ULL;
        if (std::strcmp(argument, "BEGIN") == 0) parsed.request = Request::Begin;
        else if (std::strcmp(argument, "STATUS") == 0) parsed.request = Request::Status;
        else if (std::strncmp(argument, "ADD\t", 4) == 0) { parsed.request = Request::Add; parsed.text = argument + 4; }
        else if (std::strncmp(argument, "COMMIT\t", 7) == 0)
        {
            // The number of the last action that had been applied, and the opening the description was written for.
            char handled[24]{};
            const char* tab = std::strchr(argument + 7, '\t');
            if (tab && tab - (argument + 7) < 24)
            {
                std::memcpy(handled, argument + 7, static_cast<size_t>(tab - (argument + 7)));
                if (ReadUnsigned(handled, any, parsed.number) && ReadUnsigned(tab + 1, any, parsed.second)) parsed.request = Request::Commit;
            }
        }
        else if (std::strncmp(argument, "POLL\t", 5) == 0) { if (ReadUnsigned(argument + 5, any, parsed.number)) parsed.request = Request::Poll; }
        else if (std::strncmp(argument, "SHOW\t", 5) == 0) { if (ReadUnsigned(argument + 5, 1, parsed.number)) parsed.request = Request::Show; }
        else if (std::strncmp(argument, "SCALE\t", 6) == 0) { if (ReadUnsigned(argument + 6, 300, parsed.number) && parsed.number >= 50) parsed.request = Request::Scale; }
        else if (std::strncmp(argument, "KEY\t", 4) == 0)
        {
            // A virtual-key code (0: no key) and the keys held with it: Alt 1, Ctrl 2, Shift 4.
            char key[8]{};
            const char* tab = std::strchr(argument + 4, '\t');
            if (tab && tab - (argument + 4) < 8)
            {
                std::memcpy(key, argument + 4, static_cast<size_t>(tab - (argument + 4)));
                if (ReadUnsigned(key, 255, parsed.number) && ReadUnsigned(tab + 1, 7, parsed.second)) parsed.request = Request::Key;
            }
        }
        return parsed;
    }
}
