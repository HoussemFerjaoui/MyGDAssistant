#pragma once
#include "SupportedBuilds.h"
#include "RadarCanvasState.h"
#include "LiveNearby.h"
#include <algorithm>
#include <cstdio>
#include <cstring>
#include <iterator>
#include <memory>

namespace RadarCanvas
{
    using FanFn = void(__fastcall*)(void*, const void*, const float*);
    using RectFn = void(__fastcall*)(void*, const float*, const float*);
    using TextFn = void(__fastcall*)(void*, int, int, const std::wstring&, const std::string&, const float*, int);
    inline FanFn fan = nullptr;
    inline RectFn rectangle = nullptr;
    inline TextFn text = nullptr;
    inline bool available = false;
    inline SRWLOCK stateLock = SRWLOCK_INIT;
    inline State state;
    // The committed markers, shared with the render thread without copying them every frame.
    inline std::shared_ptr<const Frame> activeSnapshot;
    inline std::atomic<unsigned long long> lastDraw{0};
    // Catalogue count only. STATUS adds live diamonds while their sample is current.
    inline std::atomic<unsigned int> drawnCount{0};
    // Zero = no current live sample. A valid sample can have zero visible targets.
    inline std::atomic<unsigned> liveStatus{0};
    inline constexpr float kOutline[]{ .03f, .067f, .114f, 1.f };
    // One colour per marker kind, in the order listed at MaxMarkerKind.
    inline constexpr float kColors[][4]{ {1.f,.82f,.35f,1.f}, {.20f,.88f,.79f,1.f}, {.67f,.50f,1.f,1.f},
        {.30f,.67f,1.f,1.f}, {1.f,.60f,.32f,1.f}, {.95f,.77f,.40f,1.f}, {.8f,.86f,.94f,1.f}, {.35f,.92f,.42f,1.f},
        {1.f,.25f,.22f,1.f}, {.86f,.20f,.72f,1.f}, {1.f,.95f,.25f,1.f}, {.97f,.97f,.97f,1.f}, {1.f,.55f,.80f,1.f} };
    static_assert(std::size(kColors) == MaxMarkerKind + 1, "every marker kind needs a colour");

    inline void Clear()
    {
        AcquireSRWLockExclusive(&stateLock);
        state.Clear();
        activeSnapshot.reset();
        liveStatus = 0;
        ReleaseSRWLockExclusive(&stateLock);
        lastDraw = 0;
        drawnCount = 0;
    }
    inline bool Command(const char* command, bool allowMarkers = true)
    {
        AcquireSRWLockExclusive(&stateLock);
        const bool accepted = state.Command(command, GetTickCount64(), allowMarkers);
        if (accepted)
        {
            if (strcmp(command, "COMMIT") == 0)
            {
                if (!state.active.minRank || !activeSnapshot || activeSnapshot->liveSince != state.active.liveSince)
                    liveStatus = 0;
                activeSnapshot = std::make_shared<const Frame>(state.active);
            }
            else if (strcmp(command, "CLEAR") == 0) { activeSnapshot.reset(); liveStatus = 0; }
        }
        ReleaseSRWLockExclusive(&stateLock);
        return accepted;
    }
    inline void Glyph(void* canvas, float x, float y, float radius, bool star, const float* color)
    {
        struct Point { float x, y; };
        std::array<Point, 14> vertices{};
        const size_t count = star ? 10 : 12;
        vertices[0] = {x, y};
        for (size_t i = 0; i <= count; ++i)
        {
            const auto angle = -1.570796327f + static_cast<float>(i % count) * 6.283185307f / static_cast<float>(count);
            const auto r = star && i % 2 ? radius * .43f : radius;
            vertices[i + 1] = { x + cosf(angle) * r, y + sinf(angle) * r };
        }
        const std::array<const Point*, 3> view {vertices.data(), vertices.data() + count + 2, vertices.data() + count + 2};
        fan(canvas, &view, color);
    }
    // Split the hollow diamond into two chevrons. Each fan starts at the inner tip so the
    // centre remains transparent, including when there is a catalogue dot underneath.
    inline void Diamond(void* canvas, float x, float y, float outer, float inner, const float* color)
    {
        struct Point { float x, y; };
        for (float side : { 1.f, -1.f })
        {
            const float inset = inner * side, edge = outer * side;
            const std::array<Point, 6> vertices{{
                {x, y - inset}, {x - inset, y}, {x - edge, y}, {x, y - edge}, {x + edge, y}, {x + inset, y}
            }};
            const auto end = vertices.data() + vertices.size();
            const std::array<const Point*, 3> view{vertices.data(), end, end};
            fan(canvas, &view, color);
        }
    }
    inline unsigned DrawLive(void* canvas, const Frame& frame, unsigned long long now,
        bool fullMap, const std::array<float, 4>& mapWindow, const std::array<float, 8>& transform,
        float centerX, float centerY, float halfW, float halfH, float scale, float mouseX, float mouseY, Marker& tooltip)
    {
        static_assert(MaxLiveMarkers == LiveNearby::RadarSnapshot::Limit);
        LiveNearby::RadarSnapshot snapshot{};
        LivePoints points{};
        // On M, clip against the current pan and zoom before applying the live budget.
        // Keep the exact pixels for drawing and hover. The minimap instead needs all bearings.
        const auto visible = [&](const LiveNearby::Row& row, size_t slot) noexcept {
            if (!row.alive || row.rank < frame.minRank || row.rank > LiveNearby::MaxRank) return false;
            return !fullMap || ProjectLiveMap(row.x, row.z, transform, mapWindow,
                LiveOutline(row.rank == LiveNearby::MinRank, scale), points[slot]);
        };
        LiveNearby::TakeRadar(snapshot, now, frame.liveSince, frame.minRank, frame.range, visible);
        if (!snapshot.valid) return 0;
        constexpr float bossColor[]{1.f, .28f, .63f, 1.f}, heroColor[]{.08f, 1.f, .97f, 1.f};
        size_t used = snapshot.count;
        if (!fullMap)
        {
            Marker position;
            used = 0;
            for (size_t i = 0; i < snapshot.count; ++i)
            {
                position.x = snapshot.rows[i].x;
                position.z = snapshot.rows[i].z;
                const auto point = ProjectLive(position, transform, points, used);
                if (!std::isfinite(point[0]) || !std::isfinite(point[1])) continue;
                if (used != i) snapshot.rows[used] = snapshot.rows[i];
                points[used++] = point;
            }
        }
        // Highest priority markers get first choice of lane, are drawn last and win hover ties.
        const LiveNearby::Row* hovered = nullptr;
        float nearest = std::max(10.f, 11.f * scale);
        for (size_t i = used; i > 0; --i)
        {
            const auto& row = snapshot.rows[i - 1];
            const auto& point = points[i - 1];
            const float x = fullMap ? point[0] : centerX + point[0] * halfW;
            const float y = fullMap ? point[1] : centerY + point[1] * halfH;
            const bool hero = row.rank == LiveNearby::MinRank;
            const float radius = LiveRadius(hero, scale);
            Diamond(canvas, x, y, LiveOutline(hero, scale), radius - 4.5f * scale, kOutline);
            Diamond(canvas, x, y, radius, radius - 3.f * scale, hero ? heroColor : bossColor);
            const float distance = hypotf(mouseX - x, mouseY - y);
            if (distance <= nearest) { hovered = &row; nearest = distance; }
        }
        if (hovered)
        {
            const char* rank = hovered->rank == 2 ? "Hero" : hovered->rank == 3 ? "Boss" :
                hovered->rank == 4 ? "Quest" : "Superboss";
            const auto slash = std::strrchr(hovered->record, '/');
            const char* name = slash ? slash + 1 : hovered->record;
            char label[LiveNearby::MaxName + 48]{};
            std::snprintf(label, sizeof label, "Live %s (%.1f)  %s", rank, std::sqrt(hovered->distance2), name);
            tooltip.label = label;
            if (tooltip.label.size() >= 4 && tooltip.label.compare(tooltip.label.size() - 4, 4, ".dbr") == 0)
                tooltip.label.resize(tooltip.label.size() - 4);
            for (auto& ch : tooltip.label) if (ch == '^' || ch == '{' || ch == '}' || ch == '_') ch = ' ';
        }
        return (snapshot.regional ? 512u : 256u) + static_cast<unsigned>(used);
    }
    inline void DrawTooltip(void* canvas, float mouseX, float mouseY, float viewWidth, float viewHeight,
        const Marker& marker, float offsetX, float offsetY)
    {
        if (!text || !rectangle) return;
        // Use an installed UI text style through the public canvas API;
        // no borrowed font/texture/device pointers survive a render call.
        std::array<wchar_t, 256> label{};
        if (MultiByteToWideChar(CP_UTF8, MB_ERR_INVALID_CHARS, marker.label.c_str(), -1, label.data(),
            static_cast<int>(label.size())) <= 0) return;
        const float boxWidth = std::min(460.f, viewWidth - 16.f);
        const float left = std::clamp(mouseX - boxWidth, 8.f, viewWidth - boxWidth - 8.f);
        const float top = std::clamp(mouseY + 18.f, 8.f, viewHeight - 46.f);
        const float box[]{ left - offsetX, top - offsetY, boxWidth, 34.f };
        rectangle(canvas, box, kOutline);
        const std::string style("records/ui/styles/text/style_textwhite_sizes.dbr");
        std::wstring title(label.data());
        if (title.size() > 48)
        {
            size_t end = 47;
            if (title[end - 1] >= 0xD800 && title[end - 1] <= 0xDBFF) --end;
            title.resize(end); title += L'\x2026';
        }
        text(canvas, static_cast<int>(left - offsetX + 8), static_cast<int>(top - offsetY + 6), title, style, kColors[6], 0);
    }
    // Draws the committed markers on one of the two maps. On the minimap `bounds` is its circle and
    // positions are clamped to the rim; on the full map positions are screen pixels and a marker outside
    // `mapWindow` is left out, so nothing lands on the rest of the interface.
    inline void DrawSurface(void* canvas, bool fullMap, const std::array<float, 6>& bounds,
        const std::array<float, 8>& transform, const std::array<float, 4>& mapWindow,
        float viewWidth, float viewHeight, float scale, unsigned long long context)
    {
        if (!available || !canvas) { liveStatus = 0; return; }
        DWORD foregroundPid = 0;
        const auto window = GetForegroundWindow();
        GetWindowThreadProcessId(window, &foregroundPid);
        if (foregroundPid != GetCurrentProcessId() || IsIconic(window)) { liveStatus = 0; return; }
        std::shared_ptr<const Frame> frame;
        AcquireSRWLockShared(&stateLock); frame = activeSnapshot; ReleaseSRWLockShared(&stateLock);
        const auto now = GetTickCount64();
        if (!frame || !Fresh(*frame, context, now)) { liveStatus = 0; return; }
        const auto canvasBytes = static_cast<const unsigned char*>(canvas);
        const float offsetX = *reinterpret_cast<const float*>(canvasBytes + MinimapTelemetry::canvasOffsetX);
        const float offsetY = *reinterpret_cast<const float*>(canvasBytes + MinimapTelemetry::canvasOffsetY);
        const float halfW = bounds[2] * .5f, halfH = bounds[3] * .5f;
        const float centerX = bounds[0] + halfW, centerY = bounds[1] + halfH;
        POINT cursor{}; RECT client{};
        const bool haveCursor = GetCursorPos(&cursor) && ScreenToClient(window, &cursor) &&
            GetClientRect(window, &client) && client.right > 0 && client.bottom > 0;
        const float mouseX = haveCursor ? cursor.x * viewWidth / client.right : -10000.f;
        const float mouseY = haveCursor ? cursor.y * viewHeight / client.bottom : -10000.f;
        const Marker* hovered = nullptr;
        float nearest = 100000.f;
        unsigned count = 0;
        for (const auto& marker : frame->markers)
        {
            if (fullMap ? !marker.onMap : !marker.onMinimap) continue;
            const auto point = fullMap ? ProjectRaw(marker, transform) : Project(marker, transform);
            if (!std::isfinite(point[0]) || !std::isfinite(point[1])) continue;
            const float x = fullMap ? point[0] : centerX + point[0] * halfW;
            const float y = fullMap ? point[1] : centerY + point[1] * halfH;
            if (fullMap && !InsideMap(x, y, mapWindow)) continue;
            const bool star = marker.kind == 0;
            const float radius = (star ? 6.5f : marker.kind == 8 || marker.kind == 9 ? 5.25f : 4.f) * scale;
            // RenderTriFan consumes viewport pixel positions directly, unlike
            // RenderRect/Text, which add the canvas translation themselves.
            Glyph(canvas, x, y, radius + scale, star, kOutline);
            Glyph(canvas, x, y, radius, star, kColors[marker.kind]);
            ++count;
            const float distance = hypotf(mouseX - x, mouseY - y);
            if (distance < std::max(10.f, radius * 1.5f) && distance < nearest) { hovered = &marker; nearest = distance; }
        }
        Marker liveTooltip;
        const auto status = frame->minRank ? DrawLive(canvas, *frame, now, fullMap, mapWindow, transform,
            centerX, centerY, halfW, halfH, scale, mouseX, mouseY, liveTooltip) : 0u;
        if (!liveTooltip.label.empty()) hovered = &liveTooltip;
        if (hovered) DrawTooltip(canvas, mouseX, mouseY, viewWidth, viewHeight, *hovered, offsetX, offsetY);
        AcquireSRWLockExclusive(&stateLock);
        if (frame == activeSnapshot) { drawnCount = count; lastDraw = now; liveStatus = status; }
        ReleaseSRWLockExclusive(&stateLock);
    }
    inline void Draw(void* canvas, const std::array<float, 6>& bounds, const std::array<float, 8>& transform,
        unsigned long long context)
    {
        DrawSurface(canvas, false, bounds, transform, {}, bounds[4], bounds[5],
            std::clamp(bounds[2] / 230.f, .75f, 2.25f), context);
    }
    inline void DrawMap(void* canvas, const std::array<float, 8>& transform, const std::array<float, 4>& mapWindow,
        unsigned long long context)
    {
        auto graphics = MinimapTelemetry::engineInstance && *MinimapTelemetry::engineInstance
            ? MinimapTelemetry::getGraphics(*MinimapTelemetry::engineInstance) : nullptr;
        if (!graphics) { liveStatus = 0; return; }
        const int width = MinimapTelemetry::getWidth(graphics), height = MinimapTelemetry::getHeight(graphics);
        if (width < 640 || height < 480) { liveStatus = 0; return; }
        DrawSurface(canvas, true, {}, transform, mapWindow, static_cast<float>(width), static_cast<float>(height),
            std::clamp(height / 1080.f, .75f, 2.f), context);
    }
    inline void Initialize(HMODULE engine)
    {
        if (!MinimapProjection::available || SupportedBuilds::Engine(engine) == SupportedBuilds::Build::Unknown) return;
        fan = reinterpret_cast<FanFn>(GetProcAddress(engine, "?RenderTriFan@GraphicsCanvas@GAME@@QEAAXAEBV?$vector@VVec2@GAME@@@mem@@AEBVColor@2@@Z"));
        rectangle = reinterpret_cast<RectFn>(GetProcAddress(engine, "?RenderRect@GraphicsCanvas@GAME@@QEAAXAEBVRect@2@AEBVColor@2@@Z"));
        text = reinterpret_cast<TextFn>(GetProcAddress(engine, "?RenderColoredText2d@GraphicsCanvas@GAME@@QEAAXHHAEBV?$basic_string@GU?$char_traits@G@std@@V?$allocator@G@2@@std@@AEBV?$basic_string@DU?$char_traits@D@std@@V?$allocator@D@2@@4@AEBVColor@2@W4FontLayout@2@@Z"));
        available = fan && rectangle && text;
        if (available)
        {
            MinimapTelemetry::onFrame.store(&Draw, std::memory_order_release);
            MinimapTelemetry::onMapFrame.store(&DrawMap, std::memory_order_release);
        }
    }
}
