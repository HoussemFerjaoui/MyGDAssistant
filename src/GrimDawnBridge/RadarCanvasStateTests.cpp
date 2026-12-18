#include "RadarCanvasState.h"
#include <cstdio>
#include <cstdlib>

static void Check(bool value, const char* name)
{
    printf("%s %s\n", value ? "PASS" : "FAIL", name);
    if (!value) std::exit(1);
}
int main()
{
    using namespace RadarCanvas;
    State state;
    Check(state.Command("BEGIN\t7\t2", 100) && state.Command("ADD\t104,200,0,5175657374", 101) &&
        state.active.markers.empty(), "radar staging never exposes a partial marker set");
    Check(state.Command("ADD\t105,201,3,426F6174", 102) && state.Command("COMMIT", 103) &&
        state.active.markers.size() == 2 && state.active.markers[1].label == "Boat", "radar frame commits atomically with labels");
    Check(Fresh(state.active, 7, 104) && !Fresh(state.active, 8, 104) && !Fresh(state.active, 7, 1603) &&
        !Fresh(state.active, 7, 102), "radar rejects expired, other-map and time-reversed frames");
    Check(state.Command("BEGIN\t8\t1", 200) && !state.Command("COMMIT", 201) &&
        state.active.context == 7, "incomplete updates cannot replace a committed frame");
    Check(state.Command("BEGIN\t8\t0", 200) && !state.Command("COMMIT", 1201) &&
        state.active.context == 7, "expired transactions cannot revive stale markers");
    Check(!state.Command("BEGIN\t0\t1", 300) && !state.Command("BEGIN\t8\t513", 300), "radar rejects missing context and oversized frames");
    Check(MaxMarkers == 512 && state.Command("BEGIN\t8\t512", 300), "a frame may carry the full map's larger marker set");
    Check(state.Command("BEGIN\t8\t1", 300) &&
        !state.Command("ADD\t1,2,0,41\t3,4,0,42", 301) && !state.Command("COMMIT", 302),
        "too many entries invalidate the whole pending transaction");
    Marker marker;
    for (const auto invalid : {"nan,2,0,41", "1,inf,0,41", "1000001,2,0,41", "1,2,13,41", "1,2,45,41", "1,2,96,41", "1,2,128,41",
        "1,2,0,00", "1,2,0,09", "1,2,0,7F", "1,2,0,GG", "1,2,0,4", "1,2,0,"})
        Check(!ParseMarker(invalid, marker), "radar rejects malformed coordinates, kinds and labels");
    Check(ParseMarker("-1.25,2.5,7,426F6174", marker) && marker.kind == 7 && marker.onMinimap && marker.onMap &&
        ParseMarker("1,2,12,41", marker) && marker.kind == MaxMarkerKind && marker.onMinimap && marker.onMap,
        "radar wire accepts every marker kind, shown on both maps by default");
    Check(ParseMarker("1,2,40,426F7373", marker) && marker.kind == 8 && marker.onMap && !marker.onMinimap && marker.label == "Boss" &&
        ParseMarker("1,2,67,41", marker) && marker.kind == 3 && marker.onMinimap && !marker.onMap &&
        ParseMarker("1,2,3,41", marker) && marker.onMinimap && marker.onMap,
        "a marker can be limited to the full map or to the minimap");
    Check(ParseMarker("-1.25,2.5,6,E28886", marker) && marker.label.size() == 3,
        "radar wire supports invariant decimals and UTF-8 labels");
    std::array<float, 8> transform{100,200,0,0,.05f,0,0,.05f};
    marker = {104,200,0,"Quest"};
    auto p = Project(marker, transform);
    Check(fabsf(p[0] - .2f) < .00001f && p[1] == 0, "native projection follows the measured minimap transform");
    transform[0] = 102; transform[1] = 201;
    p = Project(marker, transform);
    Check(fabsf(p[0] - .1f) < .00001f && fabsf(p[1] + .05f) < .00001f,
        "stationary world marker moves correctly with the same-frame camera origin");
    transform = {100,200,0,0,0,.1f,-.1f,0};
    p = Project(marker, transform);
    Check(p[0] == 0 && fabsf(p[1] - .4f) < .00001f, "native projection follows camera rotation and zoom");
    marker.x = 10000;
    p = Project(marker, transform);
    Check(fabsf(hypotf(p[0], p[1]) - 1.05f) < .00001f, "distant quest directions use the outer minimap rim");
    for (unsigned i = 0; i < 8; ++i)
    {
        const float angle = i * .785398163f;
        transform = {0,0,0,0,.05f,0,0,.05f};
        marker = {200 * cosf(angle),200 * sinf(angle),0,"Quest"};
        const auto questPoint = Project(marker, transform);
        marker.kind = 3;
        const auto poiPoint = Project(marker, transform);
        Check(fabsf(hypotf(questPoint[0], questPoint[1]) - 1.05f) < .00001f &&
            fabsf(hypotf(poiPoint[0], poiPoint[1]) - .91f) < .00001f &&
            fabsf(questPoint[0] * poiPoint[1] - questPoint[1] * poiPoint[0]) < .00001f,
            "quest and POI rim lanes remain separate without changing compass bearing");
    }
    marker = {19,0,0,"Visible quest"};
    p = Project(marker, transform);
    Check(fabsf(p[0] - .95f) < .00001f && p[1] == 0,
        "near-edge visible quest is not displaced into the distant lane");
    std::array<float, 8> mapTransform{100,200,960,540,2.f,0,0,-2.f};
    marker = {150,175,3,"Distant Riftgate"};
    const auto raw = ProjectRaw(marker, mapTransform);
    Check(fabsf(raw[0] - 1060.f) < .0001f && fabsf(raw[1] - 590.f) < .0001f,
        "full-map projection maps world coordinates straight to screen pixels without rim clamping");
    marker = {10000,200,0,"Offscreen Quest"};
    const auto offscreen = ProjectRaw(marker, mapTransform);
    Check(offscreen[0] > 20000.f && fabsf(offscreen[1] - 540.f) < .0001f,
        "full-map projection keeps off-screen coordinates, so that they can be left out");
    const std::array<float, 4> mapWindow{444, 234, 1034, 643};
    Check(InsideMap(raw[0], raw[1], mapWindow) && InsideMap(444, 234, mapWindow) && InsideMap(1478, 877, mapWindow) &&
        !InsideMap(offscreen[0], offscreen[1], mapWindow) && !InsideMap(443.5f, 300, mapWindow) &&
        !InsideMap(600, 233.5f, mapWindow) && !InsideMap(1478.5f, 300, mapWindow) && !InsideMap(600, 877.5f, mapWindow),
        "a full-map marker is drawn only inside the map window");
    std::array<float, 2> pixel{};
    const float outline = LiveOutline(false, 1.f);
    Check(ProjectLiveMap(150, 175, mapTransform, mapWindow, outline, pixel) && pixel == raw,
        "a live boss and a landmark at the same position share viewport pixels on M");
    const std::array<float, 8> panned{100,200,880,490,0,4,4,0};
    Check(ProjectLiveMap(150, 175, panned, mapWindow, outline, pixel) && pixel[0] == 780 && pixel[1] == 690,
        "live diamonds follow the full map pan, zoom and orientation");
    Check(!ProjectLiveMap(10000, 200, mapTransform, mapWindow, outline, pixel) &&
        !ProjectLiveMap(250, 200, panned, mapWindow, outline, pixel),
        "full-map targets outside the visible area never become direction indicators");
    const std::array<float, 8> identity{0,0,0,0,1,0,0,1};
    Check(ProjectLiveMap(453.5f, 540, identity, mapWindow, outline, pixel) &&
        !ProjectLiveMap(453, 540, identity, mapWindow, outline, pixel) &&
        ProjectLiveMap(453, 540, identity, mapWindow, LiveOutline(true, 1.f), pixel) &&
        !ProjectLiveMap(960, 250, identity, mapWindow, LiveOutline(true, 2.f), pixel) &&
        !ProjectLiveMap(1469, 540, identity, mapWindow, outline, pixel) &&
        !ProjectLiveMap(960, 868, identity, mapWindow, outline, pixel),
        "the entire scaled live outline fits within each map edge");
    Check(state.Command("BEGIN\t8\t0", 400) && state.Command("COMMIT", 401) && state.active.markers.empty(),
        "empty target selection removes previous markers");
    Check(state.Command("BEGIN\t8\t1", 500) && state.Command("CLEAR", 501) && !state.Command("COMMIT", 502) &&
        !Fresh(state.active, 8, 502), "disable clears both active and queued frames");

    Check(state.Command("BEGIN\t9\t1\t3\t100", 600) && state.Command("ADD\t1,2,8,41", 601) &&
        state.active.minRank == 0 && state.Command("COMMIT", 602) && state.active.minRank == 3 &&
        state.active.range == 100 && state.active.liveSince == 602 && state.active.markers.size() == 1,
        "live options start at commit, alongside the existing marker set");
    for (const auto bad : {"BEGIN\t9\t0\t3", "BEGIN\t9\t0\t2\t100\t", "BEGIN\t9\t0\t0\t100",
        "BEGIN\t9\t0\t4\t250", "BEGIN\t9\t0\t2\t101", "BEGIN\t9\t0\t3\t300", "BEGIN\t9\t0\t3\t150x"})
        Check(state.Command("BEGIN\t9\t0", 603) && !state.Command(bad, 604) && !state.Command("COMMIT", 605) &&
            state.active.liveSince == 602, "invalid live mode cancels staging and leaves the committed frame intact");
    Check(state.Command("BEGIN\t9\t0\t3\t100", 700) && state.Command("COMMIT", 701) &&
        state.active.liveSince == 602 && state.active.updated == 701, "a fresh renewal keeps its sampling session");
    Check(state.Command("BEGIN\t9\t0\t2\t100", 800) && state.Command("COMMIT", 801) && state.active.liveSince == 801 &&
        state.Command("BEGIN\t9\t0\t2\t150", 900) && state.Command("COMMIT", 901) && state.active.liveSince == 901 &&
        state.Command("BEGIN\t10\t0\t2\t150", 1000) && state.Command("COMMIT", 1001) && state.active.liveSince == 1001,
        "rank, range or context change requires a new live reading");
    Check(state.Command("BEGIN\t10\t0\t2\t150", 2500) && state.Command("COMMIT", 2501) &&
        state.active.liveSince == 2501, "a frame expiring during upload cannot renew the old live session");
    Check(state.Command("BEGIN\t10\t0", 2510) && state.Command("COMMIT", 2511) && !state.active.minRank &&
        !state.active.range && !state.active.liveSince, "legacy frames turn live tracking off");
    Check(!state.Command("BEGIN\t10\t0", 2520, false) && !state.Command("BEGIN\t10\t1\t3\t200", 2521, false) &&
        state.Command("BEGIN\t10\t0\t3\t200", 2522, false) && !state.Command("ADD\t1,2,8,41", 2523, false) &&
        !state.Command("COMMIT", 2524, false), "a live-only client cannot upload marker data");
    Check(state.Command("BEGIN\t10\t1\t3\t200", 2530) && state.Command("ADD\t1,2,8,41", 2531) &&
        !state.Command("COMMIT", 2532, false), "a restricted commit cannot publish previously staged markers");
    Check(state.Command("BEGIN\t10\t0\t2\t250", 2540, false) && state.Command("COMMIT", 2541, false) &&
        state.active.liveSince == 2541 && state.active.range == 250 && state.active.markers.empty() &&
        state.Command("CLEAR", 2542, false) && !state.active.liveSince &&
        state.Command("BEGIN\t10\t0\t2\t250", 2543, false) && state.Command("COMMIT", 2544, false) &&
        state.active.liveSince == 2544, "clear invalidates a live-only session even if its next settings match");

    LivePoints live{};
    transform = {0,0,0,0,0,.05f,-.05f,0};
    marker = {19,0,8,"Visible target"};
    auto visible = ProjectLive(marker, transform, live, 0);
    Check(visible[0] == 0 && fabsf(visible[1] - .95f) < .00001f,
        "a live target inside the minimap uses its exact position even outside the indicator lane");
    marker = {60,80,8,"Off-map target"};
    live[0] = ProjectLive(marker, transform, live, 0);
    live[1] = ProjectLive(marker, transform, live, 1);
    Check(fabsf(hypotf(live[0][0], live[0][1]) - .77f) < .00001f &&
        live[0][0] < 0 && live[0][1] > 0 && fabsf(3 * live[0][0] + 4 * live[0][1]) < .00001f &&
        hypotf(live[1][0], live[1][1]) < .62f &&
        fabsf(live[0][0] * live[1][1] - live[0][1] * live[1][0]) < .00001f,
        "coincident off-map diamonds use separate inner lanes and retain their rotated bearing");
}
