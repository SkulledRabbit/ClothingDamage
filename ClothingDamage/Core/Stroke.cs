using System.Numerics;

namespace ClothingDamage.Core;

/// <summary> Turns lines drawn on the cloth into rips. </summary>
public static class Stroke
{
    private const int Most = 40;

    /// <param name="lines"> One for each separate cut, as points on the cloth with the direction they face. </param>
    /// <param name="radius"> Half the width at the widest part, in metres. </param>
    /// <param name="rough"> How ragged the edges are, from 0 to 1. </param>
    public static Rip? ToRip(RipStyle style, IReadOnlyList<IReadOnlyList<(Vector3 At, Vector3 Normal)>> lines, float radius, float rough, int seed)
    {
        radius = Math.Clamp(radius, 0.0015f, 0.2f);
        List<List<(Vector3, Vector3, float)>> cuts = [];
        foreach (var line in lines)
        {
            var points = Resample(line.Where(p => Good(p.At) && Good(p.Normal) && p.Normal.LengthSquared() > 1e-6f).ToList(), MathF.Max(0.006f, radius * 0.6f));
            if (points.Count == 0)
                continue;
            cuts.Add(points.Select((p, i) => (p.At, p.Normal, points.Count == 1 ? radius : radius * Taper(style, i / (points.Count - 1f)))).ToList());
        }
        return cuts.Count == 0 ? null : new Rip
        {
            Path = cuts[0], More = cuts.Skip(1).ToList(), Rough = 0.8f * Math.Clamp(rough, 0, 1), Seed = seed, Drawn = true,
            Depth = MathF.Max(0.04f, radius * 0.6f), Detail = Math.Clamp(radius * 0.45f, 0.005f, 0.02f),
        };
    }

    private static bool Good(Vector3 v) => float.IsFinite(v.X + v.Y + v.Z);

    /// <summary> Cuts are pointed at both ends, holes are as wide as the brush all along. </summary>
    private static float Taper(RipStyle style, float x)
        => style is RipStyle.Hole ? 1 : MathF.Max(0.15f, MathF.Pow(MathF.Max(0, MathF.Sin(MathF.PI * MathF.Pow(x, 0.85f))), 0.6f));

    private static List<(Vector3 At, Vector3 Normal)> Resample(IReadOnlyList<(Vector3 At, Vector3 Normal)> line, float step)
    {
        if (line.Count == 0)
            return [];
        var length = 0f;
        for (var i = 1; i < line.Count; ++i)
            length += Vector3.Distance(line[i - 1].At, line[i].At);
        var n = Math.Clamp((int)MathF.Ceiling(length / step), 0, Most - 1);
        // Even a short slash needs a middle to be widest at.
        if (n > 0)
            n = Math.Max(n, 2);
        List<(Vector3, Vector3)> r = [(line[0].At, Vector3.Normalize(line[0].Normal))];
        var at = 0;
        var gone = 0f;
        for (var k = 1; k <= n; ++k)
        {
            var goal = length * k / n;
            while (at < line.Count - 2 && gone + Vector3.Distance(line[at].At, line[at + 1].At) < goal)
                gone += Vector3.Distance(line[at].At, line[++at].At);
            var part = Vector3.Distance(line[at].At, line[at + 1].At);
            var x = part > 1e-7f ? Math.Clamp((goal - gone) / part, 0, 1) : 1;
            var normal = Vector3.Lerp(line[at].Normal, line[at + 1].Normal, x);
            r.Add((Vector3.Lerp(line[at].At, line[at + 1].At, x), normal.LengthSquared() > 1e-8f ? Vector3.Normalize(normal) : line[at].Normal));
        }
        return r;
    }
}
