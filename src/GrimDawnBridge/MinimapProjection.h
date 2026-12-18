#pragma once
#include "SupportedBuilds.h"

// Read-only observer of the supported executable's minimap render. Project
// three local reference points through the same camera/viewport as native POIs.
namespace MinimapProjection
{
    using RenderFn = void(__fastcall*)(void*, void*, const float*);
    using ProjectFn = float*(__fastcall*)(const void*, float*, const float*, const void*);
    using WorldCtorFn = void*(__fastcall*)(void*, void*, const float*);
    using WorldPositionFn = float*(__fastcall*)(const void*, float*);
    inline RenderFn originalRender = nullptr;
    inline ProjectFn project = nullptr;
    inline WorldCtorFn worldCtor = nullptr;
    inline WorldPositionFn worldPosition = nullptr;
    inline unsigned char* executable = nullptr;
    inline size_t renderRva = 0;
    inline size_t mapVtableRva = 0;
    inline bool available = false;
    // The corner minimap and the full map are two objects of one class, drawn by the same function. Byte
    // +0x161 of the object is 1 for the minimap and 0 for the full map: the 1.3.1.2 render function picks
    // its mask texture and its icon pass by it, and the two live objects showed it. That was read from the
    // 1.3.1.2 exe only, so the full map is supported on that build alone.
    inline bool fullMapSupported = false;
    inline thread_local void* currentMap = nullptr;
    inline thread_local const float* currentOffset = nullptr;
    inline void (*onRendered)(void*) = nullptr;

    template<typename T> T Field(const void* object, size_t offset)
    { return *reinterpret_cast<const T*>(static_cast<const unsigned char*>(object) + offset); }

    inline void __fastcall RenderHook(void* map, void* canvas, const float* offset)
    {
        const auto previousMap = currentMap;
        const auto previousOffset = currentOffset;
        currentMap = map; currentOffset = offset;
        originalRender(map, canvas, offset);
        if (onRendered) onRendered(canvas);
        currentMap = previousMap; currentOffset = previousOffset;
    }

    inline bool Fingerprint(size_t rva, size_t length, unsigned long long expected)
    {
        unsigned long long hash = 14695981039346656037ULL;
        for (size_t i = 0; i < length; ++i) hash = (hash ^ executable[rva + i]) * 1099511628211ULL;
        return hash == expected;
    }

    inline void Initialize(HMODULE engine)
    {
        executable = reinterpret_cast<unsigned char*>(GetModuleHandleW(nullptr));
        project = reinterpret_cast<ProjectFn>(GetProcAddress(engine, "?Project@Camera@GAME@@QEBA?AVVec2@2@AEBVVec3@2@AEBVViewport@2@@Z"));
        worldCtor = reinterpret_cast<WorldCtorFn>(GetProcAddress(engine, "??0WorldVec3@GAME@@QEAA@PEAVRegion@1@AEBVVec3@1@@Z"));
        worldPosition = reinterpret_cast<WorldPositionFn>(GetProcAddress(engine, "?GetWorldPosition@WorldVec3@GAME@@QEBA?AVVec3@2@XZ"));
        bool supported = false;
        __try
        {
            const auto dos = reinterpret_cast<IMAGE_DOS_HEADER*>(executable);
            const auto pe = reinterpret_cast<IMAGE_NT_HEADERS64*>(executable + dos->e_lfanew);
            const auto build = SupportedBuilds::Executable(reinterpret_cast<HMODULE>(executable));
            if (build == SupportedBuilds::Build::V1308 &&
                Fingerprint(0x176830, 0x410, 0x4CD9847DCA67E0CEULL) &&
                Fingerprint(0x175B90, 0x470, 0x5E3EA46E4EE07C7DULL))
            {
                renderRva = 0x176830;
                mapVtableRva = 0x3159A0;
            }
            else if (build == SupportedBuilds::Build::V1311 &&
                Fingerprint(0x1769A0, 0x410, 0xD5B40342BE9C44E8ULL) &&
                Fingerprint(0x175D00, 0x470, 0x3320F5C2728F21E0ULL))
            {
                renderRva = 0x1769A0;
                mapVtableRva = 0x3159E0;
            }
            else if (build == SupportedBuilds::Build::V1312 &&
                Fingerprint(0x176C10, 0x410, 0xE1F7913DBFDD2586ULL) &&
                Fingerprint(0x175F70, 0x470, 0x34500D8D8917A636ULL))
            {
                renderRva = 0x176C10;
                mapVtableRva = 0x316A90;
                fullMapSupported = true;
            }
            supported = project && worldCtor && worldPosition && renderRva && mapVtableRva &&
                dos->e_magic == IMAGE_DOS_SIGNATURE && pe->Signature == IMAGE_NT_SIGNATURE;
        }
        __except (EXCEPTION_EXECUTE_HANDLER) { supported = false; }
        if (!supported) return;
        auto target = executable + renderRva;
        if (MH_CreateHook(target, reinterpret_cast<void*>(&RenderHook), reinterpret_cast<void**>(&originalRender)) != MH_OK) return;
        if (MH_EnableHook(target) == MH_OK) available = true;
        else MH_RemoveHook(target);
    }

    // One sampler for both maps: three reference points go through the game's own camera, which gives
    // the affine transform from world X/Z to the screen. For the minimap the result is in units of its
    // circle (origin at the centre); for the full map it is in screen pixels, and `mapWindow` receives
    // the map window's rectangle (left, top, width, height), which the render function draws into.
    // From upstream pull request 6, with the full map limited to the build it was verified on.
    inline bool SampleAffine(bool fullMap, float originX, float originY, float scale, float canvasX, float canvasY,
        std::array<float, 8>& result, void** outRegion = nullptr, std::array<float, 4>* mapWindow = nullptr)
    {
        if (!available || !currentMap || !currentOffset || (fullMap && !fullMapSupported)) return false;
        __try
        {
            const auto map = static_cast<const unsigned char*>(currentMap);
            if (Field<void*>(map, 0) != executable + mapVtableRva ||
                (Field<unsigned char>(map, 0x161) == 0) != fullMap ||
                Field<int>(map, 0x38) == 2) return false; // The native render skips mode 2 (closed).
            auto region = Field<void*>(map, 0x1C0);
            auto camera = map + 0x170;
            auto viewport = map + 0x1C8;
            if (!region || Field<int>(camera, 0) != 1) return false; // Orthographic only.
            float origin[3] = { Field<float>(camera, 0x28), 0, Field<float>(camera, 0x30) };
            float xPoint[3] = { origin[0] + 16, 0, origin[2] };
            float zPoint[3] = { origin[0], 0, origin[2] + 16 };
            float p[2]{}, x[2]{}, z[2]{}, world[3]{};
            alignas(16) unsigned char worldVector[32]{};
            worldCtor(worldVector, region, origin);
            worldPosition(worldVector, world);
            project(camera, p, origin, viewport);
            project(camera, x, xPoint, viewport);
            project(camera, z, zPoint, viewport);
            const float windowLeft = Field<float>(map, 0xAC4) + currentOffset[0] + canvasX;
            const float windowTop = Field<float>(map, 0xAC8) + currentOffset[1] + canvasY;
            const float screenX = p[0] + windowLeft, screenY = p[1] + windowTop;
            result = { world[0], world[2],
                (screenX - originX) / scale, (screenY - originY) / scale,
                (x[0] - p[0]) / (16 * scale), (x[1] - p[1]) / (16 * scale),
                (z[0] - p[0]) / (16 * scale), (z[1] - p[1]) / (16 * scale) };
            for (auto value : result) if (!std::isfinite(value)) return false;
            const float xs = hypotf(result[4], result[5]), zs = hypotf(result[6], result[7]);
            const float minScale = fullMap ? .01f : .001f;
            const float maxScale = fullMap ? 1000.f : 1.f;
            bool valid = xs >= minScale && xs <= maxScale && zs >= minScale && zs <= maxScale &&
                fabsf(xs - zs) < xs * .02f && fabsf(result[4] * result[6] + result[5] * result[7]) < xs * zs * .02f &&
                (fullMap || (fabsf(result[2]) < 2 && fabsf(result[3]) < 2));
            if (valid && fullMap)
            {
                // The render function draws the map into a rectangle of this size at this place.
                const float width = Field<float>(map, 0xAA8), height = Field<float>(map, 0xAAC);
                valid = std::isfinite(windowLeft) && std::isfinite(windowTop) && std::isfinite(width) && std::isfinite(height) &&
                    width >= 64 && height >= 64 && width <= 16384 && height <= 16384;
                if (valid && mapWindow) *mapWindow = { windowLeft, windowTop, width, height };
            }
            if (valid && outRegion) *outRegion = region;
            return valid;
        }
        __except (EXCEPTION_EXECUTE_HANDLER) { return false; }
    }

    // origin world X/Z, origin circle ratios X/Y, X basis X/Y, Z basis X/Y.
    inline bool Sample(float left, float top, float diameter, float canvasX, float canvasY,
        std::array<float, 8>& result, void** outRegion = nullptr)
    {
        const float radius = diameter * .5f;
        return SampleAffine(false, left + radius, top + radius, radius, canvasX, canvasY, result, outRegion);
    }

    // origin world X/Z, origin screen pixels X/Y, X pixel basis, Z pixel basis; and the map window.
    inline bool SampleMap(float canvasX, float canvasY, std::array<float, 8>& result, std::array<float, 4>& mapWindow,
        void** outRegion = nullptr)
    {
        return SampleAffine(true, 0.f, 0.f, 1.f, canvasX, canvasY, result, outRegion, &mapWindow);
    }
}
