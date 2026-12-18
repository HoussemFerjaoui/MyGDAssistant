// Drives the in-game panel without a game and without a screen: the real drawing library builds each
// frame, a pretend mouse and keyboard act on it, and the actions that come out are checked. What is not
// covered here is the part that puts those frames on the game's screen (Overlay.h).
#include <cstdio>
#include <cstdlib>
#include <string>
#include <vector>
#include "OverlayUi.h"
#include "backends/imgui_impl_null.h"
using namespace Overlay;

void OverlayTestFailed(const char* what, const char* file, int line)
{
    std::fprintf(stderr, "FAIL the drawing library refused: %s (%s:%d)\n", what, file, line);
    std::exit(1);
}

static void Check(bool condition, const char* label)
{
    if (!condition) { std::fprintf(stderr, "FAIL %s\n", label); std::exit(1); }
    std::printf("PASS %s\n", label);
}

struct Sink final : EventSink
{
    Events events;
    std::vector<Event> seen;
    unsigned long long Emit(const std::string& id, char action, const std::string& value) override
    {
        seen.push_back({ id, action, value });
        return events.Add(id, action, value);
    }
    const Event* Last(char action) const
    {
        for (auto event = seen.rbegin(); event != seen.rend(); ++event) if (event->action == action) return &*event;
        return nullptr;
    }
    size_t Count(char action) const { size_t count = 0; for (const Event& event : seen) count += event.action == action; return count; }
};

static std::string Record(std::initializer_list<std::string> fields)
{
    std::string record;
    for (const std::string& field : fields) { if (!record.empty()) record += FieldSeparator; record += field; }
    return record + RecordSeparator;
}

// A page like the companion's Item Catalog: tabs, a search box, a list, a card with boxes and buttons.
static std::string Page(bool boxTicked, int tab, const std::string& search, int firstRow, const std::string& question = "")
{
    std::string text = Record({ "W", "Item Catalog", "Search installed items and deliver your selection." });
    text += Record({ "A", "nav", std::to_string(tab), "Item Catalog", "Navigation", "Loot Alarm" });
    text += Record({ "N", "cols", "200", "100" });
    text += Record({ "[" }) + Record({ "E", "search", "1", "60", search, "Search items" }) +
        Record({ "O", "category", "1", "1", "Category", "All", "Weapons", "Armor" }) + Record({ "T", "3", "3,970 items" }) + Record({ "]" });
    std::string table = Record({ "G", "items", "1", "400", "2", std::to_string(firstRow), "100", "2", "60", "7", "ITEM", "200", "LEVEL", "70" });
    table.pop_back();
    for (int row = firstRow; row < firstRow + 60; ++row)
        table += std::string(1, FieldSeparator) + "k" + std::to_string(row) + std::string(1, FieldSeparator) + "Item " + std::to_string(row) + std::string(1, FieldSeparator) + std::to_string(row % 100);
    text += table + RecordSeparator;
    text += Record({ "|" }) + Record({ "{", "card" }) + Record({ "T", "1", "Selected Item" }) + Record({ "T", "3", "Line one\\nLine two with a back\\\\slash" }) +
        Record({ "C", "complete", "1", boxTicked ? "1" : "0", "Spawn Component Completed", "A tip" }) +
        Record({ "S", "speed", "1", "100", "500", "5", "150", "" }) +
        Record({ "<" }) + Record({ "B", "spawn", "1", "1", "Spawn Selected Item", "" }) + Record({ "B", "locked", "0", "0", "Not Now", "Unavailable" }) + Record({ ">" }) +
        Record({ "X", "more", "More" }) + Record({ "T", "0", "Folded away" }) + Record({ "x" }) +
        Record({ "(" }) + Record({ "-" }) + Record({ "P", "40" }) + Record({ ")" }) + Record({ "}" });
    text += Record({ "n" }) + Record({ "a" });
    if (!question.empty()) text += Record({ "D", question, "Confirm Resource Balance", "Set money from 10 to 20?\\n\\nBack up the character first.", "1", "1", "Yes", "yes", "No", "no" });
    return text;
}

static Ui ui;
static Sink sink;
static std::shared_ptr<const Model> model;
static bool open = true, keptOpen = true;

static void Frame()
{
    ImGui_ImplNullPlatform_NewFrame();
    ImGui_ImplNullRender_NewFrame();
    ImGui::NewFrame();
    keptOpen = ui.Draw(*model, sink, open, false);
    ImGui::Render();
    ImGui_ImplNullRender_RenderDrawData(ImGui::GetDrawData());
}
static void Frames(int count) { for (int i = 0; i < count; ++i) Frame(); }
static bool Has(const char* id) { return ui.places.count(id) != 0; }
static void MoveTo(const char* id)
{
    Check(Has(id), (std::string("the panel drew ") + id).c_str());
    const ImVec4 place = ui.places[id];
    ImGui::GetIO().AddMousePosEvent((place.x + place.z) * 0.5f, (place.y + place.w) * 0.5f);
    Frames(2);
}
static void Click(const char* id)
{
    MoveTo(id);
    ImGui::GetIO().AddMouseButtonEvent(0, true); Frame();
    ImGui::GetIO().AddMouseButtonEvent(0, false); Frames(2);
}
static void Key(ImGuiKey key) { ImGui::GetIO().AddKeyEvent(key, true); Frame(); ImGui::GetIO().AddKeyEvent(key, false); Frames(2); }
static void Show(const std::string& text) { model = ParseDescription(text, sink.events.Newest()); Check(model != nullptr, "the description is accepted"); Frames(3); }

int main()
{
    IMGUI_CHECKVERSION();
    ImGui::CreateContext();
    ImGuiIO& io = ImGui::GetIO();
    io.IniFilename = nullptr;
    io.LogFilename = nullptr;
    io.Fonts->AddFontDefaultVector();
    ApplyStyle(1.0f);
    ImGui_ImplNullPlatform_Init();
    ImGui_ImplNullRender_Init();
    ui.probe = true;

    model = std::make_shared<Model>();
    Frames(2);
    Check(keptOpen, "an empty description is drawn as a waiting panel");

    Show(Page(false, 0, "", 0));
    Check(Has("search") && Has("category") && Has("items") && Has("complete") && Has("speed") && Has("spawn") && Has("locked") && Has("nav#1"),
        "every kind of thing in the description is drawn");
    Check(!Has("question#0"), "no question is drawn when the description has none");

    Click("spawn");
    Check(sink.Last('c') && sink.Last('c')->id == "spawn" && sink.Count('c') == 1, "pressing a button gives one action with its id");
    const std::string weapons = std::to_string(Mark("Weapons"));
    Check(sink.Last('c')->value == std::to_string(Mark("nav=0;search=;category=" + weapons + ";items=7;complete=0;speed=150;")),
        "a press carries the mark of what is set on the page: the tab, the text box, the list item, the row, the tick box and the slider");
    Click("locked");
    Check(sink.Count('c') == 1, "a button the companion switched off gives no action");
    {
        // A slow frame: the player clicked the button and has moved on to the tick box before the frame came.
        MoveTo("complete");
        const ImVec4 button = ui.places["spawn"], box = ui.places["complete"];
        const InputEvent late[] = {
            { InputEvent::Button, 0, 1, 0, (button.x + button.z) * 0.5f, (button.y + button.w) * 0.5f },
            { InputEvent::Button, 0, 0, 0, (button.x + button.z) * 0.5f, (button.y + button.w) * 0.5f } };
        Replay(io, late, 2, true, (box.x + box.z) * 0.5f, (box.y + box.w) * 0.5f);
        Frames(5);
        Check(sink.Count('c') == 2 && sink.Last('c')->id == "spawn" && sink.Count('k') == 0,
            "a click lands where it was made, not where the pointer has moved to by the time the frame is drawn");
        ImVec2 now = io.MousePos;
        Check(now.x > box.x && now.x < box.z && now.y > box.y && now.y < box.w, "and afterwards the pointer is where it really is");
    }

    Click("complete");
    Check(sink.Last('k') && sink.Last('k')->id == "complete" && sink.Last('k')->value == "1", "ticking a box says so");
    Click("spawn");
    Check(sink.Last('c')->value == std::to_string(Mark("nav=0;search=;category=" + weapons + ";items=7;complete=1;speed=150;")),
        "and the next press carries the tick the player just made, before the companion has confirmed it");
    Click("complete");
    Click("complete");
    const unsigned long long ticked = sink.events.Newest();
    model = ParseDescription(Page(false, 0, "", 0), ticked - 1); Frames(2);
    Click("complete");
    Check(sink.Last('k')->value == "0", "until the companion has seen the tick the box stays ticked, so the next press unticks it");
    model = ParseDescription(Page(true, 0, "", 0), sink.events.Newest()); Frames(2);
    Click("complete");
    Check(sink.Last('k')->value == "0", "afterwards the box shows what the companion says");

    Click("search");
    io.AddInputCharacter('a'); Frame(); io.AddInputCharacter('x'); Frames(2);
    Check(sink.Last('t') && sink.Last('t')->id == "search" && sink.Last('t')->value == "ax", "typing in a box gives its whole text");
    char reply[512];
    sink.events.Format(sink.events.Newest() - 1, 1, 1, reply, sizeof reply);
    Check(std::string(reply).find(std::string("search") + FieldSeparator + "t" + FieldSeparator + "ax") != std::string::npos, "and the companion reads it in one piece");
    model = ParseDescription(Page(true, 0, "other", 0), sink.events.Newest()); Frames(2);
    io.AddInputCharacter('!'); Frames(2);
    Check(sink.Last('t')->value == "ax!", "while the player is typing, the text the companion sends does not replace theirs");
    Click("spawn");
    Check(sink.Last('c')->value == std::to_string(Mark("nav=0;search=ax!;category=" + weapons + ";items=7;complete=1;speed=150;")),
        "a press carries the text the player typed, also while the companion's last description still shows another");
    model = ParseDescription(Page(true, 0, "other", 0), sink.events.Newest()); Frames(3);
    Click("spawn");
    Check(sink.Last('c')->value == std::to_string(Mark("nav=0;search=other;category=" + weapons + ";items=7;complete=1;speed=150;")),
        "and once the companion has answered and the box is left, the press carries the text the companion shows there: a quantity changed elsewhere is told apart");
    Click("search");
    io.AddInputCharacter(' '); Frames(2);
    Click("spawn");
    Check(sink.Last('t')->value == "other " && sink.Last('c')->value == std::to_string(Mark("nav=0;search=other ;category=" + weapons + ";items=7;complete=1;speed=150;")),
        "a space typed at the end is part of what the press carries until the companion has answered; the companion drops it, so such a press is refused and never misapplied");
    model = ParseDescription(Page(true, 0, "other", 0), sink.events.Newest()); Frames(3);

    Click("category");
    Click("category#2");
    Check(sink.Last('o') && sink.Last('o')->id == "category" && sink.Last('o')->value == "2:" + std::to_string(Mark("Armor")),
        "choosing an item of a drop-down list gives its number and the mark of its text");
    Click("items#3");
    Check(sink.Last('g') && sink.Last('g')->id == "items" && sink.Last('g')->value == "3:3243551200" &&
        sink.Last('g')->value == "3:" + std::to_string(Mark(std::string("k3") + FieldSeparator + "Item 3" + FieldSeparator + "3")),
        "choosing a row of a list gives its number and the mark of its key and of what it showed, so a row that only looks the same is another row");
    Click("spawn");
    Check(sink.Last('c')->value.find(std::to_string(Mark("nav=0;search=other;category=" + std::to_string(Mark("Armor")) + ";items=3243551200;complete=1;speed=150;"))) == 0,
        "and a press right after carries the row and the list item the player just chose");
    MoveTo("items#3");
    for (int i = 0; i < 12; ++i) { io.AddMouseWheelEvent(0, -5); Frame(); }
    Frames(2);
    Check(sink.Last('v') && sink.Last('v')->id == "items" && std::atoi(sink.Last('v')->value.c_str()) > 0, "scrolling past the rows that were sent asks for the rows on screen");
    Show(Page(true, 0, "ax!", std::atoi(sink.Last('v')->value.c_str())));

    Click("nav#2");
    Check(sink.Last('a') && sink.Last('a')->id == "nav" && sink.Last('a')->value == "2", "choosing a tab gives its number");
    Check(!Has("spawn"), "until the companion has switched tabs, the other tab's content is not shown under the new one");
    Show(Page(true, 2, "ax!", 0));
    Check(Has("spawn") && sink.Count('a') == 1, "the tab the companion selects is shown, and following it gives no action");
    Show(Page(true, 1, "ax!", 0));
    Frames(3);
    Check(sink.Count('a') == 1, "a tab the companion changed by itself gives no action either");

    {
        const size_t before = sink.Count('c');
        model = ParseDescription(Page(true, 1, "ax!", 0), sink.events.Newest());
        for (int i = 0; i < 3; ++i) { ImGui_ImplNullPlatform_NewFrame(); ImGui_ImplNullRender_NewFrame(); ImGui::NewFrame(); ui.Draw(*model, sink, true, false, true); ImGui::Render(); }
        const ImVec4 place = ui.places["spawn"];
        io.AddMousePosEvent((place.x + place.z) * 0.5f, (place.y + place.w) * 0.5f);
        for (int i = 0; i < 6; ++i)
        {
            if (i == 2) io.AddMouseButtonEvent(0, true);
            if (i == 3) io.AddMouseButtonEvent(0, false);
            ImGui_ImplNullPlatform_NewFrame(); ImGui_ImplNullRender_NewFrame(); ImGui::NewFrame(); ui.Draw(*model, sink, true, false, true); ImGui::Render();
        }
        Check(sink.Count('c') == before, "a panel that was just opened and still shows an older picture cannot be pressed");
        Frames(2);
    }
    const size_t pressed = sink.Count('c');
    Show(Page(true, 1, "ax!", 0, "q1"));
    Check(Has("question#0") && Has("question#1"), "a question of the companion is shown with its buttons");
    Click("spawn");
    Check(sink.Count('c') == pressed, "while a question waits nothing else can be pressed");
    Click("question#0");
    Check(sink.Last('d') && sink.Last('d')->id == "q1" && sink.Last('d')->value == "yes", "pressing a button of the question gives its answer");
    Frames(2);
    Check(!Has("question#0"), "an answered question goes away");
    Show(Page(true, 1, "ax!", 0, "q2"));
    Key(ImGuiKey_Escape);
    Check(sink.Last('d')->id == "q2" && sink.Last('d')->value == "no", "Escape gives the cautious answer");
    Show(Page(true, 1, "ax!", 0, "q3"));
    Key(ImGuiKey_Enter);
    Check(sink.Last('d')->id == "q3" && sink.Last('d')->value == "no", "Enter gives the default answer, which for this question is No");

    {
        // The same small page the companion's own test writes: both sides must give this number.
        Sink small;
        Ui other;
        other.probe = true;
        const auto page = ParseDescription(Record({ "A", "nav", "2", "One", "Two", "Three" }) + Record({ "C", "box", "1", "1", "Box", "" }) +
            Record({ "B", "go", "1", "0", "Go", "" }) + Record({ "a" }), 0);
        Check(page != nullptr, "the small page is accepted");
        auto frame = [&] { ImGui_ImplNullPlatform_NewFrame(); ImGui_ImplNullRender_NewFrame(); ImGui::NewFrame(); other.Draw(*page, small, true, false); ImGui::Render(); };
        for (int i = 0; i < 4; ++i) frame();
        const ImVec4 place = other.places["go"];
        io.AddMousePosEvent((place.x + place.z) * 0.5f, (place.y + place.w) * 0.5f); frame(); frame();
        io.AddMouseButtonEvent(0, true); frame(); io.AddMouseButtonEvent(0, false); frame(); frame();
        Check(small.Last('c') && small.Last('c')->value == "3280950970", "the mark of the selections is the number the companion computes for the same page");
    }
    open = false;
    Show(Page(true, 1, "ax!", 0, "q4"));
    Check(!Has("spawn") && Has("question#1"), "with the panel closed only a waiting question is drawn");
    Click("question#1");
    Show(Page(true, 1, "ax!", 0));
    Check(ui.places.empty() && !keptOpen, "a closed panel without a question draws nothing");

    ImGui_ImplNullRender_Shutdown();
    ImGui_ImplNullPlatform_Shutdown();
    ImGui::DestroyContext();
    std::printf("overlay panel tests passed\n");
    return 0;
}
