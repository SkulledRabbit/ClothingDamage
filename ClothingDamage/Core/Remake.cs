using System.Numerics;

namespace ClothingDamage.Core;

/// <summary> What a piece of gear is cut from: flat parts, and the seams that hold them together. About 100 units tall, with x counted from the middle. </summary>
public sealed class Pattern
{
    /// <param name="Stripes"> Lines woven into the cloth, which make it easy to see how it lies. </param>
    public sealed record Part(Vector2[] Edge, int[] Triangles, Vector2 Middle, (Vector2 A, Vector2 B)[] Stripes);

    /// <summary> Sewn in one go. It usually runs over several seams, with corners between them. </summary>
    /// <param name="Ends"> How far along each of its seams ends. </param>
    public sealed record Route(Vector2[] Line, float[] Ends)
    {
        public float Length => Ends[^1];
    }

    public readonly List<Part> Parts = [];
    public readonly List<Route> Routes = [];
    public int Seams => Routes.Sum(r => r.Ends.Length);
    /// <summary> Lines that only one part has, so they're on the outside. </summary>
    public readonly List<(Vector2 A, Vector2 B)> Outside = [], Inside = [];
    public Vector2 Low { get; private set; } = new(float.MaxValue);
    public Vector2 High { get; private set; } = new(float.MinValue);

    // Lines have names, so that two parts that are sewn together share exactly the same one. "-" goes along it backwards, and "'" is its mirror image.
    // A route lists its seams with commas between them.
    private sealed record Plan(string Lines, string Parts, string Routes);

    private static readonly Plan[] Plans =
    [
        // A hood: a strip over the top, two sides, and a collar.
        new("top=M-8 2 Q0 0 8 2; s=M8 2 Q13 20 10 42; brow=M10 42 Q0 34 -10 42; face=M10 42 Q23 58 13 79; n=M13 79 Q30 84 45 73; back=M45 73 Q48 24 8 2; side=M45 73 L52 94; hem=M52 94 Q26 108 0 106; c=M0 106 L0 88; lip=M0 88 Q8 86 13 79",
            "top s brow -s'; s face n back; s' face' n' back'; n side hem c lip; n' side' hem' c lip'",
            "s, face, n; s', face', n'; hem', c"),
        // A tunic: shoulders, two fronts, sleeves, and a skirt in two halves.
        new("neck=M-14 4 Q0 18 14 4; sh=M14 4 L34 10; y=M0 28 Q22 27 34 10; arm=M34 10 Q25 24 31 42; top=M34 10 Q50 12 56 24; cuff=M56 24 L66 48; hem=M66 48 Q58 56 47 56; under=M47 56 L31 42; side=M31 42 L29 66; w=M0 70 Q16 70 29 66; c=M0 70 L0 28; hip=M29 66 Q39 82 42 100; low=M42 100 Q22 110 0 106; sk=M0 106 L0 70",
            "neck sh -y y' -sh'; y arm side -w c; y' arm' side' -w' c; top cuff hem under -arm; top' cuff' hem' under' -arm'; w hip low sk; w' hip' low' sk",
            "-arm', -y', y, arm; -w, c; -w', -sk"),
        // A pair of gloves: cuffs, backs, fingers and thumbs.
        new("top=M16 0 Q31 4 47 0; side=M47 0 L42 34; wr=M20 34 Q31 39 42 34; in=M20 34 L16 0; out=M42 34 Q50 52 50 70; kn=M26 74 Q38 67 50 70; palm=M20 34 L19 48; th=M19 48 Q29 58 26 74; tip=M50 70 Q49 97 38 98 Q28 98 26 74; thumb=M26 74 Q10 86 5 72 Q4 58 19 48",
            "top side -wr in; top' side' -wr' in'; wr out -kn -th -palm; wr' out' -kn' -th' -palm'; kn tip; kn' tip'; th thumb; th' thumb'",
            "-wr, palm th, kn; -wr', palm' th', kn'"),
        // Trousers: a waistband, two legs, and two cuffs.
        new("top=M-27 0 Q0 4 27 0; end=M27 0 L30 13; b=M0 16 Q17 17 30 13; out=M30 13 Q40 42 35 76; k=M10 78 Q23 82 35 76; in=M10 78 Q11 54 0 42; c=M0 42 L0 16; leg=M35 76 L34 102; hem=M34 102 Q23 106 12 103; gap=M12 103 L10 78",
            "top end -b b' -end'; b out -k in c; b' out' -k' in' c; k leg hem gap; k' leg' hem' gap'",
            "-k, in, c, b; b', out', -k', in'"),
        // A pair of boots: folds, shafts, feet and soles.
        new("top=M9 0 Q26 5 43 0; a=M43 0 L46 17; f=M7 17 Q26 23 46 17; i=M7 17 L9 0; front=M46 17 Q40 40 42 59; an=M12 59 Q27 65 42 59; heel=M12 59 Q13 36 7 17; toe=M42 59 Q64 70 62 89; so=M10 89 Q36 84 62 89; h=M10 89 L12 59; s1=M62 89 L61 99; s2=M61 99 L10 99; s3=M10 99 L10 89",
            "top a -f i; top' a' -f' i'; f front -an heel; f' front' -an' heel'; an toe -so h; an' toe' -so' h'; so s1 s2 s3; so' s1' s2' s3'",
            "f, front, -an, -h, so; f', front', -an', -h', so'"),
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
            Parts.Add(new Part(edge.ToArray(), Person.Triangles(edge, Enumerable.Range(0, edge.Count).ToList()), (low + high) / 2, Stripes(edge, low, high)));
            (Low, High) = (Vector2.Min(Low, low), Vector2.Max(High, high));
        }
        foreach (var route in plan.Routes.Split(';', StringSplitOptions.TrimEntries))
        {
            var far = 0f;
            var ends = route.Split(',', StringSplitOptions.TrimEntries).Select(s => far += Length(Chain(s))).ToArray();
            Routes.Add(new Route(Chain(route.Replace(",", "")).ToArray(), ends));
        }

        static (int, int) Key(Vector2 a, Vector2 b) => ((int)MathF.Round((a.X + b.X) * 50), (int)MathF.Round((a.Y + b.Y) * 50));
        foreach (var same in Parts.SelectMany(p => p.Edge.Select((a, i) => (A: a, B: p.Edge[(i + 1) % p.Edge.Length]))).GroupBy(e => Key(e.A, e.B)))
            (same.Count() > 1 ? Inside : Outside).Add(same.First());
    }

    public static float Length(IReadOnlyList<Vector2> line)
    {
        var sum = 0f;
        for (var i = 1; i < line.Count; ++i)
            sum += Vector2.Distance(line[i - 1], line[i]);
        return sum;
    }

    private static (Vector2, Vector2)[] Stripes(List<Vector2> edge, Vector2 low, Vector2 high)
    {
        const float apart = 5;
        List<(Vector2, Vector2)> all = [];
        for (var x = MathF.Ceiling(low.X / apart) * apart + 0.013f; x < high.X; x += apart)
        {
            List<float> cross = [];
            for (var i = 0; i < edge.Count; ++i)
            {
                Vector2 a = edge[i], b = edge[(i + 1) % edge.Count];
                if (a.X > x != b.X > x)
                    cross.Add(a.Y + (b.Y - a.Y) * (x - a.X) / (b.X - a.X));
            }
            cross.Sort();
            for (var i = 0; i + 1 < cross.Count; i += 2)
                all.Add((new(x, cross[i]), new(x, cross[i + 1])));
        }
        return all.ToArray();
    }
}

/// <summary> What the player does on the table right now. </summary>
/// <param name="Pressed"> The left button just went down. </param>
/// <param name="Grip"> The right button, which turns the cloth without sewing. </param>
/// <param name="Steps"> Of the mouse wheel, or a right click while laying parts out. </param>
/// <param name="Turn"> Turning with the keyboard, from -1 to 1. </param>
/// <param name="Pedal"> Sewing with the keyboard. </param>
public readonly record struct Hands(Vector2 Mouse, bool Pressed = false, bool Held = false, bool Grip = false, int Steps = 0, float Turn = 0, bool Pedal = false);

/// <summary>
/// Making a destroyed piece again. First the parts are laid out where they belong. Then they are sewn together like on a sewing machine:
/// the needle stays where it is and pulls the cloth through at an even speed, and the player turns the cloth to keep the line beneath the needle.
/// </summary>
public sealed class RemakeGame
{
    private const float View = 136, Close = 72, Turn = 45, Stitch = 1.5f;
    private const int Weak = 35;

    private sealed class Loose(int part)
    {
        public readonly int Part = part;
        public Vector2 At;
        public float Angle;
    }

    /// <summary> How the cloth lies: this point of it is at this place on the table, turned and scaled. </summary>
    private record struct Pose(Vector2 Point, Vector2 Place, float Angle, float Scale);

    private readonly bool _easy, _click;
    private readonly float _tempo, _patience;
    private readonly Random _rng;
    private readonly List<Loose> _loose;
    private readonly List<(Vector2 At, float Score, int Seam)>[] _sewn;
    private Loose? _held;
    private Vector2 _grip, _size, _mouse;
    private Pose _pose, _from;
    private float _time, _snap = 1, _word = 9, _snagged = 9, _move = 1, _speed, _along, _since, _push;
    private Vector2 _snapped;
    private bool _dealt, _running, _ready;

    public int Slot { get; }
    public Pattern Pattern { get; }
    public bool Started { get; private set; }
    public bool Finished { get; private set; }
    public bool RanOut { get; private set; }
    public bool Laying => _loose.Count > 0;
    public int Placed => Pattern.Parts.Count - _loose.Count;
    /// <summary> The route that is being sewn. </summary>
    public int Route { get; private set; }
    public int Snags { get; private set; }
    public float Limit => (16 + 5 * Pattern.Parts.Count + 5 * Pattern.Routes.Count + Pattern.Routes.Sum(r => r.Length) / 11 * 1.9f / _tempo) * _patience;
    public float? Left => _easy ? null : MathF.Max(0, Limit - _time);
    /// <summary> The part in the player's hand is over its place, but turned the wrong way. </summary>
    public bool Twisted { get; private set; }
    /// <summary> The line was lost a moment ago, so this route starts again. </summary>
    public bool Snagged => _snagged < 2.5f;

    /// <param name="click"> Start and stop sewing with a click each, so that no button has to be held. </param>
    /// <param name="speed"> 1 is normal. </param>
    /// <param name="time"> 1 is normal. The time for sewing itself follows the speed. </param>
    public RemakeGame(int slot, bool easy, int seed = 0, bool click = false, float speed = 1, float time = 1)
    {
        (Slot, _easy, _click, _rng) = (slot, easy, click, new Random(seed));
        (_tempo, _patience) = (speed, time);
        Pattern = new Pattern(slot);
        _sewn = Pattern.Routes.Select(_ => new List<(Vector2, float, int)>()).ToArray();
        var order = Enumerable.Range(0, Pattern.Parts.Count).ToArray();
        _rng.Shuffle(order);
        _loose = order.Select(p => new Loose(p)).ToList();
    }

    // ---- How good it is ----

    /// <summary> Every seam counts on its own, and the part of it that wasn't reached counts as 0. </summary>
    private IEnumerable<float> Scores()
    {
        for (var r = 0; r < Pattern.Routes.Count; ++r)
        {
            var route = Pattern.Routes[r];
            var reached = r < Route ? route.Length : r == Route ? _along : 0;
            for (var k = 0; k < route.Ends.Length; ++k)
            {
                var from = k > 0 ? route.Ends[k - 1] : 0;
                yield return Average(_sewn[r].Where(s => s.Seam == k)) * Math.Clamp((reached - from) / (route.Ends[k] - from), 0, 1);
            }
        }
    }

    private static float Average(IEnumerable<(Vector2 At, float Score, int Seam)> stitches) => stitches.Select(s => s.Score).DefaultIfEmpty(0).Average();

    public float Quality => Scores().Average();

    /// <summary> Seams too weak to hold, which come open again as rips. </summary>
    public int Failed => Scores().Count(s => s < Weak);

    /// <summary> How well the current route is going. </summary>
    public float? Now => Laying || Finished || _sewn[Route].Count == 0 ? null : Average(_sewn[Route]);

    /// <summary> The last route, for a word of praise. </summary>
    public (float Score, float Ago)? Last => Route == 0 ? null : (Average(_sewn[Route - 1]), _word);

    // ---- Playing ----

    private static Vector2 Rotate(Vector2 v, float degrees)
    {
        var (s, c) = MathF.SinCos(degrees * MathF.PI / 180);
        return new Vector2(v.X * c - v.Y * s, v.X * s + v.Y * c);
    }

    private Vector2 Place(Vector2 p) => _pose.Place + Rotate(p - _pose.Point, _pose.Angle) * _pose.Scale;
    private Vector2 Back(Vector2 s) => Rotate((s - _pose.Place) / _pose.Scale, -_pose.Angle) + _pose.Point;

    private Pose Whole => new((Pattern.Low + Pattern.High) / 2, _size / 2, 0, _size.Y / View);

    /// <summary> Where the needle comes down. There is more room on the side the cloth comes from. </summary>
    private Vector2 Needle => _size * new Vector2(0.5f, 0.36f);

    /// <summary> A point along a line, and which way the line goes there. </summary>
    private static (Vector2 At, Vector2 Way) Along(Vector2[] line, float far)
    {
        for (var i = 1; i < line.Length; ++i)
        {
            var part = Vector2.Distance(line[i - 1], line[i]);
            if (part > 0 && (far <= part || i == line.Length - 1))
                return (Vector2.Lerp(line[i - 1], line[i], Math.Clamp(far / part, 0, 1)), (line[i] - line[i - 1]) / part);
            far -= part;
        }
        return (line[^1], Vector2.UnitY);
    }

    /// <summary> How a route lies at its start, with the line leading towards the player. </summary>
    private Pose Begin(int route)
    {
        var (at, way) = Along(Pattern.Routes[route].Line, 0);
        return new Pose(at, Needle, 90 - MathF.Atan2(way.Y, way.X) * 180 / MathF.PI, _size.Y / Close);
    }

    /// <summary> How far the cloth would have to turn so that the needle heads for the line some way ahead. </summary>
    public float Bend(float ahead)
    {
        if (Laying || Finished)
            return 0;
        var to = Rotate(Along(Pattern.Routes[Route].Line, _along + ahead).At - _pose.Point, _pose.Angle);
        return to.LengthSquared() < 0.01f ? 0 : MathF.IEEERemainder(90 - MathF.Atan2(to.Y, to.X) * 180 / MathF.PI, 360);
    }

    /// <summary> Ready to sew, so the cloth isn't being moved to the next route. </summary>
    public bool Ready => !Laying && !Finished && _move >= 1;

    /// <summary> Where a part is, and where it belongs, for whoever wants to help. </summary>
    public (Vector2 At, Vector2 Home, int Turns)? Next
        => _loose.Count == 0 ? null : (Place(_loose[^1].At), Place(Pattern.Parts[_loose[^1].Part].Middle), (int)MathF.Round((360 - _loose[^1].Angle) % 360 / Turn));

    /// <summary> Move on by some time. </summary>
    public void Step(float seconds, Vector2 size, Hands hands)
    {
        seconds = Math.Clamp(seconds, 0, 0.1f);
        if (size.X <= 0 || size.Y <= 0)
            return;
        var before = _mouse;
        var resized = size != _size;
        (_size, _mouse) = (size, hands.Mouse);
        (_snap, _word, _snagged, _move) = (_snap + seconds, _word + seconds, _snagged + seconds, _move + seconds * 1.8f);
        if (!_dealt)
        {
            _pose = _from = Whole;
            Deal();
        }

        if (Laying || Finished || _move < 1)
        {
            // Carried over to where it's needed next.
            var goal = Laying || Finished ? Whole : Begin(Route);
            var t = Math.Clamp(_move, 0, 1);
            t = t * t * (3 - 2 * t);
            _pose = new Pose(Vector2.Lerp(_from.Point, goal.Point, t), Vector2.Lerp(_from.Place, goal.Place, t),
                _from.Angle + MathF.IEEERemainder(goal.Angle - _from.Angle, 360) * t, float.Lerp(_from.Scale, goal.Scale, t));
        }
        else if (resized || !_ready)
            _pose = (_ready ? _pose : Begin(Route)) with { Place = Needle, Scale = _size.Y / Close };
        _ready = Ready;

        if (Finished)
            return;
        // The clock starts with the first part picked up, so there is time to look.
        if (Started)
            _time += seconds;
        if (!_easy && _time >= Limit)
        {
            (RanOut, _held) = (true, null);
            End();
            return;
        }
        if (Laying)
            Lay(hands.Pressed, hands.Held, hands.Steps);
        else if (_ready)
            Sew(seconds, hands, _mouse - before);
        else
            _running = false;
    }

    private void Move() => (_from, _move, _running, _speed, _since, _along, _push) = (_pose, 0, false, 0, 0, 0, 0);

    private void End()
    {
        var along = _along;
        Finished = true;
        Move();
        _along = along;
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
            _loose[i].At = _pose.Point + new Vector2(x, y) + new Vector2(_rng.NextSingle() - 0.5f, _rng.NextSingle() - 0.5f) * 6;
            _loose[i].Angle = _easy ? 0 : _rng.Next(1, 8) * Turn;
            // All of it has to be on the table.
            var part = Pattern.Parts[_loose[i].Part];
            var reach = part.Edge.Select(p => Vector2.Abs(Rotate(p - part.Middle, _loose[i].Angle))).Aggregate(Vector2.Max) + new Vector2(2);
            var room = Vector2.Max(new Vector2(wide, View) / 2 - reach, Vector2.Zero);
            _loose[i].At = Vector2.Clamp(_loose[i].At, _pose.Point - room, _pose.Point + room);
        }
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
        h.At = Vector2.Clamp(at - _grip, _pose.Point - half, _pose.Point + half);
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
            Move();
    }

    private void Sew(float seconds, Hands hands, Vector2 moved)
    {
        if (_click)
            _running ^= hands.Pressed;
        else
            _running = hands.Held && (_running || hands.Pressed);
        var sewing = _running || hands.Pedal;

        // Turning: the cloth follows the hand around the needle. Close to the needle it would spin far too easily.
        var turn = 0f;
        if (_running || hands.Grip)
        {
            var arm = _mouse - Needle;
            var least = _size.Y * 0.22f;
            turn += Math.Clamp((arm.X * moved.Y - arm.Y * moved.X) / MathF.Max(arm.LengthSquared(), least * least) * 180 / MathF.PI, -30, 30);
        }
        turn += hands.Steps * 5;
        // Keys start slowly, so that a tap is a small correction.
        _push = hands.Turn == 0 ? 0 : MathF.Min(1, _push + seconds / 0.45f);
        turn += hands.Turn * (25 + 125 * _push) * seconds;
        // Easy helps around the curves, but corners are still up to the player.
        if (_easy && _speed > 0)
            turn += Math.Clamp(Bend(3) * 3, -40, 40) * seconds;
        _pose.Angle = MathF.IEEERemainder(_pose.Angle + turn, 360);

        // Always the same speed, apart from a moment to start and stop.
        var full = (_easy ? 8f : 11f) * _tempo;
        _speed = sewing ? MathF.Min(full, _speed + full * seconds / 0.15f) : MathF.Max(0, _speed - full * seconds / 0.08f);
        if (_speed <= 0)
            return;
        var step = _speed * seconds;
        _pose.Point += Rotate(Vector2.UnitY, -_pose.Angle) * step;
        _since += step;

        // The nearest spot on the line, but only a little ahead, so nothing can be skipped where it comes back close to itself.
        var route = Pattern.Routes[Route];
        var (near, best) = (float.MaxValue, _along);
        for (var s = MathF.Max(0, _along - 1); s <= MathF.Min(route.Length, _along + 5); s += 0.1f)
            if (Vector2.Distance(Along(route.Line, s).At, _pose.Point) is var d && d < near)
                (near, best) = (d, s);
        _along = MathF.Max(_along, best);
        if (near > (_easy ? 11 : 7))
        {
            // Lost it. Unpick everything and start this one over, while the clock goes on.
            ++Snags;
            _sewn[Route].Clear();
            Move();
            _snagged = 0;
            return;
        }
        if (_since >= Stitch)
        {
            _since -= Stitch;
            var score = 100 * (1 - Math.Clamp((near - (_easy ? 1 : 0.5f)) / (_easy ? 5 : 2.8f), 0, 1));
            _sewn[Route].Add((_pose.Point, score, Array.FindIndex(route.Ends, e => _along <= e + 0.01f) is >= 0 and var k ? k : route.Ends.Length - 1));
        }
        var (end, last) = Along(route.Line, route.Length);
        if (_along < route.Length - 1.5f || Vector2.Dot(_pose.Point - end, last) < 0)
            return;
        ++Route;
        _word = 0;
        if (Route == Pattern.Routes.Count)
            End();
        else
            Move();
    }

    // ---- Looks ----

    private static readonly Vector4 Table = new(0.13f, 0.16f, 0.17f, 1), Grid = new(1, 1, 1, 0.045f), Chalk = new(0.95f, 0.93f, 0.85f, 1), Thread = new(0.98f, 0.86f, 0.62f, 1), Shadow = new(0, 0, 0, 0.35f);

    /// <param name="over"> Whether the mouse is on the table. </param>
    public void Draw(IPaint g, Vector2 size, Vector3 cloth, bool over)
    {
        if (!_dealt)
            return;
        static Vector4 C(Vector3 c, float a = 1) => new(Vector3.Clamp(c, Vector3.Zero, Vector3.One), a);
        // A cutting mat. It stays where it is, which shows how the cloth moves.
        g.Shape([Vector2.Zero, new(size.X, 0), size, new(0, size.Y)], Table);
        var apart = size.Y / 14;
        for (var x = size.X / 2 % apart; x < size.X; x += apart)
            g.Line(new Vector2(x, 0), new Vector2(x, size.Y), Grid, 1);
        for (var y = size.Y / 2 % apart; y < size.Y; y += apart)
            g.Line(new Vector2(0, y), new Vector2(size.X, y), Grid, 1);

        var thin = MathF.Max(1.5f, size.Y / 300);
        if (Laying || Finished && _loose.Count > 0)
        {
            // Only the outline, so that where the parts go has to be worked out.
            foreach (var (a, b) in Pattern.Outside)
                g.Line(Place(a), Place(b), Chalk with { W = 0.4f }, thin);
            if (_easy)
                foreach (var (a, b) in Pattern.Inside)
                    g.Line(Place(a), Place(b), Chalk with { W = 0.2f }, thin);
        }
        Vector3 Tint(int part) => cloth * ((part % 3) switch { 0 => 1f, 1 => 0.91f, _ => 1.08f });
        var drop = new Vector2(3, 5) * size.Y / 600;
        for (var i = 0; i < Pattern.Parts.Count && !Laying; ++i)
            Part(i, p => Place(p) + drop, null, null);
        for (var i = 0; i < Pattern.Parts.Count; ++i)
            if (_loose.All(l => l.Part != i))
                Part(i, Place, Tint(i), C(cloth * 0.5f));

        if (_loose.Count == 0)
        {
            foreach (var (a, b) in Pattern.Inside)
                g.Line(Place(a), Place(b), C(cloth * 0.22f), Finished ? thin : 0.45f * _pose.Scale);
            var thick = MathF.Max(2, size.Y / 170);
            for (var r = 0; r < Pattern.Routes.Count; ++r)
            {
                if (r == Route && !Finished)
                    Arrows(Pattern.Routes[r].Line, _along, Pattern.Routes[r].Length);
                else if (r > Route && !Finished)
                    Arrows(Pattern.Routes[r].Line, 0, 0);
                var before = Pattern.Routes[r].Line[0];
                foreach (var (at, score, _) in _sewn[r])
                {
                    Vector2 a = Place(Vector2.Lerp(before, at, 0.25f)), b = Place(at);
                    g.Line(a + new Vector2(1, 2), b + new Vector2(1, 2), Shadow, thick);
                    g.Line(a, b, Vector4.Lerp(Thread, SewingGame.Color(score), 0.75f), thick);
                    before = at;
                }
            }
        }

        foreach (var l in _loose)
        {
            var part = Pattern.Parts[l.Part];
            Vector2 To(Vector2 p) => Place(l.At + Rotate(p - part.Middle, l.Angle));
            var lift = drop * (l == _held ? 2.2f : 1);
            Part(l.Part, p => To(p) + lift, null, null);
            var hot = over && (l == _held || _held == null && l == _loose.FindLast(x => Over(x, Back(_mouse))));
            Part(l.Part, To, Tint(l.Part), hot ? Chalk : C(cloth * 0.5f));
        }
        if (_snap < 0.5f)
            g.Ring(Place(_snapped), size.Y * (0.03f + _snap * 0.16f), new Vector4(0.55f, 0.87f, 0.60f, 1 - _snap * 2), 3);

        if (Laying || Finished)
            return;
        // The foot that holds the cloth down, and the needle that goes up and down in it.
        var n = Needle;
        var u = size.Y / 560;
        var steel = new Vector4(0.80f, 0.82f, 0.87f, 1);
        var dark = new Vector4(0.50f, 0.52f, 0.58f, 1);
        foreach (var side in new[] { -1, 1 })
        {
            g.Line(n + new Vector2(side * 9 + 2, -16 + 3) * u, n + new Vector2(side * 9 + 2, 12 + 3) * u, Shadow, 6 * u);
            g.Line(n + new Vector2(side * 9, -16) * u, n + new Vector2(side * 9, 12) * u, steel, 5 * u);
        }
        g.Line(n + new Vector2(-11, -18) * u, n + new Vector2(11, -18) * u, steel, 7 * u);
        g.Line(n + new Vector2(0, -20) * u, n + new Vector2(0, -74) * u, dark, 8 * u);
        var lifted = _speed > 0 ? 7 + 7 * MathF.Sin(_time * 50) : 12;
        g.Line(n - new Vector2(0, lifted) * u, n - new Vector2(0, lifted + 34) * u, steel, 2.5f * u);
        g.Dot(n, 3 * u, new Vector4(0.93f, 0.33f, 0.33f, 1));
        if (_running && over)
            g.Ring(_mouse, 16 * u, Chalk with { W = 0.5f }, 2);

        void Part(int i, Func<Vector2, Vector2> to, Vector3? tint, Vector4? edge)
        {
            var part = Pattern.Parts[i];
            var fill = tint is { } t ? C(t) : Shadow;
            for (var k = 0; k + 2 < part.Triangles.Length; k += 3)
                g.Shape([to(part.Edge[part.Triangles[k]]), to(part.Edge[part.Triangles[k + 1]]), to(part.Edge[part.Triangles[k + 2]])], fill);
            if (tint is { } c)
                foreach (var (a, b) in part.Stripes)
                    g.Line(to(a), to(b), C(c * 1.14f), thin);
            if (edge is not { } color)
                return;
            for (var k = 0; k < part.Edge.Length; ++k)
                g.Line(to(part.Edge[k]), to(part.Edge[(k + 1) % part.Edge.Length]), color, thin);
        }

        // Where to go and which way, or only a thin line for what comes later.
        void Arrows(Vector2[] line, float from, float length)
        {
            if (length <= 0)
            {
                for (var i = 1; i < line.Length; ++i)
                    g.Line(Place(line[i - 1]), Place(line[i]), Chalk with { W = 0.3f }, thin);
                return;
            }
            for (var at = MathF.Ceiling(from / 1.8f) * 1.8f; at <= length; at += 1.8f)
            {
                var (p, way) = Along(line, at);
                var side = new Vector2(-way.Y, way.X) * 0.85f;
                foreach (var wing in new[] { p - way * 0.9f + side, p - way * 0.9f - side })
                    g.Line(Place(wing), Place(p), new Vector4(0, 0, 0, 0.55f), thin * 3);
                foreach (var wing in new[] { p - way * 0.9f + side, p - way * 0.9f - side })
                    g.Line(Place(wing), Place(p), Chalk, thin * 1.5f);
            }
        }
    }
}
