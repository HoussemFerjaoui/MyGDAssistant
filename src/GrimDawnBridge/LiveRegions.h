#pragma once
#include "SupportedBuilds.h"
#include <atomic>
#include <cstddef>
#include <cstdint>
#include <cstring>

// Optional wider source for the live radar, x64 1.3.1.2 only. The caller owns the game-thread
// map pass, SEH guard, player recheck and scratch rows. False means discard ALL rows of this scan.
// Read the already loaded spatial trees. No calls into the world, allocation or retained entities.
namespace LiveRegions
{
    using Ptr = const void*;
    static_assert(sizeof(Ptr) == 8);
    // An address in the verified game image. Never a world, region, level or entity pointer.
    inline Ptr monsterClass = nullptr;

    inline bool Verify(HMODULE engine, HMODULE game)
    {
        monsterClass = nullptr;
        if (SupportedBuilds::Engine(engine) != SupportedBuilds::Build::V1312 ||
            SupportedBuilds::Game(game) != SupportedBuilds::Build::V1312 ||
            SupportedBuilds::Executable(GetModuleHandleW(nullptr)) != SupportedBuilds::Build::V1312) return false;
        const auto table = reinterpret_cast<Ptr>(GetProcAddress(game, "??_7Monster@GAME@@6BObject@1@@"));
        if (table != reinterpret_cast<const unsigned char*>(game) + 0x775C20) return false;
        // FNV-1a over Engine.dll code from the owner's 6AF7742E:450000 image. These include the
        // internal routines reached from Level::GetEntities. The accessors here are evidence for
        // the fields below, never invoked (some accessors load a level or reset its idle timer).
        struct Code { size_t rva, length; std::uint64_t hash; };
        constexpr Code checks[] = {
            {0x1942F0, 0x08, 0xE052BB26AB6AB0D3ULL}, // Region::GetConnectedRegions
            {0x194300, 0x55, 0x19756DC8EDEA7D33ULL}, // Region::IsNeighbor
            {0x194620, 0x05, 0x729E201FF9547E72ULL}, // Region::GetLevelPtr
            {0x194630, 0x2C, 0x8B0C58FB57B0EF9CULL}, // Region::IsLevelLoaded
            {0x194430, 0x74, 0x5F71EEE14DB962D4ULL}, // Region::IsUnderground
            {0x00DF50, 0x04, 0x1DA58EF6FFBD5A78ULL}, // Region::GetWorldIndex
            {0x194C20, 0x83, 0x048AA7251109D25BULL}, // Region::SetLevel
            {0x222EE0, 0x29, 0xDFEDA38934D1FD78ULL}, // World::GetRegion
            {0x025740, 0x05, 0x7156601FF83CC292ULL}, // Level::GetRegion
            {0x131020, 0x4A, 0x0AD5315924B4FF45ULL}, // Level::GetEntities
            {0x133770, 0x5F, 0x7180C1EB814DAFAEULL}, // reserve and visit root
            {0x133F20, 0xF0, 0x9000DFD0A1582A9AULL}, // visit node, linked list and children
            {0x07F2D0, 0x08, 0xCBC2CE32CDF72965ULL}, // Entity::GetParent
            {0x07F340, 0xB3, 0x8EB6A02414058206ULL}, // Entity::GetCoords
        };
        for (const auto& code : checks)
        {
            const auto bytes = reinterpret_cast<const unsigned char*>(engine) + code.rva;
            std::uint64_t hash = 14695981039346656037ULL;
            for (size_t i = 0; i < code.length; ++i) hash = (hash ^ bytes[i]) * 1099511628211ULL;
            if (hash != code.hash) return false;
        }
        monsterClass = table;
        return true;
    }

    namespace Detail
    {
        template<class T = Ptr>
        inline T At(Ptr address, size_t offset)
        {
            T value;
            std::memcpy(&value, static_cast<const unsigned char*>(address) + offset, sizeof value);
            return value;
        }

        inline bool Aligned(Ptr p)
        {
            const auto value = reinterpret_cast<std::uintptr_t>(p);
            return value >= 0x10000 && value % sizeof(Ptr) == 0;
        }

        struct List
        {
            Ptr start;
            size_t count;
            Ptr Item(size_t i) const { return At(start, i * sizeof(Ptr)); }
            bool operator==(const List&) const = default;
        };

        inline bool Pointers(Ptr owner, size_t offset, size_t cap, List& result)
        {
            const auto first = At<std::uintptr_t>(owner, offset);
            const auto last = At<std::uintptr_t>(owner, offset + sizeof(Ptr));
            if (last < first || (last - first) % sizeof(Ptr) || (last - first) / sizeof(Ptr) > cap) return false;
            result = {reinterpret_cast<Ptr>(first), (last - first) / sizeof(Ptr)};
            return !result.count || Aligned(result.start);
        }

        struct Area
        {
            Ptr region, level, tree, root;
            List neighbors;
            unsigned hops;
            bool underground;
            bool operator==(const Area&) const = default;
        };

        // Unloaded neighbors form a boundary. Never use GetLevel to force one to load. Require
        // the active world's own index to identify this region and a reciprocal level link.
        inline bool Describe(Ptr region, unsigned hops, Ptr world, const List& index, Area& out)
        {
            if (!Aligned(region) || At(region, 0x30) != world) return false;
            const auto slot = At<unsigned>(region, 0x38);
            if (slot >= index.count || index.Item(slot) != region) return false;
            out = {};
            if (At<unsigned char>(region, 0x90)) return true;
            const Ptr level = At(region, 0x68);
            if (!level) return true;
            if (!Aligned(level)) return false;
            if (!At<unsigned char>(level, 0x538C)) return true;
            if (At(level, 8) != region || At<unsigned char>(region, 0x90) || At(region, 0x68) != level) return false;
            const Ptr tree = At(level, 0x10);
            if (!Aligned(tree)) return false;
            const Ptr root = At(tree, 0x10);
            if (!Aligned(root)) return false;
            out = {region, level, tree, root, {}, hops, At(level, 0x38) != nullptr};
            return Pointers(region, 0x100, 64, out.neighbors);
        }

        // Iterative version of the game's 0x133F20 traversal. Do not use the tree's reserve
        // estimate as a count. A cyclic chain/tree or pathological crowd invalidates the pass.
        struct Budget
        {
            bool (*keepGoing)();
            unsigned nodes = 16384, entities = 65536;
            bool Continue() const { return !keepGoing || keepGoing(); }
        };
        template<class Visit>
        bool Walk(const Area& area, Ptr table, Visit& visit, Budget& budget)
        {
            constexpr unsigned maxDepth = 24;
            struct Node { Ptr address; unsigned depth; };
            Node stack[1 + maxDepth * 3]; // at most three pending siblings per descent
            unsigned top = 0;
            stack[top++] = {area.root, 0};
            while (top)
            {
                const auto [node, depth] = stack[--top];
                if (!Aligned(node) || !budget.nodes) return false;
                if (budget.nodes % 128 == 0 && !budget.Continue()) return false;
                --budget.nodes;
                const Ptr head = At(node, 0x48);
                Ptr anchor = head;
                unsigned span = 1, steps = 0;
                for (Ptr p = head; p; )
                {
                    if (!Aligned(p) || !budget.entities) return false;
                    if (budget.entities % 128 == 0 && !budget.Continue()) return false;
                    --budget.entities;
                    const Ptr next = At(p, 0x128);
                    if (At(p, 0) == table && !At(p, 0x130))
                    {
                        // Only unparented objects have the region directly at +0xD8.
                        const Ptr placed = At(p, 0xD8);
                        if (placed && (placed != area.region || !visit(p))) return false;
                        if (At(p, 0) != table || At(p, 0x130) || At(p, 0xD8) != placed ||
                            At(p, 0x128) != next) return false;
                    }
                    if (next == anchor) return false;
                    if (++steps == span) { anchor = next; span *= 2; steps = 0; }
                    p = next;
                }
                if (At(node, 0x48) != head) return false;
                for (unsigned i = 0; i < 4; ++i)
                {
                    const Ptr child = At(node, 0x10 + sizeof(Ptr) * i);
                    if (!child) continue;
                    if (depth == maxDepth || child == node || top == 1 + maxDepth * 3) return false;
                    stack[top++] = {child, depth + 1};
                }
            }
            return true;
        }

        template<class Visit>
        bool Collect(Ptr origin, Ptr table, Visit& visit, bool (*keepGoing)())
        {
            if (!table || !Aligned(origin)) return false;
            const Ptr world = At(origin, 0x30);
            List index;
            if (!Aligned(world) || !Pointers(world, 0xA8, 65536, index)) return false;
            constexpr unsigned maxAreas = 64;
            Area areas[maxAreas];
            if (!Describe(origin, 0, world, index, areas[0]) || !areas[0].level) return false;
            unsigned count = 1;
            Budget budget{keepGoing};
            for (unsigned i = 0; i < count; ++i)
            {
                const Area& area = areas[i];
                if (!budget.Continue() || !Walk(area, table, visit, budget)) return false;
                if (area.hops == 3) continue;
                for (size_t n = 0; n < area.neighbors.count; ++n)
                {
                    const Ptr next = area.neighbors.Item(n);
                    unsigned j = 0;
                    while (j < count && areas[j].region != next) ++j;
                    if (j < count) continue;
                    Area candidate;
                    if (!Describe(next, area.hops + 1, world, index, candidate)) return false;
                    if (!candidate.level || candidate.underground != area.underground) continue;
                    bool reciprocal = false;
                    for (size_t k = 0; k < candidate.neighbors.count; ++k)
                        if (candidate.neighbors.Item(k) == area.region) { reciprocal = true; break; }
                    if (!reciprocal || count == maxAreas) return false;
                    areas[count++] = candidate;
                }
            }
            std::atomic_signal_fence(std::memory_order_seq_cst);
            List current;
            if (!Pointers(world, 0xA8, 65536, current) || !(current == index)) return false;
            for (unsigned i = 0; i < count; ++i)
            {
                Area check;
                if (!Describe(areas[i].region, areas[i].hops, world, current, check) || !(check == areas[i])) return false;
            }
            return true;
        }
    }

    template<class Visit>
    bool Scan(Ptr originRegion, Visit visit, bool (*keepGoing)() = nullptr)
    {
        return Detail::Collect(originRegion, monsterClass, visit, keepGoing);
    }
}
