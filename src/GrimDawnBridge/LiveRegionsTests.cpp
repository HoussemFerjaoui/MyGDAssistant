#include <windows.h>
#include <cstdio>
#include <cstdlib>
#include "LiveRegions.h"

// Synthetic x64 layouts; the game and its DLLs do not participate in these tests.
namespace
{
    using LiveRegions::Ptr;

    void Check(bool result, const char* label)
    {
        if (!result) { std::fprintf(stderr, "FAIL: %s\n", label); std::exit(1); }
        std::printf("PASS: %s\n", label);
    }

    template<size_t Size>
    struct alignas(8) Block
    {
        unsigned char bytes[Size]{};
        void Put(size_t offset, Ptr value) { std::memcpy(bytes + offset, &value, sizeof value); }
    };

    struct Tile
    {
        Block<0x118> region;
        Block<0x5390> level;
        Block<0x18> tree;
        Block<0x50> root;
        Block<0x138> enemy;
        Ptr adjacent[2]{};
    };

    // A chain of five loaded tiles, all with a monster. The last one is four links away.
    Tile tiles[5];
    Block<0xB8> world;
    Ptr regions[5];
    int monsterTable, otherTable;

    void Build()
    {
        world.Put(0xA8, regions);
        world.Put(0xB0, regions + 5);
        for (unsigned i = 0; i < 5; ++i)
        {
            auto& tile = tiles[i];
            regions[i] = &tile.region;
            tile.region.Put(0x30, &world);
            std::memcpy(tile.region.bytes + 0x38, &i, sizeof i);
            tile.region.Put(0x68, &tile.level);
            unsigned edges = 0;
            if (i > 0) tile.adjacent[edges++] = &tiles[i - 1].region;
            if (i < 4) tile.adjacent[edges++] = &tiles[i + 1].region;
            tile.region.Put(0x100, tile.adjacent);
            tile.region.Put(0x108, tile.adjacent + edges);
            tile.level.Put(8, &tile.region);
            tile.level.Put(0x10, &tile.tree);
            tile.level.bytes[0x538C] = 1;
            tile.tree.Put(0x10, &tile.root);
            tile.root.Put(0x48, &tile.enemy);
            tile.enemy.Put(0, &monsterTable);
            tile.enemy.Put(0xD8, &tile.region);
        }
    }
}

int main()
{
    Build();
    Tile& a = tiles[0];
    Tile& b = tiles[1];
    unsigned seen = 0;
    auto count = [&](Ptr) { ++seen; return true; };
    auto run = [&]() { seen = 0; return LiveRegions::Scan(&a.region, count); };
    Check(!LiveRegions::Verify(nullptr, nullptr) && !run() && !seen, "unknown build is inert");
    LiveRegions::monsterClass = &monsterTable;
    Check(!LiveRegions::Scan(nullptr, count), "no origin");
    Check(!LiveRegions::Scan(&a.region, count, [] { return false; }) && !seen,
        "expired time budget stops before the first entity");
    Check(run() && seen == 4, "includes three links, never revisits a region and stops before the fourth");
    Check(!LiveRegions::Scan(&a.region, [](Ptr) { return false; }), "callback can reject a scan");

    Block<0x50> leaf;
    Block<0x138> ordinary, extra;
    a.root.Put(0x28, &leaf);
    leaf.Put(0x48, &ordinary);
    ordinary.Put(0, &otherTable);
    ordinary.Put(0x128, &extra);
    extra.Put(0, &monsterTable);
    extra.Put(0xD8, &a.region);
    Check(run() && seen == 5, "fourth child and next link are read, other classes excluded");
    extra.Put(0x130, &a.enemy);
    Check(run() && seen == 4, "parented monster excluded");
    extra.Put(0x130, nullptr);
    extra.Put(0xD8, nullptr);
    Check(run() && seen == 4, "unplaced copy excluded");
    extra.Put(0xD8, &b.region);
    Check(!run(), "monster assigned to the wrong tile invalidates the pass");
    extra.Put(0xD8, &a.region);
    extra.Put(0x128, &ordinary);
    Check(!run(), "cyclic entity list rejected");
    extra.Put(0x128, nullptr);
    leaf.Put(0x10, &a.root);
    Check(!run(), "cyclic tree bounded by depth");
    a.root.Put(0x28, nullptr);

    b.region.Put(0x68, nullptr);
    Check(run() && seen == 1, "unloaded neighbor is a boundary");
    b.region.Put(0x68, &b.level);
    b.region.bytes[0x90] = 1;
    Check(run() && seen == 1, "loading neighbor is a boundary");
    b.region.bytes[0x90] = 0;
    b.level.bytes[0x538C] = 0;
    Check(run() && seen == 1, "unready level is a boundary");
    b.level.bytes[0x538C] = 1;
    b.level.Put(0x38, &otherTable);
    Check(run() && seen == 1, "no underground tile from a surface region");
    b.level.Put(0x38, nullptr);
    b.level.Put(8, &a.region);
    Check(!run(), "broken backpointer");
    b.level.Put(8, &b.region);
    b.region.Put(0x30, &otherTable);
    Check(!run(), "old world rejected");
    b.region.Put(0x30, &world);
    regions[1] = &a.region;
    Check(!run(), "world index no longer owns neighbor");
    regions[1] = &b.region;
    b.adjacent[0] = &tiles[2].region;
    Check(!run(), "one-way connection rejected");
    b.adjacent[0] = &a.region;
    a.region.Put(0x108, a.adjacent);
    Check(run() && seen == 1, "disconnected loaded monsters invisible");
    a.region.Put(0x108, a.adjacent + 1);
    a.region.Put(0x100, a.adjacent + 2);
    Check(!run(), "reversed pointer interval");
    a.region.Put(0x100, a.adjacent);
    Check(!LiveRegions::Scan(&a.region, [&](Ptr p) {
        if (p == &b.enemy) a.region.bytes[0x90] = 1;
        return true;
    }), "origin unloading during scan invalidates every row");
    a.region.bytes[0x90] = 0;
    Check(run() && seen == 4, "a subsequent scan has no stale traversal state");
    std::printf("live regions tests passed\n");
    return 0;
}
