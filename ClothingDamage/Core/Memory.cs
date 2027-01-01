using System.Numerics;

namespace ClothingDamage.Core;

/// <summary> Everything about a character's torn gear that should still be there after logging out or closing the game. </summary>
public sealed class Memory
{
    public sealed record Piece(int Slot, uint Equipped, ushort Race, bool Destroyed, float Remaining, float? Covered, List<Rip> Rips, uint Item = 0, float Condition = 0);

    public readonly List<Piece> Pieces = [];
    public readonly List<(int Slot, uint Gear, float[] Bonus)> Seams = [];
    public readonly List<(int Slot, uint Gear, int By)> Offsets = [];
    /// <summary> Layers that took the place of gear: which one, what it looks like, and what was worn before. </summary>
    public readonly List<(int Slot, int Level, uint Key, uint Equipped, ushort Race, ulong Item, byte[] Dyes)> Layers = [];
    /// <summary> Which items were worn and how durable they were, to notice if one is repaired in the meantime. </summary>
    public readonly (uint Item, float Durability)?[] Worn = new (uint, float)?[5];

    private const uint Mark = 0x52544443; // "CDTR"
    private const int Version = 3, Most = 20000;

    public byte[] Write()
    {
        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream);
        w.Write(Mark);
        w.Write(Version);
        w.Write(Pieces.Count);
        foreach (var p in Pieces)
        {
            w.Write(p.Slot);
            w.Write(p.Equipped);
            w.Write(p.Race);
            w.Write(p.Destroyed);
            w.Write(p.Remaining);
            w.Write(p.Covered ?? -1);
            w.Write(p.Item);
            w.Write(p.Condition);
            w.Write(p.Rips.Count);
            foreach (var r in p.Rips)
            {
                w.Write(r.Rough);
                w.Write(r.Detail);
                w.Write(r.Depth);
                w.Write(r.Seed);
                w.Write((byte)((r.Drawn ? 1 : 0) | (r.Threaded ? 2 : 0) | (r.Cut ? 4 : 0)));
                w.Write(1 + r.More.Count);
                foreach (var line in r.More.Prepend(r.Path))
                {
                    w.Write(line.Count);
                    foreach (var (at, normal, radius) in line)
                        foreach (var f in (ReadOnlySpan<float>)[at.X, at.Y, at.Z, normal.X, normal.Y, normal.Z, radius])
                            w.Write(f);
                }
            }
        }
        w.Write(Seams.Count);
        foreach (var (slot, gear, bonus) in Seams)
        {
            w.Write(slot);
            w.Write(gear);
            w.Write(bonus.Length);
            foreach (var b in bonus)
                w.Write(b);
        }
        w.Write(Offsets.Count);
        foreach (var (slot, gear, by) in Offsets)
        {
            w.Write(slot);
            w.Write(gear);
            w.Write(by);
        }
        foreach (var x in Worn)
        {
            w.Write(x?.Item ?? 0);
            w.Write(x?.Durability ?? 0);
        }
        w.Write(Layers.Count);
        foreach (var l in Layers)
        {
            w.Write(l.Slot);
            w.Write(l.Level);
            w.Write(l.Key);
            w.Write(l.Equipped);
            w.Write(l.Race);
            w.Write(l.Item);
            w.Write(l.Dyes.ElementAtOrDefault(0));
            w.Write(l.Dyes.ElementAtOrDefault(1));
        }
        w.Flush();
        return stream.ToArray();
    }

    /// <exception cref="InvalidDataException"> The file is damaged, or from a newer version. </exception>
    public static Memory Read(byte[] data)
    {
        using var r = new BinaryReader(new MemoryStream(data));
        int Count()
        {
            var n = r.ReadInt32();
            return n is >= 0 and <= Most ? n : throw new InvalidDataException("A number in it makes no sense");
        }
        float Number()
        {
            var f = r.ReadSingle();
            return float.IsFinite(f) && MathF.Abs(f) < 1000 ? f : throw new InvalidDataException("A number in it makes no sense");
        }
        int Slot()
        {
            var n = r.ReadInt32();
            return n is >= 0 and < 5 ? n : throw new InvalidDataException("There is no such slot");
        }

        try
        {
            // The first version didn't know which item a piece belongs to.
            if (r.ReadUInt32() != Mark || r.ReadInt32() is var version && version is not (>= 1 and <= Version))
                throw new InvalidDataException("Not written by this version");
            var m = new Memory();
            for (var n = Count(); n > 0; --n)
            {
                var (slot, gear, race, gone, left, covered) = (Slot(), r.ReadUInt32(), r.ReadUInt16(), r.ReadBoolean(), Number(), Number());
                var (item, condition) = version > 1 ? (r.ReadUInt32(), Number()) : (0, 0);
                List<Rip> rips = [];
                for (var k = Count(); k > 0; --k)
                {
                    var rip = new Rip { Rough = Number(), Detail = Number(), Depth = Number(), Seed = r.ReadInt32() };
                    var flags = r.ReadByte();
                    (rip.Drawn, rip.Threaded, rip.Cut) = ((flags & 1) != 0, (flags & 2) != 0, (flags & 4) != 0);
                    var lines = Enumerable.Range(0, Count()).Select(_ => Enumerable.Range(0, Count())
                        .Select(_ => (new Vector3(Number(), Number(), Number()), new Vector3(Number(), Number(), Number()), Number())).ToList()).ToList();
                    if (lines.Count == 0 || lines.Any(l => l.Count == 0))
                        throw new InvalidDataException("A rip without points");
                    (rip.Path, rip.More) = (lines[0], lines.Skip(1).ToList());
                    rips.Add(rip);
                }
                m.Pieces.Add(new Piece(slot, gear, race, gone, Math.Clamp(left, 0, 1), covered < 0 ? null : covered, rips, item, condition));
            }
            for (var n = Count(); n > 0; --n)
                m.Seams.Add((Slot(), r.ReadUInt32(), Enumerable.Range(0, Count()).Select(_ => Number()).ToArray()));
            for (var n = Count(); n > 0; --n)
                m.Offsets.Add((Slot(), r.ReadUInt32(), r.ReadInt32()));
            for (var i = 0; i < 5; ++i)
                if ((r.ReadUInt32(), Number()) is (> 0, _) x)
                    m.Worn[i] = x;
            for (var n = version > 2 ? Count() : 0; n > 0; --n)
                m.Layers.Add((Slot(), Count(), r.ReadUInt32(), r.ReadUInt32(), r.ReadUInt16(), r.ReadUInt64(), [r.ReadByte(), r.ReadByte()]));
            return m;
        }
        catch (EndOfStreamException)
        {
            throw new InvalidDataException("The end is missing");
        }
    }
}
