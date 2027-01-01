using System.Numerics;

namespace ClothingDamage.Core;

/// <summary> Tells which skin is covered by something, even where it sticks out through it. </summary>
public sealed class Cover
{
    // Skin this close to an opening stays, because it can be seen from the side.
    private const float Rim = 0.015f, Above = 0.05f, Below = 0.1f;
    private readonly Bvh _surface;
    private readonly PointGrid _rim;

    public Cover(Bvh surface)
    {
        _surface = surface;
        Dictionary<(int, int, int), int> index = [];
        List<Vector3> at = [];
        var map = surface.Points.Select(p =>
        {
            if (!index.TryGetValue(Weld.Key(p), out var i))
            {
                index[Weld.Key(p)] = i = at.Count;
                at.Add(p);
            }
            return i;
        }).ToArray();
        Dictionary<(int, int), int> uses = [];
        for (var t = 0; t < surface.Triangles.Length; t += 3)
            for (var k = 0; k < 3; ++k)
            {
                int a = map[surface.Triangles[t + k]], b = map[surface.Triangles[t + (k + 1) % 3]];
                if (a != b)
                    uses[a < b ? (a, b) : (b, a)] = uses.GetValueOrDefault(a < b ? (a, b) : (b, a)) + 1;
            }
        List<Vector3> rim = [];
        foreach (var ((a, b), n) in uses)
            if (n == 1)
            {
                var steps = Math.Max(1, (int)(Vector3.Distance(at[a], at[b]) / 0.005f));
                for (var i = 0; i <= steps; ++i)
                    rim.Add(Vector3.Lerp(at[a], at[b], i / (float)steps));
            }
        _rim = new PointGrid(rim, Rim);
    }

    public bool Hides(Vector3 p, Vector3 normal)
    {
        // Looking straight out or in, something facing the same way has to be close. An arm beside the chest faces it instead.
        foreach (var d in new[] { normal, -normal })
            if (_surface.Cast(p - d * 1e-4f, d, d == normal ? Above : Below, d == normal ? 1 : -1) is { } h && _rim.Distance(h.Point) > Rim)
                return true;
        return false;
    }
}
