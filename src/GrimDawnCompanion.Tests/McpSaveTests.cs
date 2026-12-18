using System.IO;
using System.Text;
using GrimDawnCompanion.Core;

namespace GrimDawnCompanion.Tests;

public static class McpSaveTests
{
    public static void Run()
    {
        var data = Fixture();
        var copy = data.ToArray();
        var snapshot = McpSave.Parse(data);
        Check(data.SequenceEqual(copy), "input unchanged");
        Check(snapshot.Name == "Tést" && snapshot.Level == 27 && snapshot.Experience == 60000, "identity");
        Check(snapshot.Id == McpSave.Parse(data).Id && snapshot.Id != McpSave.Parse(Fixture("Test")).Id,
            "stable fallback identity for empty UID");
        Check(snapshot.Attributes == 1 && snapshot.SkillPoints == 4 && snapshot.DevotionPoints == 3 &&
            snapshot.DevotionsUnlocked == 18, "independent pools");
        Check(snapshot.Skills.Single() == new McpSkill("attack", 5, "proc"), "binding");
        Check(snapshot.Alternate && snapshot.Items.Length == 5, "empty slots");
        Check(snapshot.Items.Single(x => x.Location == "Main hand").Record == "sword", "active set");
        Check(snapshot.Items.Single(x => x.Location == "Alternate main hand").Record == "wand", "reserve set");
        var equipped = snapshot.Items.Single(x => x.Location == "Ring 1");
        var spare = snapshot.Items.Single(x => x.Location.StartsWith("Bag "));
        Check(equipped.Record == spare.Record && equipped.Seed != spare.Seed, "separate rolls");
        Check(equipped.Prefix == "prefix" && equipped.Suffix == "suffix" && equipped.Component == "component"
            && equipped.Augment == "augment", "gear details");
        Check(equipped is { Page: null, GridX: null, GridY: null }, "equipped has no cell");
        Check(spare is { Page: 2, GridX: 7, GridY: 0 }, "bag integer position after an empty page");
        Check(snapshot.Items.Single(x => x.Location.StartsWith("Stash ")) is
            { Record: "helm", Page: 1, GridX: 3, GridY: 14 }, "stash single-precision position");
        foreach (float x in new[] { float.NaN, float.PositiveInfinity, -1f, 1.5f, 10f })
            Check(McpSave.Parse(Fixture(stashX: x)).Items.Single(i => i.Record == "helm") is
                { Page: 1, GridX: null, GridY: null }, "invalid stash coordinates withheld");
        Check(McpSave.Parse(Fixture(bagX: 8)).Items.Single(i => i.Seed == 2) is
            { Page: 2, GridX: null, GridY: null }, "out-of-bounds bag coordinates withheld");
        Reject([]);
        Reject(data[..4]);
        Reject(data[..^1]);
        Reject(data[..^16]); // Complete earlier section but missing final block.
        Reject(Fixture(version: 10));
        copy[^1] ^= 1;
        Reject(copy);
        data[4] ^= 1;
        Reject(data);
    }

    private static void Check(bool value, string label)
    {
        if (!value) throw new InvalidOperationException("Mcp save regression: " + label);
    }

    private static void Reject(byte[] data)
    {
        try { McpSave.Parse(data); }
        catch (InvalidDataException) { return; }
        throw new InvalidOperationException("Mcp accepted invalid character data.");
    }

    // Synthetic records in memory. No real character data or filesystem dependency.
    internal static byte[] Fixture(string name = "Tést", uint version = 11, float stashX = 3, uint bagX = 7)
    {
        uint key = 0x1234abcd;
        var data = new List<byte>(BitConverter.GetBytes(key ^ 0x55555555u));
        uint seed = key;
        uint[] map = new uint[256];
        for (int i = 0; i < map.Length; i++)
            map[i] = seed = unchecked(((seed >> 1) | (seed << 31)) * 39916801u);

        void Emit(byte cipher)
        {
            data.Add(cipher);
            key ^= map[cipher];
        }
        void Byte(byte plain = 0) => Emit(unchecked((byte)(plain ^ key)));
        void Word(uint plain = 0)
        {
            foreach (byte b in BitConverter.GetBytes(plain ^ key)) Emit(b);
        }
        void Text(string text, bool wide = false)
        {
            Word((uint)text.Length);
            foreach (byte b in (wide ? Encoding.Unicode : Encoding.ASCII).GetBytes(text)) Byte(b);
        }
        void Block(uint id, Action body)
        {
            Word(id);
            int offset = data.Count;
            uint mask = key;
            body();
            data.InsertRange(offset, BitConverter.GetBytes((uint)(data.Count - offset) ^ mask));
            data.AddRange(BitConverter.GetBytes(key));
        }
        void Item(string record, uint roll = 1)
        {
            Text(record); Text("prefix"); Text("suffix"); Text(""); Text(""); Word(roll);
            Text("component"); Text(""); Word(); Text("augment");
            for (int i = 0; i < 8; ++i) Word();
        }

        Word(0x58434447); Word(2); Text(name, true); Byte(); Text("tag"); Word(27); Byte(); Byte();
        data.AddRange(BitConverter.GetBytes(key));
        Word(8);
        for (int i = 0; i < 16; i++) Byte();
        Block(2, () =>
        {
            Word(8); Word(27); Word(60000); Word(1); Word(4); Word(3); Word(18);
            for (int i = 0; i < 5; i++) Word();
        });
        Block(3, () =>
        {
            Word(version); Byte(1); Word(2); Word(); Word();
            Block(0, () => { Byte(); Word(0); });
            Block(0, () => { Byte(); Word(1); Item("ring", 2); Word(bagX); Word(0); });
            Byte(1);
            for (int i = 0; i < 16; i++)
            {
                if (i == 12 || i == 14) Byte();
                Item(i switch { 6 => "ring", 12 => "wand", 14 => "sword", _ => "" });
                Byte();
            }
        });
        Block(4, () =>
        {
            Word(11); Word(1);
            Block(0, () =>
            {
                Word(10); Word(19); Word(1); Item("helm");
                Word(BitConverter.SingleToUInt32Bits(stashX)); Word(BitConverter.SingleToUInt32Bits(14));
                for (int i = 0; i < 5; i++) Word();
            });
        });
        Block(8, () =>
        {
            Word(8); Word(1); Text("attack"); Word(5); Byte(); Byte(); Word(); Word(); Word();
            Byte(); Byte(); Text("proc"); Text("");
            for (int i = 0; i < 5; i++) Word();
        });
        Block(10, () => Word(2));
        return data.ToArray();
    }
}
