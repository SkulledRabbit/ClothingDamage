using System.Globalization;
using System.Numerics;

namespace ClothingDamage.Core;

/// <summary>
/// The figure that shows the condition of gear. It is made of outlines instead of a picture, so it takes up next to no space and is sharp at any size.
/// </summary>
public static class Person
{
    public static readonly Vector2 Size = new(176, 391);

    /// <summary> A flat shape: points on its edge with the direction out of it, where each edge starts and ends, and triangles that fill it. </summary>
    public sealed record Shape(int Slot, Vector2[] Points, Vector2[] Out, (int From, int To)[] Edges, int[] Triangles);

    // Only the right half, with x counted from the middle. M starts an outline, L is a straight line and Q a curve.
    // "=" is half a shape that goes on mirrored, "+" a whole one that is there twice, and "o" cuts a hole into the one before.
    private static readonly (int Slot, string Path)[] Outlines =
    [
        // Hood
        (0, "= M0 4 Q14 8 27 24 Q35.5 33.5 38.5 48 Q41 61 48 72 Q52.5 78 52.5 82 Q51 90.5 36 95.5 L37.2 87.5 Q37.5 80 28 79.5 L26.5 84 Q12 87 0 93.5"),
        (0, "o M0 40 Q12 50 20.5 62.5 Q8 84 0 87.5"),
        // Collar, chest with sleeves, arms, belt, skirt
        (1, "= M0 102 Q1.5 97.5 4.5 96 Q20 92.5 32.5 87 Q31 95 31.5 102.5 Q14 111 0 126"),
        (1, "o M0 105.5 L1.8 110.7 L7 112.5 L1.8 114.3 L0 119.5"),
        (1, "= M0 135.5 Q8 125 23 116 Q36 108 38.5 102 Q55 105 61 121 Q67 135 79.5 147 Q66 159 40 163.5 Q43 148 38 135 Q38 149 35 159 Q33.5 166 39 176 Q38 181 7 183 L0 178"),
        (1, "+ M48 168 Q61 166 69 161 L73 174 Q62 176 52 180.5"),
        (1, "+ M11 188 Q28 187 41 183.5 Q44 190 44.5 196 Q28 200 11 201 L15.5 194.5"),
        (1, "= M0 184.5 L10 195 L0 205.5"),
        (1, "= M0 212.5 L6 206.5 Q25 206 44.5 203 Q52 217 54.5 232.5 Q36 249 8 255.5 Q3 240 0 228"),
        // Cuffs and hands
        (2, "+ M49 188 Q65 179 82 179.5 Q78 196 79 211 Q70 210 60.5 213 Q58 200 49 188"),
        (2, "+ M60 219 Q70 214 81 215.5 Q83 219 80.5 223 Q87 234 83 243 Q77 252 67 248.5 Q62 246 64 239 Q57 241 57.5 234 Q58 227 61 223.5"),
        // Trousers
        (3, "= M0 245 Q4 252 5.5 262 Q30 257 51 243.5 Q54 260 56.5 275 Q54 281 45.5 285.5 L45.5 291 L41.5 294.5 L40 304 Q26 308 13 304 L11 292 L5 288.5 Q4 278 0 266"),
        // Boots
        (4, "+ M7 307.5 Q26 313 46 306 Q48 317 52.5 326.5 Q30 340 3 328 Q6 318 7 307.5"),
        (4, "+ M9 335.5 Q27 341 44 335.5 Q42 344 40.5 352 L42.5 357 L40.5 361 Q42 366 47 369 Q53 374 52 383 Q51 387.5 46 387.5 L15 387.5 Q10 387 10 378 Q12 368 12.5 361 L10.5 356 L12.5 351 Q11 343 9 335.5"),
    ];

    public static readonly Shape[] Shapes = Build();

    /// <summary> The gear slot at a point, or the closest one if it's between two, or null away from the figure. </summary>
    public static int? SlotAt(Vector2 at, float reach = 24)
    {
        (float Distance, int? Slot) best = (reach, null);
        foreach (var s in Shapes)
        {
            for (var i = 0; i < s.Triangles.Length; i += 3)
            {
                Vector2 a = s.Points[s.Triangles[i]], b = s.Points[s.Triangles[i + 1]], c = s.Points[s.Triangles[i + 2]];
                if (Cross(b - a, at - a) >= 0 && Cross(c - b, at - b) >= 0 && Cross(a - c, at - c) >= 0)
                    return s.Slot;
            }
            foreach (var (from, to) in s.Edges)
                for (var i = from; i < to; ++i)
                {
                    Vector2 a = s.Points[i], along = s.Points[i + 1 == to ? from : i + 1] - a;
                    var d = Vector2.Distance(at, a + along * Math.Clamp(Vector2.Dot(at - a, along) / MathF.Max(along.LengthSquared(), 1e-6f), 0, 1));
                    if (d < best.Distance)
                        best = (d, s.Slot);
                }
        }
        return best.Slot;
    }

    private static Shape[] Build()
    {
        var shapes = new List<Shape>();
        for (var i = 0; i < Outlines.Length; ++i)
        {
            var (slot, path) = Outlines[i];
            if (path[0] is 'o')
                continue;
            var whole = Trace(path);
            if (path[0] is '+')
            {
                shapes.Add(Fill(slot, whole, null));
                shapes.Add(Fill(slot, whole.Select(p => p with { X = Size.X - p.X }).ToList(), null));
            }
            else
            {
                shapes.Add(Fill(slot, whole, i + 1 < Outlines.Length && Outlines[i + 1].Path[0] is 'o' ? Trace(Outlines[i + 1].Path) : null));
            }
        }
        return shapes.ToArray();
    }

    private static List<Vector2> Trace(string path)
    {
        var points = Line(path[2..]);
        if (path[0] is not '+')
            points.AddRange(points.Where(p => p.X > 0).Reverse().Select(p => p with { X = -p.X }).ToList());
        if (Vector2.Distance(points[0], points[^1]) < 0.01f)
            points.RemoveAt(points.Count - 1);
        return Round(points.Select(p => p with { X = p.X + Size.X / 2 }).ToList());
    }

    /// <summary> The points along a line that is written down as described above. </summary>
    public static List<Vector2> Line(string path, int steps = 10)
    {
        var parts = path.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var points = new List<Vector2>();
        for (var i = 0; i < parts.Length;)
        {
            var kind = parts[i][0];
            var to = Read(kind);
            if (kind is not 'Q')
            {
                points.Add(to);
                continue;
            }
            Vector2 from = points[^1], bend = to, end = Read(' ');
            for (var s = 1; s <= steps; ++s)
            {
                var t = s / (float)steps;
                points.Add(Vector2.Lerp(Vector2.Lerp(from, bend, t), Vector2.Lerp(bend, end, t), t));
            }

            Vector2 Read(char skip)
            {
                var x = float.Parse(skip is ' ' ? parts[i] : parts[i][1..], CultureInfo.InvariantCulture);
                var y = float.Parse(parts[i + 1], CultureInfo.InvariantCulture);
                i += 2;
                return new Vector2(x, y);
            }
        }
        return points;
    }

    /// <summary> Take the edge off sharp corners. </summary>
    private static List<Vector2> Round(List<Vector2> points)
    {
        var result = new List<Vector2>();
        for (var i = 0; i < points.Count; ++i)
        {
            Vector2 at = points[i], before = points[(i + points.Count - 1) % points.Count] - at, after = points[(i + 1) % points.Count] - at;
            if (Vector2.Dot(Vector2.Normalize(before), Vector2.Normalize(after)) < -0.85f)
            {
                result.Add(at);
                continue;
            }
            Vector2 a = at + Vector2.Normalize(before) * MathF.Min(1.2f, before.Length() * 0.45f), b = at + Vector2.Normalize(after) * MathF.Min(1.2f, after.Length() * 0.45f);
            for (var s = 0; s <= 4; ++s)
                result.Add(Vector2.Lerp(Vector2.Lerp(a, at, s / 4f), Vector2.Lerp(at, b, s / 4f), s / 4f));
        }
        return result;
    }

    private static float Cross(Vector2 a, Vector2 b) => a.X * b.Y - a.Y * b.X;

    public static float Area(IReadOnlyList<Vector2> p) => Enumerable.Range(0, p.Count).Sum(i => Cross(p[i], p[(i + 1) % p.Count])) / 2;

    private static Shape Fill(int slot, List<Vector2> edge, List<Vector2>? hole)
    {
        if (Area(edge) < 0)
            edge.Reverse();
        var points = edge.ToList();
        var order = Enumerable.Range(0, edge.Count).ToList();
        var edges = new List<(int, int)> { (0, edge.Count) };
        if (hole != null)
        {
            if (Area(hole) > 0)
                hole.Reverse();
            points.AddRange(hole);
            edges.Add((edge.Count, points.Count));
            // Join both edges with a cut where they are closest, which makes it a single outline again.
            var (top, inner) = Enumerable.Range(0, edge.Count).SelectMany(i => Enumerable.Range(0, hole.Count).Select(j => (i, j))).MinBy(p => Vector2.DistanceSquared(edge[p.i], hole[p.j]));
            order = [.. order[..(top + 1)], .. Enumerable.Range(0, hole.Count + 1).Select(i => edge.Count + (inner + i) % hole.Count), .. order[top..]];
        }

        var away = new Vector2[points.Count];
        foreach (var (from, to) in edges)
            for (var i = from; i < to; ++i)
            {
                var a = Vector2.Normalize(points[i] - points[i == from ? to - 1 : i - 1]);
                var b = Vector2.Normalize(points[i + 1 == to ? from : i + 1] - points[i]);
                var n = new Vector2(a.Y + b.Y, -a.X - b.X);
                away[i] = n / MathF.Max(0.5f, n.LengthSquared() / 2);
            }

        return new Shape(slot, points.ToArray(), away, edges.ToArray(), Triangles(points, order));
    }

    /// <summary> Fill an outline by cutting off one corner after the other. </summary>
    public static int[] Triangles(List<Vector2> points, List<int> order)
    {
        var triangles = new List<int>();
        while (order.Count > 3)
        {
            var found = -1;
            var best = float.MinValue;
            for (var i = 0; i < order.Count; ++i)
            {
                Vector2 a = points[order[(i + order.Count - 1) % order.Count]], b = points[order[i]], c = points[order[(i + 1) % order.Count]];
                var turn = Cross(b - a, c - b);
                if (turn < 0 || order.Any(o => points[o] is var p && p != a && p != b && p != c && Cross(b - a, p - a) >= 0 && Cross(c - b, p - b) >= 0 && Cross(a - c, p - c) >= 0))
                    continue;
                // Those with the shortest cut first, which avoids long slivers.
                var score = -Vector2.DistanceSquared(a, c);
                if (score > best)
                    (best, found) = (score, i);
            }
            if (found < 0)
                break;
            triangles.AddRange([order[(found + order.Count - 1) % order.Count], order[found], order[(found + 1) % order.Count]]);
            order.RemoveAt(found);
        }
        triangles.AddRange(order.Take(3));
        return triangles.ToArray();
    }
}
