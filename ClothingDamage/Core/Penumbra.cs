using System.IO.Compression;
using System.Numerics;

namespace ClothingDamage.Core;

/// <summary> Penumbra's compressed format for equipment parameters, the rules by which gear hides other body parts. </summary>
public static class EquipParameters
{
    // What the game uses for ordinary gear that hides nothing.
    private const ulong Plain = 0x3fe00070603f00;

    private static readonly (byte Slot, ulong Mask)[] Slots =
    [
        (3, 0xFFFFFFul << 40), (4, 0xFFFFul), (5, 0xFFul << 24), (7, 0xFFul << 16), (8, 0xFFul << 32),
    ];

    private const ulong HideScalp = 0x02ul << 40, HideHair = 0x04ul << 40, HideNeck = 0x10ul << 40;
    // Some races don't show most hats. A helmet that is being torn is clearly visible, so keep it that way.
    private const ulong ShowHats = 0x030000ul << 40;

    /// <summary> Rules for gear that is gone and covers nothing any more. </summary>
    public static ulong Gone(int slot) => slot == 0 ? Plain | ShowHats : Plain;

    /// <summary> Rules for a helmet with holes: its own, but with the head inside it showing. </summary>
    public static ulong TornHelmet(ulong original, bool flatHair)
        => original & ~(HideHair | HideNeck | (flatHair ? 0 : HideScalp)) | (flatHair ? HideScalp : 0) | ShowHats;

    // Elbow and forearm for gloves; knee, calf and ankle for boots.
    private static ulong LimbBits(int slot) => slot switch { 2 => 0x06ul << 24, 4 => 0x0Eul << 32, _ => 0 };

    /// <summary> Whether gloves or boots hide the sleeves or trouser legs inside them. </summary>
    public static bool HidesLimbs(int slot, ulong rules) => (rules & LimbBits(slot)) != 0;

    /// <summary> Rules for gloves or boots with holes: their own, but with what is inside them showing. </summary>
    public static ulong ShowLimbs(int slot, ulong original) => original & ~LimbBits(slot);

    /// <summary> Look up a set in the game's own table. Blocks of 160 sets that nothing uses are left out of the file. </summary>
    public static ulong Read(byte[] table, ushort set)
    {
        set = Math.Max(set, (ushort)1);
        int block = set / 160;
        var used = BitConverter.ToUInt64(table);
        if (block >= 64 || (used >> block & 1) == 0)
            return Plain;
        var at = (BitOperations.PopCount(used & (1ul << block) - 1) * 160 + set % 160) * 8;
        return at + 8 <= table.Length ? BitConverter.ToUInt64(table, at) : Plain;
    }

    /// <param name="gear"> Equipment set, slot (head, body, hands, legs, feet) and the rules it should have. </param>
    public static string Pack(IReadOnlyCollection<(ushort Set, int Slot, ulong Rules)> gear)
    {
        if (gear.Count == 0)
            return "";
        using var ms = new MemoryStream();
        using (var zip = new GZipStream(ms, CompressionMode.Compress, true))
        using (var w = new BinaryWriter(zip))
        {
            w.Write((byte)2);
            w.Write("META0002"u8);
            w.Write((uint)'E' << 24 | (uint)'Q' << 16 | (uint)'P' << 8);
            w.Write(gear.Count);
            foreach (var (set, slot, rules) in gear)
            {
                w.Write(set);
                w.Write(Slots[slot].Slot);
                w.Write((byte)0);
                w.Write(rules & Slots[slot].Mask);
            }
        }
        return Convert.ToBase64String(ms.ToArray());
    }
}
