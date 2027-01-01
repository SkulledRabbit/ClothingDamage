using System.Numerics;

namespace ClothingDamage.Core;

/// <summary> Where the picture is seen from. There is no perspective, so a centimetre is the same size everywhere. </summary>
/// <param name="Zoom"> Pixels for each metre. </param>
public readonly record struct Camera(float Yaw, float Pitch, float Zoom, Vector3 Center)
{
    /// <summary> Directions in the world for right, up and towards the viewer. </summary>
    public (Vector3 Right, Vector3 Up, Vector3 Near) Axes
    {
        get
        {
            float sy = MathF.Sin(Yaw), cy = MathF.Cos(Yaw), sp = MathF.Sin(Pitch), cp = MathF.Cos(Pitch);
            return (new Vector3(cy, 0, -sy), new Vector3(-sy * sp, cp, -cy * sp), new Vector3(sy * cp, sp, cy * cp));
        }
    }

    public Vector2 Project(Vector3 p, Vector2 size)
    {
        var (right, up, _) = Axes;
        var d = p - Center;
        return size / 2 + new Vector2(Vector3.Dot(d, right), -Vector3.Dot(d, up)) * Zoom;
    }
}

/// <summary> One piece of gear as it is now, ready to be drawn. </summary>
public sealed class Piece
{
    public required int Slot;
    /// <summary> In the shape the character wears it, and as it is in the gear's own file, which is where rips are placed. </summary>
    public required Vector3[] At, Own, Normal, OwnNormal;
    public required int[] Tris;
    public required bool[] Skin;
    /// <summary> Belongs to the layer beneath. Like skin, it isn't what gets torn. </summary>
    public bool[] Layer = [];
    /// <summary> Makes parts with different materials look a little different. </summary>
    public required float[] Tone;
    /// <summary> Distance from the edge of the nearest rip, and which one that is, for each point. </summary>
    public required float[] Edge;
    public required short[] Nearest;
    /// <summary> How much further the middle of each triangle is from a rip than its corners suggest. </summary>
    public required float[] Bulge;
    public required IReadOnlyList<Rip> Rips;
    /// <summary> The middle of each rip in the picture, and which way it faces. </summary>
    public required (Vector3 At, Vector3 Normal)[] Marks;

    public static Piece Make(int slot, byte[] model, IReadOnlySet<string> hidden, Reshape? fit, IReadOnlyList<Rip> rips, IReadOnlySet<string>? skins = null)
    {
        List<Vector3> at = [], own = [], normal = [], ownNormal = [];
        List<int> tris = [];
        List<bool> skin = [], layer = [];
        List<float> tone = [];
        var tones = new Dictionary<string, float>();
        foreach (var m in Mdl.Read(model).Meshes)
        {
            m.PromotePositions();
            var show = m.Subs.Select(s => !s.Attributes.Any(hidden.Contains)).ToArray();
            var map = new int[m.Count];
            Array.Fill(map, -1);
            var first = own.Count;
            var beneath = m.Material.EndsWith(UnderGear.Mark, StringComparison.OrdinalIgnoreCase);
            var isSkin = beneath || Garment.IsSkin(m, skins);
            if (!tones.TryGetValue(m.Material, out var shade))
                tones[m.Material] = shade = 1 - 0.13f * (tones.Count % 4);
            List<int> used = [];
            for (var t = 0; t < m.TriCount; ++t)
            {
                if (!show[m.TriSub[t]])
                    continue;
                for (var k = 0; k < 3; ++k)
                {
                    var v = m.Tris[3 * t + k];
                    if (map[v] < 0)
                    {
                        map[v] = first + used.Count;
                        used.Add(v);
                        own.Add(m.Position(v));
                        ownNormal.Add(m.Normal(v));
                    }
                    tris.Add(map[v]);
                }
                skin.Add(isSkin);
                layer.Add(beneath);
                tone.Add(shade);
            }
            fit?.Apply(m);
            foreach (var v in used)
            {
                at.Add(m.Position(v));
                normal.Add(m.Normal(v));
            }
        }

        var fields = rips.Select(r => new RipField(r, 1)).ToArray();
        var edge = new float[own.Count];
        var nearest = new short[own.Count];
        Parallel.For(0, own.Count, v =>
        {
            (edge[v], nearest[v]) = (1, -1);
            for (var i = 0; i < fields.Length; ++i)
                if (fields[i].At(own[v]) is var d && d < edge[v])
                    (edge[v], nearest[v]) = (d, (short)i);
        });

        var bulge = new float[skin.Count];
        Parallel.For(0, bulge.Length, t =>
        {
            int a = tris[3 * t], b = tris[3 * t + 1], c = tris[3 * t + 2];
            // Only matters for large ones that reach from one rip to another.
            var mean = (edge[a] + edge[b] + edge[c]) / 3;
            if (fields.Length == 0 || mean > 0.02f || Vector3.DistanceSquared(own[a], own[b]) + Vector3.DistanceSquared(own[b], own[c]) < 1e-4f)
                return;
            var middle = (own[a] + own[b] + own[c]) / 3;
            bulge[t] = Math.Clamp(fields.Min(f => f.At(middle)) - mean, -0.05f, 0.05f);
        });

        var marks = rips.Select(r =>
        {
            var cut = r.More.Count > 0 ? r.More.Prepend(r.Path).ElementAt((r.More.Count + 1) / 2) : r.Path;
            var (p, n, _) = cut[cut.Count / 2];
            var best = -1;
            var far = float.MaxValue;
            for (var v = 0; v < own.Count; ++v)
                if (Vector3.DistanceSquared(own[v], p) is var d && d < far)
                    (best, far) = (v, d);
            return best < 0 ? (p, n) : (p + at[best] - own[best], n);
        }).ToArray();
        return new Piece
        {
            Slot = slot, At = [..at], Own = [..own], Normal = [..normal], OwnNormal = [..ownNormal], Tris = [..tris], Skin = [..skin], Layer = [..layer], Tone = [..tone],
            Edge = edge, Nearest = nearest, Bulge = bulge, Rips = rips, Marks = marks,
        };
    }
}

/// <param name="Rip"> Which of the piece's rips this is on or right beside, or -1. </param>
public readonly record struct Pick(Piece Piece, Vector3 At, Vector3 Own, Vector3 OwnNormal, bool Skin, int Rip);

/// <summary> A finished picture. Remembers what is where, so that it can be clicked. </summary>
public sealed class Frame
{
    public required int Width, Height;
    public required byte[] Pixels;
    public required Camera Camera;
    public required IReadOnlyList<Piece> Pieces;
    private float[] _depth = [];
    private int[] _owner = [];
    private int[] _start = [];

    private static readonly Vector3[] Tints =
        [new(0.62f, 0.52f, 0.72f), new(0.46f, 0.53f, 0.72f), new(0.45f, 0.66f, 0.66f), new(0.58f, 0.60f, 0.70f), new(0.70f, 0.60f, 0.50f)];
    public static readonly Vector3 Flesh = new(0.86f, 0.67f, 0.57f);
    public static Vector3 Tint(int slot) => Tints[slot];
    private static readonly Vector3 Gold = new(1f, 0.78f, 0.36f), Chosen = new(1f, 0.36f, 0.36f);

    /// <param name="highlight"> Mark the edges of rips. </param>
    /// <param name="chosen"> A rip to stand out from the others. </param>
    public static Frame Render(IReadOnlyList<Piece> pieces, Camera camera, int width, int height, bool highlight, Rip? chosen = null)
    {
        var f = new Frame { Width = width, Height = height, Pixels = new byte[width * height * 4], Camera = camera, Pieces = pieces };
        f._depth = new float[width * height];
        f._owner = new int[width * height];
        Array.Fill(f._depth, float.MinValue);
        Array.Fill(f._owner, -1);
        var (right, up, near) = camera.Axes;
        var screens = pieces.Select(p =>
        {
            var s = new Vector3[p.At.Length];
            for (var v = 0; v < s.Length; ++v)
            {
                var d = p.At[v] - camera.Center;
                s[v] = new Vector3(width / 2f + Vector3.Dot(d, right) * camera.Zoom, height / 2f - Vector3.Dot(d, up) * camera.Zoom, Vector3.Dot(d, near));
            }
            return s;
        }).ToArray();
        f._start = new int[pieces.Count + 1];
        for (var i = 0; i < pieces.Count; ++i)
            f._start[i + 1] = f._start[i] + pieces[i].Skin.Length;

        // From above on the left, with a weaker one from the other side so that nothing is lost in the dark.
        Vector3 key = Vector3.Normalize(near + up * 0.8f - right * 0.7f), fill = Vector3.Normalize(near + right * 1.2f - up * 0.2f);
        const int band = 48;
        Parallel.For(0, (height + band - 1) / band, b =>
        {
            int from = b * band, to = Math.Min(height, from + band);
            for (var i = 0; i < pieces.Count; ++i)
                f.Fill(pieces[i], screens[i], f._start[i], from, to);
            for (var y = from; y < to; ++y)
                for (var x = 0; x < width; ++x)
                    f.Shade(x, y, screens, highlight, chosen, key, fill, near);
        });
        return f;
    }

    private void Fill(Piece p, Vector3[] s, int first, int from, int to)
    {
        // Many clothes have a lining in the very same place as the outside. The side that faces the viewer has to win, every time.
        const float behind = 0.003f, same = 5e-5f;
        var near = Camera.Axes.Near;
        for (var t = 0; t < p.Skin.Length; ++t)
        {
            Vector3 a = s[p.Tris[3 * t]], b = s[p.Tris[3 * t + 1]], c = s[p.Tris[3 * t + 2]];
            float top = MathF.Min(a.Y, MathF.Min(b.Y, c.Y)), bottom = MathF.Max(a.Y, MathF.Max(b.Y, c.Y));
            if (!(bottom >= from && top <= to))
                continue;
            var area = (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
            if (MathF.Abs(area) < 1e-6f)
                continue;
            int y0 = Math.Max(from, (int)MathF.Ceiling(top - 0.5f)), y1 = Math.Min(to - 1, (int)MathF.Floor(bottom - 0.5f));
            int x0 = Math.Max(0, (int)MathF.Ceiling(MathF.Min(a.X, MathF.Min(b.X, c.X)) - 0.5f)), x1 = Math.Min(Width - 1, (int)MathF.Floor(MathF.Max(a.X, MathF.Max(b.X, c.X)) - 0.5f));
            var back = Vector3.Dot(p.Normal[p.Tris[3 * t]] + p.Normal[p.Tris[3 * t + 1]] + p.Normal[p.Tris[3 * t + 2]], near) < 0 ? behind : 0;
            float dv = (c.Y - a.Y) / area, dw = -(b.Y - a.Y) / area;
            for (var y = y0; y <= y1; ++y)
            {
                float px = x0 + 0.5f - a.X, py = y + 0.5f - a.Y;
                float v = (px * (c.Y - a.Y) - py * (c.X - a.X)) / area, w = (py * (b.X - a.X) - px * (b.Y - a.Y)) / area;
                for (var x = x0; x <= x1; ++x, v += dv, w += dw)
                {
                    if (v < -1e-4f || w < -1e-4f || v + w > 1.0001f)
                        continue;
                    var z = a.Z + (b.Z - a.Z) * v + (c.Z - a.Z) * w - back;
                    var at = y * Width + x;
                    if (z <= _depth[at] + same)
                        continue;
                    _depth[at] = z;
                    _owner[at] = first + t;
                }
            }
        }
    }

    private (int Piece, int Tri) Owner(int pixel)
    {
        var o = _owner[pixel];
        if (o < 0)
            return (-1, -1);
        var i = 0;
        while (o >= _start[i + 1])
            ++i;
        return (i, o - _start[i]);
    }

    private static Vector3 Shares(Vector2 p, Vector3 a, Vector3 b, Vector3 c)
    {
        var area = (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
        float v = ((p.X - a.X) * (c.Y - a.Y) - (p.Y - a.Y) * (c.X - a.X)) / area, w = ((p.Y - a.Y) * (b.X - a.X) - (p.X - a.X) * (b.Y - a.Y)) / area;
        return new Vector3(1 - v - w, v, w);
    }

    private void Shade(int x, int y, Vector3[][] screens, bool highlight, Rip? chosen, Vector3 key, Vector3 fill, Vector3 near)
    {
        var pixel = y * Width + x;
        var (i, t) = Owner(pixel);
        if (i < 0)
            return;
        var p = Pieces[i];
        int a = p.Tris[3 * t], b = p.Tris[3 * t + 1], c = p.Tris[3 * t + 2];
        var s = Shares(new Vector2(x + 0.5f, y + 0.5f), screens[i][a], screens[i][b], screens[i][c]);
        var n = p.Normal[a] * s.X + p.Normal[b] * s.Y + p.Normal[c] * s.Z;
        n = n.LengthSquared() > 1e-10f ? Vector3.Normalize(n) : near;
        // The far side of cloth, seen through a hole, is darker.
        var back = Vector3.Dot(n, near) < -0.05f;
        if (back)
            n = -n;
        var facing = MathF.Max(0, Vector3.Dot(n, near));
        var light = 0.24f + 0.62f * MathF.Max(0, Vector3.Dot(n, key)) + 0.22f * MathF.Max(0, Vector3.Dot(n, fill));
        var color = (p.Skin[t] ? p.Layer.Length > t && p.Layer[t] ? Vector3.Lerp(Tints[p.Slot], new Vector3(0.93f, 0.9f, 0.8f), 0.6f) : Flesh : Tints[p.Slot] * p.Tone[t]) * (light * (back ? 0.55f : 1));
        color += new Vector3(0.10f, 0.11f, 0.14f) * MathF.Pow(1 - facing, 3);
        // A dark line wherever something lies clearly in front of something else.
        var z = _depth[pixel];
        var step = 0.012f;
        if (x > 0 && z < _depth[pixel - 1] - step || x < Width - 1 && z < _depth[pixel + 1] - step)
            color *= 0.6f;

        if (highlight)
        {
            var edge = p.Edge[a] * s.X + p.Edge[b] * s.Y + p.Edge[c] * s.Z + 27 * s.X * s.Y * s.Z * p.Bulge[t];
            var most = s.X >= s.Y && s.X >= s.Z ? a : s.Y >= s.Z ? b : c;
            if (p.Nearest[most] is >= 0 and var r)
            {
                var mine = chosen != null && ReferenceEquals(p.Rips[r], chosen);
                var wide = mine ? 0.007f : 0.0045f;
                var strong = MathF.Max(MathF.Max(0, 1 - MathF.Abs(edge) / wide), edge < 0 ? mine ? 0.4f : 0.18f : 0);
                color = Vector3.Lerp(color, mine ? Chosen : Gold, MathF.Min(1, strong * 1.1f));
            }
        }
        var o = pixel * 4;
        // Roughly how a screen expects brightness.
        Pixels[o] = Level(color.X);
        Pixels[o + 1] = Level(color.Y);
        Pixels[o + 2] = Level(color.Z);
        Pixels[o + 3] = 255;

        static byte Level(float v) => (byte)(255 * MathF.Pow(Math.Clamp(v, 0, 1), 0.87f));
    }

    /// <summary> What is at a point of the picture, or null for the background. </summary>
    public Pick? At(Vector2 point)
    {
        int x = (int)MathF.Floor(point.X), y = (int)MathF.Floor(point.Y);
        if (x < 0 || y < 0 || x >= Width || y >= Height)
            return null;
        var (i, t) = Owner(y * Width + x);
        if (i < 0)
            return null;
        var p = Pieces[i];
        int a = p.Tris[3 * t], b = p.Tris[3 * t + 1], c = p.Tris[3 * t + 2];
        var size = new Vector2(Width, Height);
        Vector3 Flat(int v) => new(Camera.Project(p.At[v], size), 0);
        var s = Shares(new Vector2(x + 0.5f, y + 0.5f), Flat(a), Flat(b), Flat(c));
        Vector3 Mix(Vector3[] f) => f[a] * s.X + f[b] * s.Y + f[c] * s.Z;
        var edge = p.Edge[a] * s.X + p.Edge[b] * s.Y + p.Edge[c] * s.Z + 27 * s.X * s.Y * s.Z * p.Bulge[t];
        var most = s.X >= s.Y && s.X >= s.Z ? a : s.Y >= s.Z ? b : c;
        var n = Mix(p.OwnNormal);
        n = n.LengthSquared() > 1e-10f ? Vector3.Normalize(n) : Vector3.UnitY;
        return new Pick(p, Mix(p.At), Mix(p.Own), n, p.Skin[t], edge < 0.008f ? p.Nearest[most] : -1);
    }

    /// <summary> The rip at a point. Where one goes all the way through there is nothing to hit, so its middle counts too. </summary>
    public (Piece Piece, int Rip)? RipAt(Vector2 point, float reach)
    {
        if (At(point) is { Rip: >= 0 } hit)
            return (hit.Piece, hit.Rip);
        var near = Camera.Axes.Near;
        (Piece, int)? best = null;
        foreach (var p in Pieces)
            for (var i = 0; i < p.Marks.Length; ++i)
                if (Vector3.Dot(p.Marks[i].Normal, near) > 0 && Vector2.Distance(Camera.Project(p.Marks[i].At, new Vector2(Width, Height)), point) is var d && d < reach)
                    (best, reach) = ((p, i), d);
        return best;
    }

    /// <summary> The box around these pieces, to place the camera. </summary>
    public static (Vector3 Low, Vector3 High)? Bounds(IEnumerable<Piece> pieces)
    {
        Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
        foreach (var p in pieces)
            foreach (var v in p.At)
                (lo, hi) = (Vector3.Min(lo, v), Vector3.Max(hi, v));
        return lo.X <= hi.X ? (lo, hi) : null;
    }
}
