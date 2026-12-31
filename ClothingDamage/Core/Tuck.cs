using System.Numerics;

namespace ClothingDamage.Core;

/// <summary>
/// Gloves or boots worn over a sleeve or trouser leg. The game hides whatever is inside them, so nothing there was made to
/// fit. Once they have holes it shows, and has to be tucked in to stay out of the cloth that is left.
/// </summary>
/// <param name="Data"> The uncut gloves or boots. </param>
/// <param name="Reshape"> Turns them into the shape they have for the race this piece was made for. </param>
public sealed record OverGear(byte[] Data, Reshape? Reshape, IReadOnlySet<string>? Skins = null);

public static class Tuck
{
    private const float Gap = 0.002f, Reach = 0.06f, Fade = 0.02f;

    /// <summary> Attributes of the parts that gloves and boots can hide. </summary>
    public static readonly HashSet<string> Limbs = ["atr_ude", "atr_hij", "atr_hiz", "atr_sne"];

    public static bool IsLimb(Mesh m, int triangle) => m.Subs[m.TriSub[triangle]].Attributes.Any(Limbs.Contains);

    /// <summary> Whether a top has sleeves, or trousers have legs, in the part that gloves or boots hide. </summary>
    public static bool HasCloth(byte[] gear, IReadOnlySet<string>? skins = null)
    {
        var area = 0f;
        foreach (var m in Mdl.Read(gear).Meshes.Where(m => !Garment.IsSkin(m, skins)))
            for (var t = 0; t < m.TriCount; ++t)
                if (IsLimb(m, t))
                    area += Vector3.Cross(m.Position(m.Tris[3 * t + 1]) - m.Position(m.Tris[3 * t]), m.Position(m.Tris[3 * t + 2]) - m.Position(m.Tris[3 * t])).Length() / 2;
        return area > 0.004f;
    }

    /// <summary> Move the limb parts of these meshes beneath the gloves or boots. </summary>
    /// <param name="over"> Their surface. </param>
    /// <param name="skin"> The bare limb, which tells which way is inwards. </param>
    /// <param name="layers"> What else is being tucked in. Whatever lies beneath it goes deeper. </param>
    /// <param name="keepEdges"> Leave every open edge where it is, because something else joins there. </param>
    public static void Under(List<Mesh> meshes, Bvh over, Bvh skin, Bvh layers, bool keepEdges, Func<int, Vector3, List<(string, float)>> weightsAt)
    {
        Dictionary<(int, int, int), int> index = [];
        List<Vector3> at = [];
        List<HashSet<int>> near = [];
        HashSet<int> stay = [], limb = [];
        Dictionary<(int, int), int> uses = [];
        int Id(Vector3 p)
        {
            if (index.TryGetValue(Weld.Key(p), out var i))
                return i;
            index[Weld.Key(p)] = i = at.Count;
            at.Add(p);
            near.Add([]);
            return i;
        }
        foreach (var m in meshes)
            for (var t = 0; t < m.TriCount; ++t)
            {
                var ids = Enumerable.Range(0, 3).Select(k => Id(m.Position(m.Tris[3 * t + k]))).ToArray();
                var part = IsLimb(m, t);
                for (var k = 0; k < 3; ++k)
                {
                    // Where a sleeve goes on into the part above the glove, nothing may move.
                    (part ? limb : stay).Add(ids[k]);
                    if (!part)
                        continue;
                    int a = ids[k], b = ids[(k + 1) % 3];
                    near[a].Add(b);
                    near[b].Add(a);
                    var e = a < b ? (a, b) : (b, a);
                    uses[e] = uses.GetValueOrDefault(e) + 1;
                }
            }
        stay.IntersectWith(limb);
        if (keepEdges)
            foreach (var ((a, b), n) in uses)
                if (n == 1)
                    stay.UnionWith([a, b]);
        if (limb.Count == 0)
            return;

        var fixedAt = new PointGrid(stay.Select(i => at[i]), Fade);
        var inward = new Vector3[at.Count];
        var depth = new float[at.Count];
        var free = new float[at.Count];
        var hit = new Bvh.Hit?[at.Count];
        var all = limb.ToArray();
        Parallel.ForEach(all, i =>
        {
            var d = stay.Count == 0 ? 1 : Math.Clamp(fixedAt.Distance(at[i]) / Fade, 0, 1);
            free[i] = stay.Contains(i) ? 0 : d * d * (3 - 2 * d);
            if (skin.Nearest(at[i], 0.15f) is not { } s)
                return;
            // Straight towards the limb, but along its surface normal when close, where the direction gets unsteady.
            inward[i] = -s.Normal;
            var room = MathF.Max(0, Vector3.Dot(at[i] - s.Point, s.Normal)) + 0.012f;

            // The innermost layer of the glove counts. Look from outside, down to just below the skin.
            var o = at[i] - inward[i] * Reach;
            var left = Reach + room;
            for (var k = 0; k < 16 && left > 0; ++k)
            {
                if (over.Cast(o, inward[i], left) is not { } h)
                    break;
                if (Vector3.Dot(h.Normal, inward[i]) < -0.15f)
                    hit[i] = h with { Distance = Vector3.Dot(h.Point - at[i], inward[i]) };
                o = h.Point + inward[i] * 1e-4f;
                left -= h.Distance + 1e-4f;
            }
            if (hit[i] is not { } g)
                return;
            // Keep layers in order: a strap on the sleeve, the sleeve, then the skin.
            var beneath = 0f;
            o = at[i] - inward[i] * 0.0003f;
            for (var k = 0; k < 6; ++k)
            {
                if (layers.Cast(o, -inward[i], 0.03f - beneath) is not { } h)
                    break;
                beneath = Vector3.Dot(at[i] - h.Point, inward[i]);
                o = h.Point - inward[i] * 1e-4f;
            }
            depth[i] = MathF.Max(0, g.Distance + Gap + MathF.Min(MathF.Max(beneath, 0) * 0.5f, 0.003f));
        });
        // Even it out, never by less than needed.
        for (var round = 0; round < 12; ++round)
        {
            var from = (float[])depth.Clone();
            Parallel.ForEach(all, i =>
            {
                if (near[i].Count > 0)
                    depth[i] = MathF.Max(from[i], 0.92f * near[i].Sum(j => from[j]) / near[i].Count);
            });
        }

        foreach (var m in meshes)
        {
            var place = Enumerable.Range(0, m.Count).Select(v => index.GetValueOrDefault(Weld.Key(m.Position(v)), -1)).ToArray();
            var part = new bool[m.Count];
            for (var t = 0; t < m.TriCount; ++t)
                if (IsLimb(m, t))
                    for (var k = 0; k < 3; ++k)
                        part[m.Tris[3 * t + k]] = true;
            void Move(int v, int i)
            {
                if (i < 0 || !limb.Contains(i))
                    return;
                m.SetPosition(v, m.Position(v) + inward[i] * depth[i] * free[i]);
                if (hit[i] is { } h && free[i] > 0.01f)
                    Body.BlendWeights(m, v, weightsAt(h.Triangle, h.Point), free[i]);
            }
            foreach (var list in m.Shapes.Values)
                foreach (var vertex in list.Where(x => x.Corner < m.Tris.Count && x.Vertex < m.Count && !part[x.Vertex]).GroupBy(x => x.Vertex))
                    if (part[m.Tris[vertex.First().Corner]])
                        Move(vertex.Key, place[m.Tris[vertex.First().Corner]]);
            for (var v = 0; v < m.Count; ++v)
                if (part[v])
                    Move(v, place[v]);
        }
    }
}
