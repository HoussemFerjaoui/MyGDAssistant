// The game-free part of the in-game panel: reading a description, the player's actions, the commands.
#include <cstdio>
#include <cstdlib>
#include <memory>
#include <string>
#include "OverlayModel.h"
using namespace Overlay;

static void Check(bool condition, const char* label)
{
    if (!condition) { std::fprintf(stderr, "FAIL %s\n", label); std::exit(1); }
    std::printf("PASS %s\n", label);
}
static std::string Record(std::initializer_list<std::string> fields)
{
    std::string record;
    for (const std::string& field : fields) { if (!record.empty()) record += FieldSeparator; record += field; }
    return record + RecordSeparator;
}
static bool Accepted(const std::string& text) { return ParseDescription(text, 0) != nullptr; }

int main()
{
    const std::string good = Record({ "W", "Title", "Sub" }) + Record({ "A", "nav", "1", "One", "Two" }) + Record({ "N", "cols", "100", "50" }) +
        Record({ "T", "0", "a\\nb\\\\c" }) + Record({ "|" }) + Record({ "{", "card" }) + Record({ "B", "go", "1", "1", "Go", "" }) + Record({ "}" }) +
        Record({ "n" }) + Record({ "a" }) + Record({ "G", "list", "1", "5", "-1", "2", "100", "2", "1", "0", "A", "100", "B", "50", "k", "x", "y" }) +
        Record({ "D", "q1", "Caption", "Text", "1", "1", "Yes", "Yes", "No", "No" });
    const auto model = ParseDescription(good, 7);
    Check(model && model->ack == 7 && model->nodes.size() == 12, "a description becomes one record per thing, with the number the companion gave it");
    Check(model->nodes[1].kind == 'A' && model->nodes[1].end == 9 && model->nodes[2].end == 8 && model->nodes[5].end == 7, "what a record opens knows where it is closed");
    Check(model->nodes[3].Text(1) == "a\nb\\c", "a line break and a backslash inside a text are read back");
    Check(model->nodes[10].Number(2) == 5 && model->nodes[10].Number(3) == -1 && model->nodes[10].Text(13) == "k" && model->nodes[10].Text(14) == "x" && model->nodes[10].Text(99).empty() &&
        model->nodes[10].Number(14, 42) == 42, "fields are read as text or as numbers, and a missing one is empty");

    Check(ParseDescription("", 0) && ParseDescription("", 0)->nodes.empty(), "an empty description is an empty panel");
    Check(!Accepted(Record({ "?", "x" })) && !Accepted(Record({ "TT", "0", "x" })), "an unknown kind of record is refused");
    Check(!Accepted(Record({ "T", "0" })) && !Accepted(Record({ "B", "go", "1", "1", "Go" })), "a record with too few fields is refused");
    Check(!Accepted(Record({ "[" })) && !Accepted(Record({ "]" })) && !Accepted(Record({ "[" }) + Record({ "}" })) && !Accepted(Record({ "|" })),
        "what is opened must be closed by its own kind, and a column break belongs in columns");
    Check(!Accepted(Record({ "B", "has space", "1", "1", "Go", "" })) && !Accepted(Record({ "B", "", "1", "1", "Go", "" })), "an id is letters, digits, dots, dashes and underscores");
    Check(Accepted(Record({ "G", "list", "1", "5", "0", "0", "100", "2", "1", "0", "A", "100", "B", "50", "k", "x", "y" })) &&
        !Accepted(Record({ "G", "list", "1", "5", "0", "0", "100", "2", "1", "0", "A", "100", "B", "50", "x", "y" })) &&
        !Accepted(Record({ "G", "list", "1", "5", "0", "0", "100", "2", "1", "0", "A", "100", "B", "50", "k", "x" })) &&
        !Accepted(Record({ "G", "list", "1", "1", "0", "1", "100", "1", "1", "0", "A", "100", "k", "x" })) &&
        !Accepted(Record({ "G", "list", "1", "0", "0", "0", "100", "1", "1", "0", "A", "100", "k", "x" })),
        "a list must carry exactly what it announces, a key and the cells for each row, for rows that exist");
    Check(!Accepted(Record({ "D", "q", "C", "T", "2", "0", "Yes", "Yes", "No", "No" })) && !Accepted(Record({ "D", "q", "C", "T", "0", "0", "Yes" })),
        "a question must name its buttons, and its default must be one of them");
    Check(!Accepted(Record({ "A", "nav", "2", "One", "Two" })) && !Accepted(Record({ "O", "c", "1", "3", "", "a", "b" })) && Accepted(Record({ "O", "c", "1", "-1", "", "a", "b" })),
        "a selected tab or list item must exist; a list may have nothing selected");
    Check(!Accepted(std::string("T") + FieldSeparator + "0" + FieldSeparator + "a\tb" + RecordSeparator), "a control character inside a text is refused");
    std::string deep;
    for (size_t i = 0; i <= MaxDepth; ++i) deep += Record({ "(" });
    for (size_t i = 0; i <= MaxDepth; ++i) deep += Record({ ")" });
    Check(!Accepted(deep), "a description nested too deeply is refused");

    Stage stage;
    Check(!stage.Add("x") && !stage.Commit(1), "pieces are refused before a description is begun");
    stage.Begin();
    const size_t half = good.size() / 2;
    Check(stage.Add(good.substr(0, half).c_str()) && stage.Add(good.substr(half).c_str()), "a description may arrive in pieces, cut anywhere");
    const auto staged = stage.Commit(3);
    Check(staged && staged->nodes.size() == 12 && staged->ack == 3 && !stage.Commit(4), "the pieces together give the description, once");
    stage.Begin();
    stage.Add(Record({ "[" }).c_str());
    Check(!stage.Commit(5), "a broken description gives nothing");

    Events events;
    char reply[8192];
    events.Format(0, 0, 0, reply, sizeof reply);
    Check(std::string(reply) == "OK UI 0 0 0 0", "with nothing done the answer says so, and that the panel is closed");
    events.Format(0, 3, 12, reply, sizeof reply);
    Check(std::string(reply) == "OK UI 3 0 0 12", "the answer says when the panel is open and has the keyboard, and which opening of the panel it is");
    Check(Mark("") == 2166136261u && Mark(std::string("Item 3") + FieldSeparator + "3") == 2419152213u &&
        Mark(std::string("k3") + FieldSeparator + "Item 3" + FieldSeparator + "3") == 3243551200u && Mark("Armor") != Mark("Armour"),
        "the mark of a text is the same number the companion computes for it");
    Check(events.Add("go", 'c', "") == 1 && events.Add("box", 'k', "1") == 2, "actions are numbered from 1");
    Check(events.Add("name", 't', "a") == 3 && events.Add("name", 't', "ab") == 3 && events.Add("other", 't', "x") == 4 && events.Add("name", 't', "abc") == 5,
        "typing in one box replaces its last unread action; an action for another thing does not");
    events.Format(0, 1, 2, reply, sizeof reply);
    const std::string fs(1, FieldSeparator);
    Check(std::string(reply) == "OK UI 1 5 0 2\tgo" + fs + "c" + fs + "\tbox" + fs + "k" + fs + "1\tname" + fs + "t" + fs + "ab\tother" + fs + "t" + fs + "x\tname" + fs + "t" + fs + "abc",
        "the answer lists the actions in order, with their values");
    Check(events.Add("name", 't', "abcd") == 6, "an action the companion has read is never changed afterwards");
    events.Format(5, 1, 2, reply, sizeof reply);
    Check(std::string(reply) == "OK UI 1 6 0 2\tname" + fs + "t" + fs + "abcd", "asking after a number gives only what came later");
    events.Format(99, 1, 2, reply, sizeof reply);
    Check(std::string(reply) == "OK UI 1 6 0 2", "a reader that is ahead is set back to the newest");
    Check(events.Add("a\tb", 'c', "line\nbreak\x1F!") == 7, "an action with control characters is taken");
    events.Format(6, 1, 2, reply, sizeof reply);
    Check(std::string(reply) == "OK UI 1 7 0 2\ta b" + fs + "c" + fs + "line break !", "and they are replaced, so an action stays in one line and one field");
    Events many;
    for (size_t i = 0; i < MaxEvents + 10; ++i) many.Add("b" + std::to_string(i), 'c', "");
    many.Format(0, 1, 2, reply, sizeof reply);
    Check(std::string(reply).rfind("OK UI 1 ", 0) == 0 && std::string(reply).find(" 10 2\tb10" + fs) != std::string::npos, "actions that were not read in time are counted as lost");
    Events big;
    for (int i = 0; i < 40; ++i) big.Add("box" + std::to_string(i), 't', std::string(500, 'x'));
    char small[4096];
    big.Format(0, 1, 2, small, sizeof small);
    const std::string first(small);
    unsigned long long last = 0, lost = 0; int open = 0;
    Check(std::sscanf(small, "OK UI %d %llu %llu", &open, &last, &lost) == 3 && last > 0 && last < 40 && first.size() < sizeof small, "an answer holds as many actions as fit");
    big.Format(last, 1, 2, small, sizeof small);
    Check(std::string(small).find("\tbox" + std::to_string(last) + fs) != std::string::npos, "and the next answer goes on with the following one");

    Check(Parse("BEGIN").request == Request::Begin && Parse("STATUS").request == Request::Status, "BEGIN and STATUS are commands");
    Check(Parse("ADD\tabc").request == Request::Add && std::string(Parse("ADD\tabc").text) == "abc" && Parse("ADD\t").request == Request::Add, "ADD carries a piece");
    Check(Parse("COMMIT\t12\t3").request == Request::Commit && Parse("COMMIT\t12\t3").number == 12 && Parse("COMMIT\t12\t3").second == 3 &&
        Parse("COMMIT\t12").request == Request::Invalid && Parse("COMMIT\t\t3").request == Request::Invalid && Parse("COMMIT\t12\t").request == Request::Invalid &&
        Parse("COMMIT\t").request == Request::Invalid, "COMMIT carries the number of the last action applied and the opening the description was written for");
    Check(Parse("POLL\t0").request == Request::Poll && Parse("POLL\tx").request == Request::Invalid && Parse("POLL\t12345678901234567890").request == Request::Invalid, "POLL carries a number of at most 19 digits");
    Check(Parse("SHOW\t1").number == 1 && Parse("SHOW\t0").request == Request::Show && Parse("SHOW\t2").request == Request::Invalid, "SHOW is 0 or 1");
    Check(Parse("KEY\t120\t0").request == Request::Key && Parse("KEY\t120\t6").second == 6 && Parse("KEY\t300\t0").request == Request::Invalid &&
        Parse("KEY\t120\t8").request == Request::Invalid && Parse("KEY\t120").request == Request::Invalid, "KEY carries a key and the keys held with it");
    Check(Parse("SCALE\t100").request == Request::Scale && Parse("SCALE\t40").request == Request::Invalid && Parse("SCALE\t301").request == Request::Invalid, "SCALE is 50 to 300");
    Check(Parse("NOPE").request == Request::Invalid && Parse("").request == Request::Invalid && Parse(nullptr).request == Request::Invalid, "anything else is refused");
    {
        // The rule the block on clicks from outside rests on: after an opening nothing can be pressed
        // until the companion has written a description for that very opening.
        Openings openings;
        Check(!openings.Stale() && openings.Current() == 0, "a panel that was never opened waits for nothing");
        Check(openings.Open() == 1 && openings.Stale(), "a panel that was just opened shows an older picture");
        openings.Described(1);
        Check(!openings.Stale(), "a description written for that opening makes it usable");
        Check(openings.Open() == 2 && openings.Stale(), "hidden and shown again, it waits again");
        openings.Described(1);
        Check(openings.Stale(), "a description written for the opening before does not count, however late it arrives");
        openings.Described(7);
        Check(openings.Stale(), "nor does one for an opening that never was");
        openings.Described(2);
        Check(!openings.Stale() && openings.Current() == 2, "only one for the opening that is on screen does");
    }
    {
        // The panel's key. 0x78 is F9, 'D' a key that also types a letter, 0x60 the numpad's 0.
        Check(HotkeyToggles(0x78, 0, 0x78, 0, false, false) && HotkeyToggles(0x78, 0, 0x78, 0, false, true) && HotkeyToggles(0x78, 0, 0x78, 4, false, true),
            "the panel's key shows and hides it, and a function key does so while the player types as well");
        Check(!HotkeyToggles(0x78, 0, 0x78, 0, true, false) && !HotkeyToggles(0x78, 0, 0x79, 0, false, false) && !HotkeyToggles(0, 0, 0, 0, false, false),
            "a held key counts once, another key not at all, and without a key nothing does");
        Check(HotkeyToggles('D', 2, 'D', 2, false, true) && HotkeyToggles('D', 2, 'D', 6, false, false) && !HotkeyToggles('D', 2, 'D', 4, false, false),
            "the keys that must be held with it must be held; more may be");
        Check(HotkeyToggles('D', 0, 'D', 0, false, false) && !HotkeyToggles('D', 0, 'D', 0, false, true) && !HotkeyToggles('D', 0, 'D', 4, false, true),
            "a letter as the panel's key works outside a text box, and inside one it is the letter and nothing else");
        Check(HotkeyToggles('D', 0, 'D', 2, false, true) && HotkeyToggles('D', 0, 'D', 1, false, true) && !HotkeyToggles('5', 0, '5', 0, false, true) &&
            !HotkeyToggles(0x60, 0, 0x60, 0, false, true) && HotkeyToggles(0x05, 0, 0x05, 0, false, true),
            "with Ctrl or Alt it types nothing and still counts; digits and numpad digits type, a mouse side button does not");
    }
    {
        // Unloading while a thread is inside one of the panel's hooks: any of the five, the input ones included.
        Callbacks callbacks;
        int pauses = 0;
        Check(callbacks.Idle() && callbacks.Drain(5, [&] { ++pauses; }) && pauses == 0 && MayUnload(true, true, callbacks),
            "with no thread inside a hook nothing is waited for, and the bridge may be unloaded");
        {
            const Callbacks::Inside held(callbacks);
            Check(!callbacks.Idle() && !callbacks.Drain(5, [&] { ++pauses; }) && pauses == 5 && !MayUnload(true, true, callbacks),
                "a hook that is held open across the disconnect is waited for, and unloading is refused while it is still inside");
            const Callbacks::Inside second(callbacks);
            Check(!callbacks.Idle(), "two threads inside are two");
        }
        Check(callbacks.Idle() && MayUnload(true, true, callbacks), "once it has returned, unloading is allowed");
        auto late = std::make_unique<Callbacks::Inside>(callbacks);
        pauses = 0;
        Check(callbacks.Drain(300, [&] { if (++pauses == 3) late.reset(); }) && pauses == 3, "the wait ends as soon as the hook returns");
        Check(!MayUnload(false, true, callbacks) && !MayUnload(true, false, callbacks),
            "a hook that could not be switched off, or a listener Windows did not confirm gone, keeps the bridge loaded");
    }
    std::printf("overlay model tests passed\n");
    return 0;
}
