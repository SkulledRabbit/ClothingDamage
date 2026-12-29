using System.Numerics;

namespace ClothingDamage.Core;

/// <summary>
/// Finds cloth that would fall off: pieces cut free on every side. A sleeve or trouser leg that was cut through stays,
/// because it still goes around the limb.
/// </summary>
public sealed class LooseCloth
{
    // Anything larger is a garment in its own right, not something sewn onto one.
    private const float OrnamentArea = 0.012f, Reach = 0.025f;

    private readonly record struct Triangle(Vector3 A, Vector3 B, Vector3 C)
    {
        public Vector3 Cross => Vector3.Cross(B - A, C - A);
        public Vector3 Middle => (A + B + C) / 3;
    }

    private readonly Dictionary<int, List<Vector3>> _restsOn = [];

    /// <summary> Number the separate parts of the uncut clothes, across all of its meshes. </summary>
    public LooseCloth(ClothCutter[] whole)
    {
        var parts = Parts(whole);
        for (var i = 0; i < parts.Count; ++i)
            foreach (var (mesh, t) in parts[i])
                whole[mesh].Island[t] = i;

        // Buckles, buttons and pockets are often separate parts that only touch the cloth. They have to go when it does.
        var small = parts.Select((p, i) => (Id: i, Tris: p.Select(x => Get(whole, x)).ToList())).Where(p => Area(p.Tris) < OrnamentArea).ToList();
        if (small.Count == 0 || small.Count == parts.Count)
            return;
        var ids = small.Select(s => s.Id).ToHashSet();
        var rest = Surface(whole, ids);
        foreach (var (id, tris) in small)
        {
            var points = tris.SelectMany(t => new[] { t.A, t.B, t.C }).Distinct().ToList();
            var on = points.Select(p => rest.Nearest(p, Reach)).Where(h => h != null).Select(h => h!.Value).ToList();
            if (on.Count == 0 || on.Count < points.Count / 2)
                continue;
            // A bracelet has cloth on the inside all the way round and holds by itself. A buckle is a ring too, but lies on one side.
            var facing = on.Aggregate(Vector3.Zero, (s, h) => s + h.Normal).Length() / on.Count;
            if (facing < 0.5f && GoesAround(tris))
                continue;
            _restsOn[id] = on.Select(h => h.Point).ToList();
        }
    }

    private static Triangle Get(ClothCutter[] all, (int Mesh, int Tri) x) => new(all[x.Mesh].Corner(x.Tri, 0), all[x.Mesh].Corner(x.Tri, 1), all[x.Mesh].Corner(x.Tri, 2));

    private static float Area(List<Triangle> tris) => tris.Sum(t => t.Cross.Length()) / 2;

    private static Bvh Surface(ClothCutter[] all, IReadOnlySet<int> without)
    {
        List<Vector3> p = [];
        List<int> t = [];
        foreach (var c in all)
            foreach (var x in c.Alive)
                if (!without.Contains(c.Island[x]))
                {
                    t.AddRange([p.Count, p.Count + 1, p.Count + 2]);
                    p.AddRange([c.Corner(x, 0), c.Corner(x, 1), c.Corner(x, 2)]);
                }
        return new Bvh(p, t);
    }

    /// <summary> Triangles grouped by what is still connected. Points in the same place count as connected, also between meshes. </summary>
    private static List<List<(int Mesh, int Tri)>> Parts(ClothCutter[] all)
    {
        Dictionary<(int, int, int), int> ids = [];
        List<int> parent = [];
        int Find(int k)
        {
            while (parent[k] != k)
                k = parent[k] = parent[parent[k]];
            return k;
        }
        List<(int Mesh, int Tri, int Point)> tris = [];
        for (var m = 0; m < all.Length; ++m)
        {
            var known = new int[all[m].Vertices];
            int Id(int v)
            {
                if (known[v] > 0)
                    return known[v] - 1;
                var key = Weld.Key(all[m].Point(v));
                if (!ids.TryGetValue(key, out var id))
                {
                    ids[key] = id = parent.Count;
                    parent.Add(id);
                }
                known[v] = id + 1;
                return id;
            }
            foreach (var t in all[m].Alive)
            {
                int a = Id(all[m].Mesh.Tris[3 * t]), b = Id(all[m].Mesh.Tris[3 * t + 1]), c = Id(all[m].Mesh.Tris[3 * t + 2]);
                parent[Find(b)] = Find(a);
                parent[Find(c)] = Find(a);
                tris.Add((m, t, a));
            }
        }
        Dictionary<int, int> index = [];
        List<List<(int, int)>> parts = [];
        foreach (var (m, t, p) in tris)
        {
            var root = Find(p);
            if (!index.TryGetValue(root, out var i))
            {
                index[root] = i = parts.Count;
                parts.Add([]);
            }
            parts[i].Add((m, t));
        }
        return parts;
    }

    /// <summary> Remove everything that has nothing left to hold it. Returns how many pieces fell off. </summary>
    public int Drop(ClothCutter[] all)
    {
        List<List<(int Mesh, int Tri)>> gone = [];
        // The largest part of what used to be one piece is the garment. Anything cut off it needs a hold of its own.
        foreach (var island in Parts(all).GroupBy(p => all[p[0].Mesh].Island[p[0].Tri]))
        {
            var pieces = island.ToList();
            if (pieces.Count == 1)
                continue;
            var sized = pieces.Select(p => (Piece: p, Tris: p.Select(x => Get(all, x)).ToList())).OrderByDescending(p => Area(p.Tris)).ToList();
            gone.AddRange(sized.Skip(1).Where(p => !GoesAround(p.Tris)).Select(p => p.Piece));
        }
        Remove(all, gone);

        if (_restsOn.Count == 0)
            return gone.Count;
        var left = Surface(all, _restsOn.Keys.ToHashSet());
        var bare = _restsOn.Where(r => r.Value.Count(p => left.Nearest(p, 0.002f) != null) < 0.15f * r.Value.Count).Select(r => r.Key).ToHashSet();
        if (bare.Count == 0)
            return gone.Count;
        for (var m = 0; m < all.Length; ++m)
            all[m].Drop(all[m].Alive.Where(t => bare.Contains(all[m].Island[t])).ToList());
        return gone.Count + bare.Count;
    }

    private static void Remove(ClothCutter[] all, List<List<(int Mesh, int Tri)>> gone)
    {
        foreach (var mesh in gone.SelectMany(g => g).GroupBy(x => x.Mesh))
            all[mesh.Key].Drop(mesh.Select(x => x.Tri).ToList());
    }

    private static readonly Vector3[] Axes = Enumerable.Range(0, 90).Select(i =>
    {
        // Evenly spread over half a sphere.
        var y = (i + 0.5f) / 90;
        var (sin, cos) = MathF.SinCos(i * 2.399963f);
        var r = MathF.Sqrt(1 - y * y);
        return new Vector3(r * cos, y, r * sin);
    }).ToArray();

    /// <summary> Whether a piece wraps far enough around something that it can't fall off: about three quarters of the way. </summary>
    private static bool GoesAround(List<Triangle> tris)
    {
        // A sample is plenty to tell the overall shape.
        if (tris.Count > 3000)
            tris = tris.Where((_, i) => i % (tris.Count / 1500) == 0).ToList();
        var area = Area(tris);
        if (area <= 0)
            return false;
        var middle = tris.Aggregate(Vector3.Zero, (s, t) => s + t.Middle * t.Cross.Length()) / (2 * area);
        foreach (var axis in Axes)
        {
            var x = Vector3.Normalize(Vector3.Cross(axis, MathF.Abs(axis.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX));
            var y = Vector3.Cross(axis, x);
            const int bins = 36;
            var facing = new float[bins];
            var placed = new bool[bins];
            var sideways = 0f;
            foreach (var t in tris)
            {
                var c = t.Cross;
                var len = c.Length();
                if (len < 1e-12f)
                    continue;
                // Both the direction it faces and where it sits have to go all the way round. The first alone would let
                // through a flat patch with a lining, and the second alone any flat patch at all.
                foreach (var p in new[] { t.A, t.B, t.C, t.Middle })
                    placed[Bin(p - middle)] = true;
                if (MathF.Abs(Vector3.Dot(c / len, axis)) > 0.7f)
                    continue;
                sideways += len / 2;
                facing[Bin(c)] += len / 2;
            }
            if (sideways > 0.6f * area && Gap(facing.Select(f => f > 0.002f * area).ToArray()) <= 9 && Gap(placed) <= 9)
                return true;

            int Bin(Vector3 v) => (int)((MathF.Atan2(Vector3.Dot(v, y), Vector3.Dot(v, x)) / MathF.Tau + 1) * bins) % bins;
        }
        return false;
    }

    /// <summary> Longest run of empty bins around the circle. </summary>
    private static int Gap(bool[] filled)
    {
        int run = 0, most = 0;
        for (var i = 0; i < 2 * filled.Length; ++i)
        {
            run = filled[i % filled.Length] ? 0 : run + 1;
            most = Math.Max(most, run);
        }
        return Math.Min(most, filled.Length);
    }
}
