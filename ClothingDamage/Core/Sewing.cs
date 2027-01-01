using System.Numerics;

namespace ClothingDamage.Core;

/// <summary> The few things the sewing game needs to draw itself. </summary>
public interface IPaint
{
    void Shape(ReadOnlySpan<Vector2> convex, Vector4 color);
    void Line(Vector2 a, Vector2 b, Vector4 color, float thick);
    void Dot(Vector2 at, float radius, Vector4 color);
    void Ring(Vector2 at, float radius, Vector4 color, float thick);
}

/// <summary> A rip laid out flat, with the places the needle has to go through. </summary>
public sealed class Seam
{
    /// <summary> A cut from one end to the other: its middle, the way across, and how far it's open to both sides. </summary>
    public sealed record Cut(Vector2[] Middle, Vector2[] Across, float[] Left, float[] Right);

    /// <param name="Along"> How far along its cut this is, from 0 to 1. </param>
    /// <param name="Side"> +1 for the left edge, -1 for the right one. </param>
    public readonly record struct Hole(int Cut, float Along, int Side);

    public readonly List<Cut> Cuts = [];
    public readonly List<Hole> Holes = [];
    public Vector2 Low { get; private set; } = new(float.MaxValue);
    public Vector2 High { get; private set; } = new(float.MinValue);

    public Seam(Rip rip, bool easy)
    {
        var field = new RipField(rip, 1);
        var lines = rip.More.Prepend(rip.Path).ToList();
        var facing = lines.SelectMany(l => l).Aggregate(Vector3.Zero, (s, p) => s + p.Normal);
        facing = facing.LengthSquared() > 1e-6f ? Vector3.Normalize(facing) : Vector3.UnitZ;
        // Lies on its side, so that sewing goes from left to right.
        var longest = lines.MaxBy(l => Vector3.Distance(l[0].Point, l[^1].Point))!;
        var x = longest[^1].Point - longest[0].Point;
        x -= facing * Vector3.Dot(x, facing);
        if (x.LengthSquared() < 1e-6f)
            x = Vector3.Cross(facing, MathF.Abs(facing.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX);
        x = Vector3.Normalize(x);
        var y = Vector3.Cross(facing, x);
        var origin = longest[0].Point;

        foreach (var line in lines)
            if (Lay(field, line, x, y, facing, origin) is { } c)
                Cuts.Add(c);
        if (Cuts.Count == 0)
            // Nothing measurable is left of it, but it should still be possible to close.
            Cuts.Add(new Cut([new(-0.01f, 0), new(0, 0), new(0.01f, 0)], [new(0, 1), new(0, 1), new(0, 1)], [0, 0.002f, 0], [0, 0.002f, 0]));

        // Claw marks are several seams in a row, so each gets fewer stitches.
        var least = Cuts.Count > 1 ? 2 : 4;
        var most = Cuts.Count > 1 ? 4 : 11;
        for (var i = 0; i < Cuts.Count; ++i)
        {
            var c = Cuts[i];
            var length = 0f;
            for (var k = 1; k < c.Middle.Length; ++k)
                length += Vector2.Distance(c.Middle[k - 1], c.Middle[k]);
            var n = Math.Clamp((int)MathF.Round(length / 0.014f), least, most);
            if (easy)
                n = Math.Max(2, (n * 2 + 2) / 3);
            for (var k = 0; k < n; ++k)
                Holes.Add(new Hole(i, (k + 0.5f) / n, k % 2 == 0 ? 1 : -1));
            for (var k = 0; k < c.Middle.Length; ++k)
                foreach (var p in new[] { c.Middle[k] + c.Across[k] * c.Left[k], c.Middle[k] - c.Across[k] * c.Right[k] })
                    (Low, High) = (Vector2.Min(Low, p), Vector2.Max(High, p));
        }
    }

    private static Cut? Lay(RipField field, List<(Vector3 Point, Vector3 Normal, float Radius)> line, Vector3 x, Vector3 y, Vector3 facing, Vector3 origin)
    {
        // The opening goes on a little past the points at both ends.
        var first = line[0];
        var last = line[^1];
        Vector3 Way(Vector3 a, Vector3 b) => (b - a).LengthSquared() > 1e-10f ? Vector3.Normalize(b - a) : x;
        List<(Vector3 P, Vector3 N)> path = [(first.Point - Way(first.Point, line.Count > 1 ? line[1].Point : first.Point + x) * first.Radius * 1.8f, first.Normal)];
        path.AddRange(line.Select(p => (p.Point, p.Normal)));
        path.Add((last.Point + Way(line.Count > 1 ? line[^2].Point : last.Point - x, last.Point) * last.Radius * 1.8f, last.Normal));

        const int n = 64;
        var lengths = new float[path.Count];
        for (var i = 1; i < path.Count; ++i)
            lengths[i] = lengths[i - 1] + Vector3.Distance(path[i - 1].P, path[i].P);
        if (lengths[^1] < 1e-5f)
            return null;
        var widest = line.Max(p => p.Radius) * 2.2f + 0.004f;
        List<(Vector3 P, float L, float R, Vector3 Way)> row = [];
        for (int k = 0, i = 0; k <= n; ++k)
        {
            var goal = lengths[^1] * k / n;
            while (i < path.Count - 2 && lengths[i + 1] < goal)
                ++i;
            var part = lengths[i + 1] - lengths[i];
            var t = part > 1e-7f ? Math.Clamp((goal - lengths[i]) / part, 0, 1) : 0;
            var p = Vector3.Lerp(path[i].P, path[i + 1].P, t);
            var normal = Vector3.Normalize(Vector3.Lerp(path[i].N, path[i + 1].N, t) + facing * 1e-3f);
            // Smoothed over the neighbours, or the edges would fold at every point of the line.
            var way = Way(path[Math.Max(0, i - (t < 0.5f ? 1 : 0))].P, path[Math.Min(path.Count - 1, i + (t < 0.5f ? 1 : 2))].P);
            var side = Vector3.Cross(normal, way);
            side = side.LengthSquared() > 1e-8f ? Vector3.Normalize(side) : y;
            row.Add((p, Open(p, side), Open(p, -side), way));
        }
        var from = row.FindIndex(r => r.L + r.R > 0);
        var to = row.FindLastIndex(r => r.L + r.R > 0);
        if (from < 0 || to - from < 3)
            return null;
        from = Math.Max(0, from - 1);
        to = Math.Min(row.Count - 1, to + 1);
        row = row[from..(to + 1)];

        // Flat, but with the true lengths, so that a cut around an arm isn't squashed.
        var middle = new Vector2[row.Count];
        var across = new Vector2[row.Count];
        Vector2 Flat(Vector3 v) => new(Vector3.Dot(v, x), Vector3.Dot(v, y));
        middle[0] = Flat(row[0].P - origin);
        var heading = Vector2.UnitX;
        for (var k = 0; k < row.Count; ++k)
        {
            if (Flat(row[k].Way) is var w && w.LengthSquared() > 1e-4f)
                heading = Vector2.Normalize(w);
            across[k] = new Vector2(-heading.Y, heading.X);
            if (k > 0)
                middle[k] = middle[k - 1] + heading * Vector3.Distance(row[k - 1].P, row[k].P);
        }
        return new Cut(middle, across, row.Select(r => r.L).ToArray(), row.Select(r => r.R).ToArray());

        float Open(Vector3 p, Vector3 way)
        {
            if (field.At(p) > 0)
                return 0;
            const float step = 0.0015f;
            var d = 0f;
            while (d < widest && field.At(p + way * (d + step)) <= 0)
                d += step;
            return d + step / 2;
        }
    }

    /// <summary> A spot on a cut: its middle, the way across, and how far the edge on one side is. </summary>
    public (Vector2 Middle, Vector2 Across, float Open) Spot(int cut, float along, int side)
    {
        var c = Cuts[cut];
        var f = Math.Clamp(along, 0, 1) * (c.Middle.Length - 1);
        var i = Math.Min((int)f, c.Middle.Length - 2);
        var t = f - i;
        var open = side > 0 ? c.Left : c.Right;
        return (Vector2.Lerp(c.Middle[i], c.Middle[i + 1], t), Vector2.Normalize(Vector2.Lerp(c.Across[i], c.Across[i + 1], t)), float.Lerp(open[i], open[i + 1], t));
    }
}

public enum Grade { Poor, Rough, Good, Flawless }

/// <summary>
/// Sewing one rip closed: put the needle through the marked spots in order, from side to side, while the cloth moves a little.
/// How close each stitch is to its mark decides how well the seam holds.
/// </summary>
public sealed class SewingGame
{
    private readonly bool _easy;
    private readonly List<(float Score, Vector2 Off)> _done = [];
    private readonly float _phase;
    private float _time, _closed, _sting, _pop = 1;
    private Vector2 _size;

    public Rip Rip { get; }
    public int Slot { get; }
    public Seam Seam { get; }
    public int Pricks { get; private set; }
    public int Stitches => Seam.Holes.Count;
    public int Sewn => _done.Count;
    public bool Finished { get; private set; }
    /// <summary> Seconds left, or null if there is no hurry. </summary>
    public float? Left => _easy ? null : MathF.Max(0, Limit - _time);
    public float Limit => 5 + 1.6f * Stitches;
    public bool RanOut { get; private set; }

    public SewingGame(int slot, Rip rip, bool easy, int seed = 0)
    {
        (Slot, Rip, _easy, _phase) = (slot, rip, easy, seed % 628 / 100f);
        Seam = new Seam(rip, easy);
    }

    /// <summary> How good the seam is, from 0 to 100. Stitches that weren't made count as 0. </summary>
    public float Quality => Math.Clamp(_done.Sum(d => d.Score) / Stitches - 5 * Pricks, 0, 100);

    /// <summary> The last stitch, for a word of praise. </summary>
    public (float Score, float Ago)? Last => _done.Count == 0 ? null : (_done[^1].Score, _pop);

    public static Grade GradeOf(float quality) => quality >= 88 ? Grade.Flawless : quality >= 65 ? Grade.Good : quality >= 40 ? Grade.Rough : Grade.Poor;

    /// <summary> What a seam of this quality does to the piece: how much more, or less, it takes to rip it. </summary>
    /// <param name="best"> The most it can gain, in percent. </param>
    /// <param name="worst"> The most it can lose, in percent. </param>
    public static float Bonus(float quality, float best, float worst)
        => (quality >= 45 ? best * Math.Clamp((quality - 45) / 50, 0, 1) : -worst * Math.Clamp((45 - quality) / 45, 0, 1)) / 100;

    // ---- Playing ----

    public void Tick(float seconds)
    {
        seconds = Math.Clamp(seconds, 0, 0.25f);
        _pop += seconds;
        _sting = MathF.Max(0, _sting - seconds * 3);
        _closed += (_done.Count - _closed) * MathF.Min(1, seconds * 9);
        if (Finished)
            return;
        // The clock starts with the first stitch, so there is time to look at it.
        if (_done.Count > 0 || Pricks > 0)
            _time += seconds;
        if (!_easy && _time >= Limit)
            (Finished, RanOut) = (true, true);
    }

    private float Radius => (_easy ? 0.045f : 0.03f) * MathF.Min(_size.X, _size.Y * 1.4f);

    /// <summary> The cloth moves more the further along the seam is. </summary>
    private Vector2 Sway
    {
        get
        {
            if (_easy || Finished)
                return Vector2.Zero;
            var t = _time + _phase;
            return new Vector2(MathF.Sin(t * 1.7f) + 0.4f * MathF.Sin(t * 3.1f), MathF.Cos(t * 1.3f) + 0.3f * MathF.Sin(t * 2.7f))
                * Radius * (0.25f + 0.75f * _done.Count / Stitches);
        }
    }

    private (float Scale, Vector2 Shift) Fit
    {
        get
        {
            var pad = new Vector2(_size.X * 0.10f, _size.Y * 0.2f);
            var span = Vector2.Max(Seam.High - Seam.Low, new Vector2(0.01f));
            var scale = MathF.Min((_size.X - 2 * pad.X) / span.X, (_size.Y - 2 * pad.Y) / span.Y);
            var mid = (Seam.Low + Seam.High) / 2;
            return (scale, _size / 2 - new Vector2(mid.X, -mid.Y) * scale);
        }
    }

    private Vector2 Place(Vector2 p)
    {
        var (scale, shift) = Fit;
        return shift + new Vector2(p.X, -p.Y) * scale + Sway;
    }

    /// <summary> How far a cut is still open somewhere, from 0 to 1. Every stitch pulls it shut behind it. </summary>
    private float Gape(int cut, float along)
    {
        var before = 0;
        var own = 0;
        foreach (var h in Seam.Holes)
            if (h.Cut < cut)
                ++before;
            else if (h.Cut == cut)
                ++own;
        var x = Math.Clamp((_closed - before) - along * (own - 1), 0, 1);
        return 1 - 0.93f * x * x * (3 - 2 * x);
    }

    /// <summary> Where the needle goes through, a little outside the edge. </summary>
    private Vector2 Mark(int i)
    {
        var h = Seam.Holes[i];
        var (middle, across, open) = Seam.Spot(h.Cut, h.Along, h.Side);
        var way = new Vector2(across.X, -across.Y) * h.Side;
        return Place(middle + across * (h.Side * open * Gape(h.Cut, h.Along))) + way * _size.Y * 0.045f;
    }

    /// <summary> Where the next stitch belongs, or null at the end. </summary>
    public Vector2? Target => Finished || _done.Count >= Stitches ? null : Mark(_done.Count);

    /// <summary> Put the needle in. Returns whether that made a stitch. </summary>
    public bool Click(Vector2 at)
    {
        if (Target is not { } goal || _size.X <= 0)
            return false;
        var off = Vector2.Distance(at, goal) / Radius;
        if (off > 1.7f)
        {
            ++Pricks;
            _sting = 1;
            return false;
        }
        _done.Add((100 * (1 - Math.Clamp((off - 0.2f) / 1.5f, 0, 1)), (at - goal) / _size.Y));
        _pop = 0;
        if (_done.Count == Stitches)
            Finished = true;
        return true;
    }

    // ---- Looks ----

    private static readonly Vector4 Thread = new(0.98f, 0.86f, 0.62f, 1), Shadow = new(0.05f, 0.04f, 0.07f, 0.45f), Red = new(0.93f, 0.33f, 0.33f, 1), Green = new(0.55f, 0.87f, 0.60f, 1);

    public static Vector4 Color(float score) => score >= 65 ? Vector4.Lerp(Thread, Green, Math.Clamp((score - 65) / 30, 0, 1)) : Vector4.Lerp(Red, Thread, Math.Clamp(score / 65, 0, 1));

    /// <param name="needle"> Where the mouse is, if it's over the cloth. </param>
    public void Draw(IPaint g, Vector2 size, Vector3 cloth, Vector3 skin, Vector2? needle)
    {
        _size = size;
        static Vector4 C(Vector3 c, float a = 1) => new(Vector3.Clamp(c, Vector3.Zero, Vector3.One), a);
        g.Shape([Vector2.Zero, new(size.X, 0), size, new(0, size.Y)], C(cloth));
        // The weave moves with the cloth, which makes the movement easy to see.
        var sway = Sway;
        var gap = MathF.Max(7, size.Y / 42);
        for (var x = sway.X % gap - gap; x < size.X + gap; x += gap)
            g.Line(new Vector2(Math.Clamp(x, 0, size.X), 0), new Vector2(Math.Clamp(x, 0, size.X), size.Y), C(cloth * 0.9f, 0.7f), 1);
        for (var y = sway.Y % gap - gap; y < size.Y + gap; y += gap)
            g.Line(new Vector2(0, Math.Clamp(y, 0, size.Y)), new Vector2(size.X, Math.Clamp(y, 0, size.Y)), C(cloth * 1.12f, 0.45f), 1);

        for (var i = 0; i < Seam.Cuts.Count; ++i)
            DrawCut(g, i, size, C(cloth * 0.45f), C(cloth * 1.35f), C(skin), C(skin * 0.62f));

        // The thread: across the rip on top, and beneath the cloth from one stitch to the next.
        var thick = MathF.Max(2, size.Y / 130);
        Vector2 Stitch(int k) => Mark(k) + _done[k].Off * size.Y;
        for (var k = 1; k < _done.Count; ++k)
        {
            if (Seam.Holes[k].Cut != Seam.Holes[k - 1].Cut)
                continue;
            Vector2 a = Stitch(k - 1), b = Stitch(k);
            g.Line(a + new Vector2(1.5f, 2.5f), b + new Vector2(1.5f, 2.5f), Shadow, thick * 1.3f);
            g.Line(a, b, Thread, thick);
        }
        for (var k = 0; k < _done.Count; ++k)
        {
            g.Dot(Stitch(k), thick * 1.25f, new Vector4(0.12f, 0.09f, 0.1f, 1));
            g.Dot(Stitch(k), thick * 0.75f, Color(_done[k].Score));
        }

        if (Finished)
            return;
        var r = Radius;
        for (var k = _done.Count; k < Stitches; ++k)
        {
            var at = Mark(k);
            if (k > _done.Count)
            {
                g.Dot(at, r * 0.16f, C(Vector3.One, k == _done.Count + 1 ? 0.6f : 0.25f));
                continue;
            }
            var pulse = 1 + 0.08f * MathF.Sin((_time + _pop) * 6);
            g.Ring(at, r * pulse, new Vector4(1, 1, 1, 0.9f), 2);
            g.Ring(at, r * 0.25f, Thread, 1.5f);
            g.Line(at - new Vector2(r * 0.6f, 0), at + new Vector2(r * 0.6f, 0), C(Vector3.One, 0.45f), 1);
            g.Line(at - new Vector2(0, r * 0.6f), at + new Vector2(0, r * 0.6f), C(Vector3.One, 0.45f), 1);
        }
        if (_done.Count > 0 && _pop < 0.6f)
            g.Ring(Stitch(_done.Count - 1), r * (0.6f + _pop * 2.4f), Color(_done[^1].Score) with { W = 1 - _pop / 0.6f }, 3);

        if (needle is not { } tip)
            return;
        // The needle, and the thread hanging from its eye.
        var way = Vector2.Normalize(new Vector2(0.75f, -1));
        var side = new Vector2(-way.Y, way.X);
        var length = size.Y * 0.17f;
        var eye = tip + way * length;
        if (_done.Count > 0)
        {
            var from = Stitch(_done.Count - 1);
            var sag = new Vector2(0, MathF.Min(size.Y * 0.12f, Vector2.Distance(from, eye) * 0.35f));
            var last = from;
            for (var k = 1; k <= 14; ++k)
            {
                var t = k / 14f;
                var p = Vector2.Lerp(Vector2.Lerp(from, (from + eye) / 2 + sag, t), Vector2.Lerp((from + eye) / 2 + sag, eye, t), t);
                g.Line(last, p, Thread, thick);
                last = p;
            }
        }
        var steel = Vector4.Lerp(new Vector4(0.86f, 0.88f, 0.93f, 1), Red, _sting);
        var w = MathF.Max(2, size.Y * 0.0065f);
        g.Line(tip + new Vector2(3, 4), eye + new Vector2(3, 4), Shadow, w * 1.6f);
        g.Shape([tip, tip + way * length * 0.35f + side * w, eye + side * w, eye - side * w, tip + way * length * 0.35f - side * w], steel);
        g.Dot(eye, w, steel);
        g.Line(eye - way * w * 3, eye - way * w * 0.5f, new Vector4(0.15f, 0.12f, 0.15f, 1), MathF.Max(1, w * 0.6f));
        if (_sting > 0)
            g.Ring(tip, r * (1.4f - _sting * 0.6f), Red with { W = _sting }, 3);
    }

    private void DrawCut(IPaint g, int i, Vector2 size, Vector4 dark, Vector4 light, Vector4 skin, Vector4 deep)
    {
        var c = Seam.Cuts[i];
        var n = c.Middle.Length;
        Span<Vector2> left = stackalloc Vector2[n], right = stackalloc Vector2[n];
        for (var k = 0; k < n; ++k)
        {
            var open = Gape(i, k / (n - 1f));
            left[k] = Place(c.Middle[k] + c.Across[k] * c.Left[k] * open);
            right[k] = Place(c.Middle[k] - c.Across[k] * c.Right[k] * open);
        }
        for (var k = 1; k < n; ++k)
        {
            g.Shape([left[k - 1], left[k], right[k], right[k - 1]], skin);
            // The edge above throws a shadow on what is inside.
            const float cast = 0.3f;
            g.Shape([left[k - 1], left[k], Vector2.Lerp(left[k], right[k], cast), Vector2.Lerp(left[k - 1], right[k - 1], cast)], deep);
        }
        var edge = MathF.Max(1.5f, size.Y / 220);
        for (var k = 1; k < n; ++k)
        {
            g.Line(left[k - 1], left[k], dark, edge * 1.6f);
            g.Line(right[k - 1], right[k], light, edge);
        }
        // Loose fibres.
        for (var k = 1; k < n - 1; k += 2)
        {
            var frayed = MathF.Min(1, Vector2.Distance(left[k], right[k]) / (size.Y * 0.03f));
            if (frayed < 0.25f)
                continue;
            var inwards = Vector2.Normalize(right[k] - left[k]);
            var skew = new Vector2(-inwards.Y, inwards.X) * MathF.Sin(k * 2.7f);
            var far = size.Y * 0.016f * frayed * (0.6f + 0.4f * MathF.Sin(k * 5.1f));
            g.Line(left[k], left[k] + (inwards + skew * 0.6f) * far, dark, 1.2f);
            g.Line(right[k], right[k] - (inwards - skew * 0.5f) * far, light, 1.2f);
        }
    }
}

/// <summary> How well the seams of each piece hold. </summary>
public sealed class Seams
{
    // Older seams stop mattering, so one bad evening isn't held against a piece forever.
    private const int Remembered = 4;
    private readonly Dictionary<(int Slot, uint Gear), List<float>> _all = [];

    public void Add(int slot, uint gear, float bonus)
    {
        if (!_all.TryGetValue((slot, gear), out var l))
            _all[(slot, gear)] = l = [];
        l.Add(Math.Clamp(float.IsFinite(bonus) ? bonus : 0, -0.9f, 5));
        if (l.Count > Remembered)
            l.RemoveAt(0);
    }

    /// <summary> How much damage it takes to rip this piece, compared to normal. </summary>
    public float Strength(int slot, uint gear) => _all.TryGetValue((slot, gear), out var l) ? 1 + l.Average() : 1;

    public void Forget(int slot, uint gear) => _all.Remove((slot, gear));

    /// <summary> Gear that was repaired as a whole has no bad seams left. Good ones stay. </summary>
    public void Repaired(int slot, uint gear)
    {
        if (Strength(slot, gear) < 1)
            Forget(slot, gear);
    }

    public void Repaired()
    {
        foreach (var k in _all.Keys.Where(k => Strength(k.Slot, k.Gear) < 1).ToList())
            _all.Remove(k);
    }

    public void Clear() => _all.Clear();

    public IEnumerable<(int Slot, uint Gear, float[] Bonus)> All => _all.Select(s => (s.Key.Slot, s.Key.Gear, s.Value.ToArray()));

    /// <summary>
    /// How much of the damage counts, so that a piece twice as strong gets half as many rips and the others the usual number.
    /// Goes together with picking pieces by weight divided by strength.
    /// </summary>
    public static float Share(IEnumerable<(float Weight, float Strength)> pieces)
    {
        float all = 0, sum = 0;
        foreach (var (w, s) in pieces)
            (all, sum) = (all + w, sum + w / s);
        return all > 0 ? sum / all : 1;
    }
}
