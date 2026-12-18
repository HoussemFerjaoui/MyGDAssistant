using System.Buffers.Binary;
using System.IO;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;

namespace GrimDawnCompanion.Core;

public sealed record McpSnapshot(string Id, string Name, string ClassTag, int Level, int Experience,
    int Attributes, int SkillPoints, int DevotionPoints, int DevotionsUnlocked, bool Alternate,
    McpItem[] Items, McpSkill[] Skills);

public sealed record McpItem(string Location, string Record, string Prefix, string Suffix,
    string Component, string Augment, uint Seed)
{
    // Pages start at 1. Coordinates are zero-based top-left cells, never item ordinals.
    // Equipped items and snapshots from earlier versions have no position.
    public int? Page { get; init; }
    public int? GridX { get; init; }
    public int? GridY { get; init; }
}
public sealed record McpSkill(string Record, int Rank, string Binding);

/// <summary>Read-only player.gdc v8 snapshots. Never opens a file with write access.</summary>
public static class McpSave
{
    private const int MaxBytes = 16 * 1024 * 1024;

    public static IEnumerable<string> Discover()
    {
        var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if (documents.Length > 0) roots.Add(Path.Combine(documents, "My Games", "Grim Dawn", "save"));

        var steam = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam")
        };
        try
        {
            if (Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) is string path
                && Path.IsPathFullyQualified(path)) steam.Add(Path.GetFullPath(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }

        foreach (string install in steam)
        foreach (string account in Folders(Path.Combine(install, "userdata")))
            if (uint.TryParse(Path.GetFileName(account), out _))
                roots.Add(Path.Combine(account, "219990", "remote", "save"));

        return roots.SelectMany(root => new[] { Path.Combine(root, "main"), Path.Combine(root, "user") })
            .SelectMany(Folders)
            .Select(dir => Path.Combine(dir, "player.gdc"))
            .Where(File.Exists)
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .ToArray();
    }

    private static string[] Folders(string path)
    {
        try
        {
            return Directory.GetDirectories(path, "*", new EnumerationOptions
            {
                IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }

    public static McpSnapshot Read(string path)
    {
        var file = new FileInfo(path);
        long length = file.Length;
        var time = file.LastWriteTimeUtc;
        if (length is < 4 or > MaxBytes) throw new InvalidDataException("Invalid player save size.");
        byte[] bytes = new byte[length];
        using (var input = new FileStream(file.FullName, FileMode.Open, FileAccess.Read,
                   FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.SequentialScan))
        {
            input.ReadExactly(bytes);
            file.Refresh();
            if (input.Length != length || !file.Exists || file.Length != length || file.LastWriteTimeUtc != time)
                throw new IOException("Save changed during the read. Try again after the game finishes saving.");
        }
        return new Decoder(bytes).Snapshot(file.FullName.ToUpperInvariant());
    }

    public static McpSnapshot Parse(byte[] data) => new Decoder(data).Snapshot("");

    private sealed class Decoder
    {
        private static readonly string[] Slots =
        [
            "Head", "Neck", "Chest", "Legs", "Feet", "Hands", "Ring 1", "Ring 2",
            "Waist", "Shoulders", "Medal", "Relic"
        ];
        private readonly List<McpItem> _items = [];
        private readonly List<McpSkill> _skills = [];
        private readonly byte[] _bytes;
        private readonly uint[] _table = new uint[256];
        private int _pos;
        private uint _key;

        public Decoder(byte[] data)
        {
            Require(data.Length is >= 4 and <= MaxBytes);
            _bytes = data;
            _key = Word(raw: true) ^ 0x55555555u;
            uint seed = _key;
            for (int i = 0; i < _table.Length; ++i)
                _table[i] = seed = unchecked(BitOperations.RotateRight(seed, 1) * 39916801u);
        }

        public McpSnapshot Snapshot(string source)
        {
            Require(Word() == 0x58434447 && Word() == 2);
            string name = Text(wide: true);
            Require(!string.IsNullOrWhiteSpace(name));
            Byte(); // sex
            string tag = Text();
            int level = Count(10000);
            bool hardcore = Flag();
            Byte(); // expansion flags
            Checksum();
            Require(Word() == 8);
            var uid = new byte[16];
            for (int i = 0; i < uid.Length; i++) uid[i] = Byte();
            // Some saves have an all-zero UID. Scope profiles to the account / save root
            // and character too. Never persist the path itself as the profile identifier.
            string identity = $"{source}\0{name}\0{hardcore}\0{Convert.ToHexString(uid)}";
            string id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));

            int experience = 0, attributes = 0, skills = 0, devotion = 0, unlocked = 0;
            bool alternate = false;
            var seen = new HashSet<uint>();
            while (_pos < _bytes.Length)
            {
                uint block = Word();
                Require(seen.Add(block) && seen.Count <= 64);
                int end = End();
                uint version = Word();
                switch (block)
                {
                    case 2:
                        Require(version == 8 && Word() == level);
                        experience = Count(int.MaxValue);
                        attributes = Count(100000);
                        skills = Count(100000);
                        devotion = Count(100000);
                        unlocked = Count(100000);
                        for (int i = 0; i < 5; i++) Word();
                        break;
                    case 3:
                        Require(version == 11);
                        if (Flag()) alternate = Inventory();
                        break;
                    case 4:
                        Require(version == 11);
                        Containers(stash: true);
                        break;
                    case 8:
                        Require(version == 8);
                        Skills();
                        break;
                    default:
                        // Unused sections are flat in this format. Include their encrypted
                        // bytes in the checksum instead of trusting the next key on disk.
                        while (_pos < end) Byte();
                        break;
                }
                Finish(end);
            }
            Require(seen.IsSupersetOf(new uint[] { 2, 3, 4, 8, 10 }));
            return new McpSnapshot(id, name, tag, level, experience, attributes, skills,
                devotion, unlocked, alternate, _items.ToArray(), _skills.ToArray());
        }

        private bool Inventory()
        {
            void Equipped(string slot)
            {
                if (Item(slot) is { } gear) _items.Add(gear);
                Byte();
            }

            Containers(stash: false);
            bool alternate = Flag();
            foreach (string slot in Slots) Equipped(slot);
            for (int set = 0; set < 2; set++)
            {
                Byte();
                bool active = set == (alternate ? 1 : 0);
                Equipped(active ? "Main hand" : "Alternate main hand");
                Equipped(active ? "Off hand" : "Alternate off hand");
            }
            return alternate;
        }

        private void Containers(bool stash)
        {
            // v11 stores inventory positions as integers and personal stash positions as floats.
            double Coordinate() => stash ? (double)BitConverter.UInt32BitsToSingle(Word()) : Word();
            static bool Valid(double cell, uint size) =>
                cell >= 0 && cell <= int.MaxValue && cell < size && cell == Math.Truncate(cell);

            int pages = Count(128);
            if (!stash) { Word(); Word(); }
            for (int page = 1; page <= pages; page++)
            {
                Require(Word() == 0);
                int end = End();
                uint width = page == 1 ? 12u : 8u, height = 8;
                if (stash) { width = Word(); height = Word(); } else Byte();
                int count = Count(4096);
                for (int i = 1; i <= count; i++)
                {
                    var item = Item($"{(stash ? "Stash" : "Bag")} {page} · {i}");
                    double x = Coordinate(), y = Coordinate();
                    if (item == null) continue;
                    _items.Add(Valid(x, width) && Valid(y, height)
                        ? item with { Page = page, GridX = (int)x, GridY = (int)y }
                        : item with { Page = page });
                }
                if (stash) for (int i = 0; i < 5; i++) Word();
                Finish(end);
            }
        }

        private McpItem? Item(string location)
        {
            string record = Text(), prefix = Text(), suffix = Text();
            Text(); Text(); // modifier and illusion
            uint seed = Word();
            string component = Text();
            Text(); Word();
            string augment = Text();
            for (int i = 0; i < 8; i++) Word();
            return record.Length == 0 ? null : new McpItem(location, record, prefix, suffix, component, augment, seed);
        }

        private void Skills()
        {
            int count = Count(8192);
            for (int i = 0; i < count; i++)
            {
                string skill = Text();
                int rank = Count(100000);
                Byte(); Byte(); Word(); Word(); Word(); Byte(); Byte();
                string binding = Text();
                Text();
                _skills.Add(new McpSkill(skill, rank, binding));
            }
            for (int i = 0; i < 5; i++) Word();
        }

        private int End()
        {
            uint size = Word(raw: true);
            Require(size <= MaxBytes && _pos + size <= _bytes.Length - 4);
            return _pos + (int)size;
        }

        private void Finish(int end)
        {
            Require(_pos == end);
            Checksum();
        }

        private void Checksum() => Require(Word(raw: true) == 0);

        private int Count(int max)
        {
            uint value = Word();
            Require(value <= max);
            return (int)value;
        }

        private string Text(bool wide = false)
        {
            int size = Count(2048) * (wide ? 2 : 1);
            if (size == 0) return "";
            var buffer = new byte[size];
            for (int i = 0; i < size; i++) buffer[i] = Byte();
            return (wide ? Encoding.Unicode : Encoding.UTF8).GetString(buffer);
        }

        private bool Flag()
        {
            byte value = Byte();
            Require(value <= 1);
            return value == 1;
        }

        private byte Byte()
        {
            Require(_pos < _bytes.Length);
            byte encrypted = _bytes[_pos++];
            byte decoded = unchecked((byte)(_key ^ encrypted));
            _key ^= _table[encrypted];
            return decoded;
        }

        // Each word is XORed once. Lengths and checksums do not advance the key.
        private uint Word(bool raw = false)
        {
            Require(_pos <= _bytes.Length - 4);
            uint value = BinaryPrimitives.ReadUInt32LittleEndian(_bytes.AsSpan(_pos)) ^ _key;
            if (!raw) for (int i = 0; i < 4; i++) _key ^= _table[_bytes[_pos + i]];
            _pos += 4;
            return value;
        }

        private static void Require(bool valid)
        {
            if (!valid) throw new InvalidDataException("Unsupported, incomplete or corrupted player.gdc. Wait for a complete save or check the game version.");
        }
    }
}
