#include <windows.h>
#include <MinHook.h>
#include <atomic>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <vector>
// Runs the real hook and switch code of the map reveal against a fake game: objects with the FogOfWar
// layout and stand-ins for the game's functions. No game, game DLL or save is involved.
#include "MapReveal.h"
using namespace MapReveal;

struct Fog
{
    void* vtable = nullptr;
    void* texture = nullptr;
    unsigned char* cells = nullptr;
    int width = 0, height = 0;
    unsigned char refresh = 0;
    unsigned char unused[7]{};
};
static_assert(sizeof(Fog) == sizeof(StandIn), "the fake game object has the layout the stand-in copies");

// One call of the game's "fill the texture from the cells" function, as the fake saw it.
struct Fill { void* object; void* texture; const unsigned char* cells; int width, height; unsigned char refresh; bool allClear; };
std::vector<Fill> fills;
std::vector<void*> marked;
char textures[16];
int nextTexture = 0, creates = 0, destroys = 0, fogQuestions = 0;

void Check(bool condition, const char* label)
{
    if (!condition) { std::fprintf(stderr, "FAIL %s\n", label); std::exit(1); }
    std::printf("PASS %s\n", label);
}
// Like FogOfWar::UpdateTexture: needs cells, a texture and the refresh flag; reads every cell; clears the flag.
void __fastcall FakeUpdate(void* object)
{
    auto fog = static_cast<Fog*>(object);
    bool clear = false;
    if (fog->cells && fog->texture && fog->refresh)
    {
        clear = true;
        for (int i = 0; i < fog->width * fog->height; ++i) if (fog->cells[i] != 0) { clear = false; break; }
    }
    fills.push_back({ object, fog->texture, fog->cells, fog->width, fog->height, fog->refresh, clear });
    if (fog->cells && fog->texture) fog->refresh = 0;
}
// Like FogOfWar::CreateTexture: a new texture, filled from the real cells, and the flag set.
void __fastcall FakeCreate(void* object)
{
    auto fog = static_cast<Fog*>(object);
    fog->texture = &textures[++nextTexture];
    fog->refresh = 1;
    ++creates;
}
// Like FogOfWar::Destroy: cells and texture released and zeroed.
void __fastcall FakeDestroy(void* object)
{
    auto fog = static_cast<Fog*>(object);
    fog->cells = nullptr; fog->texture = nullptr; fog->width = fog->height = 0;
    ++destroys;
}
bool __fastcall FakeInFog(void*, const void*) { ++fogQuestions; return true; }
void* __fastcall FakeTexture(void* object) { return static_cast<Fog*>(object)->texture; }
int __fastcall FakeWidth(const void* object) { return static_cast<const Fog*>(object)->width; }
int __fastcall FakeHeight(const void* object) { return static_cast<const Fog*>(object)->height; }
void __fastcall FakeMark(void* object) { static_cast<Fog*>(object)->refresh = 1; marked.push_back(object); }

int main()
{
    originalUpdateTexture = &FakeUpdate; originalCreateTexture = &FakeCreate; originalDestroy = &FakeDestroy;
    originalInFog = &FakeInFog; getTexture = &FakeTexture; getWidth = &FakeWidth; getHeight = &FakeHeight;
    markForRefresh = &FakeMark;
    static int vtable; fogVtable = &vtable;

    std::vector<unsigned char> cellsA(6 * 4, 255), cellsB(3 * 3, 255);
    cellsA[5] = 0; cellsA[6] = 120;                       // partly explored
    Fog a; a.cells = cellsA.data(); a.width = 6; a.height = 4; FakeCreate(&a);
    Fog b; b.cells = cellsB.data(); b.width = 3; b.height = 3; FakeCreate(&b);
    creates = 0;

    Check(!Set(true) && !on.load(), "the reveal cannot be switched on while the bridge has not verified the game");
    available = true;

    UpdateTextureHook(&a);
    Check(fills.size() == 1 && fills[0].object == &a && !fills[0].allClear && a.refresh == 0,
        "while the reveal is off the game fills the texture from its own cells");
    fills.clear();

    Check(Set(true) && on.load(), "the reveal switches on");
    const Fog objectBefore = a;
    const std::vector<unsigned char> cellsBefore = cellsA;
    UpdateTextureHook(&a);
    Check(fills.size() == 1 && fills[0].object != &a && fills[0].texture == a.texture && fills[0].cells == clearCells &&
        fills[0].width == 6 && fills[0].height == 4 && fills[0].refresh == 1 && fills[0].allClear,
        "a revealed refresh fills the real texture with all clear through a stand-in object");
    Check(std::memcmp(&objectBefore, &a, sizeof(Fog)) == 0 && cellsBefore == cellsA,
        "the game's object and its fog cells are byte for byte unchanged after a revealed refresh");
    fills.clear();

    a.refresh = 1;                                        // the game marks it when the character explores
    cellsA[7] = 0;
    UpdateTextureHook(&a); UpdateTextureHook(&a);
    Check(fills.empty() && a.refresh == 1 && cellsA[7] == 0,
        "a texture that already shows all clear is not filled again, and the game's flag and cells stay as the game set them");

    CreateTextureHook(&a);                                // a graphics device reset
    UpdateTextureHook(&a);
    Check(creates == 1 && fills.size() == 1 && fills[0].object != &a && fills[0].texture == a.texture && fills[0].allClear,
        "a texture the game re-created from its cells is cleared again at the next refresh");
    fills.clear();

    UpdateTextureHook(&b);
    Check(fills.size() == 1 && fills[0].texture == b.texture && fills[0].width == 3 && fills[0].allClear, "a second region is revealed");
    fills.clear();

    Fog noTexture; noTexture.cells = cellsB.data(); noTexture.width = 3; noTexture.height = 3;
    Fog tooLarge; tooLarge.cells = cellsB.data(); tooLarge.texture = &textures[0]; tooLarge.width = 2000; tooLarge.height = 2000;
    Fog empty; empty.cells = cellsB.data(); empty.texture = &textures[0];
    UpdateTextureHook(&noTexture); UpdateTextureHook(&tooLarge); UpdateTextureHook(&empty);
    Check(fills.size() == 3 && fills[0].object == &noTexture && fills[1].object == &tooLarge && fills[2].object == &empty && ledger.Count() == 2,
        "an object without a texture, with an implausible size or without a size is handed to the game untouched");
    fills.clear();

    Check(!InFogHook(nullptr, nullptr) && fogQuestions == 0, "during the reveal nothing counts as in fog, and the game is not asked");

    DestroyHook(&b);                                      // its region unloads
    const Fog destroyed = b;
    Check(destroys == 1 && ledger.Count() == 1, "a destroyed object leaves the list before the game destroys it");
    Check(Set(false) && !on.load() && marked.size() == 1 && marked[0] == &a && a.refresh == 1 &&
        std::memcmp(&destroyed, &b, sizeof(Fog)) == 0,
        "switching off marks exactly the live revealed textures for the game to refill, and writes nothing to a destroyed object");

    UpdateTextureHook(&a);
    Check(fills.size() == 1 && fills[0].object == &a && fills[0].cells == cellsA.data() && !fills[0].allClear && a.refresh == 0,
        "after switching off the game fills the texture from its own cells again");
    Check(InFogHook(nullptr, nullptr) && fogQuestions == 1, "after switching off the game answers fog questions itself");
    marked.clear();
    Check(Set(false) && marked.empty(), "switching off twice marks nothing");
    return 0;
}
