using System.Numerics;

namespace ClothingDamage.Core;

/// <summary> What a piece of gear is cut from: flat parts, and the seams that hold them together. About 100 units tall, with x counted from the middle. </summary>
public sealed class Pattern
{
    public sealed record Part(Vector2[] Edge, int[] Triangles, Vector2 Middle);

    public readonly List<Part> Parts = [];
    public readonly List<Vector2[]> Seams = [];
    /// <summary> Lines that only one part has, so they're on the outside. </summary>
    public readonly List<(Vector2 A, Vector2 B)> Outside = [], Inside = [];
    public Vector2 Low { get; private set; } = new(float.MaxValue);
    public Vector2 High { get; private set; } = new(float.MinValue);

    // Lines have names, so that two parts that are sewn together share exactly the same one. "-" goes along it backwards, and "'" is its mirror image.
    private sealed record Plan(string Lines, string Parts, string Seams);

    private static readonly Plan[] Plans =
    [
        // A hood: a strip over the top, two sides, and a collar.
        new("top=M-8 2 Q0 0 8 2; s=M8 2 Q13 20 10 42; brow=M10 42 Q0 34 -10 42; face=M10 42 Q23 58 13 79; n=M13 79 Q30 84 45 73; back=M45 73 Q48 24 8 2; side=M45 73 L52 94; hem=M52 94 Q26 108 0 106; c=M0 106 L0 88; lip=M0 88 Q8 86 13 79",
            "top s brow -s'; s face n back; s' face' n' back'; n side hem c lip; n' side' hem' c lip'",
            "s; s'; n; n'; c"),
        // A tunic: shoulders, two fronts, sleeves, and a skirt in two halves.
        new("neck=M-14 4 Q0 18 14 4; sh=M14 4 L34 10; y=M0 28 Q22 27 34 10; arm=M34 10 Q25 24 31 42; top=M34 10 Q50 12 56 24; cuff=M56 24 L66 48; hem=M66 48 Q58 56 47 56; under=M47 56 L31 42; side=M31 42 L29 66; w=M0 70 Q16 70 29 66; c=M0 70 L0 28; hip=M29 66 Q39 82 42 100; low=M42 100 Q22 110 0 106; sk=M0 106 L0 70",
            "neck sh -y y' -sh'; y arm side -w c; y' arm' side' -w' c; top cuff hem under -arm; top' cuff' hem' under' -arm'; w hip low sk; w' hip' low' sk",
            "-y' y; c; arm; arm'; -w' w; sk"),
        // A pair of gloves: cuffs, backs, fingers and thumbs.
        new("top=M16 0 Q31 4 47 0; side=M47 0 L42 34; wr=M20 34 Q31 39 42 34; in=M20 34 L16 0; out=M42 34 Q50 52 50 70; kn=M26 74 Q38 67 50 70; palm=M20 34 L19 48; th=M19 48 Q29 58 26 74; tip=M50 70 Q49 97 38 98 Q28 98 26 74; thumb=M26 74 Q10 86 5 72 Q4 58 19 48",
            "top side -wr in; top' side' -wr' in'; wr out -kn -th -palm; wr' out' -kn' -th' -palm'; kn tip; kn' tip'; th thumb; th' thumb'",
            "wr; kn; th; wr'; kn'; th'"),
        // Trousers: a waistband, two legs, and two cuffs.
        new("top=M-27 0 Q0 4 27 0; end=M27 0 L30 13; b=M0 16 Q17 17 30 13; out=M30 13 Q40 42 35 76; k=M10 78 Q23 82 35 76; in=M10 78 Q11 54 0 42; c=M0 42 L0 16; leg=M35 76 L34 102; hem=M34 102 Q23 106 12 103; gap=M12 103 L10 78",
            "top end -b b' -end'; b out -k in c; b' out' -k' in' c; k leg hem gap; k' leg' hem' gap'",
            "-b' b; c; k; k'"),
        // A pair of boots: folds, shafts, feet and soles.
        new("top=M9 0 Q26 5 43 0; a=M43 0 L46 17; f=M7 17 Q26 23 46 17; i=M7 17 L9 0; front=M46 17 Q40 40 42 59; an=M12 59 Q27 65 42 59; heel=M12 59 Q13 36 7 17; toe=M42 59 Q64 70 62 89; so=M10 89 Q36 84 62 89; h=M10 89 L12 59; s1=M62 89 L61 99; s2=M61 99 L10 99; s3=M10 99 L10 89",
            "top a -f i; top' a' -f' i'; f front -an heel; f' front' -an' heel'; an toe -so h; an' toe' -so' h'; so s1 s2 s3; so' s1' s2' s3'",
            "f; an; so; f'; an'; so'"),
    ];

    public Pattern(int slot)
    {
        var plan = Plans[slot];
        var lines = plan.Lines.Split(';', StringSplitOptions.TrimEntries).Select(l => l.Split('=')).ToDictionary(l => l[0], l => Person.Line(l[1], 14).ToArray());
        List<Vector2> Chain(string names)
        {
            var all = new List<Vector2>();
            foreach (var name in names.Split(' '))
            {
                IEnumerable<Vector2> l = lines[name.Trim('-', '\'')];
                if (name.EndsWith('\''))
                    l = l.Select(p => p with { X = -p.X });
                if (name.StartsWith('-'))
                    l = l.Reverse();
                var next = l.ToList();
                // They can be written down in either direction, as long as the ends meet.
                if (all.Count > 0 && Vector2.Distance(all[^1], next[0]) > 0.01f)
                    next.Reverse();
                all.AddRange(all.Count > 0 ? next.Skip(1) : next);
            }
            return all;
        }

        foreach (var names in plan.Parts.Split(';', StringSplitOptions.TrimEntries))
        {
            var edge = Chain(names);
            edge.RemoveAt(edge.Count - 1);
            if (Person.Area(edge) < 0)
                edge.Reverse();
            var low = edge.Aggregate(Vector2.Min);
            var high = edge.Aggregate(Vector2.Max);
            Parts.Add(new Part(edge.ToArray(), Person.Triangles(edge, Enumerable.Range(0, edge.Count).ToList()), (low + high) / 2));
            (Low, High) = (Vector2.Min(Low, low), Vector2.Max(High, high));
        }
        Seams.AddRange(plan.Seams.Split(';', StringSplitOptions.TrimEntries).Select(s => Chain(s).ToArray()));

        static (int, int) Key(Vector2 a, Vector2 b) => ((int)MathF.Round((a.X + b.X) * 50), (int)MathF.Round((a.Y + b.Y) * 50));
        foreach (var same in Parts.SelectMany(p => p.Edge.Select((a, i) => (A: a, B: p.Edge[(i + 1) % p.Edge.Length]))).GroupBy(e => Key(e.A, e.B)))
            (same.Count() > 1 ? Inside : Outside).Add(same.First());
    }
}

/// <summary>
/// Making a destroyed piece again. First the parts are laid out where they belong, then every seam is sewn in one go:
/// the cloth feeds itself while the button is held, and the player steers.
/// </summary>
public sealed class RemakeGame
{
    private const float View = 136, Turn = 45;
    private const int Weak = 35;

    private sealed class Loose(int part)
    {
        public readonly int Part = part;
        public Vector2 At;
        public float Angle;
    }

    private readonly bool _easy;
    private readonly Random _rng;
    private readonly float _phase;
    private readonly List<Loose> _loose;
    private readonly List<List<(float Score, Vector2 Off)>> _sewn = [];
    private readonly List<float> _scores = [];
    private Loose? _held;
    private Vector2 _grip, _size, _camera, _mouse;
    private float _zoom = 1, _time, _along, _pop = 1, _snap = 1, _word = 1;
    private Vector2 _snapped;
    private bool _dealt, _feeding;

    public int Slot { get; }
    public Pattern Pattern { get; }
    public bool Started { get; private set; }
    public bool Finished { get; private set; }
    public bool RanOut { get; private set; }
    public bool Laying => _loose.Count > 0;
    public int Placed => Pattern.Parts.Count - _loose.Count;
    public int Seam => _scores.Count;
    public float Limit => 14 + 5 * Pattern.Parts.Count + 6 * Pattern.Seams.Count;
    public float? Left => _easy ? null : MathF.Max(0, Limit - _time);
    /// <summary> The part in the player's hand is over its place, but turned the wrong way. </summary>
    public bool Twisted { get; private set; }

    public RemakeGame(int slot, bool easy, int seed = 0)
    {
        (Slot, _easy, _rng, _phase) = (slot, easy, new Random(seed), seed % 628 / 100f);
        Pattern = new Pattern(slot);
        _camera = (Pattern.Low + Pattern.High) / 2;
        var order = Enumerable.Range(0, Pattern.Parts.Count).ToArray();
        _rng.Shuffle(order);
        _loose = order.Select(p => new Loose(p)).ToList();
    }

    /// <summary> The average of all seams. Those that weren't sewn count as 0. </summary>
    public float Quality => _scores.Sum() / Pattern.Seams.Count;

    /// <summary> Seams too weak to hold, which come open again as rips. </summary>
    public int Failed => _scores.Count(s => s < Weak) + Pattern.Seams.Count - _scores.Count;

    /// <summary> The last seam, for a word of praise. </summary>
    public (float Score, float Ago)? Last => _scores.Count == 0 ? null : (_scores[^1], _word);

    // ---- Playing ----

    private float Scale => _size.Y / View * _zoom;
    private float Radius => (_easy ? 0.05f : 0.032f) * _size.Y;

    private Vector2 Place(Vector2 p) => _size / 2 + (p - _camera) * Scale;
    private Vector2 Back(Vector2 s) => (s - _size / 2) / Scale + _camera;

    /// <summary> The cloth slips more with every seam. </summary>
    private Vector2 Sway
    {
        get
        {
            if (_easy || Laying || Finished || !_feeding)
                return Vector2.Zero;
            var t = _time + _phase;
            return new Vector2(MathF.Sin(t * 2.1f) + 0.4f * MathF.Sin(t * 3.7f), MathF.Cos(t * 1.7f) + 0.3f * MathF.Sin(t * 3.1f)) * Radius * (0.3f + 0.6f * Seam / Pattern.Seams.Count);
        }
    }

    private static float Length(Vector2[] line)
    {
        var sum = 0f;
        for (var i = 1; i < line.Length; ++i)
            sum += Vector2.Distance(line[i - 1], line[i]);
        return sum;
    }

    private static Vector2 Along(Vector2[] line, float far)
    {
        for (var i = 1; i < line.Length; ++i)
        {
            var part = Vector2.Distance(line[i - 1], line[i]);
            if (far <= part || i == line.Length - 1)
                return Vector2.Lerp(line[i - 1], line[i], part > 0 ? Math.Clamp(far / part, 0, 1) : 0);
            far -= part;
        }
        return line[^1];
    }

    /// <summary> Short seams are looked at more closely. </summary>
    private (Vector2 Middle, float Zoom) Look(int seam)
    {
        var low = Pattern.Seams[seam].Aggregate(Vector2.Min);
        var high = Pattern.Seams[seam].Aggregate(Vector2.Max);
        var span = Vector2.Max(high - low, new Vector2(1));
        return ((low + high) / 2, Math.Clamp(MathF.Min(View * _size.X / MathF.Max(1, _size.Y) * 0.6f / span.X, View * 0.6f / span.Y), 1, 3));
    }

    private int Stitches(int seam) => Math.Max(8, (int)(Length(Pattern.Seams[seam]) * 0.55f));

    /// <summary> Where the needle has to be right now, or null while there is nothing to sew. </summary>
    public Vector2? Target => Laying || Finished ? null : Place(Along(Pattern.Seams[Seam], _along)) + Sway;

    /// <summary> Where a part is, and where it belongs, for whoever wants to help. </summary>
    public (Vector2 At, Vector2 Home, int Turns)? Next
        => _loose.Count == 0 ? null : (Place(_loose[^1].At), Place(Pattern.Parts[_loose[^1].Part].Middle), (int)MathF.Round((360 - _loose[^1].Angle) % 360 / Turn));

    /// <summary> Move on by some time with what the mouse is doing. </summary>
    /// <param name="turn"> Steps to turn the part in hand by. </param>
    public void Step(float seconds, Vector2 size, Vector2 mouse, bool pressed, bool held, int turn)
    {
        seconds = Math.Clamp(seconds, 0, 0.1f);
        (_size, _mouse) = (size, mouse);
        if (size.X <= 0 || size.Y <= 0)
            return;
        if (!_dealt)
            Deal();
        (_pop, _snap, _word) = (_pop + seconds, _snap + seconds, _word + seconds);

        var (middle, zoom) = Laying || Finished ? ((Pattern.Low + Pattern.High) / 2, 1) : Look(Seam);
        var ease = 1 - MathF.Exp(-seconds * 9);
        _camera = Vector2.Lerp(_camera, middle, ease);
        _zoom = float.Lerp(_zoom, zoom, ease);
        if (Finished)
            return;
        // The clock starts with the first part picked up, so there is time to look.
        if (Started)
            _time += seconds;
        if (!_easy && _time >= Limit)
        {
            (Finished, RanOut, _held, _feeding) = (true, true, null, false);
            return;
        }
        if (Laying)
            Lay(pressed, held, turn);
        else
            Feed(seconds, pressed, held);
    }

    /// <summary> Spread the parts out to both sides. </summary>
    private void Deal()
    {
        _dealt = true;
        var wide = View * _size.X / _size.Y;
        var rows = (_loose.Count + 1) / 2;
        for (var i = 0; i < _loose.Count; ++i)
        {
            var x = MathF.Max(20, wide / 2 - 24) * (i % 2 == 0 ? -1 : 1);
            var y = View * ((i / 2 + 0.5f) / rows - 0.5f) * 0.84f;
            _loose[i].At = _camera + new Vector2(x, y) + new Vector2(_rng.NextSingle() - 0.5f, _rng.NextSingle() - 0.5f) * 6;
            _loose[i].Angle = _easy ? 0 : _rng.Next(1, 8) * Turn;
            // All of it has to be on the table.
            var part = Pattern.Parts[_loose[i].Part];
            var reach = part.Edge.Select(p => Vector2.Abs(Rotate(p - part.Middle, _loose[i].Angle))).Aggregate(Vector2.Max) + new Vector2(2);
            var room = Vector2.Max(new Vector2(wide, View) / 2 - reach, Vector2.Zero);
            _loose[i].At = Vector2.Clamp(_loose[i].At, _camera - room, _camera + room);
        }
    }

    private static Vector2 Rotate(Vector2 v, float degrees)
    {
        var (s, c) = MathF.SinCos(degrees * MathF.PI / 180);
        return new Vector2(v.X * c - v.Y * s, v.X * s + v.Y * c);
    }

    private bool Over(Loose l, Vector2 at)
    {
        var part = Pattern.Parts[l.Part];
        var p = Rotate(at - l.At, -l.Angle) + part.Middle;
        var inside = false;
        for (int i = 0, k = part.Edge.Length - 1; i < part.Edge.Length; k = i++)
            if (part.Edge[i].Y > p.Y != part.Edge[k].Y > p.Y && p.X < (part.Edge[k].X - part.Edge[i].X) * (p.Y - part.Edge[i].Y) / (part.Edge[k].Y - part.Edge[i].Y) + part.Edge[i].X)
                inside = !inside;
        return inside;
    }

    private void Lay(bool pressed, bool held, int turn)
    {
        var at = Back(_mouse);
        if (pressed && _loose.FindLast(l => Over(l, at)) is { } up)
        {
            // The one in hand lies on top.
            _loose.Remove(up);
            _loose.Add(up);
            (_held, _grip, Started) = (up, at - up.At, true);
        }
        if (_held is not { } h)
        {
            if (turn != 0 && _loose.FindLast(l => Over(l, at)) is { } under)
            {
                under.Angle = (under.Angle + turn * Turn + 720) % 360;
                Started = true;
            }
            return;
        }
        if (turn != 0)
        {
            h.Angle = (h.Angle + turn * Turn + 720) % 360;
            _grip = Rotate(_grip, turn * Turn);
        }
        var half = new Vector2(View * _size.X / _size.Y, View) / 2;
        h.At = Vector2.Clamp(at - _grip, _camera - half, _camera + half);
        var near = Vector2.Distance(h.At, Pattern.Parts[h.Part].Middle) < (_easy ? 9 : 6);
        var straight = MathF.Abs(MathF.IEEERemainder(h.Angle, 360)) < 1;
        Twisted = near && !straight;
        if (held)
            return;
        (_held, Twisted) = (null, false);
        if (!near || !straight)
            return;
        _loose.Remove(h);
        (_snapped, _snap) = (Pattern.Parts[h.Part].Middle, 0);
        if (_loose.Count == 0)
            _sewn.Add([]);
    }

    private void Feed(float seconds, bool pressed, bool held)
    {
        var line = Pattern.Seams[Seam];
        var length = Length(line);
        if (pressed && Vector2.Distance(_mouse, Target!.Value) < Radius * 1.8f)
            _feeding = true;
        _feeding &= held;
        if (!_feeding)
            return;
        var t = _along / length;
        // Every seam goes faster than the one before, and each picks up speed on the way.
        var speed = (_easy ? 0.15f : 0.22f + 0.13f * Seam / Pattern.Seams.Count) * (0.8f + 0.5f * t) * _size.Y / Scale;
        var stitches = Stitches(Seam);
        var before = (int)(t * stitches);
        _along = MathF.Min(length, _along + speed * seconds);
        var off = _mouse - Target!.Value;
        var far = off.Length() / Radius;
        var score = 100 * (1 - Math.Clamp((far - 0.35f) / 1.5f, 0, 1));
        for (var k = before; k < (_along >= length ? stitches : (int)(_along / length * stitches)); ++k)
        {
            _sewn[^1].Add((score, off * MathF.Min(1, 1.6f / MathF.Max(0.01f, far)) / _size.Y));
            _pop = 0;
        }
        if (_along < length)
            return;
        _scores.Add(_sewn[^1].Average(s => s.Score));
        (_along, _feeding, _word) = (0, false, 0);
        if (_scores.Count == Pattern.Seams.Count)
            Finished = true;
        else
            _sewn.Add([]);
    }

    // ---- Looks ----

    private static readonly Vector4 Table = new(0.13f, 0.16f, 0.17f, 1), Grid = new(1, 1, 1, 0.045f), Chalk = new(0.95f, 0.93f, 0.85f, 1), Thread = new(0.98f, 0.86f, 0.62f, 1), Shadow = new(0, 0, 0, 0.35f);

    public void Draw(IPaint g, Vector2 size, Vector3 cloth, bool over)
    {
        if (!_dealt)
            return;
        static Vector4 C(Vector3 c, float a = 1) => new(Vector3.Clamp(c, Vector3.Zero, Vector3.One), a);
        g.Shape([Vector2.Zero, new(size.X, 0), size, new(0, size.Y)], Table);
        // A cutting mat.
        var corner = Back(Vector2.Zero);
        var end = Back(size);
        for (var x = MathF.Ceiling(corner.X / 10) * 10; x < end.X; x += 10)
            g.Line(new Vector2(Place(new(x, 0)).X, 0), new Vector2(Place(new(x, 0)).X, size.Y), Grid, 1);
        for (var y = MathF.Ceiling(corner.Y / 10) * 10; y < end.Y; y += 10)
            g.Line(new Vector2(0, Place(new(0, y)).Y), new Vector2(size.X, Place(new(0, y)).Y), Grid, 1);

        var thin = MathF.Max(1.5f, size.Y / 300);
        if (Laying || RanOut)
        {
            // Only the outline, so that where the parts go has to be worked out.
            foreach (var (a, b) in Pattern.Outside)
                g.Line(Place(a), Place(b), Chalk with { W = 0.4f }, thin);
            if (_easy)
                foreach (var (a, b) in Pattern.Inside)
                    g.Line(Place(a), Place(b), Chalk with { W = 0.2f }, thin);
        }
        var sway = Sway;
        Vector4 Tint(int part) => C(cloth * ((part % 3) switch { 0 => 1f, 1 => 0.91f, _ => 1.08f }));
        for (var i = 0; i < Pattern.Parts.Count; ++i)
            if (_loose.All(l => l.Part != i))
                Part(i, p => Place(p) + sway, Tint(i), C(cloth * 0.5f));

        for (var s = 0; s < Pattern.Seams.Count && !Laying; ++s)
        {
            var line = Pattern.Seams[s];
            var done = s < _scores.Count;
            var current = s == Seam && !Finished;
            for (var i = 1; i < line.Length; ++i)
                g.Line(Place(line[i - 1]) + sway, Place(line[i]) + sway, C(cloth * 0.22f), done && _scores[s] >= Weak ? thin : 0.9f * Scale);
            if (current)
                Dashes(line, _along, Chalk with { W = 0.85f }, thin * 1.3f);
            if (s >= _sewn.Count)
                continue;
            var n = Stitches(s);
            var length = Length(line);
            var thick = MathF.Max(2, size.Y / 150);
            Vector2 At(int k) => Place(Along(line, (k + 1f) / n * length)) + _sewn[s][k].Off * size.Y / (current ? 1 : Look(s).Zoom) + sway;
            for (var k = 0; k < _sewn[s].Count; ++k)
            {
                var b = At(k);
                var a = Vector2.Lerp(k > 0 ? At(k - 1) : Place(line[0]) + sway, b, 0.28f);
                g.Line(a + new Vector2(1, 2), b + new Vector2(1, 2), Shadow, thick);
                g.Line(a, b, Vector4.Lerp(Thread, SewingGame.Color(_sewn[s][k].Score), 0.75f), thick);
            }
        }

        foreach (var l in _loose)
        {
            var part = Pattern.Parts[l.Part];
            Vector2 To(Vector2 p) => Place(l.At + Rotate(p - part.Middle, l.Angle));
            var lift = new Vector2(l == _held ? 7 : 3, l == _held ? 10 : 4) * size.Y / 600;
            Part(l.Part, p => To(p) + lift, Shadow, null);
            var hot = over && (l == _held || _held == null && l == _loose.FindLast(x => Over(x, Back(_mouse))));
            Part(l.Part, To, Tint(l.Part), hot ? Chalk : C(cloth * 0.5f));
        }
        if (_snap < 0.5f)
            g.Ring(Place(_snapped), size.Y * (0.03f + _snap * 0.16f), new Vector4(0.55f, 0.87f, 0.60f, 1 - _snap * 2), 3);

        if (Target is not { } goal)
            return;
        var r = Radius;
        var pulse = _feeding ? 1 : 1 + 0.12f * MathF.Sin(_word * 7);
        g.Ring(goal, r * pulse, new Vector4(1, 1, 1, _feeding ? 0.9f : 1), _feeding ? 2 : 3);
        g.Dot(goal, r * 0.16f, Chalk);
        if (!over)
            return;
        // The needle comes straight down, with the thread behind it.
        var high = new Vector2(0, size.Y * (_feeding ? 0.10f + 0.02f * MathF.Sin(_time * 45) : 0.13f));
        var w = MathF.Max(2, size.Y * 0.006f);
        var steel = new Vector4(0.86f, 0.88f, 0.93f, 1);
        g.Line(_mouse + new Vector2(4, 5), _mouse - high + new Vector2(4, 5), Shadow, w * 1.6f);
        g.Shape([_mouse, _mouse - high * 0.25f + new Vector2(w, 0), _mouse - high + new Vector2(w, 0), _mouse - high - new Vector2(w, 0), _mouse - high * 0.25f - new Vector2(w, 0)], steel);
        g.Shape([_mouse - high + new Vector2(-w * 2.4f, 0), _mouse - high + new Vector2(w * 2.4f, 0), _mouse - high * 1.5f + new Vector2(w * 2.4f, 0), _mouse - high * 1.5f - new Vector2(w * 2.4f, 0)], steel with { X = 0.55f, Y = 0.56f, Z = 0.62f });

        void Part(int i, Func<Vector2, Vector2> to, Vector4 fill, Vector4? edge)
        {
            var part = Pattern.Parts[i];
            for (var k = 0; k + 2 < part.Triangles.Length; k += 3)
                g.Shape([to(part.Edge[part.Triangles[k]]), to(part.Edge[part.Triangles[k + 1]]), to(part.Edge[part.Triangles[k + 2]])], fill);
            if (edge is not { } color)
                return;
            for (var k = 0; k < part.Edge.Length; ++k)
                g.Line(to(part.Edge[k]), to(part.Edge[(k + 1) % part.Edge.Length]), color, thin);
        }

        void Dashes(Vector2[] line, float from, Vector4 color, float thick)
        {
            var length = Length(line);
            var step = size.Y * 0.022f / Scale;
            for (var at = from; at < length; at += step)
                g.Line(Place(Along(line, at)) + sway, Place(Along(line, MathF.Min(length, at + step * 0.55f))) + sway, color, thick);
        }
    }
}
