using System.Numerics;

namespace ClothingDamage.Core;

/// <summary>
/// Where the game can swap a lower arm, a shin or the neck for the one that gloves, boots or a collar bring. Those are
/// rougher and rarely end in exactly the same place, which leaves a gap. So the skin on this side goes on beneath them for
/// a bit, slightly smaller, where it can't be seen unless there is a gap.
/// </summary>
public sealed class Joint
{
    private const float Length = 0.015f, Start = 0.0003f, End = 0.002f;
    private readonly Mesh _skin;

    private Joint(Mesh skin) => _skin = skin;

    public static List<Joint> Find(List<Mesh> skin)
    {
        List<Joint> r = [];
        foreach (var m in skin)
        {
            // Points of each part, to see where two parts touch.
            var points = m.Subs.Select(_ => new HashSet<(int, int, int)>()).ToList();
            for (var t = 0; t < m.TriCount; ++t)
                for (var k = 0; k < 3; ++k)
                    points[m.TriSub[t]].Add(Weld.Key(m.Position(m.Tris[3 * t + k])));
            for (var far = 0; far < m.Subs.Count; ++far)
                for (var near = 0; near < m.Subs.Count; ++near)
                {
                    if (near == far || !m.Subs[far].Attributes.Any(a => Body.Swapped.Contains(a) && !m.Subs[near].Attributes.Contains(a)))
                        continue;
                    var shared = points[far].Where(points[near].Contains).ToHashSet();
                    if (shared.Count < 3)
                        continue;
                    var c = m.Clone();
                    c.Shapes.Clear();
                    var at = Enumerable.Range(0, c.Count).Where(v => shared.Contains(Weld.Key(c.Position(v)))).Select(c.Position).ToList();
                    var grid = new PointGrid(at, Length);
                    var part = far;
                    c.Filter(t => c.TriSub[t] == part && Enumerable.Range(0, 3).Any(k => grid.Distance(c.Position(c.Tris[3 * t + k])) < Length));
                    if (c.TriCount == 0)
                        continue;
                    // Shown together with the side that stays.
                    c.Subs[far].Attributes = [..m.Subs[near].Attributes];
                    c.Compact();
                    for (var v = 0; v < c.Count; ++v)
                        c.SetPosition(v, c.Position(v) - c.Normal(v) * float.Lerp(Start, End, Math.Clamp(grid.Distance(c.Position(v)) / Length, 0, 1)));
                    r.Add(new Joint(c));
                }
        }
        return r;
    }

    /// <summary> The part of it that isn't covered by cloth, or null. </summary>
    public Mesh? Build(Bvh cloth)
    {
        var open = new bool[_skin.Count];
        for (var v = 0; v < open.Length; ++v)
        {
            Vector3 p = _skin.Position(v), n = _skin.Normal(v);
            open[v] = cloth.Cast(p, n, 0.03f) == null && !(cloth.Cast(p, -n, 0.012f) is { } h && Vector3.Dot(h.Normal, n) > 0.2f);
        }
        var m = _skin.Clone();
        m.Filter(t => open[m.Tris[3 * t]] || open[m.Tris[3 * t + 1]] || open[m.Tris[3 * t + 2]]);
        if (m.TriCount == 0)
            return null;
        m.Compact();
        return m;
    }
}
