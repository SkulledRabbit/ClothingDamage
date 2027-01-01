using System.Numerics;

namespace ClothingDamage.Core;

public enum RipStyle { Hole, Slash, Claw }

/// <summary> How often each style turns up, relative to the others. </summary>
public sealed class RipMix
{
    public int Holes = 40, Slashes = 35, Claws = 25;

    public RipStyle Pick(Random rng)
    {
        var x = rng.Next(Math.Max(1, Holes + Slashes + Claws));
        return x < Holes ? RipStyle.Hole : x < Holes + Slashes ? RipStyle.Slash : Holes + Slashes + Claws == 0 ? RipStyle.Hole : RipStyle.Claw;
    }
}

/// <summary> One ragged hole or slash, or a set of claw marks, stored so it can be re-applied to the untouched model at any time. </summary>
public sealed class Rip
{
    public List<(Vector3 Point, Vector3 Normal, float Radius)> Path = [];
    /// <summary> Further separate cuts, for claw marks. </summary>
    public List<List<(Vector3 Point, Vector3 Normal, float Radius)>> More = [];
    public float Rough = 0.5f, Detail = 0.013f, Depth = 0.04f;
    public int Seed;
    /// <summary> Placed by hand or by another plugin. These don't count towards the number that destroys a piece. </summary>
    public bool Drawn;
    /// <summary> Already paid for with thread, for sewing it up or for making the whole piece again. </summary>
    public bool Threaded, Cut;
}

/// <summary> Signed distance to a rip. Negative means torn away. Growing a rip only ever lowers it. </summary>
public sealed class RipField
{
    private readonly (Vector3 P, Vector3 N, float R)[][] _cuts;
    private readonly float _rough, _detail, _depth;
    private readonly Vector3 _offset, _center;
    public readonly float Reach, Target;

    public RipField(Rip rip, float scale)
    {
        _cuts = rip.More.Prepend(rip.Path).Select(c => c.Select(p => (p.Point, p.Normal, p.Radius * scale)).ToArray()).ToArray();
        var all = _cuts.SelectMany(c => c).ToArray();
        var max = all.Max(p => p.Item3);
        (_rough, _detail) = (rip.Rough, MathF.Max(rip.Detail, 0.003f));
        _depth = rip.Depth * MathF.Max(1, scale);
        _offset = new Vector3(rip.Seed * 3.17f % 97, rip.Seed * 7.31f % 89, rip.Seed * 1.93f % 83);
        Target = Math.Max(0.004f, Math.Min(_detail * 0.7f, max * 0.5f));
        _center = all.Aggregate(Vector3.Zero, (s, p) => s + p.Item1) / all.Length;
        Reach = all.Max(p => Vector3.Distance(p.Item1, _center)) + max * 2 + Target;
    }

    public float At(Vector3 p)
    {
        var far = Vector3.Distance(p, _center) - Reach;
        if (far > 0)
            return far + Target;
        float best = float.MaxValue, radius = 0, height = 0;
        foreach (var cut in _cuts)
        for (var i = 0; i < Math.Max(1, cut.Length - 1); ++i)
        {
            var (a, n, r) = cut[i];
            if (cut.Length > 1)
            {
                var (b, nb, rb) = cut[i + 1];
                var ab = b - a;
                var t = Math.Clamp(Vector3.Dot(p - a, ab) / MathF.Max(ab.LengthSquared(), 1e-12f), 0, 1);
                (a, n, r) = (a + ab * t, Vector3.Lerp(n, nb, t), float.Lerp(r, rb, t));
            }
            var d = p - a;
            var v = d.Length() - r;
            if (v < best)
                (best, radius, height) = (v, r, Vector3.Dot(d, n));
        }
        var q = (p + _offset) / _detail;
        var noise = Math.Clamp(Noise.At(q) + 0.45f * Noise.At(q * 2.3f), -1.2f, 1.2f);
        return MathF.Max(best - _rough * MathF.Min(radius, 0.03f) * noise, MathF.Abs(height) - _depth);
    }
}

/// <summary> The default hash is nearly the same for all edges between neighbouring vertices, which makes lookups crawl. </summary>
file sealed class EdgeHash : IEqualityComparer<ulong>
{
    public static readonly EdgeHash Instance = new();
    public bool Equals(ulong a, ulong b) => a == b;
    public int GetHashCode(ulong e) => (int)(e * 0x9E3779B97F4A7C15 >> 32);
}

/// <summary> Cuts rips into one cloth mesh. </summary>
public sealed class ClothCutter
{
    private readonly Mesh _m;
    private readonly List<Vector3> _pos = [];
    private readonly Dictionary<ulong, List<int>> _edges = new(EdgeHash.Instance);
    private readonly HashSet<ulong> _torn = new(EdgeHash.Instance);
    private readonly HashSet<int> _dead = [];
    private readonly float _sign;
    // Cloth with a lining this close needs no other inside.
    private const float LiningGap = 0.004f;

    /// <summary> Which part of the uncut clothes each triangle came from. </summary>
    public List<int> Island { get; }

    private static ulong Edge(int a, int b) => a < b ? (ulong)a << 32 | (uint)b : (ulong)b << 32 | (uint)a;

    /// <param name="sign"> +1 when triangle winding agrees with the vertex normals, otherwise -1. </param>
    public ClothCutter(Mesh mesh, float sign)
    {
        (_m, _sign) = (mesh, sign);
        for (var v = 0; v < mesh.Count; ++v)
            _pos.Add(mesh.Position(v));
        for (var t = 0; t < mesh.TriCount; ++t)
            Link(t);
        Island = [..new int[mesh.TriCount]];
    }

    private ClothCutter(ClothCutter o)
    {
        (_m, _sign) = (o._m.Clone(), o._sign);
        _pos = [..o._pos];
        _edges = o._edges.ToDictionary(e => e.Key, e => new List<int>(e.Value), EdgeHash.Instance);
        _torn = new HashSet<ulong>(o._torn, EdgeHash.Instance);
        _dead = [..o._dead];
        Island = [..o.Island];
    }

    public Mesh Mesh => _m;
    public ClothCutter Clone() => new(this);

    public int Vertices => _m.Count;
    public bool Wasteful => _dead.Count > 1000 + _m.TriCount / 4;

    /// <summary> Drop removed triangles and the vertices only they used, which would otherwise count towards the game's limit. </summary>
    public void Compact()
    {
        if (_dead.Count == 0)
            return;
        var kept = Island.Where((_, t) => !_dead.Contains(t)).ToList();
        Island.Clear();
        Island.AddRange(kept);
        _m.Filter(t => !_dead.Contains(t));
        _dead.Clear();
        var map = _m.Compact();
        var torn = _torn.Select(e => (A: map[(int)(e >> 32)], B: map[(int)(uint)e])).Where(e => e is { A: >= 0, B: >= 0 }).Select(e => Edge(e.A, e.B)).ToList();
        _torn.Clear();
        _torn.UnionWith(torn);
        var pos = _pos.Where((_, v) => map[v] >= 0).ToList();
        _pos.Clear();
        _pos.AddRange(pos);
        _edges.Clear();
        for (var t = 0; t < _m.TriCount; ++t)
            Link(t);
    }

    private void Link(int t)
    {
        for (var i = 0; i < 3; ++i)
        {
            var e = Edge(_m.Tris[3 * t + i], _m.Tris[3 * t + (i + 1) % 3]);
            if (!_edges.TryGetValue(e, out var l))
                _edges[e] = l = [];
            l.Add(t);
        }
    }

    private void Unlink(int t)
    {
        for (var i = 0; i < 3; ++i)
        {
            var e = Edge(_m.Tris[3 * t + i], _m.Tris[3 * t + (i + 1) % 3]);
            if (_edges.TryGetValue(e, out var l) && l.Remove(t) && l.Count == 0)
                _edges.Remove(e);
        }
    }

    private int Split(int a, int b, float t)
    {
        // Both sides of a texture seam must land on exactly the same point.
        Vector3 pa = _pos[a], pb = _pos[b];
        if ((pa.X, pa.Y, pa.Z).CompareTo((pb.X, pb.Y, pb.Z)) > 0)
            (a, b, t) = (b, a, 1 - t);
        var e = Edge(a, b);
        var tris = _edges[e].ToArray();
        var n = _m.Lerp(a, b, t);
        _pos.Add(_m.Position(n));
        if (_torn.Remove(e))
        {
            _torn.Add(Edge(a, n));
            _torn.Add(Edge(n, b));
        }
        foreach (var id in tris)
        {
            Unlink(id);
            var i = Enumerable.Range(0, 3).First(k => Edge(_m.Tris[3 * id + k], _m.Tris[3 * id + (k + 1) % 3]) == e);
            int j = (i + 1) % 3, z = (i + 2) % 3;
            int y = _m.Tris[3 * id + j], o = _m.Tris[3 * id + z], sy = _m.CornerSource[3 * id + j], so = _m.CornerSource[3 * id + z];
            _m.Tris[3 * id + j] = n;
            _m.CornerSource[3 * id + j] = -1;
            _m.Tris.AddRange([n, y, o]);
            _m.CornerSource.AddRange([-1, sy, so]);
            _m.TriSub.Add(_m.TriSub[id]);
            Island.Add(Island[id]);
            Link(id);
            Link(_m.TriCount - 1);
        }
        return n;
    }

    public void Cut(RipField f)
    {
        var val = new List<float>(_pos.Count);
        float Eval(int v)
        {
            while (val.Count <= v)
                val.Add(float.NaN);
            if (float.IsNaN(val[v]))
            {
                var x = f.At(_pos[v]);
                val[v] = MathF.Abs(x) < f.Target * 0.08f ? 0 : x;
            }
            return val[v];
        }

        // Narrow cuts can cross an edge while both of its ends and its middle are clear of them.
        bool Crosses(int a, int b, float len, bool outside)
        {
            var n = Math.Clamp((int)MathF.Ceiling(len / (f.Target * 0.75f)), 2, 48);
            for (var i = 1; i < n; ++i)
                if (f.At(Vector3.Lerp(_pos[a], _pos[b], i / (float)n)) > 0 != outside)
                    return true;
            return false;
        }

        // Only triangles that could touch the rip matter, including large ones that contain it without a corner nearby.
        List<int> near = [];
        for (var t = 0; t < _m.TriCount; ++t)
        {
            if (_dead.Contains(t))
                continue;
            int a = _m.Tris[3 * t], b = _m.Tris[3 * t + 1], c = _m.Tris[3 * t + 2];
            var longest = MathF.Max(Vector3.Distance(_pos[a], _pos[b]), MathF.Max(Vector3.Distance(_pos[b], _pos[c]), Vector3.Distance(_pos[c], _pos[a])));
            if (MathF.Min(Eval(a), MathF.Min(Eval(b), Eval(c))) <= longest + f.Target)
                near.Add(t);
        }
        if (near.Count == 0)
            return;
        List<ulong> Edges() => near.SelectMany(t => new[] { Edge(_m.Tris[3 * t], _m.Tris[3 * t + 1]), Edge(_m.Tris[3 * t + 1], _m.Tris[3 * t + 2]), Edge(_m.Tris[3 * t + 2], _m.Tris[3 * t]) }).Distinct(EdgeHash.Instance).ToList();

        for (var pass = 0; pass < 14; ++pass)
        {
            List<(float Length, ulong Edge)> todo = [];
            var before = _m.TriCount;
            foreach (var e in Edges())
            {
                int a = (int)(e >> 32), b = (int)(uint)e;
                var len = Vector3.Distance(_pos[a], _pos[b]);
                float fa = Eval(a), fb = Eval(b);
                if (len <= f.Target)
                {
                    // Near the tips a cut is narrower than the usual detail.
                    if (fa > 0 && fb > 0 && len > f.Target * 0.3f && Crosses(a, b, len * 3, true))
                        todo.Add((len, e));
                    continue;
                }
                if (MathF.Min(fa, fb) > len + f.Target)
                    continue;
                var middle = f.At((_pos[a] + _pos[b]) / 2);
                if (fa * fb < 0 || MathF.Abs(middle) < len * 0.3f || middle < len * 0.6f && Crosses(a, b, len, fa > 0))
                    todo.Add((len, e));
            }
            // A cut can also start and end inside one triangle without touching its edges.
            foreach (var id in near)
            {
                int a = _m.Tris[3 * id], b = _m.Tris[3 * id + 1], c = _m.Tris[3 * id + 2];
                if (Eval(a) <= 0 || Eval(b) <= 0 || Eval(c) <= 0 || f.At((_pos[a] + _pos[b] + _pos[c]) / 3) >= 0)
                    continue;
                var (len, e) = new[] { (a, b), (b, c), (c, a) }.Select(x => (Vector3.Distance(_pos[x.Item1], _pos[x.Item2]), Edge(x.Item1, x.Item2))).Max();
                if (len > f.Target * 0.3f)
                    todo.Add((len, e));
            }
            if (todo.Count == 0)
                break;
            foreach (var (_, e) in todo.DistinctBy(x => x.Edge, EdgeHash.Instance).OrderByDescending(x => x.Length).ThenBy(x => x.Edge))
                Split((int)(e >> 32), (int)(uint)e, 0.5f);
            near.AddRange(Enumerable.Range(before, _m.TriCount - before));
        }

        var whole = _m.TriCount;
        foreach (var e in Edges())
        {
            int a = (int)(e >> 32), b = (int)(uint)e;
            float fa = Eval(a), fb = Eval(b);
            if (fa * fb >= 0)
                continue;
            var n = Split(a, b, fa / (fa - fb));
            Eval(n);
            val[n] = 0;
        }

        near.AddRange(Enumerable.Range(whole, _m.TriCount - whole));
        List<int> gone = [];
        foreach (var t in near)
        {
            int a = _m.Tris[3 * t], b = _m.Tris[3 * t + 1], c = _m.Tris[3 * t + 2];
            float x = Eval(a), y = Eval(b), z = Eval(c);
            var inside = f.At((_pos[a] + _pos[b] + _pos[c]) / 3);
            // The second case is a leftover bridge: corners on the edges of a narrow cut, but the triangle itself lies in it.
            if (MathF.Max(x, MathF.Max(y, z)) <= 0 && (MathF.Min(x, MathF.Min(y, z)) < 0 || inside < 0) || inside < -f.Target * 0.15f && MathF.Min(x, MathF.Min(y, z)) >= 0)
                gone.Add(t);
        }
        Kill(gone, true);
    }

    private void Kill(List<int> gone, bool mark)
    {
        var set = gone.ToHashSet();
        if (mark)
            foreach (var t in gone)
                for (var i = 0; i < 3; ++i)
                {
                    var e = Edge(_m.Tris[3 * t + i], _m.Tris[3 * t + (i + 1) % 3]);
                    if (_edges[e].Any(o => !set.Contains(o)))
                        _torn.Add(e);
                }
        foreach (var t in gone)
        {
            Unlink(t);
            _dead.Add(t);
        }
        _torn.RemoveWhere(e => !_edges.ContainsKey(e));
    }

    public Vector3 Point(int v) => _pos[v];
    public Vector3 Corner(int t, int i) => _pos[_m.Tris[3 * t + i]];
    public void Drop(List<int> tris) => Kill(tris, false);

    public IEnumerable<int> Alive => Enumerable.Range(0, _m.TriCount).Where(t => !_dead.Contains(t));

    private float Area(int t)
        => Vector3.Cross(_pos[_m.Tris[3 * t + 1]] - _pos[_m.Tris[3 * t]], _pos[_m.Tris[3 * t + 2]] - _pos[_m.Tris[3 * t]]).Length() / 2;

    public void DropScraps(float minArea)
    {
        var parent = new Dictionary<(int, int, int), (int, int, int)>();
        (int, int, int) Find((int, int, int) k)
        {
            while (parent[k] != k)
                k = parent[k] = parent[parent[k]];
            return k;
        }
        foreach (var t in Alive)
        {
            (int, int, int)? first = null;
            for (var i = 0; i < 3; ++i)
            {
                var k = Weld.Key(_pos[_m.Tris[3 * t + i]]);
                parent.TryAdd(k, k);
                if (first is { } a)
                    parent[Find(k)] = Find(a);
                first ??= k;
            }
        }
        Dictionary<(int, int, int), (float Area, bool Torn, List<int> Tris)> pieces = [];
        foreach (var t in Alive)
        {
            var k = Find(Weld.Key(_pos[_m.Tris[3 * t]]));
            var p = pieces.GetValueOrDefault(k, (0, false, []));
            p.Area += Area(t);
            p.Tris.Add(t);
            for (var i = 0; i < 3; ++i)
                p.Torn |= _torn.Contains(Edge(_m.Tris[3 * t + i], _m.Tris[3 * t + (i + 1) % 3]));
            pieces[k] = p;
        }
        Kill(pieces.Values.Where(p => p.Torn && p.Area < minArea).SelectMany(p => p.Tris).ToList(), false);
    }

    /// <summary> Copy the outer surface, oriented outwards, into shared collision lists. </summary>
    public float Collect(List<Vector3> points, List<int> tris)
    {
        var at = points.Count;
        points.AddRange(_pos);
        var area = 0f;
        foreach (var t in Alive)
        {
            area += Area(t);
            tris.Add(at + _m.Tris[3 * t]);
            tris.Add(at + _m.Tris[3 * t + (_sign > 0 ? 1 : 2)]);
            tris.Add(at + _m.Tris[3 * t + (_sign > 0 ? 2 : 1)]);
        }
        return area;
    }

    /// <summary>
    /// How far behind this cloth the next layer lies, and whether that one faces the other way. Two such layers back to back are
    /// the outside and the sewn-in lining of the same cloth, so they already are each other's inside.
    /// </summary>
    private static (float Room, bool Backed) Behind(Bvh cloth, Vector3 p, Vector3 normal, float most)
    {
        // Layers made of large triangles can cut a little into each other, so look from slightly in front.
        // Those that face the same way start behind it instead, or this layer would find itself.
        const float slack = 5e-4f, self = 5e-5f;
        var back = cloth.Cast(p + normal * slack, -normal, most + slack, 1) is { } b ? MathF.Max(0, b.Distance - slack) : float.MaxValue;
        var same = cloth.Cast(p - normal * self, -normal, most, -1) is { } s ? s.Distance + self : float.MaxValue;
        return back <= same ? (back, back < float.MaxValue) : (same, false);
    }

    /// <summary> Give cuts an inside and a thin rim, then hand the finished mesh back. </summary>
    /// <param name="cloth"> All layers of the piece as they are now. The inside must not come out through any of them. </param>
    public void Finish(float width, float thickness, Bvh cloth)
    {
        _m.Limit = ushort.MaxValue;
        var rim = _torn.Where(e => _edges.TryGetValue(e, out var l) && l.Count == 1).ToList();
        if (rim.Count > 0 && width > 0)
        {
            var verts = rim.SelectMany(e => new[] { (int)(e >> 32), (int)(uint)e }).ToHashSet();
            var grid = new PointGrid(verts.Select(v => _pos[v]), width);
            var band = Alive.Where(t => Enumerable.Range(0, 3).Any(i => _m.Tris[3 * t + i] is var v && (verts.Contains(v) || grid.Distance(_pos[v]) <= width))).ToList();
            Dictionary<(int, int, int), List<Vector3>> dir = [];
            foreach (var v in band.SelectMany(t => new[] { _m.Tris[3 * t], _m.Tris[3 * t + 1], _m.Tris[3 * t + 2] }).Distinct())
            {
                if (!dir.TryGetValue(Weld.Key(_pos[v]), out var l))
                    dir[Weld.Key(_pos[v])] = l = [];
                l.Add(_m.Normal(v));
            }
            Dictionary<int, int> twin = [];
            int Twin(int v)
            {
                if (twin.TryGetValue(v, out var n))
                    return n;
                n = _m.Copy(v);
                // The lining of a hem can share its points with the outside, but goes the other way.
                var own = _m.Normal(v);
                var d = dir[Weld.Key(_pos[v])].Where(x => Vector3.Dot(x, own) > -0.5f).Aggregate(Vector3.Zero, (a, x) => a + x);
                d = d.LengthSquared() > 1e-8f ? Vector3.Normalize(d) : own;
                var p = _pos[v] - d * MathF.Min(thickness, Behind(cloth, _pos[v], d, thickness * 3).Room * 0.4f);
                _m.SetPosition(n, p);
                _m.Flip(n);
                _pos.Add(p);
                return twin[v] = n;
            }
            foreach (var t in band)
            {
                Vector3 a = Corner(t, 0), b = Corner(t, 1), c = Corner(t, 2);
                var normal = Vector3.Cross(b - a, c - a) * _sign;
                if (normal.LengthSquared() > 1e-20f && Behind(cloth, (a + b + c) / 3, Vector3.Normalize(normal), LiningGap).Backed)
                    continue;
                _m.AddTri(Twin(_m.Tris[3 * t]), Twin(_m.Tris[3 * t + 2]), Twin(_m.Tris[3 * t + 1]), _m.TriSub[t]);
            }
            foreach (var e in rim)
            {
                var t = _edges[e][0];
                var i = Enumerable.Range(0, 3).First(k => Edge(_m.Tris[3 * t + k], _m.Tris[3 * t + (k + 1) % 3]) == e);
                int a = _m.Tris[3 * t + i], b = _m.Tris[3 * t + (i + 1) % 3], ta = Twin(a), tb = Twin(b);
                _m.AddTri(b, a, ta, _m.TriSub[t]);
                _m.AddTri(b, ta, tb, _m.TriSub[t]);
            }
        }
        _m.Filter(t => !_dead.Contains(t));
    }
}
