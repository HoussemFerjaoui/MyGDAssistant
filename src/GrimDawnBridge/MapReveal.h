#pragma once
#include "SupportedBuilds.h"
#include "MapRevealState.h"
#include <cstring>
#include <initializer_list>

// Display-only reveal of Grim Dawn's map and minimap.
//
// The game keeps, per map region, fog data (one byte per cell: 0 revealed, 255 unexplored) and a texture
// made from it. The map draws only the textures. While the reveal is on, a texture the map is about to
// refresh is filled with "all clear" instead of the fog data. The fog data, which is what the game saves
// to map.fow, is never changed, repointed or even read here. The single write to a game object is the
// game's own "this texture needs refreshing" call when the reveal ends, so that the real fog comes back.
//
// Everything below was read from the Engine.dll of build 1.3.1.2 (V1312). No other build's file was
// available, so the feature stays off on every other build.
namespace MapReveal
{
    using ObjectFn = void(__fastcall*)(void*);
    using TextureFn = void*(__fastcall*)(void*);
    using SizeFn = int(__fastcall*)(const void*);
    using InFogFn = bool(__fastcall*)(void*, const void*);

    inline ObjectFn originalUpdateTexture = nullptr, originalCreateTexture = nullptr, originalDestroy = nullptr;
    inline InFogFn originalInFog = nullptr;
    inline TextureFn getTexture = nullptr;
    inline SizeFn getWidth = nullptr, getHeight = nullptr;
    inline ObjectFn markForRefresh = nullptr;
    inline void* fogVtable = nullptr;
    inline std::atomic<bool> available{false};
    // Read without the lock on every refresh; the ledger, read under the lock, decides.
    inline std::atomic<bool> on{false};
    inline SRWLOCK lock = SRWLOCK_INIT;
    inline Ledger ledger;

    // A FogOfWar object as FogOfWar::UpdateTexture uses it: the texture, the cell bytes and the refresh
    // flag. It makes no virtual call on the object and reads the size from the texture.
    struct StandIn
    {
        void* vtable;
        void* texture;
        const unsigned char* cells;
        int width, height;
        unsigned char refresh;
    };
    static_assert(sizeof(StandIn) == 0x28 && offsetof(StandIn, texture) == 0x08 && offsetof(StandIn, cells) == 0x10 &&
        offsetof(StandIn, width) == 0x18 && offsetof(StandIn, height) == 0x1C && offsetof(StandIn, refresh) == 0x20,
        "StandIn must match the FogOfWar layout that Engine.dll's accessors state");

    // "All clear" cells, never written. UpdateTexture reads as many as the texture has texels. The game
    // creates the texture with the object's own width and height; the buffer is four times the largest
    // size accepted, in case a graphics device rounds a texture up.
    constexpr size_t MaxCells = 1 << 20;
    inline unsigned char clearCells[MaxCells * 4]{};

    // Builds a stand-in that shares the real object's texture. Reads go through the game's own accessors.
    inline bool Usable(void* fog, StandIn& standIn)
    {
        __try
        {
            const int width = getWidth(fog), height = getHeight(fog);
            void* texture = getTexture(fog);
            if (!texture || width <= 0 || height <= 0 ||
                static_cast<size_t>(width) * static_cast<size_t>(height) > MaxCells) return false;
            standIn = { fogVtable, texture, clearCells, width, height, 1 };
            return true;
        }
        __except (EXCEPTION_EXECUTE_HANDLER) { return false; }
    }

    inline void __fastcall UpdateTextureHook(void* fog)
    {
        if (!fog || !on.load(std::memory_order_acquire)) { originalUpdateTexture(fog); return; }
        StandIn standIn{};
        const bool usable = Usable(fog, standIn);
        // Decide and fill under the lock, so that ending the reveal cannot slip in between and leave a
        // clear texture nobody remembers.
        AcquireSRWLockExclusive(&lock);
        const auto refresh = ledger.OnRefresh(fog, usable);
        if (refresh == Refresh::Clear) originalUpdateTexture(&standIn);
        ReleaseSRWLockExclusive(&lock);
        if (refresh == Refresh::Real) originalUpdateTexture(fog);
    }

    // The game fills a new texture from the real fog data: new region, loaded save, graphics device reset.
    inline void __fastcall CreateTextureHook(void* fog)
    {
        originalCreateTexture(fog);
        AcquireSRWLockExclusive(&lock);
        ledger.Forget(fog);
        ReleaseSRWLockExclusive(&lock);
    }

    // Every way a FogOfWar object ends goes through this function, so the ledger only ever holds live objects.
    inline void __fastcall DestroyHook(void* fog)
    {
        AcquireSRWLockExclusive(&lock);
        ledger.Forget(fog);
        ReleaseSRWLockExclusive(&lock);
        originalDestroy(fog);
    }

    // Only the full map asks this, to hide its own icons under fog.
    inline bool __fastcall InFogHook(void* world, const void* position)
    {
        return on.load(std::memory_order_acquire) ? false : originalInFog(world, position);
    }

    inline void Restore(void* fog)
    {
        __try { markForRefresh(fog); }
        __except (EXCEPTION_EXECUTE_HANDLER) { }
    }

    // Switching off marks every texture that shows "all clear", on screen or not, so that the game
    // refreshes it from its fog data the next time it draws it, with or without the bridge loaded.
    inline bool Set(bool value)
    {
        if (!available) return false;
        AcquireSRWLockExclusive(&lock);
        if (value) ledger.SwitchOn();
        else ledger.SwitchOff([](const void* fog) { Restore(const_cast<void*>(fog)); });
        on.store(value, std::memory_order_release);
        ReleaseSRWLockExclusive(&lock);
        return true;
    }

    inline bool Starts(const void* function, std::initializer_list<unsigned char> expected)
    { return function && memcmp(function, expected.begin(), expected.size()) == 0; }

    // The exported function must sit at the stated place and its whole code must be the code that was read.
    inline bool Fingerprint(HMODULE module, const void* target, size_t rva, size_t length, unsigned long long expected)
    {
        if (!target || target != reinterpret_cast<const unsigned char*>(module) + rva) return false;
        unsigned long long hash = 14695981039346656037ULL;
        for (size_t i = 0; i < length; ++i) hash = (hash ^ static_cast<const unsigned char*>(target)[i]) * 1099511628211ULL;
        return hash == expected;
    }

    inline void Initialize(HMODULE engine)
    {
        if (SupportedBuilds::Engine(engine) != SupportedBuilds::Build::V1312) return;
        const auto find = [engine](const char* name) { return reinterpret_cast<void*>(GetProcAddress(engine, name)); };
        void* const update = find("?UpdateTexture@FogOfWar@GAME@@QEAAXXZ");
        void* const create = find("?CreateTexture@FogOfWar@GAME@@AEAAXXZ");
        void* const destroy = find("?Destroy@FogOfWar@GAME@@QEAAXXZ");
        void* const inFog = find("?IsInFog@World@GAME@@QEBA_NAEBVWorldVec3@2@@Z");
        void* const texture = find("?GetTexture@FogOfWar@GAME@@QEAAPEAVRenderTexture@2@XZ");
        void* const cells = find("?GetData@FogOfWar@GAME@@QEAAPEAEXZ");
        void* const width = find("?GetXSize@FogOfWar@GAME@@QEBAHXZ");
        void* const height = find("?GetYSize@FogOfWar@GAME@@QEBAHXZ");
        void* const refresh = find("?SetDirty@FogOfWar@GAME@@QEAAXXZ");
        fogVtable = find("??_7FogOfWar@GAME@@6B@");
        if (!fogVtable) return;
        // The game's one-line accessors state where the fields are; the stand-in has to agree with them.
        // They are only ever called, never hooked: the linker shares their code with unrelated functions.
        if (!Starts(texture, { 0x48, 0x8B, 0x41, 0x08, 0xC3 }) || !Starts(cells, { 0x48, 0x8B, 0x41, 0x10, 0xC3 }) ||
            !Starts(width, { 0x8B, 0x41, 0x18, 0xC3 }) || !Starts(height, { 0x8B, 0x41, 0x1C, 0xC3 }) ||
            !Starts(refresh, { 0xC6, 0x41, 0x20, 0x01, 0xC3 })) return;
        if (!Fingerprint(engine, update, 0x8C370, 0x17C, 0xBFFF16A8C376F4D3ULL) ||
            !Fingerprint(engine, create, 0x8CB20, 0x88, 0x3354200E1C60BAF8ULL) ||
            !Fingerprint(engine, destroy, 0x8BFB0, 0x63, 0x230178BC2B87D190ULL) ||
            !Fingerprint(engine, inFog, 0x218E60, 0x63, 0x54E3A771C09B9627ULL)) return;
        getTexture = reinterpret_cast<TextureFn>(texture);
        getWidth = reinterpret_cast<SizeFn>(width);
        getHeight = reinterpret_cast<SizeFn>(height);
        markForRefresh = reinterpret_cast<ObjectFn>(refresh);
        struct Hook { void* target; void* replacement; void** original; };
        const Hook hooks[] = {
            { update, reinterpret_cast<void*>(&UpdateTextureHook), reinterpret_cast<void**>(&originalUpdateTexture) },
            { create, reinterpret_cast<void*>(&CreateTextureHook), reinterpret_cast<void**>(&originalCreateTexture) },
            { destroy, reinterpret_cast<void*>(&DestroyHook), reinterpret_cast<void**>(&originalDestroy) },
            { inFog, reinterpret_cast<void*>(&InFogHook), reinterpret_cast<void**>(&originalInFog) }
        };
        unsigned created = 0;
        for (; created < 4; ++created)
            if (MH_CreateHook(hooks[created].target, hooks[created].replacement, hooks[created].original) != MH_OK) break;
        bool enabled = created == 4;
        if (enabled) for (const auto& hook : hooks) if (MH_EnableHook(hook.target) != MH_OK) { enabled = false; break; }
        if (!enabled)
        {
            for (unsigned i = 0; i < created; ++i) { MH_DisableHook(hooks[i].target); MH_RemoveHook(hooks[i].target); }
            return;
        }
        available = true;
    }
}
