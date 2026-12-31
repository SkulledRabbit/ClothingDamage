using System.Numerics;

namespace ClothingDamage.Core;

/// <summary> How much of the body a piece of gear covers, to tell a robe from a few straps. </summary>
public static class Size
{
    /// <summary> What the largest pieces cover, such as a long coat with sleeves, in square metres. </summary>
    public const float Full = 1.4f;
    private const float Cell = 0.02f;
    private const int Least = 3;

    /// <summary>
    /// The area covered, in square metres. Counts small cubes that have cloth in them, because adding up triangles would
    /// count a lining, a hem and the thickness of armour as cloth of their own.
    /// </summary>
    public static float Covered(IEnumerable<Mesh> cloth)
    {
        HashSet<(int, int, int)> cells = [];
        foreach (var m in cloth)
            for (var t = 0; t < m.TriCount; ++t)
            {
                Vector3 a = m.Position(m.Tris[3 * t]), b = m.Position(m.Tris[3 * t + 1]) - a, c = m.Position(m.Tris[3 * t + 2]) - a;
                var longest = MathF.Max(b.Length(), MathF.Max(c.Length(), (b - c).Length()));
                if (!float.IsFinite(longest))
                    continue;
                var n = Math.Clamp((int)MathF.Ceiling(longest / (Cell * 0.6f)), 1, 200);
                for (var i = 0; i <= n; ++i)
                    for (var j = 0; j <= n - i; ++j)
                    {
                        var p = (a + b * i / n + c * j / n) / Cell;
                        cells.Add(((int)MathF.Floor(p.X), (int)MathF.Floor(p.Y), (int)MathF.Floor(p.Z)));
                    }
            }
        // A surface at a random angle runs through about one and a half cubes for each cube's worth of area.
        return cells.Count * Cell * Cell / 1.5f;
    }

    /// <summary> How many rips it takes to destroy a piece of this size. </summary>
    /// <param name="most"> For the largest pieces. </param>
    /// <remarks> A little gentler than in proportion. Otherwise anything small would be gone at once. </remarks>
    public static int Rips(int most, float covered)
        => Math.Clamp((int)MathF.Round(most * MathF.Pow(Math.Clamp(covered / Full, 0, 1), 0.75f)), Math.Min(Least, most), most);
}
