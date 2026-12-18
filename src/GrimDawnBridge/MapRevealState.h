#pragma once
#include <cstddef>
#include <unordered_set>

// Bookkeeping for the map reveal, free of game calls so that it can be tested on its own: which of the
// game's fog pictures currently show "all clear" instead of their real contents. The addresses kept here
// are only compared; this class never reads or writes through them.
namespace MapReveal
{
    // What to do when the game asks for one fog picture to be refreshed.
    //   Real:  let the game refresh it from its fog data, as it would without the bridge.
    //   Clear: fill it with "all clear" now.
    //   Keep:  it already shows "all clear"; do nothing.
    enum class Refresh { Real, Clear, Keep };

    class Ledger
    {
        std::unordered_set<const void*> cleared;
        bool on = false;
    public:
        // Far more fog objects than the map shows at once (two per region in view). A region beyond the
        // limit simply keeps its fog.
        static constexpr size_t Capacity = 8192;

        bool On() const { return on; }
        size_t Count() const { return cleared.size(); }
        void SwitchOn() { on = true; }

        // The game is about to refresh this object's picture. `usable` says the picture can be replaced.
        Refresh OnRefresh(const void* fog, bool usable)
        {
            if (!on) return Refresh::Real;
            if (cleared.count(fog) != 0) return Refresh::Keep;
            if (!fog || !usable || cleared.size() >= Capacity) return Refresh::Real;
            try { cleared.insert(fog); }
            catch (...) { return Refresh::Real; }
            return Refresh::Clear;
        }

        // The object received a new picture, which the game fills from its real fog data, or it is being
        // destroyed. Either way its picture no longer shows "all clear".
        void Forget(const void* fog) { cleared.erase(fog); }

        // Ends the reveal: hands every object whose picture shows "all clear" to `restore`, once each,
        // and forgets them. Every such object is alive, because Forget is called before one is destroyed.
        template<typename Callback> void SwitchOff(Callback&& restore)
        {
            on = false;
            for (const void* fog : cleared) restore(fog);
            cleared.clear();
        }
    };
}
