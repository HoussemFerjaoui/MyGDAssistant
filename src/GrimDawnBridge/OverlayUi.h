#pragma once
#include "OverlayModel.h"
#include "imgui.h"
#include <algorithm>
#include <cfloat>
#include <climits>
#include <string>
#include <unordered_map>

// Draws a description (OverlayModel.h) as a window of the drawing library, and turns what the player
// does in it into actions. It knows neither the game nor Windows, so a test can drive it without a
// screen: it asks the library for a frame, moves a pretend mouse and reads the actions that come out.
namespace Overlay
{
    // Where the player's actions go. Returns the number of the action.
    struct EventSink
    {
        virtual unsigned long long Emit(const std::string& id, char action, const std::string& value) = 0;
    protected:
        ~EventSink() = default;
    };

    // One thing the player did with the keyboard or the mouse, as the game's window was told.
    struct InputEvent
    {
        enum Type : unsigned char { Key, Character, Wheel, Button } type;
        // Key: the library's key and 1 for down. Character: its code. Wheel: notches times 120. Button: which, and 1 for down.
        int a, b;
        // Key: the keys held with it (Alt 1, Ctrl 2, Shift 4).
        unsigned char modifiers;
        // Wheel and Button: where the pointer was at that moment, in the picture's own measure.
        float x, y;
    };

    // Hands what happened since the last frame to the library, in the order it happened. A click is given
    // with the place it was made at, and where the pointer is now comes last: when a frame takes long, a
    // click made on one button must not land on another the pointer has moved to since.
    inline void Replay(ImGuiIO& io, const InputEvent* events, size_t count, bool pointerInside, float x, float y)
    {
        for (size_t i = 0; i < count; ++i)
        {
            const InputEvent& event = events[i];
            switch (event.type)
            {
            case InputEvent::Key:
                io.AddKeyEvent(ImGuiMod_Alt, (event.modifiers & 1) != 0);
                io.AddKeyEvent(ImGuiMod_Ctrl, (event.modifiers & 2) != 0);
                io.AddKeyEvent(ImGuiMod_Shift, (event.modifiers & 4) != 0);
                if (event.a != ImGuiKey_None) io.AddKeyEvent(static_cast<ImGuiKey>(event.a), event.b != 0);
                break;
            case InputEvent::Character: io.AddInputCharacterUTF16(static_cast<ImWchar16>(event.a)); break;
            case InputEvent::Wheel:
                io.AddMousePosEvent(event.x, event.y);
                io.AddMouseWheelEvent(0.0f, static_cast<float>(event.a) / 120.0f);
                break;
            case InputEvent::Button:
                io.AddMousePosEvent(event.x, event.y);
                io.AddMouseButtonEvent(event.a, event.b != 0);
                break;
            }
        }
        if (pointerInside) io.AddMousePosEvent(x, y);
        else io.AddMousePosEvent(-FLT_MAX, -FLT_MAX);
    }

    // The colours of the companion's window (App.xaml): dusk greys and brass.
    inline ImVec4 Colour(unsigned rgb, float alpha = 1.0f)
    { return ImVec4(((rgb >> 16) & 255) / 255.0f, ((rgb >> 8) & 255) / 255.0f, (rgb & 255) / 255.0f, alpha); }
    constexpr unsigned kBackground = 0x101418, kPanel = 0x191F23, kRaised = 0x242C31, kBorder = 0x343D42,
        kText = 0xF1EFE9, kSecondary = 0xAFBCC1, kAccent = 0xF3BE78, kAccentDark = 0x40342A, kAccentText = 0x26190D,
        kAccentLight = 0xF8D29F, kAccentDeep = 0xD9A562, kRaisedHover = 0x2E383E, kRaisedActive = 0x38444B,
        kAccentDarkHover = 0x524335, kAccentDarkActive = 0x655340, kTitle = 0x111619, kGripHover = 0x48555D, kWarning = 0xE8857F;

    // Sets sizes and colours for a text size of `scale` times the usual one.
    inline void ApplyStyle(float scale)
    {
        ImGuiStyle style;
        ImGui::StyleColorsDark(&style);
        style.WindowRounding = 6; style.ChildRounding = 5; style.FrameRounding = 4; style.PopupRounding = 5;
        style.GrabRounding = 4; style.TabRounding = 4; style.ScrollbarRounding = 6;
        style.WindowPadding = ImVec2(14, 12); style.FramePadding = ImVec2(8, 5); style.ItemSpacing = ImVec2(9, 7);
        style.CellPadding = ImVec2(7, 4); style.WindowBorderSize = 1; style.ScrollbarSize = 15;
        style.WindowTitleAlign = ImVec2(0.0f, 0.5f);
        style.ScaleAllSizes(scale);
        style.FontSizeBase = 14.0f;
        style.FontScaleMain = scale;
        ImVec4* c = style.Colors;
        c[ImGuiCol_Text] = Colour(kText); c[ImGuiCol_TextDisabled] = Colour(kSecondary);
        c[ImGuiCol_WindowBg] = Colour(kBackground, 0.97f); c[ImGuiCol_ChildBg] = Colour(kPanel, 0.0f); c[ImGuiCol_PopupBg] = Colour(kPanel, 0.99f);
        c[ImGuiCol_Border] = Colour(kBorder); c[ImGuiCol_Separator] = Colour(kBorder);
        c[ImGuiCol_FrameBg] = Colour(kRaised); c[ImGuiCol_FrameBgHovered] = Colour(kRaisedHover); c[ImGuiCol_FrameBgActive] = Colour(kRaisedActive);
        c[ImGuiCol_TitleBg] = Colour(kTitle); c[ImGuiCol_TitleBgActive] = Colour(kTitle); c[ImGuiCol_TitleBgCollapsed] = Colour(kTitle);
        c[ImGuiCol_Button] = Colour(kRaised); c[ImGuiCol_ButtonHovered] = Colour(kRaisedHover); c[ImGuiCol_ButtonActive] = Colour(kAccentDark);
        c[ImGuiCol_Header] = Colour(kAccentDark); c[ImGuiCol_HeaderHovered] = Colour(kAccentDarkHover); c[ImGuiCol_HeaderActive] = Colour(kAccentDarkActive);
        c[ImGuiCol_CheckMark] = Colour(kAccent); c[ImGuiCol_SliderGrab] = Colour(kAccent); c[ImGuiCol_SliderGrabActive] = Colour(kAccentLight);
        c[ImGuiCol_Tab] = Colour(kPanel); c[ImGuiCol_TabHovered] = Colour(kAccentDarkHover); c[ImGuiCol_TabSelected] = Colour(kAccentDark);
        c[ImGuiCol_TabSelectedOverline] = Colour(kAccent); c[ImGuiCol_TabDimmed] = Colour(kPanel); c[ImGuiCol_TabDimmedSelected] = Colour(kAccentDark);
        c[ImGuiCol_TabDimmedSelectedOverline] = Colour(kAccent, 0.5f);
        c[ImGuiCol_TableHeaderBg] = Colour(kRaised); c[ImGuiCol_TableBorderStrong] = Colour(kBorder); c[ImGuiCol_TableBorderLight] = Colour(kBorder, 0.6f);
        c[ImGuiCol_TableRowBg] = Colour(kPanel, 0.55f); c[ImGuiCol_TableRowBgAlt] = Colour(kRaised, 0.45f);
        c[ImGuiCol_ScrollbarBg] = Colour(kBackground, 0.4f); c[ImGuiCol_ScrollbarGrab] = Colour(kBorder); c[ImGuiCol_ScrollbarGrabHovered] = Colour(kGripHover);
        c[ImGuiCol_ScrollbarGrabActive] = Colour(kAccent, 0.7f); c[ImGuiCol_ResizeGrip] = Colour(kBorder); c[ImGuiCol_ResizeGripHovered] = Colour(kAccent, 0.6f);
        c[ImGuiCol_ResizeGripActive] = Colour(kAccent); c[ImGuiCol_PlotHistogram] = Colour(kAccent); c[ImGuiCol_ModalWindowDimBg] = Colour(0x000000, 0.55f);
        c[ImGuiCol_NavCursor] = Colour(kAccent);
        ImGui::GetStyle() = style;
    }

    class Ui
    {
    public:
        // For tests: where each thing was drawn (left, top, right, bottom), by its id.
        bool probe = false;
        std::unordered_map<std::string, ImVec4> places;

        // The question that waits for an answer, if the description has one.
        const Node* Question(const Model& model) const
        {
            for (auto node = model.nodes.rbegin(); node != model.nodes.rend(); ++node)
                if (node->kind == 'D') return node->Text(0) == answered_ ? nullptr : &*node;
            return nullptr;
        }

        // Draws one frame. `open`: whether the panel is shown; a question is shown either way. `silent`: the
        // companion has stopped answering. `stale`: the panel was just opened and still shows what the
        // companion wrote before that. In both cases nothing can be pressed. Returns whether the panel stays open.
        bool Draw(const Model& model, EventSink& sink, bool open, bool silent, bool stale = false)
        {
            model_ = &model;
            if (probe) places.clear();
            const Node* question = Question(model);
            bool keep = open;
            if (open)
            {
                const ImGuiViewport* viewport = ImGui::GetMainViewport();
                const float em = ImGui::GetFontSize();
                ImGui::SetNextWindowPos(ImVec2(viewport->WorkPos.x + viewport->WorkSize.x * 0.5f, viewport->WorkPos.y + viewport->WorkSize.y * 0.5f),
                    ImGuiCond_FirstUseEver, ImVec2(0.5f, 0.5f));
                ImGui::SetNextWindowSize(ImVec2(std::max(viewport->WorkSize.x * 0.64f, em * 46), std::max(viewport->WorkSize.y * 0.76f, em * 28)), ImGuiCond_FirstUseEver);
                ImGui::SetNextWindowSizeConstraints(ImVec2(em * 34, em * 18), ImVec2(viewport->WorkSize.x, viewport->WorkSize.y));
                if (ImGui::Begin("MyGDAssistant###MyGDAssistantPanel", &keep, ImGuiWindowFlags_NoCollapse | ImGuiWindowFlags_NoSavedSettings))
                {
                    ImGui::PushTextWrapPos(0.0f);
                    if (silent) ImGui::TextColored(Colour(kWarning), "MyGDAssistant's own window is not answering. The panel works again when it does.");
                    else if (model.nodes.empty()) ImGui::TextDisabled("Waiting for MyGDAssistant...");
                    pageHeight_ = ImGui::GetContentRegionAvail().y;
                    ImGui::BeginDisabled(silent || stale || question != nullptr);
                    Sequence(model, sink, 0, model.nodes.size(), Layout::Vertical);
                    ImGui::EndDisabled();
                    ImGui::PopTextWrapPos();
                }
                ImGui::End();
            }
            if (question && !silent) Ask(*question, sink);
            return keep;
        }

    private:
        enum class Layout { Vertical, Row, Wrap };
        struct Pending { std::string value; unsigned long long event = 0; double until = 0; };
        struct EditState { char text[256]{}; bool active = false; };
        struct Wanted { long long first = -1; double time = 0; };

        std::unordered_map<std::string, Pending> pending_;
        std::unordered_map<std::string, EditState> edits_;
        std::unordered_map<std::string, Wanted> wanted_;
        std::unordered_map<std::string, int> tabs_;
        std::string answered_, asked_;
        const Model* model_ = nullptr;
        float pageHeight_ = 0, wrapRight_ = 0, wrapLeft_ = 0, wrapCell_ = 0;
        int wrapColumn_ = 0;

        // What the player just chose is shown until the companion has seen the choice (or three seconds
        // have passed): otherwise a description written before the choice would briefly undo it on screen.
        const std::string* Chosen(const Model& model, const std::string& id)
        {
            const auto found = pending_.find(id);
            if (found == pending_.end()) return nullptr;
            if (model.ack >= found->second.event || ImGui::GetTime() > found->second.until) { pending_.erase(found); return nullptr; }
            return &found->second.value;
        }
        void Choose(EventSink& sink, const std::string& id, char action, const std::string& value)
        { pending_[id] = { value, sink.Emit(id, action, value), ImGui::GetTime() + 3.0 }; }

        void Note(const std::string& id)
        {
            if (!probe) return;
            const ImVec2 a = ImGui::GetItemRectMin(), b = ImGui::GetItemRectMax();
            places[id] = ImVec4(a.x, a.y, b.x, b.y);
        }

        static void Tip(const std::string& text)
        {
            if (text.empty() || !ImGui::IsItemHovered(ImGuiHoveredFlags_ForTooltip | ImGuiHoveredFlags_AllowWhenDisabled)) return;
            if (!ImGui::BeginTooltip()) return;
            ImGui::PushTextWrapPos(ImGui::GetFontSize() * 28.0f);
            ImGui::TextUnformatted(text.c_str());
            ImGui::PopTextWrapPos();
            ImGui::EndTooltip();
        }

        // Roughly how wide a thing is, to decide whether it still fits on the line.
        static float Width(const Node& node)
        {
            const ImGuiStyle& style = ImGui::GetStyle();
            const float em = ImGui::GetFontSize();
            switch (node.kind)
            {
            case 'B': return ImGui::CalcTextSize(node.Text(3).c_str()).x + style.FramePadding.x * 2;
            case 'C': return ImGui::GetFrameHeight() + style.ItemInnerSpacing.x + ImGui::CalcTextSize(node.Text(3).c_str()).x;
            case 'T': return std::min(ImGui::CalcTextSize(node.Text(1).c_str()).x, em * 30);
            case 'E': case 'O': case 'S': return em * 13;
            default: return em * 10;
            }
        }

        // The width left for a box in a row once the things after it have had theirs.
        float Fill(const Model& model, size_t index, size_t end, Layout layout) const
        {
            if (layout != Layout::Row) return -FLT_MIN;
            float after = 0;
            for (size_t next = index + 1; next < end; ++next)
            {
                const Node& node = model.nodes[next];
                after += Width(node) + ImGui::GetStyle().ItemSpacing.x;
                if (Closing(node.kind)) next = node.end;
            }
            return std::max(ImGui::GetContentRegionAvail().x - after, ImGui::GetFontSize() * 6);
        }

        void Sequence(const Model& model, EventSink& sink, size_t index, size_t end, Layout layout)
        {
            bool first = true;
            for (; index < end; ++index)
            {
                const Node& node = model.nodes[index];
                if (node.kind == '|') { ImGui::TableNextColumn(); first = true; continue; }
                if (!first && layout == Layout::Row) ImGui::SameLine();
                else if (!first && layout == Layout::Wrap)
                {
                    // Boxes of one size stand in columns; other things follow each other while they fit.
                    const float next = wrapCell_ > 0 ? wrapLeft_ + static_cast<float>(++wrapColumn_) * wrapCell_ : ImGui::GetItemRectMax().x + ImGui::GetStyle().ItemSpacing.x;
                    if (next + (wrapCell_ > 0 ? wrapCell_ - ImGui::GetStyle().ItemSpacing.x : Width(node)) < wrapRight_) ImGui::SameLine(next - ImGui::GetWindowPos().x + ImGui::GetScrollX());
                    else wrapColumn_ = 0;
                }
                first = false;
                switch (node.kind)
                {
                case 'W': Heading(node); break;
                case 'T': Text(node); break;
                case 'B': Button(sink, node); break;
                case 'C': Check(model, sink, node); break;
                case 'E': Edit(model, sink, node, Fill(model, index, end, layout)); break;
                case 'O': Combo(model, sink, node, Fill(model, index, end, layout)); break;
                case 'S': Slider(model, sink, node, Fill(model, index, end, layout)); break;
                case 'P': ImGui::ProgressBar(std::clamp(static_cast<float>(node.Number(0)) / 100.0f, 0.0f, 1.0f), ImVec2(-FLT_MIN, ImGui::GetFontSize() * 0.3f), ""); break;
                case 'G': Table(model, sink, node); break;
                case '-': ImGui::Separator(); break;
                case 'D': break;
                case '[': case '(':
                    ImGui::BeginGroup();
                    Sequence(model, sink, index + 1, node.end, node.kind == '[' ? Layout::Row : Layout::Vertical);
                    ImGui::EndGroup();
                    index = node.end; break;
                case '<':
                {
                    const float right = wrapRight_, left = wrapLeft_, cell = wrapCell_;
                    const int column = wrapColumn_;
                    wrapLeft_ = ImGui::GetCursorScreenPos().x;
                    wrapRight_ = wrapLeft_ + ImGui::GetContentRegionAvail().x;
                    wrapColumn_ = 0;
                    wrapCell_ = 0;
                    bool boxes = node.end > index + 1;
                    for (size_t child = index + 1; child < node.end && boxes; ++child) boxes = model.nodes[child].kind == 'C';
                    if (boxes)
                    {
                        for (size_t child = index + 1; child < node.end; ++child) wrapCell_ = std::max(wrapCell_, Width(model.nodes[child]));
                        wrapCell_ += ImGui::GetStyle().ItemSpacing.x * 2;
                    }
                    Sequence(model, sink, index + 1, node.end, Layout::Wrap);
                    wrapRight_ = right; wrapLeft_ = left; wrapCell_ = cell; wrapColumn_ = column;
                    index = node.end; break;
                }
                case '{': Card(model, sink, index, node); index = node.end; break;
                case 'N':
                    if (ImGui::BeginTable(node.Text(0).c_str(), static_cast<int>(node.fields.size()) - 1, ImGuiTableFlags_SizingStretchProp | ImGuiTableFlags_NoSavedSettings))
                    {
                        for (size_t column = 1; column < node.fields.size(); ++column)
                            ImGui::TableSetupColumn("", ImGuiTableColumnFlags_WidthStretch, static_cast<float>(std::clamp<long long>(node.Number(column, 100), 5, 1000)));
                        ImGui::TableNextRow();
                        ImGui::TableNextColumn();
                        Sequence(model, sink, index + 1, node.end, Layout::Vertical);
                        ImGui::EndTable();
                    }
                    index = node.end; break;
                case 'A': Tabs(model, sink, index, node); index = node.end; break;
                case 'X':
                {
                    const bool unfolded = ImGui::CollapsingHeader((node.Text(1) + "###" + node.Text(0)).c_str());
                    Note(node.Text(0));
                    if (unfolded)
                    {
                        ImGui::Indent();
                        Sequence(model, sink, index + 1, node.end, Layout::Vertical);
                        ImGui::Unindent();
                    }
                    index = node.end; break;
                }
                default: break;
                }
            }
        }

        static void Heading(const Node& node)
        {
            ImGui::PushFont(nullptr, ImGui::GetStyle().FontSizeBase * 1.5f);
            ImGui::TextUnformatted(node.Text(0).c_str());
            ImGui::PopFont();
            if (!node.Text(1).empty()) { ImGui::PushStyleColor(ImGuiCol_Text, Colour(kSecondary)); ImGui::TextUnformatted(node.Text(1).c_str()); ImGui::PopStyleColor(); }
        }

        static void Text(const Node& node)
        {
            const long long style = node.Number(0);
            if (style == 1) ImGui::PushFont(nullptr, ImGui::GetStyle().FontSizeBase * 1.25f);
            if (style == 2) ImGui::PushStyleColor(ImGuiCol_Text, Colour(kAccent));
            if (style == 3) ImGui::PushStyleColor(ImGuiCol_Text, Colour(kSecondary));
            ImGui::TextUnformatted(node.Text(1).c_str());
            if (style == 2 || style == 3) ImGui::PopStyleColor();
            if (style == 1) ImGui::PopFont();
        }

        // What the player has set on the page as they see it: every list's selected row, every drop-down
        // list's item, every tick box, every tab strip, every text box and every slider. A press carries
        // the mark of it, and the companion acts on the press only if the same is set there at that
        // moment. So a press on a picture that is out of date can never act on another row, or with
        // another quantity, than the one shown. Texts that change by themselves (a status line, a count)
        // are not part of it.
        unsigned Selections(const Model& model)
        {
            std::string all;
            for (const Node& node : model.nodes)
            {
                if (node.kind != 'G' && node.kind != 'O' && node.kind != 'C' && node.kind != 'A' && node.kind != 'E' && node.kind != 'S') continue;
                const std::string& id = node.Text(0);
                const std::string* chosen = Chosen(model, id);
                std::string value;
                if (node.kind == 'C') value = chosen ? *chosen : (node.Flag(2) ? "1" : "0");
                else if (node.kind == 'A') value = chosen ? *chosen : node.Text(1);
                else if (node.kind == 'E')
                {
                    // What the box shows: the player's own text while it leads (see Edit), else the companion's.
                    const auto edit = edits_.find(id);
                    value = edit != edits_.end() && (edit->second.active || chosen) ? std::string(edit->second.text) : node.Text(3);
                }
                else if (node.kind == 'S') value = chosen ? *chosen : node.Text(5);
                else if (chosen) value = chosen->substr(std::min(chosen->size(), chosen->find(':') + 1));
                else if (node.kind == 'G') value = node.Text(8);
                else
                {
                    const long long selected = node.Number(2, -1);
                    value = std::to_string(selected >= 0 && selected < static_cast<long long>(node.fields.size()) - 4 ? Overlay::Mark(node.Text(4 + static_cast<size_t>(selected))) : 0u);
                }
                all += id; all += '='; all += value; all += ';';
            }
            return Overlay::Mark(all);
        }

        void Button(EventSink& sink, const Node& node)
        {
            const std::string& id = node.Text(0);
            const bool main = node.Number(2) == 1;
            if (main)
            {
                ImGui::PushStyleColor(ImGuiCol_Button, Colour(kAccent)); ImGui::PushStyleColor(ImGuiCol_ButtonHovered, Colour(kAccentLight));
                ImGui::PushStyleColor(ImGuiCol_ButtonActive, Colour(kAccentDeep)); ImGui::PushStyleColor(ImGuiCol_Text, Colour(kAccentText));
            }
            ImGui::BeginDisabled(!node.Flag(1));
            if (ImGui::Button((node.Text(3) + "###" + id).c_str())) sink.Emit(id, 'c', std::to_string(Selections(*model_)));
            ImGui::EndDisabled();
            if (main) ImGui::PopStyleColor(4);
            Note(id);
            Tip(node.Text(4));
        }

        void Check(const Model& model, EventSink& sink, const Node& node)
        {
            const std::string& id = node.Text(0);
            const std::string* chosen = Chosen(model, id);
            bool checked = chosen ? *chosen == "1" : node.Flag(2);
            ImGui::BeginDisabled(!node.Flag(1));
            if (ImGui::Checkbox((node.Text(3) + "###" + id).c_str(), &checked)) Choose(sink, id, 'k', checked ? "1" : "0");
            ImGui::EndDisabled();
            Note(id);
            Tip(node.Text(4));
        }

        void Edit(const Model& model, EventSink& sink, const Node& node, float width)
        {
            const std::string& id = node.Text(0);
            EditState& state = edits_[id];
            // While the player types, their text leads; otherwise the companion's does.
            if (!state.active && !Chosen(model, id) && node.Text(3) != state.text)
                std::snprintf(state.text, sizeof state.text, "%s", node.Text(3).c_str());
            const long long limit = node.Number(2);
            const size_t room = limit > 0 && limit < static_cast<long long>(sizeof state.text) - 1 ? static_cast<size_t>(limit) + 1 : sizeof state.text;
            ImGui::SetNextItemWidth(width);
            ImGui::BeginDisabled(!node.Flag(1));
            const bool changed = ImGui::InputTextWithHint(("###" + id).c_str(), node.Text(4).c_str(), state.text, room);
            state.active = ImGui::IsItemActive();
            ImGui::EndDisabled();
            if (changed) Choose(sink, id, 't', state.text);
            Note(id);
        }

        void Combo(const Model& model, EventSink& sink, const Node& node, float width)
        {
            const std::string& id = node.Text(0);
            const long long count = static_cast<long long>(node.fields.size()) - 4;
            long long selected = node.Number(2, -1);
            if (const std::string* chosen = Chosen(model, id)) selected = std::atoll(chosen->c_str());
            const char* shown = selected >= 0 && selected < count ? node.Text(4 + static_cast<size_t>(selected)).c_str() : "";
            ImGui::SetNextItemWidth(width);
            ImGui::BeginDisabled(!node.Flag(1));
            if (ImGui::BeginCombo(("###" + id).c_str(), shown, ImGuiComboFlags_HeightLarge))
            {
                for (long long item = 0; item < count; ++item)
                {
                    ImGui::PushID(static_cast<int>(item));
                    if (ImGui::Selectable(node.Text(4 + static_cast<size_t>(item)).c_str(), item == selected) && item != selected)
                        Choose(sink, id, 'o', std::to_string(item) + ":" + std::to_string(Overlay::Mark(node.Text(4 + static_cast<size_t>(item)))));
                    if (probe) { const ImVec2 a = ImGui::GetItemRectMin(), b = ImGui::GetItemRectMax(); places[id + "#" + std::to_string(item)] = ImVec4(a.x, a.y, b.x, b.y); }
                    if (item == selected) ImGui::SetItemDefaultFocus();
                    ImGui::PopID();
                }
                ImGui::EndCombo();
            }
            ImGui::EndDisabled();
            Note(id);
            Tip(node.Text(3));
        }

        void Slider(const Model& model, EventSink& sink, const Node& node, float width)
        {
            const std::string& id = node.Text(0);
            const long long minimum = node.Number(2), maximum = std::max(node.Number(3), minimum + 1), step = std::max<long long>(node.Number(4, 1), 1);
            long long value = node.Number(5, minimum);
            if (const std::string* chosen = Chosen(model, id)) value = std::atoll(chosen->c_str());
            int steps = static_cast<int>((std::clamp(value, minimum, maximum) - minimum) / step);
            char label[32];
            std::snprintf(label, sizeof label, "%lld", minimum + steps * step);
            ImGui::SetNextItemWidth(width);
            ImGui::BeginDisabled(!node.Flag(1));
            if (ImGui::SliderInt(("###" + id).c_str(), &steps, 0, static_cast<int>((maximum - minimum) / step), label, ImGuiSliderFlags_AlwaysClamp | ImGuiSliderFlags_NoInput))
                Choose(sink, id, 's', std::to_string(minimum + steps * step));
            ImGui::EndDisabled();
            Note(id);
            Tip(node.Text(6));
        }

        void Table(const Model& model, EventSink& sink, const Node& node)
        {
            const std::string& id = node.Text(0);
            const int columns = static_cast<int>(node.Number(6)), rows = static_cast<int>(node.Number(7));
            const long long total = node.Number(2), first = node.Number(4);
            long long selected = node.Number(3, -1);
            if (const std::string* chosen = Chosen(model, id)) selected = std::atoll(chosen->c_str());
            const bool enabled = node.Flag(1);
            // A list gets its share of what the page has left after its headings, between 6 and 40 rows.
            const float line = ImGui::GetTextLineHeightWithSpacing();
            const float share = static_cast<float>(std::clamp<long long>(node.Number(5, 100), 10, 100)) / 100.0f;
            const float height = std::clamp((pageHeight_ - line * 10) * share - (share < 1 ? line * 5.5f : 0), line * 7, line * 41);
            const ImGuiTableFlags flags = ImGuiTableFlags_ScrollY | ImGuiTableFlags_RowBg | ImGuiTableFlags_BordersOuter | ImGuiTableFlags_BordersInnerV |
                ImGuiTableFlags_Resizable | ImGuiTableFlags_SizingStretchProp | ImGuiTableFlags_NoSavedSettings;
            if (!ImGui::BeginTable(id.c_str(), columns, flags, ImVec2(0, height))) return;
            ImGui::TableSetupScrollFreeze(0, 1);
            for (int column = 0; column < columns; ++column)
                ImGui::TableSetupColumn(node.Text(9 + 2 * static_cast<size_t>(column)).c_str(), ImGuiTableColumnFlags_WidthStretch,
                    static_cast<float>(std::clamp<long long>(node.Number(10 + 2 * static_cast<size_t>(column), 100), 5, 1000)));
            ImGui::TableHeadersRow();
            // The rows on screen are the longest run the clipper asks for: it also asks for single rows, to
            // measure one and to keep the focused one alive.
            long long shownFirst = -1, shownLast = -1;
            ImGuiListClipper clipper;
            clipper.Begin(static_cast<int>(std::min<long long>(total, INT_MAX)));
            while (clipper.Step())
            {
                if (clipper.DisplayEnd - clipper.DisplayStart > shownLast - shownFirst + (shownFirst < 0 ? 0 : 1))
                { shownFirst = clipper.DisplayStart; shownLast = clipper.DisplayEnd - 1; }
                for (int row = clipper.DisplayStart; row < clipper.DisplayEnd; ++row)
                {
                    const bool have = row >= first && row < first + rows;
                    // A row is its key, which is not shown, and then its cells.
                    const size_t key = 9 + 2 * static_cast<size_t>(columns) + static_cast<size_t>(have ? row - first : 0) * (static_cast<size_t>(columns) + 1), cell = key + 1;
                    ImGui::TableNextRow();
                    ImGui::TableNextColumn();
                    ImGui::PushID(row);
                    // A row that was not sent yet shows nothing that could be chosen.
                    if (ImGui::Selectable("##row", row == selected, ImGuiSelectableFlags_SpanAllColumns) && enabled && have && row != selected)
                    {
                        std::string shown = node.Text(key);
                        for (int column = 0; column < columns; ++column) { shown += FieldSeparator; shown += node.Text(cell + static_cast<size_t>(column)); }
                        Choose(sink, id, 'g', std::to_string(row) + ":" + std::to_string(Overlay::Mark(shown)));
                    }
                    if (probe) { const ImVec2 a = ImGui::GetItemRectMin(), b = ImGui::GetItemRectMax(); places[id + "#" + std::to_string(row)] = ImVec4(a.x, a.y, b.x, b.y); }
                    ImGui::PopID();
                    ImGui::SameLine(0, 0);
                    ImGui::TextUnformatted(have ? node.Text(cell).c_str() : "...");
                    for (int column = 1; column < columns; ++column)
                    {
                        ImGui::TableNextColumn();
                        if (have) ImGui::TextUnformatted(node.Text(cell + static_cast<size_t>(column)).c_str());
                    }
                }
            }
            // The companion sends some of the rows. When others are on screen, ask for those.
            if (shownFirst >= 0 && shownLast > shownFirst && (shownFirst < first || shownLast >= first + rows))
            {
                Wanted& wanted = wanted_[id];
                const long long from = std::max<long long>(0, shownFirst - 20);
                if (wanted.first != from || ImGui::GetTime() - wanted.time > 1.0)
                {
                    wanted = { from, ImGui::GetTime() };
                    sink.Emit(id, 'v', std::to_string(from));
                }
            }
            ImGui::EndTable();
            Note(id);
        }

        void Tabs(const Model& model, EventSink& sink, size_t index, const Node& node)
        {
            const std::string& id = node.Text(0);
            const std::string* chosen = Chosen(model, id);
            const int wanted = static_cast<int>(chosen ? std::atoll(chosen->c_str()) : node.Number(1));
            int& shown = tabs_[id];
            int now = -1, clicked = -1;
            if (ImGui::BeginTabBar(id.c_str(), ImGuiTabBarFlags_NoCloseWithMiddleMouseButton))
            {
                for (size_t label = 2; label < node.fields.size(); ++label)
                {
                    const int tab = static_cast<int>(label) - 2;
                    // The companion decides which tab is selected; the bar follows it.
                    const bool open = ImGui::BeginTabItem((node.Text(label) + "###" + std::to_string(tab)).c_str(), nullptr,
                        tab == wanted && shown != wanted ? ImGuiTabItemFlags_SetSelected : ImGuiTabItemFlags_None);
                    if (ImGui::IsItemClicked() && tab != wanted) clicked = tab;
                    if (probe) { const ImVec2 a = ImGui::GetItemRectMin(), b = ImGui::GetItemRectMax(); places[id + "#" + std::to_string(tab)] = ImVec4(a.x, a.y, b.x, b.y); }
                    if (open) { now = tab; ImGui::EndTabItem(); }
                }
                ImGui::EndTabBar();
            }
            shown = now;
            if (clicked >= 0) Choose(sink, id, 'a', std::to_string(clicked));
            // Until the companion has switched, the content it sent belongs to the other tab.
            if (clicked >= 0 || chosen) ImGui::TextDisabled("...");
            else Sequence(model, sink, index + 1, node.end, Layout::Vertical);
        }

        void Card(const Model& model, EventSink& sink, size_t index, const Node& node)
        {
            ImGui::PushStyleColor(ImGuiCol_ChildBg, Colour(kPanel, 0.92f));
            const bool shown = ImGui::BeginChild(node.Text(0).c_str(), ImVec2(0, 0), ImGuiChildFlags_AutoResizeY | ImGuiChildFlags_Borders | ImGuiChildFlags_AlwaysUseWindowPadding);
            ImGui::PopStyleColor();
            if (shown)
            {
                ImGui::PushTextWrapPos(0.0f);
                Sequence(model, sink, index + 1, node.end, Layout::Vertical);
                ImGui::PopTextWrapPos();
            }
            ImGui::EndChild();
        }

        // A question of the companion, with its own wording and buttons. Enter gives the default answer,
        // Escape the cautious one; for a change to a character both are "No".
        void Ask(const Node& node, EventSink& sink)
        {
            const std::string& id = node.Text(0);
            const std::string title = node.Text(1) + "###MyGDAssistantQuestion";
            if (asked_ != id) { ImGui::OpenPopup(title.c_str()); asked_ = id; }
            const ImGuiViewport* viewport = ImGui::GetMainViewport();
            const float em = ImGui::GetFontSize();
            ImGui::SetNextWindowPos(ImVec2(viewport->WorkPos.x + viewport->WorkSize.x * 0.5f, viewport->WorkPos.y + viewport->WorkSize.y * 0.5f), ImGuiCond_Appearing, ImVec2(0.5f, 0.5f));
            if (!ImGui::BeginPopupModal(title.c_str(), nullptr, ImGuiWindowFlags_AlwaysAutoResize | ImGuiWindowFlags_NoSavedSettings)) return;
            ImGui::PushTextWrapPos(em * 38.0f);
            ImGui::TextUnformatted(node.Text(2).c_str());
            ImGui::PopTextWrapPos();
            ImGui::Dummy(ImVec2(em * 38.0f, em * 0.4f));
            const long long buttons = (static_cast<long long>(node.fields.size()) - 5) / 2, usual = node.Number(3), cautious = node.Number(4);
            long long answer = -1;
            for (long long button = 0; button < buttons; ++button)
            {
                if (button > 0) ImGui::SameLine();
                const bool main = button == usual;
                if (main) ImGui::PushStyleColor(ImGuiCol_Button, Colour(kAccentDark));
                if (ImGui::Button((node.Text(5 + 2 * static_cast<size_t>(button)) + "###" + std::to_string(button)).c_str(), ImVec2(em * 8.0f, 0))) answer = button;
                if (main) ImGui::PopStyleColor();
                if (probe) { const ImVec2 a = ImGui::GetItemRectMin(), b = ImGui::GetItemRectMax(); places["question#" + std::to_string(button)] = ImVec4(a.x, a.y, b.x, b.y); }
            }
            if (answer < 0 && !ImGui::IsWindowAppearing())
            {
                if (ImGui::IsKeyPressed(ImGuiKey_Enter, false) || ImGui::IsKeyPressed(ImGuiKey_KeypadEnter, false)) answer = usual;
                else if (ImGui::IsKeyPressed(ImGuiKey_Escape, false)) answer = cautious;
            }
            if (answer >= 0)
            {
                sink.Emit(id, 'd', node.Text(6 + 2 * static_cast<size_t>(answer)));
                answered_ = id;
                ImGui::CloseCurrentPopup();
            }
            ImGui::EndPopup();
        }
    };
}
