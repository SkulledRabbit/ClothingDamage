using System.Numerics;

namespace ClothingDamage.Core;

/// <summary> Fits the bare body beneath the clothes and removes the skin nobody can see. </summary>
public sealed class Body
{
    private const float FadeIn = 0.025f;
    private readonly float _gap;
    private static readonly HashSet<string> WaistBones = ["n_hara", "j_kosi", "j_sebo_a", "j_asi_a_l", "j_asi_a_r"];
    // Parts of limbs and neck that the game hides when gloves, boots or a collar bring their own. The other model is made
    // to fit the bare body exactly, so the skin has to stay as it is where one of these starts.
    public static readonly HashSet<string> Swapped = ["atr_ude", "atr_hij", "atr_arm", "atr_nek", "atr_inr", "atr_hiz", "atr_sne", "atr_leg", "atr_lpd", "atr_kod"];
    private static readonly Vector3[] Fan = MakeFan();

    private readonly List<Mesh> _meshes;
    private readonly List<int[]> _map = [];              // mesh vertex -> welded point
    private readonly Vector3[] _rest, _inward, _full, _normal;
    private readonly List<int> _tri = [];
    private readonly List<int>[] _near;
    private readonly float[] _limit, _follow, _free;
    private readonly Bvh _self;
    private readonly (int Mesh, int Vertex)[] _source;
    // How squeezed everything was when it was built last.
    private float[] _now = [];
    private readonly bool[] _natural, _shown, _waist;
    private readonly Bvh _cloth;
    private readonly Dictionary<int, Vector3> _hold = [];
    private readonly Dictionary<int, List<(string Bone, float Weight)>> _clothWeights = [];
    private readonly float _sign;
    private readonly bool _isTop;

    private static Vector3[] MakeFan()
    {
        List<Vector3> r = [Vector3.UnitZ];
        foreach (var (deg, n) in new[] { (35f, 6), (68f, 10) })
        {
            var a = deg * MathF.PI / 180;
            for (var i = 0; i < n; ++i)
                r.Add(new Vector3(MathF.Sin(a) * MathF.Cos(i * MathF.Tau / n), MathF.Sin(a) * MathF.Sin(i * MathF.Tau / n), MathF.Cos(a)));
        }
        return [..r];
    }

    /// <param name="body"> Skin meshes of the installed body. </param>
    /// <param name="cloth"> The uncut clothes. </param>
    /// <param name="bareSkin"> Skin the outfit already had. Body skin in the same place is always kept. </param>
    /// <param name="weightsAt"> Bone weights of the clothes at a triangle and point. </param>
    /// <param name="gap"> How far beneath the clothes it has to stay. </param>
    /// <param name="loose"> Nothing else joins at its edges, so they may move as well. </param>
    /// <param name="freeAt"> The same, for edges in certain places. </param>
    /// <param name="firm"> Whether that counts, which it does not with a layer in between. </param>
    public Body(List<Mesh> body, float sign, Bvh cloth, Bvh? bareSkin, bool isTop, float reach,
        Func<int, Vector3, List<(string, float)>> weightsAt, float gap = 0.003f, bool loose = false,
        Func<Vector3, bool>? freeAt = null, bool firm = true)
    {
        _gap = gap;
        (_meshes, _sign, _cloth, _isTop) = (body, sign, cloth, isTop);
        Dictionary<(int, int, int), int> index = [];
        List<Vector3> pts = [];
        List<bool> waist = [];
        List<string> part = [];
        List<(int, int)> source = [];
        foreach (var m in body)
        {
            var names = m.Subs.Select(s => string.Join(",", s.Attributes.Where(Swapped.Contains).Order())).ToList();
            var map = new int[m.Count];
            for (var v = 0; v < m.Count; ++v)
            {
                var p = m.Position(v);
                if (!index.TryGetValue(Weld.Key(p), out var i))
                {
                    index[Weld.Key(p)] = i = pts.Count;
                    pts.Add(p);
                    source.Add((_map.Count, v));
                    waist.Add(m.Weights(v).Where(w => w.Bone < m.Bones.Count && WaistBones.Contains(m.Bones[w.Bone])).Sum(w => w.Weight) >= 0.5f);
                }
                map[v] = i;
            }
            _map.Add(map);
            for (var t = 0; t < m.TriCount; ++t)
            {
                int a = map[m.Tris[3 * t]], b = map[m.Tris[3 * t + 1]], c = map[m.Tris[3 * t + 2]];
                if (a == b || b == c || a == c)
                    continue;
                _tri.AddRange(sign > 0 ? [a, b, c] : [a, c, b]);
                part.Add(names.ElementAtOrDefault(m.TriSub[t]) ?? "");
            }
        }
        _rest = [..pts];
        _waist = [..waist];
        _source = [..source];
        var n = _rest.Length;
        Dictionary<(int, int), int> uses = [];
        Dictionary<(int, int), string> side = [];
        HashSet<(int A, int B)> seams = [];
        for (var t = 0; t < _tri.Count; t += 3)
            for (var k = 0; k < 3; ++k)
            {
                int a = _tri[t + k], b = _tri[t + (k + 1) % 3];
                var e = a < b ? (a, b) : (b, a);
                uses[e] = uses.GetValueOrDefault(e) + 1;
                if (!side.TryAdd(e, part[t / 3]) && side[e] != part[t / 3])
                    seams.Add(e);
            }
        _near = Enumerable.Range(0, n).Select(_ => new List<int>(6)).ToArray();
        foreach (var ((a, b), _) in uses)
        {
            _near[a].Add(b);
            _near[b].Add(a);
        }

        // Every open edge where another model joins never moves. Skin where the outfit has some as well is never left out, because
        // the cloth on top can be see-through. It still goes beneath the cloth, or a fuller body would come through.
        _natural = new bool[n];
        _shown = new bool[n];
        var meets = new bool[n];
        if (bareSkin != null)
            for (var i = 0; i < n; ++i)
                if (bareSkin.Nearest(_rest[i], 0.027f) is { } h)
                {
                    (_natural[i], _shown[i]) = (firm && h.Distance <= 0.012f, true);
                    // Meets skin of the outfit, which lies beneath the cloth already, so nothing has to fade in.
                    meets[i] = firm && h.Distance <= 0.002f;
                }
        var isFixed = new bool[n];
        foreach (var ((a, b), c) in uses)
            if (c == 1 && !loose)
            {
                isFixed[a] |= meets[a] || freeAt?.Invoke(_rest[a]) != true;
                isFixed[b] |= meets[b] || freeAt?.Invoke(_rest[b]) != true;
            }
        foreach (var (a, b) in seams)
            isFixed[a] = isFixed[b] = true;
        var grid = new PointGrid(Enumerable.Range(0, n).Where(i => isFixed[i] && !meets[i]).Select(i => _rest[i]), FadeIn);
        var free = new float[n];
        for (var i = 0; i < n; ++i)
        {
            var d = isFixed[i] ? 0 : Math.Clamp(grid.Distance(_rest[i]) / FadeIn, 0, 1);
            free[i] = d * d * (3 - 2 * d);
        }

        _normal = Normals(_rest);
        var broad = (Vector3[])_normal.Clone();
        for (var k = 0; k < 25; ++k)
            broad = Enumerable.Range(0, n).Select(i => _near[i].Count == 0 ? broad[i] : 0.5f * broad[i] + 0.5f * Mean(broad, i)).ToArray();
        _inward = broad.Select(b => b.LengthSquared() > 1e-10f ? -Vector3.Normalize(b) : Vector3.UnitY).ToArray();
        var self = _self = new Bvh(_rest, _tri);
        _free = free;
        _limit = new float[n];
        for (var i = 0; i < n; ++i)
            // Never look past the far side of the limb this skin belongs to.
            _limit[i] = self.Cast(_rest[i] + _inward[i] * 0.002f, _inward[i]) is { } h ? MathF.Min(reach, h.Distance * 0.6f) : reach;

        _full = Squeeze(free);
        _follow = new float[n];
        for (var i = 0; i < n; ++i)
        {
            var p = _rest[i] + _full[i];
            var squeezed = _full[i].LengthSquared() >= 1e-10f;
            if (cloth.Nearest(p, squeezed ? float.MaxValue : 0.03f) is not { } h)
                continue;
            if (squeezed)
                _hold[i] = h.Point;
            // All skin close beneath cloth has to move with it, not only the squeezed parts. Otherwise the bust setting,
            // body scaling or movement pushes it through, because those act on bones the cloth hardly follows.
            var under = Vector3.Dot(h.Normal, _inward[i]) < -0.2f && Vector3.Dot(p - h.Point, h.Normal) < 1e-3f;
            var d = under ? Math.Clamp((0.03f - Vector3.Distance(p, h.Point)) / 0.02f, 0, 1) : 0;
            _follow[i] = MathF.Max(Ease(d) * free[i], Ease(Math.Clamp(_full[i].Length() / 0.004f, 0, 1)));
            if (_follow[i] > 0.01f)
                _clothWeights[i] = weightsAt(h.Triangle, h.Point);
        }
    }

    private static float Ease(float x) => x * x * (3 - 2 * x);

    public float LargestSqueeze => _full.Length == 0 ? 0 : _full.Max(f => f.Length());

    private Vector3 Mean(Vector3[] a, int i)
    {
        var s = Vector3.Zero;
        foreach (var j in _near[i])
            s += a[j];
        return s / _near[i].Count;
    }

    private Vector3[] Normals(Vector3[] p)
    {
        var r = new Vector3[p.Length];
        for (var t = 0; t < _tri.Count; t += 3)
        {
            var f = Vector3.Cross(p[_tri[t + 1]] - p[_tri[t]], p[_tri[t + 2]] - p[_tri[t]]);
            for (var k = 0; k < 3; ++k)
                r[_tri[t + k]] += f;
        }
        return r.Select(v => v.LengthSquared() > 1e-20f ? Vector3.Normalize(v) : Vector3.UnitY).ToArray();
    }

    /// <summary> Where a point has to go to be under this cloth, or null if it already is. </summary>
    private Vector3? Target(int i, Vector3 p, Bvh cloth, float reach)
    {
        var d = _inward[i];
        Vector3? found = null;
        if (cloth.Nearest(p, reach) is { } q && Vector3.Dot(q.Normal, d) < -0.2f)
        {
            var side = Vector3.Dot(p - q.Point, q.Normal);
            // Near an open hem the closest point is off to one side, so leave it.
            if (side > -_gap && MathF.Abs(side) >= 0.6f * q.Distance)
                found = q.Point - q.Normal * _gap;
        }
        // With several layers, go under the innermost. Inward-facing layers, such as the back of a strap, are passed.
        var o = p - d * _gap;
        var left = _limit[i] + _gap;
        for (var k = 0; k < 12 && left > 0; ++k)
        {
            if (cloth.Cast(o, d, left) is not { } h)
                break;
            if (Vector3.Dot(h.Normal, d) < -0.25f)
            {
                var c = h.Point - h.Normal * _gap;
                if (found is not { } f || Vector3.Dot(c - p, d) > Vector3.Dot(f - p, d))
                    found = c;
            }
            o = h.Point + d * 1e-4f;
            left -= h.Distance + 1e-4f;
        }
        return found;
    }

    private Vector3[] Squeeze(float[] free)
    {
        const int steps = 14;
        var n = _rest.Length;
        var off = new Vector3[n];
        var held = new bool[n];
        for (var step = 0; step < steps; ++step)
        {
            var check = new bool[n];
            for (var i = 0; i < n; ++i)
            {
                if (step > 0 && !held[i] && off[i].Length() <= 2e-4f)
                    continue;
                check[i] = true;
                if (step > 0)
                    foreach (var j in _near[i])
                        check[j] = true;
            }
            var next = new bool[n];
            Parallel.For(0, n, i =>
            {
                if (!check[i] || free[i] <= 0 || Target(i, _rest[i] + off[i], _cloth, _limit[i]) is not { } q)
                    return;
                var move = q - _rest[i];
                // Squeezing goes inwards. Anything else is a bad match, such as an arm drawn to a cuff.
                if (move.Length() > _limit[i] + _gap || Vector3.Dot(move, _inward[i]) < 0.5f * move.Length())
                    return;
                off[i] = move;
                next[i] = true;
            });
            held = next;
            if (!off.Any(o => o.LengthSquared() > 0))
                break;
            if (step == steps - 1)
                break;
            for (var k = 0; k < (step < 4 ? 1 : 2); ++k)
            {
                var from = off;
                off = Enumerable.Range(0, n).Select(i => free[i] <= 0 || _near[i].Count == 0 ? Vector3.Zero
                    : held[i] ? 0.6f * from[i] + 0.4f * Mean(from, i) : Mean(from, i) * 0.93f).ToArray();
            }
        }
        for (var i = 0; i < n; ++i)
            off[i] *= free[i];
        return off;
    }

    private bool[] Even(bool[] h)
    {
        // One lone held point would pinch a dent into loose skin.
        for (var k = 0; k < 3; ++k)
        {
            var from = h;
            h = Enumerable.Range(0, h.Length).Select(i =>
            {
                if (_near[i].Count == 0)
                    return from[i];
                var share = _near[i].Count(j => from[j]) / (float)_near[i].Count;
                return share >= 0.34f && (from[i] || share > 0.67f);
            }).ToArray();
        }
        return h;
    }

    /// <summary> How squeezed each point still is, from 0 (natural) to 1. Skin lets go where the cloth over it is torn. </summary>
    private float[] Release(Bvh torn, float release)
    {
        var n = _rest.Length;
        var k = Enumerable.Repeat(1f, n).ToArray();
        if (release <= 0 || _hold.Count == 0)
            return k;
        var held = Enumerable.Repeat(true, n).ToArray();
        foreach (var (i, q) in _hold)
            held[i] = torn.Nearest(q, 0.002f) != null;
        held = Even(held);
        var keep = 1 - 0.14f * release;
        for (var round = 0; round < 4; ++round)
        {
            var loose = Enumerable.Range(0, n).Where(i => !held[i]).ToArray();
            if (loose.Length == 0)
                break;
            for (var s = 0; s < 60; ++s)
            {
                var from = (float[])k.Clone();
                foreach (var i in loose)
                    k[i] = _near[i].Count == 0 ? 0 : _near[i].Sum(j => from[j]) / _near[i].Count * keep;
                for (var i = 0; i < n; ++i)
                    if (held[i])
                        k[i] = 1;
            }
            var more = (bool[])held.Clone();
            foreach (var i in loose)
                // Cloth that is still there, such as a strap, keeps its hold.
                if (k[i] < 0.98f && torn.Cast(_rest[i] + _full[i], -_inward[i], 0.03f) is { } h && Vector3.Dot(h.Normal, _inward[i]) < 0)
                    more[i] = Target(i, _rest[i] + _full[i] * k[i], torn, _limit[i]) != null;
            more = Even(more);
            for (var i = 0; i < n; ++i)
                more[i] |= held[i];
            if (more.SequenceEqual(held))
                break;
            held = more;
        }

        // Skin that bulges out of a hole may not hang in front of the cloth beside it.
        const float step = 0.1f, slope = 0.07f;
        for (var pass = 0; pass < 16; ++pass)
        {
            var from = (float[])k.Clone();
            var over = new bool[n];
            Parallel.For(0, n, i => over[i] = from[i] < 1 && _full[i].LengthSquared() > 1e-10f
             && InFront(i, _rest[i] + _full[i] * from[i], torn));
            if (!over.Any(o => o))
                break;
            for (var i = 0; i < n; ++i)
                if (over[i])
                    k[i] = MathF.Min(1, from[i] + step);
            // The skin around it follows in a gentle slope, so that no crease forms.
            for (var ring = 0; ring < 8; ++ring)
            {
                from = (float[])k.Clone();
                for (var i = 0; i < n; ++i)
                    foreach (var j in _near[i])
                        k[i] = MathF.Max(k[i], from[j] - slope);
            }
        }
        for (var s = 0; s < 6; ++s)
        {
            // Only ever towards more squeezed, or it would come through again.
            var from = (float[])k.Clone();
            for (var i = 0; i < n; ++i)
                if (from[i] < 1 && _near[i].Count > 0)
                    k[i] = MathF.Max(from[i], _near[i].Sum(j => from[j]) / _near[i].Count);
        }
        return k;
    }

    /// <summary> Whether skin at this point covers cloth that should be covering it. </summary>
    private bool InFront(int i, Vector3 p, Bvh torn)
    {
        if (torn.Nearest(p, 0.05f) is { } q && Vector3.Dot(q.Normal, _inward[i]) < -0.2f)
        {
            var side = Vector3.Dot(p - q.Point, q.Normal);
            if (side > -_gap / 3 && side >= 0.6f * q.Distance)
                return true;
        }
        return torn.Cast(p, _inward[i], _limit[i]) is { } h && Vector3.Dot(h.Normal, _inward[i]) < -0.25f;
    }

    private static bool Covered(Bvh cloth, Vector3 p, Vector3 d)
    {
        for (var i = 0; i < 8; ++i)
        {
            if (cloth.Cast(p, d) is not { } h)
                return false;
            if (Vector3.Dot(h.Normal, d) > 0)
                return true;
            p = h.Point + d * 1e-4f;
        }
        return true;
    }

    /// <summary> How this has moved near a point, and what moves it, as it was built last. Used for what lies beneath it. </summary>
    /// <returns> Also how much that counts, which fades out away from it. Null if there is nothing near. </returns>
    public (Vector3 Offset, List<(string Bone, float Weight)> Weights, float Share)? MovedAt(Vector3 p, Vector3 normal)
    {
        if (_self.Nearest(p, 0.05f) is not { } h || Vector3.Dot(h.Normal, normal) < 0.2f)
            return null;
        int a = _self.Triangles[3 * h.Triangle], b = _self.Triangles[3 * h.Triangle + 1], c = _self.Triangles[3 * h.Triangle + 2];
        Vector3 pa = _rest[a], pb = _rest[b], pc = _rest[c];
        var area = MathF.Max(Vector3.Cross(pb - pa, pc - pa).Length(), 1e-12f);
        var offset = Vector3.Zero;
        Dictionary<string, float> weights = [];
        foreach (var (i, share) in new[]
                 {
                     (a, Vector3.Cross(pb - h.Point, pc - h.Point).Length() / area),
                     (b, Vector3.Cross(pc - h.Point, pa - h.Point).Length() / area),
                     (c, Vector3.Cross(pa - h.Point, pb - h.Point).Length() / area),
                 })
        {
            offset += _full[i] * _now[i] * share;
            var (m, v) = _source[i];
            var cloth = _clothWeights.TryGetValue(i, out var cw) ? _follow[i] * _now[i] : 0;
            foreach (var w in _meshes[m].Weights(v))
                if (w.Bone < _meshes[m].Bones.Count)
                    weights[_meshes[m].Bones[w.Bone]] = weights.GetValueOrDefault(_meshes[m].Bones[w.Bone]) + w.Weight * (1 - cloth) * share;
            if (cloth > 0)
                foreach (var (bone, w) in cw!)
                    weights[bone] = weights.GetValueOrDefault(bone) + w * cloth * share;
        }
        return (offset, weights.OrderByDescending(w => w.Value).Take(8).Select(w => (w.Key, w.Value)).ToList(), Ease(Math.Clamp((0.05f - h.Distance) / 0.025f, 0, 1)));
    }

    /// <summary> Finished skin meshes for the clothes that are left. </summary>
    /// <param name="above"> A layer that was built already. What lies beneath it moves with it, so that both stay in order. </param>
    /// <param name="whole"> Leave out only what would stick out through clothes that are still there. </param>
    public List<Mesh> Build(Bvh torn, float release, int margin = 2, float clip = 0.03f, bool whole = false, Body? above = null)
    {
        if (whole)
            (margin, clip) = (0, 0.1f);
        var n = _rest.Length;
        var k = _now = Release(torn, release);
        var off = Enumerable.Range(0, n).Select(i => _full[i] * k[i]).ToArray();
        var with = new (List<(string, float)> Weights, float Share)[n];
        if (above != null)
            Parallel.For(0, n, i =>
            {
                if (_free[i] <= 0 || above.MovedAt(_rest[i], _normal[i]) is not { } m)
                    return;
                with[i] = (m.Weights, m.Share * _free[i]);
                off[i] = Vector3.Lerp(off[i], m.Offset, with[i].Share);
            });
        var pos = Enumerable.Range(0, n).Select(i => _rest[i] + off[i]).ToArray();
        var normal = Normals(pos);

        // Faces pointing down close a top at the waist. Skin below them only sticks out.
        List<int> down = [];
        for (var t = 0; _isTop && t < torn.Triangles.Length; t += 3)
        {
            Vector3 a = torn.Points[torn.Triangles[t]], b = torn.Points[torn.Triangles[t + 1]], c = torn.Points[torn.Triangles[t + 2]];
            var x = Vector3.Cross(b - a, c - a);
            if (x.Length() > 1e-12f && x.Y < -0.85f * x.Length())
                down.AddRange([torn.Triangles[t], torn.Triangles[t + 1], torn.Triangles[t + 2]]);
        }
        var hem = down.Count > 0 ? new Bvh(torn.Points, down) : null;

        var seen = new bool[n];
        // Lies right beneath clothes that are still there.
        var under = new bool[n];
        Parallel.For(0, n, i =>
        {
            Vector3 p = pos[i], d = normal[i];
            if (_natural[i])
                seen[i] = true;
            else if (torn.Cast(p + d * 2e-4f, -d, clip) is { } h && Vector3.Dot(h.Normal, d) > 0.2f)
                seen[i] = false;
            else if (whole)
                (seen[i], under[i]) = (true, torn.Cast(p + d * 1e-4f, d, 0.03f) is { } o && Vector3.Dot(o.Normal, d) > 0.2f);
            // The outfit had skin here itself, so it isn't below the end of a top, only below a strap.
            else if (hem != null && _waist[i] && !_shown[i] && hem.Nearest(p, 0.05f) is { } q && q.Distance > 0 && Vector3.Dot(p - q.Point, q.Normal) > 0.9f * q.Distance)
                seen[i] = false;
            else
            {
                var x = Vector3.Normalize(Vector3.Cross(d, MathF.Abs(d.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX));
                var y = Vector3.Cross(d, x);
                seen[i] = !Fan.All(f => Covered(torn, p + d * 1e-4f, x * f.X + y * f.Y + d * f.Z));
            }
        });
        for (var m = 0; m < margin; ++m)
        {
            var from = (bool[])seen.Clone();
            for (var i = 0; i < n; ++i)
                if (from[i])
                    foreach (var j in _near[i])
                        seen[j] = true;
        }

        List<Mesh> ret = [];
        for (var x = 0; x < _meshes.Count; ++x)
        {
            var m = _meshes[x].Clone();
            var map = _map[x];
            var moved = new Vector3[m.Count];
            var done = new bool[m.Count];
            // Weights are changed even where the position stays the same.
            void Follow(int v, int i)
            {
                done[v] = true;
                if (_follow[i] * k[i] > 0.01f && _clothWeights.TryGetValue(i, out var cw))
                    BlendWeights(m, v, cw, _follow[i] * k[i]);
                if (with[i].Share > 0.01f)
                    BlendWeights(m, v, with[i].Weights, with[i].Share);
            }
            var used = new bool[m.Count];
            foreach (var v in m.Tris)
                used[v] = true;
            for (var v = 0; v < m.Count; ++v)
            {
                if (!used[v])
                    continue;
                var i = map[v];
                Follow(v, i);
                if (off[i].LengthSquared() < 1e-12f)
                    continue;
                moved[v] = off[i];
                m.SetPosition(v, m.Position(v) + off[i]);
                var s = Ease(Math.Clamp(off[i].Length() / 0.004f, 0, 1));
                if (s > 0.01f)
                    m.SetNormal(v, Vector3.Normalize(Vector3.Lerp(m.Normal(v), normal[i], s)));
            }
            // Body shapes swap in spare vertices, which have to go wherever the ones they replace went.
            foreach (var list in m.Shapes.Values)
                foreach (var (corner, vertex) in list)
                    if (corner < m.Tris.Count && m.CornerSource[corner] == corner && vertex < m.Count && !done[vertex])
                    {
                        var v = m.Tris[corner];
                        Follow(vertex, map[v]);
                        moved[vertex] = moved[v];
                        m.SetPosition(vertex, m.Position(vertex) + moved[v]);
                    }
            m.Filter(t =>
            {
                int a = map[m.Tris[3 * t]], b = map[m.Tris[3 * t + 1]], c = map[m.Tris[3 * t + 2]];
                // One corner out and the others beneath is a scrap that pokes through.
                return whole && !(seen[a] && seen[b] && seen[c]) ? seen[a] && !under[a] || seen[b] && !under[b] || seen[c] && !under[c] : seen[a] || seen[b] || seen[c];
            });
            if (m.TriCount > 0)
                ret.Add(m);
        }
        return ret;
    }

    internal static void BlendWeights(Mesh m, int v, List<(string Bone, float Weight)> cloth, float s)
    {
        List<(int Bone, float Weight)> add = [];
        foreach (var (name, w) in cloth)
        {
            var b = m.Bones.IndexOf(name);
            if (b < 0)
            {
                // A mesh has room for 64 bones. Without room, the bones both have in common take over.
                if (m.Bones.Count >= 64)
                    continue;
                b = m.Bones.Count;
                m.Bones.Add(name);
            }
            add.Add((b, w));
        }
        var total = add.Sum(a => a.Weight);
        if (total < 0.3f)
            return;
        m.SetWeights(v, m.Weights(v).Select(w => (w.Bone, w.Weight * (1 - s))).Concat(add.Select(a => (a.Bone, a.Weight * s / total))).Where(w => w.Item2 > 0).ToList());
    }
}
