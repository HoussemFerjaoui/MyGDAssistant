#include "MapRevealState.h"
#include <cstdio>
#include <cstdlib>
#include <vector>
using namespace MapReveal;
void Check(bool condition, const char* label)
{
    if (!condition) { std::fprintf(stderr, "FAIL %s\n", label); std::exit(1); }
    std::printf("PASS %s\n", label);
}
int main()
{
    // Stand-ins for the game's fog objects: only their addresses are used.
    std::vector<char> objects(Ledger::Capacity + 4);
    const void* a = &objects[0];
    const void* b = &objects[1];
    const void* c = &objects[2];

    Ledger ledger;
    Check(!ledger.On() && ledger.OnRefresh(a, true) == Refresh::Real && ledger.Count() == 0,
        "while the reveal is off the game refreshes its own pictures and nothing is remembered");

    ledger.SwitchOn();
    Check(ledger.On() && ledger.OnRefresh(a, true) == Refresh::Clear && ledger.Count() == 1,
        "the first refresh of a picture during the reveal fills it with all clear");
    Check(ledger.OnRefresh(a, true) == Refresh::Keep && ledger.OnRefresh(a, false) == Refresh::Keep && ledger.Count() == 1,
        "a picture that already shows all clear is left alone on later refreshes");
    Check(ledger.OnRefresh(b, false) == Refresh::Real && ledger.OnRefresh(nullptr, true) == Refresh::Real && ledger.Count() == 1,
        "a picture that cannot be replaced keeps the game's own refresh and is not remembered");
    Check(ledger.OnRefresh(b, true) == Refresh::Clear && ledger.Count() == 2,
        "the same object is cleared once its picture becomes usable");

    // A new texture is filled from the real fog data (new region, loaded save, device reset).
    ledger.Forget(a);
    Check(ledger.Count() == 1 && ledger.OnRefresh(a, true) == Refresh::Clear && ledger.OnRefresh(a, true) == Refresh::Keep,
        "a picture the game re-created is cleared again at its next refresh, once");
    // An object that is destroyed, with its address reused by a new one.
    ledger.Forget(b);
    Check(ledger.Count() == 1 && ledger.OnRefresh(b, true) == Refresh::Clear,
        "a destroyed object is forgotten, and a new object at the same address is treated as new");
    ledger.Forget(c);
    Check(ledger.Count() == 2, "forgetting an unknown object changes nothing");

    std::vector<const void*> restored;
    ledger.SwitchOff([&](const void* fog) { restored.push_back(fog); });
    Check(!ledger.On() && ledger.Count() == 0 && restored.size() == 2 &&
        ((restored[0] == a && restored[1] == b) || (restored[0] == b && restored[1] == a)),
        "switching off hands back exactly the pictures that show all clear, once each, including ones not on screen");
    Check(ledger.OnRefresh(a, true) == Refresh::Real && ledger.Count() == 0,
        "after switching off the game refreshes its own pictures again");
    restored.clear();
    ledger.SwitchOff([&](const void* fog) { restored.push_back(fog); });
    Check(restored.empty(), "switching off twice restores nothing twice");

    ledger.SwitchOn();
    Check(ledger.OnRefresh(a, true) == Refresh::Clear, "switching on again clears pictures again");
    ledger.SwitchOff([](const void*) {});

    ledger.SwitchOn();
    for (size_t i = 0; i < Ledger::Capacity; ++i)
        if (ledger.OnRefresh(&objects[i], true) != Refresh::Clear) Check(false, "pictures up to the limit are cleared");
    Check(ledger.Count() == Ledger::Capacity && ledger.OnRefresh(&objects[Ledger::Capacity], true) == Refresh::Real &&
        ledger.Count() == Ledger::Capacity && ledger.OnRefresh(&objects[0], true) == Refresh::Keep,
        "beyond the limit a region keeps its fog and known pictures stay clear");
    size_t count = 0;
    ledger.SwitchOff([&](const void*) { ++count; });
    Check(count == Ledger::Capacity && ledger.Count() == 0, "every remembered picture is handed back at the limit");
    return 0;
}
