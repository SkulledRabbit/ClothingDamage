using System.Numerics;

namespace ClothingDamage.Core;

/// <summary> A layer that is worn beneath a piece of gear, so that it shows through the holes. </summary>
/// <param name="Hidden"> Parts of the model that this version of the item doesn't have. </param>
/// <param name="Materials"> Names for its materials that don't clash with those of the gear. Parts with a material that isn't in here can't be drawn. </param>
public sealed record UnderGear(byte[] Data, Reshape? Reshape, IReadOnlySet<string> Hidden, IReadOnlyDictionary<string, string> Materials)
{
    /// <summary> Ends the name of every material that belongs to a layer. </summary>
    public const string Mark = "_cdl.mtrl";

    /// <summary> How many materials the game allows for one piece. </summary>
    public const int MostMaterials = 10;

    /// <summary> The parts that are really there, in the shape of the gear. </summary>
    public (List<Mesh> Cloth, List<Mesh> Skin) Read()
    {
        List<Mesh> cloth = [], skin = [];
        foreach (var m in Mdl.Read(Data).Meshes)
        {
            m.PromotePositions();
            m.Shapes.Clear();
            Reshape?.Apply(m);
            var there = m.Subs.Select(s => !s.Attributes.Any(Hidden.Contains)).ToArray();
            m.Filter(t => there[m.TriSub[t]]);
            foreach (var s in m.Subs)
                // The game would take these for parts of the gear.
                s.Attributes.RemoveAll(a => a.Length > 7 && a.StartsWith("atr_") && a[5] == 'v' && a[6] == '_');
            if (m.TriCount == 0)
                continue;
            if (Garment.IsSkin(m))
                skin.Add(m);
            else if (Materials.TryGetValue(m.Material, out var name))
            {
                m.Material = name;
                cloth.Add(m);
            }
            else if (!m.Material.StartsWith('/'))
                // Says itself where its material is.
                cloth.Add(m);
        }
        return (cloth, skin);
    }

    /// <summary>
    /// What the game's list of versions says about one of them: which folder its materials are in, and which extra parts it has, a bit for each.
    /// </summary>
    public static (int Material, int Parts) Version(ReadOnlySpan<byte> imc, int slot, int variant)
    {
        if (imc.Length < 4)
            return (1, 0x3FF);
        int count = BitConverter.ToUInt16(imc), mask = BitConverter.ToUInt16(imc[2..]);
        var parts = BitOperations.PopCount((uint)mask);
        if ((mask >> slot & 1) == 0)
            return (1, 0x3FF);
        var part = BitOperations.PopCount((uint)(mask & ((1 << slot) - 1)));
        var at = 4 + ((variant <= count ? variant : 0) * parts + part) * 6;
        return at + 6 <= imc.Length ? (imc[at], BitConverter.ToUInt16(imc[(at + 2)..]) & 0x3FF) : (1, 0x3FF);
    }

    private static readonly string[] Letter = ["m", "t", "g", "d", "s"];

    /// <summary> The attributes of extra parts that a version doesn't have. </summary>
    public static HashSet<string> Missing(int slot, int parts)
        => Enumerable.Range(0, 10).Where(b => (parts >> b & 1) == 0).Select(b => $"atr_{Letter[slot]}v_{(char)('a' + b)}").ToHashSet();

    /// <summary> The same material without dyes. The game would use those of the gear it's built into. </summary>
    public static byte[] Undyed(byte[] material)
    {
        // Version, sizes, then how many textures, two kinds of sets, and the length of the extra data, which starts with the flags.
        if (material.Length < 16)
            return material;
        int names = BitConverter.ToUInt16(material, 8), lists = 4 * (material[12] + material[13] + material[14]), extra = material[15];
        var flags = 16 + lists + names;
        if (extra < 4 || flags >= material.Length)
            return material;
        var copy = (byte[])material.Clone();
        copy[flags] &= 0xF7;
        return copy;
    }
}
