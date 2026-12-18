#pragma once
#include <array>
#include <charconv>
#include <cmath>
#include <string>
#include <string_view>
#include <vector>

namespace RadarCanvas
{
    // The corner minimap shows at most 112 markers, as before. The full map can show many more: every
    // catalogued landmark of the area. A bridge that accepts this says so with the capability MAP_CANVAS.
    constexpr size_t MaxMarkers = 512;
    // 0 quest objective, 1 other, 2 devotion shrine, 3 riftgate, 4 one-shot chest, 5 vendor, 6 lore note,
    // 7 travel utility, 8 boss or quest enemy, 9 nemesis spawn, 10 treasure trove, 11 entrance or exit, 12 secret.
    constexpr unsigned MaxMarkerKind = 12;
    // On the wire a marker's kind may carry one of these, for a marker that only one of the two maps shows.
    constexpr unsigned MapOnlyFlag = 32, MinimapOnlyFlag = 64;
    constexpr float PoiEdgeRatio = .91f;
    constexpr float QuestEdgeRatio = 1.05f;
    constexpr float LiveEdgeRatio = .77f;
    constexpr size_t MaxLiveMarkers = 24;
    struct Marker { float x = 0, z = 0; unsigned kind = 0; std::string label; bool onMinimap = true, onMap = true; };
    struct Frame
    {
        unsigned long long context = 0, updated = 0;
        std::vector<Marker> markers;
        unsigned minRank = 0, range = 0;
        // Old sightings cannot be shown in a new session, even if the player reuses the same settings.
        unsigned long long liveSince = 0;
    };
    inline bool Fresh(const Frame& frame, unsigned long long context, unsigned long long now)
    { return context && frame.context == context && frame.updated && now >= frame.updated && now - frame.updated < 1500; }
    inline std::vector<std::string_view> Split(std::string_view value, char separator)
    {
        std::vector<std::string_view> fields;
        for (;;)
        {
            const auto end = value.find(separator);
            fields.push_back(value.substr(0, end));
            if (end == value.npos) return fields;
            value.remove_prefix(end + 1);
        }
    }
    template<class T> bool Number(std::string_view value, T& result)
    {
        if (value.empty()) return false;
        const auto parsed = std::from_chars(value.data(), value.data() + value.size(), result);
        return parsed.ec == std::errc{} && parsed.ptr == value.data() + value.size();
    }
    inline bool ParseMarker(std::string_view input, Marker& marker)
    {
        const auto fields = Split(input, ',');
        if (fields.size() != 4 || !Number(fields[0], marker.x) || !Number(fields[1], marker.z) ||
            !Number(fields[2], marker.kind) || !std::isfinite(marker.x) || !std::isfinite(marker.z) ||
            fabsf(marker.x) > 1000000 || fabsf(marker.z) > 1000000 ||
            fields[3].empty() || fields[3].size() > 384 || fields[3].size() % 2 != 0) return false;
        const unsigned surface = marker.kind & (MapOnlyFlag | MinimapOnlyFlag);
        marker.kind &= ~(MapOnlyFlag | MinimapOnlyFlag);
        if (marker.kind > MaxMarkerKind || surface == (MapOnlyFlag | MinimapOnlyFlag)) return false;
        marker.onMinimap = surface != MapOnlyFlag;
        marker.onMap = surface != MinimapOnlyFlag;
        marker.label.clear();
        for (size_t i = 0; i < fields[3].size(); i += 2)
        {
            unsigned int byte = 0;
            const auto parsed = std::from_chars(fields[3].data() + i, fields[3].data() + i + 2, byte, 16);
            if (parsed.ec != std::errc{} || parsed.ptr != fields[3].data() + i + 2 || byte < 32 || byte == 127) return false;
            marker.label.push_back(static_cast<char>(byte));
        }
        return true;
    }
    struct State
    {
        Frame active, pending;
        size_t expected = 0;
        bool building = false;
        void Clear() { active = {}; pending = {}; expected = 0; building = false; }
        bool Command(std::string_view input, unsigned long long now, bool allowMarkers = true)
        {
            const auto parts = Split(input, '\t');
            if (parts.size() == 1 && parts[0] == "CLEAR") { Clear(); return true; }
            if (parts[0] == "BEGIN")
            {
                pending = {}; building = false;
                if (parts.size() != 3 && parts.size() != 5) return false;
                if (!Number(parts[1], pending.context) || !pending.context || !Number(parts[2], expected) || expected > MaxMarkers) return false;
                if (parts.size() == 5 &&
                    (!Number(parts[3], pending.minRank) || (pending.minRank != 2 && pending.minRank != 3) ||
                     !Number(parts[4], pending.range) || (pending.range != 100 && pending.range != 150 &&
                         pending.range != 200 && pending.range != 250))) return false;
                if (!allowMarkers && (expected || !pending.minRank)) return false;
                pending.updated = now; building = true; return true;
            }
            if (!building || now < pending.updated || now - pending.updated > 1000) { building = false; return false; }
            if (allowMarkers && parts.size() >= 2 && parts[0] == "ADD")
            {
                for (size_t i = 1; i < parts.size(); ++i)
                {
                    Marker marker;
                    if (pending.markers.size() >= expected || !ParseMarker(parts[i], marker)) { building = false; return false; }
                    pending.markers.push_back(std::move(marker));
                }
                return true;
            }
            if (parts.size() == 1 && parts[0] == "COMMIT" && pending.markers.size() == expected &&
                (allowMarkers || (!expected && pending.minRank)))
            {
                if (pending.minRank)
                {
                    const bool renewal = Fresh(active, pending.context, now) &&
                        active.minRank == pending.minRank && active.range == pending.range;
                    pending.liveSince = renewal ? active.liveSince : now;
                }
                pending.updated = now; active = std::move(pending); building = false; return true;
            }
            building = false; return false;
        }
    };
    // Apply the captured 2D orthographic affine transform without rim clamping.
    inline std::array<float, 2> ProjectRaw(float x, float z, const std::array<float, 8>& transform)
    {
        const float dx = x - transform[0], dz = z - transform[1];
        return {
            transform[2] + dx * transform[4] + dz * transform[6],
            transform[3] + dx * transform[5] + dz * transform[7]
        };
    }

    inline std::array<float, 2> ProjectRaw(const Marker& marker, const std::array<float, 8>& transform)
    { return ProjectRaw(marker.x, marker.z, transform); }

    // Apply the captured world-to-minimap transform and bounded rim clamping.
    inline std::array<float, 2> Project(const Marker& marker, const std::array<float, 8>& transform)
    {
        const auto point = ProjectRaw(marker, transform);
        const float radius = hypotf(point[0], point[1]);
        // Keep visible quest locations exact; only off-map directions use
        // the outer star lane. POIs retain their existing inner rim.
        const float scale = marker.kind == 0
            ? (radius > 1.f ? QuestEdgeRatio / radius : 1.f)
            : (radius > PoiEdgeRatio ? PoiEdgeRatio / radius : 1.f);
        return { point[0] * scale, point[1] * scale };
    }

    // Keep visible enemies at their measured positions. For off-map targets on the same bearing,
    // stagger the next two diamonds inward without pointing the player in a different direction.
    using LivePoints = std::array<std::array<float, 2>, MaxLiveMarkers>;
    inline std::array<float, 2> ProjectLive(const Marker& marker, const std::array<float, 8>& transform,
        const LivePoints& previous, size_t count)
    {
        const auto point = ProjectRaw(marker, transform);
        const float radius = hypotf(point[0], point[1]);
        if (radius <= 1.f) return point;
        std::array<float, 2> result{};
        for (int lane = 0; lane < 3; ++lane)
        {
            const float scale = (LiveEdgeRatio - lane * .16f) / radius;
            result = { point[0] * scale, point[1] * scale };
            bool occupied = false;
            for (size_t i = 0; i < count; ++i)
            {
                const float dx = previous[i][0] - result[0], dy = previous[i][1] - result[1];
                if (dx * dx + dy * dy < .15f * .15f) { occupied = true; break; }
            }
            if (!occupied) break;
        }
        return result;
    }

    // Whether a full-map marker at a screen position lies inside the map window (left, top, width, height).
    inline bool InsideMap(float x, float y, const std::array<float, 4>& map, float inset = 0.f)
    {
        return x >= map[0] + inset && y >= map[1] + inset &&
            x <= map[0] + map[2] - inset && y <= map[1] + map[3] - inset;
    }

    inline float LiveRadius(bool hero, float scale) { return (hero ? 7.f : 8.f) * scale; }
    inline float LiveOutline(bool hero, float scale) { return LiveRadius(hero, scale) + 1.5f * scale; }

    // The full map returns viewport pixels. Never pull distant sightings onto a map edge.
    inline bool ProjectLiveMap(float x, float z, const std::array<float, 8>& transform,
        const std::array<float, 4>& mapWindow, float outline, std::array<float, 2>& point)
    {
        point = ProjectRaw(x, z, transform);
        return std::isfinite(point[0]) && std::isfinite(point[1]) &&
            InsideMap(point[0], point[1], mapWindow, outline);
    }
}
