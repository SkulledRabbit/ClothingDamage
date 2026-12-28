using System.Numerics;

namespace ClothingDamage.Core;

/// <summary> Replaces groups of nearby rips with one larger rip that covers them all. </summary>
public static class RipMerger
{
    private sealed class Group
    {
        public required List<Rip> Rips;
        public Vector3 A, B, Normal;
        public float Radius;
        public float Area => MathF.PI * Radius * Radius + 2 * Radius * Vector3.Distance(A, B);
    }

    /// <param name="plain"> Also turn single rips, such as claw marks, into one simple shape each. </param>
    /// <summary> Merge until at most <paramref name="most"/> rips are left, joining the ones that waste the least cloth first. </summary>
    public static List<Rip> Merge(IReadOnlyList<Rip> rips, int most, bool plain)
    {
        var groups = rips.Select(r => Fit([r])).ToList();
        Dictionary<(Group, Group), Group?> tried = [];
        while (groups.Count > Math.Max(1, most))
        {
            var best = float.MaxValue;
            (Group A, Group B, Group Both)? pick = null;
            for (var i = 0; i < groups.Count; ++i)
                for (var j = i + 1; j < groups.Count; ++j)
                {
                    Group a = groups[i], b = groups[j];
                    // Front and back, or both sides of a sleeve, stay separate.
                    if (Vector3.Dot(a.Normal, b.Normal) < 0.25f)
                        continue;
                    if (!tried.TryGetValue((a, b), out var both))
                        tried[(a, b)] = both = Fit([..a.Rips, ..b.Rips]);
                    var waste = both!.Area - a.Area - b.Area;
                    if (waste < best)
                        (best, pick) = (waste, (a, b, both));
                }
            if (pick is not { } p)
                break;
            groups[groups.IndexOf(p.A)] = p.Both;
            groups.Remove(p.B);
        }
        return groups.Select(g => ToRip(g, plain)).ToList();
    }

    private static IEnumerable<(Vector3 P, Vector3 N, float R)> Points(IEnumerable<Rip> rips)
        => rips.SelectMany(r => r.More.Prepend(r.Path)).SelectMany(c => c).Select(p => (p.Point, p.Normal, p.Radius));

    private static (float Distance, float Height) Off(Vector3 p, Vector3 a, Vector3 b, Vector3 n)
    {
        var ab = b - a;
        var t = Math.Clamp(Vector3.Dot(p - a, ab) / MathF.Max(ab.LengthSquared(), 1e-12f), 0, 1);
        var d = p - (a + ab * t);
        return (d.Length(), MathF.Abs(Vector3.Dot(d, n)));
    }

    /// <summary> The rounded strip that covers all points of these rips. </summary>
    private static Group Fit(List<Rip> rips)
    {
        var pts = Points(rips).ToList();
        var mid = pts.Aggregate(Vector3.Zero, (s, p) => s + p.P) / pts.Count;
        var normal = pts.Aggregate(Vector3.Zero, (s, p) => s + p.N);
        normal = normal.LengthSquared() > 1e-8f ? Vector3.Normalize(normal) : pts[0].N;
        // Longest direction, found by repeatedly applying the spread of the points.
        var axis = pts.MaxBy(p => Vector3.DistanceSquared(p.P, mid)).P - mid;
        for (var i = 0; i < 12 && axis.LengthSquared() > 1e-12f; ++i)
        {
            axis = Vector3.Normalize(axis);
            axis = pts.Aggregate(Vector3.Zero, (s, p) => s + (p.P - mid) * Vector3.Dot(p.P - mid, axis));
        }
        axis = axis.LengthSquared() > 1e-16f ? Vector3.Normalize(axis) : Vector3.Zero;
        Group? best = null;
        // Rounded ends reach past the strip, so a shorter strip is often tighter.
        foreach (var part in new[] { 1f, 0.7f, 0.4f, 0f })
        {
            float lo = pts.Min(p => Vector3.Dot(p.P - mid, axis)) * part, hi = pts.Max(p => Vector3.Dot(p.P - mid, axis)) * part;
            var g = new Group { Rips = rips, Normal = normal, A = mid + axis * lo, B = mid + axis * hi };
            g.Radius = pts.Max(p => Off(p.P, g.A, g.B, normal).Distance + p.R);
            if (best == null || g.Area < best.Area)
                best = g;
        }
        return best!;
    }

    private static Rip ToRip(Group g, bool plain)
    {
        if (g.Rips.Count == 1 && !plain)
            return g.Rips[0];
        const float rough = 0.3f;
        // The ragged outline can cut in by this much, and nothing may grow back.
        var radius = g.Radius + rough * MathF.Min(g.Radius, 0.03f) * 1.2f;
        return new Rip
        {
            Seed = g.Rips[0].Seed, Rough = rough, Detail = plain ? 0.035f : 0.02f,
            Depth = Points(g.Rips).Max(p => Off(p.P, g.A, g.B, g.Normal).Height) + g.Rips.Max(r => r.Depth),
            Path = Vector3.Distance(g.A, g.B) < 0.005f ? [(g.A, g.Normal, radius)] : [(g.A, g.Normal, radius), (g.B, g.Normal, radius)],
        };
    }
}
