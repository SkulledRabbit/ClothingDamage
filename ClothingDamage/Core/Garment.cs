using System.Numerics;
using System.Text.RegularExpressions;

namespace ClothingDamage.Core;

public sealed class TearSettings
{
    public float LiningWidth = 0.04f, Thickness = 0.001f, ScrapArea = 3e-4f, Release = 0.5f, FitReach = 0.05f;
}

/// <summary>
/// A bare body model. With <paramref name="Hidden"/> set, it belongs to another slot, and only the parts are used that the
/// game hides because of this gear, or that this gear brings itself.
/// </summary>
public sealed record BodySource(byte[] Data, IReadOnlySet<string>? Hidden = null, Reshape? Reshape = null);

/// <summary> One worn piece of gear with the installed body fitted beneath it. Rips always apply to the untouched original. </summary>
public sealed partial class Garment
{
    [GeneratedRegex(@"mt_c\d{4}b\d{4}", RegexOptions.IgnoreCase)]
    private static partial Regex Skin();

    private readonly Mdl _gear;
    private readonly List<Mesh> _cloth, _keptSkin;
    // Skin of the outfit that the installed body stands in for.
    private readonly List<Mesh> _replaced = [];
    private readonly HashSet<string> _bodyKinds;
    private readonly Body? _body, _layer;
    // The layer beneath as it is without the gear on top.
    private readonly List<Mesh> _shell = [];
    private readonly List<Joint> _joints;
    private readonly float _sign, _bodySign;
    private readonly TearSettings _settings;
    private readonly float _wholeArea;
    // Edges of skin that are only there because a layer covers the rest.
    private Func<Vector3, bool>? _madeHere;
    /// <summary> The area this piece covers, in square metres. </summary>
    public float Covered { get; }

    /// <summary> The same for gear that nothing else is known about yet. </summary>
    public static float CoveredBy(byte[] gear, IReadOnlySet<string>? skins) => Size.Covered(Mdl.Read(gear).Meshes.Where(m => !IsSkin(m, skins)));

    private Bvh _left;
    private ClothCutter[] _cut = [];
    private readonly List<Rip> _applied = [];
    private LooseCloth? _loose;
    private bool _dropLoose = true;

    /// <summary> Remove cloth that was cut free on every side. </summary>
    public bool DropLoose
    {
        get => _dropLoose;
        set
        {
            if (_dropLoose != value)
                _cut = [];
            _dropLoose = value;
        }
    }

    public float Remaining { get; private set; } = 1;
    public float Squeeze => _body?.LargestSqueeze ?? 0;
    /// <summary> Which materials count as what, for the report. </summary>
    public string Parts { get; }

    public bool HasCloth => _cloth.Count > 0;

    public static bool IsSkin(Mesh m) => Skin().IsMatch(m.Material);

    /// <param name="own"> File names of materials that belong to the outfit, but draw skin. </param>
    public static bool IsSkin(Mesh m, IReadOnlySet<string>? own) => IsSkin(m) || IsOwn(m, own);

    private static bool IsOwn(Mesh m, IReadOnlySet<string>? own) => own is { Count: > 0 } && own.Contains(Name(m.Material));

    private static string Name(string material) => material[(material.LastIndexOf('/') + 1)..].ToLowerInvariant();

    /// <summary> Whether a material file draws skin. The game has a shader just for that, so the name of the shader tells. </summary>
    public static bool DrawsSkin(ReadOnlySpan<byte> material) => material.IndexOf("skin.shpk"u8) >= 0;

    /// <param name="over"> Torn gloves or boots worn over this piece. </param>
    /// <param name="skins"> Materials of this outfit that draw skin under a name of their own. </param>
    /// <param name="limbsElsewhere"> For those gloves or boots: the piece beneath them shows the limb, so they must not. </param>
    /// <param name="under"> A layer between the gear and the body. </param>
    public Garment(byte[] gear, IEnumerable<BodySource> bodies, bool isTop, TearSettings settings, OverGear? over = null, bool limbsElsewhere = false, IReadOnlySet<string>? skins = null, UnderGear? under = null)
    {
        _settings = settings;
        _gear = Mdl.Read(gear);
        foreach (var m in _gear.Meshes)
            m.PromotePositions();
        _cloth = _gear.Meshes.Where(m => !IsSkin(m, skins)).ToList();
        // Skin with a material of its own can look like nothing else, painted for example, so it's never replaced.
        var painted = _gear.Meshes.Where(m => !IsSkin(m) && IsOwn(m, skins)).ToList();
        var ownSkin = _gear.Meshes.Except(_cloth).Except(painted).ToList();
        static string Names(IEnumerable<Mesh> m) => string.Join(" ", m.Select(x => Name(x.Material)).Distinct()) is { Length: > 0 } n ? n : "none";
        Parts = $"cloth: {Names(_cloth)} | skin: {Names(ownSkin)} | own skin: {Names(painted)}";
        _sign = Winding(_gear.Meshes);

        // The first skin material is the body itself. Extras such as piercings would push past the game's material limit.
        List<(List<Mesh> Meshes, IReadOnlySet<string>? Hidden)> bare = [];
        var sign = _sign;
        foreach (var (data, hidden, reshape) in bodies)
        {
            var b = Mdl.Read(data);
            foreach (var m in b.Meshes)
            {
                m.PromotePositions();
                reshape?.Apply(m);
            }
            sign = Winding(b.Meshes);
            // Penumbra lets two pieces agree on a shape for the place where they join, and changes both once both have it.
            // The piece on the other side should stay as it was, so nothing new may turn up here.
            foreach (var m in b.Meshes)
                foreach (var name in m.Shapes.Keys.Where(k => k.StartsWith("shpx_") && !_gear.Meshes.Any(g => g.Shapes.ContainsKey(k))).ToArray())
                    m.Shapes.Remove(name);
            if (b.Meshes.Where(IsSkin).GroupBy(m => m.Material).MaxBy(g => g.Sum(m => m.Count)) is { } main)
                bare.Add(([..main], hidden));
        }
        if (over != null)
            TuckIn(over, bare.Where(b => b.Hidden == null).SelectMany(b => b.Meshes).ToList(), sign);

        List<Vector3> p = [];
        List<int> t = [];
        List<(Mesh Mesh, int Triangle)> owner = [];
        Covered = Size.Covered(_cloth);
        foreach (var m in _cloth)
        {
            var before = t.Count;
            _wholeArea += new ClothCutter(m, _sign).Collect(p, t);
            for (var i = 0; i < (t.Count - before) / 3; ++i)
                owner.Add((m, i));
        }
        _left = new Bvh(p, t);
        var own = ownSkin.Count > 0 ? Surface(ownSkin, _sign) : null;

        _bodyKinds = bare.SelectMany(b => b.Meshes).Select(m => Kind(m.Material)).ToHashSet();
        List<Mesh> skin = [], elsewhere = [], limbs = [];
        foreach (var (meshes, hidden) in bare)
            if (hidden == null)
                skin.AddRange(meshes);
            else
            {
                var taken = meshes.Where(m => TakeHidden(m, hidden, own)).ToList();
                limbs.AddRange(taken);
                (limbsElsewhere ? elsewhere : skin).AddRange(taken);
            }
        // Skin that already is the installed body stays too. Mods adjust it to their outfit, so swapping parts of it for the
        // installed one would leave steps and gaps where the two meet.
        if (isTop || limbs.Count == 0)
        {
            if (ownSkin.Any(m => _bodyKinds.Contains(Kind(m.Material))))
            {
                painted.AddRange(ownSkin);
                ownSkin.Clear();
            }
        }
        if (painted.Count > 0)
        {
            // The body only fills in what is missing.
            var there = Surface(painted, _sign);
            FitTo(skin, painted, _sign);
            own = there;
            var ends = OpenEdges(skin);
            _madeHere = p => !ends.Contains(Weld.Key(p));
            Instead(skin.Concat(elsewhere), there, new Cover(there));
            skin.RemoveAll(m => m.TriCount == 0);
            elsewhere.RemoveAll(m => m.TriCount == 0);
        }
        _keptSkin = [..painted, ..ownSkin];
        _joints = Joint.Find(skin);
        if (skin.Count == 0 && under == null || !HasCloth)
            return;

        _bodySign = sign;
        // Skin the body model doesn't have, such as the legs of a dress, stays as the gear made it.
        var surface = Surface(skin.Concat(elsewhere), sign);
        // The plain arm of gloves or leg of boots goes as a whole, since the installed one takes its place from joint to joint.
        var limb = !isTop && limbs.Count > 0;
        foreach (var m in ownSkin)
        {
            if (limb)
                m.Filter(x => Enumerable.Range(0, 3).Any(k => surface.Nearest(m.Position(m.Tris[3 * x + k]), 0.025f) == null));
            var whole = m.Clone();
            m.Filter(x => Enumerable.Range(0, 3).Any(k => !Over(surface, m.Position(m.Tris[3 * x + k]))));
            whole.Filter(x => Enumerable.Range(0, 3).All(k => Over(surface, whole.Position(whole.Tris[3 * x + k]))));
            if (whole.TriCount > 0)
                _replaced.Add(whole);
        }
        _keptSkin = [..painted, ..ownSkin.Where(m => m.TriCount > 0)];
        List<Mesh> between = [];
        if (under != null)
            (skin, between) = PutBetween(under, skin, sign, isTop);
        // With something in between, the skin needs a little more room, and the layer a little less.
        _body = new Body(skin, sign, _left, own, isTop, settings.FitReach, (tri, at) => ClothWeights(owner[tri], at), between.Count > 0 ? 0.0055f : 0.003f, freeAt: _madeHere, firm: between.Count == 0);
        if (between.Count == 0)
            return;
        Parts += $" | beneath: {Names(between)}, {between.Sum(m => m.TriCount)} triangles";
        _layer = new Body(between, sign, _left, null, false, settings.FitReach, (tri, at) => ClothWeights(owner[tri], at), 0.0025f, true);
        _shell = [..skin.Concat(between).Select(m => m.Clone())];
    }

    /// <summary>
    /// Put a layer on the body. It's always whole, because only the gear on top gets damaged. The body goes beneath it, and what the
    /// layer covers is left out entirely, so that a body with other proportions can't come through.
    /// </summary>
    private (List<Mesh> Skin, List<Mesh> Cloth) PutBetween(UnderGear under, List<Mesh> skin, float sign, bool isTop)
    {
        var (cloth, brought) = under.Read();
        var kinds = skin.Concat(_keptSkin).Select(m => Kind(m.Material)).ToHashSet();
        // The game has room for only so many materials. The smallest parts are left out first.
        var taken = _gear.Meshes.Concat(skin).Select(m => m.Material).ToHashSet();
        foreach (var g in cloth.GroupBy(m => m.Material).OrderByDescending(g => g.Sum(m => m.TriCount)).ToList())
            if (taken.Count < UnderGear.MostMaterials)
                taken.Add(g.Key);
            else
                cloth.RemoveAll(m => m.Material == g.Key);
        if (cloth.Count == 0)
            return (skin, []);

        // Armour is made of large triangles, too large to bend beneath the gear.
        foreach (var m in cloth)
            m.Refine(0.02f);
        // Skin of the gear gets out of the way like the rest of the body, as long as it's the same one.
        skin = skin.Select(m => m.Clone()).ToList();
        // Also if it took the place of the whole body.
        var bodies = skin.Select(m => Kind(m.Material)).Concat(_bodyKinds).ToHashSet();
        foreach (var m in _keptSkin.Where(m => bodies.Contains(Kind(m.Material))).ToList())
        {
            _keptSkin.Remove(m);
            skin.Add(m);
        }
        var joined = OpenEdges(skin);
        // Skin it brings fits it best, and is all there is beneath see-through parts.
        brought.RemoveAll(m => !kinds.Contains(Kind(m.Material)));
        if (brought.Count > 0)
        {
            var there = Surface(brought, sign);
            FitTo(skin, brought, sign);
            joined = OpenEdges(skin);
            foreach (var m in skin.Concat(_keptSkin))
                m.Filter(x => Enumerable.Range(0, 3).Any(k => !Over(there, m.Position(m.Tris[3 * x + k]), 0.026f)));
        }
        List<Vector3> p = [];
        List<int> t = [];
        List<(Mesh Mesh, int Triangle)> owner = [];
        foreach (var m in cloth)
        {
            new ClothCutter(m, sign).Collect(p, t);
            owner.AddRange(Enumerable.Range(0, m.TriCount).Select(x => (m, x)));
        }
        var surface = new Bvh(p, t);
        var cover = new Cover(surface);
        foreach (var m in skin.Concat(_keptSkin))
        {
            var hidden = new bool[m.Count];
            Parallel.For(0, m.Count, v => hidden[v] = cover.Hides(m.Position(v), m.Normal(v)));
            m.Filter(x => !(hidden[m.Tris[3 * x]] && hidden[m.Tris[3 * x + 1]] && hidden[m.Tris[3 * x + 2]]));
        }
        skin.RemoveAll(m => m.TriCount == 0);
        _keptSkin.RemoveAll(m => m.TriCount == 0);
        var earlier = _madeHere;
        _madeHere = p => !joined.Contains(Weld.Key(p)) || earlier?.Invoke(p) == true;
        // What is left near its edges is fitted beneath it. Edges made just now may move too, nothing joins there.
        var fitted = new Body(skin, sign, surface, null, false, _settings.FitReach, (tri, at) => ClothWeights(owner[tri], at), 0.003f, false, _madeHere).Build(surface, 0);
        return ([..fitted, ..brought], cloth);
    }

    /// <summary> Where the body ends and another model joins. </summary>
    private static HashSet<(int, int, int)> OpenEdges(List<Mesh> meshes)
    {
        Dictionary<((int, int, int), (int, int, int)), int> uses = [];
        foreach (var m in meshes)
            for (var i = 0; i < m.Tris.Count; i += 3)
                for (var k = 0; k < 3; ++k)
                {
                    var (a, b) = (Weld.Key(m.Position(m.Tris[i + k])), Weld.Key(m.Position(m.Tris[i + (k + 1) % 3])));
                    var e = a.CompareTo(b) < 0 ? (a, b) : (b, a);
                    uses[e] = uses.GetValueOrDefault(e) + 1;
                }
        return uses.Where(u => u.Value == 1).SelectMany(u => new[] { u.Key.Item1, u.Key.Item2 }).ToHashSet();
    }

    /// <summary> The layer beneath and nothing else, for the moment between losing the gear and putting the layer on. </summary>
    public byte[]? Shell() => _shell.Count == 0 ? null : Like([.._shell.Select(m => m.Clone()), .._keptSkin]);

    /// <summary>
    /// Whether this skin lies above or below a point, not merely beside it. Where one body model ends a little earlier than the
    /// other, the closest skin is its edge, and taking that for a match leaves a gap to look through.
    /// </summary>
    private static bool Over(Bvh skin, Vector3 p, float reach = 0.025f)
        => skin.Nearest(p, reach) is { } h && (h.Distance < 0.001f || MathF.Abs(Vector3.Dot(p - h.Point, h.Normal)) >= 0.7f * h.Distance);

    /// <summary> Which body a skin material belongs to, whatever race the model was made for. </summary>
    private static string Kind(string material)
    {
        var n = Name(material);
        return n.StartsWith("mt_c") && n.Length > 8 ? n[8..] : n;
    }

    /// <summary> Leave out skin where other skin takes its place, even if it's a lot fuller there. </summary>
    private static void Instead(IEnumerable<Mesh> skin, Bvh there, Cover cover)
    {
        foreach (var m in skin)
            m.Filter(x => Enumerable.Range(0, 3).Any(k => m.Tris[3 * x + k] is var v && !Over(there, m.Position(v), 0.026f) && !cover.Hides(m.Position(v), m.Normal(v))));
    }

    /// <summary> Let the body meet skin that stays: it takes on that shape where both are, and goes back to its own further away. </summary>
    private static void FitTo(List<Mesh> skin, List<Mesh> stays, float sign)
    {
        List<Vector3> p = [];
        List<int> t0 = [];
        List<(Mesh Mesh, int Triangle)> owner = [];
        foreach (var m in stays)
        {
            new ClothCutter(m, sign).Collect(p, t0);
            owner.AddRange(Enumerable.Range(0, m.TriCount).Select(x => (m, x)));
        }
        var there = new Bvh(p, t0);
        Dictionary<(int, int, int), int> index = [];
        List<Vector3> at = [], normal = [];
        List<HashSet<int>> near = [];
        var maps = skin.Select(m => Enumerable.Range(0, m.Count).Select(v =>
        {
            var key = Weld.Key(m.Position(v));
            if (!index.TryGetValue(key, out var i))
            {
                index[key] = i = at.Count;
                at.Add(m.Position(v));
                normal.Add(m.Normal(v));
                near.Add([]);
            }
            return i;
        }).ToArray()).ToList();
        foreach (var (m, map) in skin.Zip(maps))
            for (var t = 0; t < m.TriCount; ++t)
                for (var k = 0; k < 3; ++k)
                {
                    int a = map[m.Tris[3 * t + k]], b = map[m.Tris[3 * t + (k + 1) % 3]];
                    near[a].Add(b);
                    near[b].Add(a);
                }
        var off = new Vector3[at.Count];
        var set = new bool[at.Count];
        var like = new float[at.Count];
        Parallel.For(0, at.Count, i =>
        {
            // A hair below, so that the two don't flicker.
            if (Over(there, at[i]) && there.Nearest(at[i], 0.025f) is { } h && Vector3.Dot(h.Normal, normal[i]) > 0.2f)
                (off[i], set[i]) = (h.Point - h.Normal * 3e-4f - at[i], true);
            like[i] = set[i] ? 1 : 0;
        });
        for (var round = 0; round < 24; ++round)
        {
            var from = (Vector3[])off.Clone();
            var was = (float[])like.Clone();
            for (var i = 0; i < off.Length; ++i)
                if (!set[i] && near[i].Count > 0)
                {
                    off[i] = near[i].Aggregate(Vector3.Zero, (s, j) => s + from[j]) / near[i].Count * 0.94f;
                    like[i] = near[i].Sum(j => was[j]) / near[i].Count * 0.94f;
                }
        }
        foreach (var (m, map) in skin.Zip(maps))
            for (var v = 0; v < m.Count; ++v)
            {
                if (off[map[v]].LengthSquared() > 1e-10f)
                    m.SetPosition(v, m.Position(v) + off[map[v]]);
                // It has to move the same way as well, or the bust setting would pull the two apart.
                if (like[map[v]] > 0.02f && there.Nearest(at[map[v]] + off[map[v]], 0.1f) is { } h)
                    Body.BlendWeights(m, v, ClothWeights(owner[h.Triangle], h.Point), like[map[v]]);
            }
    }

    private void TuckIn(OverGear over, List<Mesh> skin, float skinSign)
    {
        var gear = Mdl.Read(over.Data);
        foreach (var m in gear.Meshes)
        {
            m.PromotePositions();
            over.Reshape?.Apply(m);
        }
        var sign = Winding(gear.Meshes);
        List<Vector3> p = [];
        List<int> t = [];
        List<(Mesh Mesh, int Triangle)> owner = [];
        foreach (var m in gear.Meshes.Where(m => !IsSkin(m, over.Skins)))
        {
            new ClothCutter(m, sign).Collect(p, t);
            owner.AddRange(Enumerable.Range(0, m.TriCount).Select(x => (m, x)));
        }
        if (skin.Count == 0 || t.Count == 0)
            return;
        var surface = new Bvh(p, t);
        var limb = Surface(skin, skinSign);
        var sleeve = Surface(_cloth, _sign);
        List<(string, float)> Weights(int tri, Vector3 at) => ClothWeights(owner[tri], at);
        Tuck.Under(_cloth, surface, limb, sleeve, false, Weights);
        // The bare arm joins the hand in the gloves, so its ends stay in place.
        Tuck.Under(skin, surface, limb, sleeve, true, Weights);
    }

    private static List<(string, float)> ClothWeights((Mesh Mesh, int Triangle) o, Vector3 at)
    {
        var (m, t) = o;
        int a = m.Tris[3 * t], b = m.Tris[3 * t + 1], c = m.Tris[3 * t + 2];
        Vector3 pa = m.Position(a), pb = m.Position(b), pc = m.Position(c);
        var area = MathF.Max(Vector3.Cross(pb - pa, pc - pa).Length(), 1e-12f);
        List<(string, float)> r = [];
        foreach (var (v, share) in new[]
                 {
                     (a, Vector3.Cross(pb - at, pc - at).Length() / area), (b, Vector3.Cross(pc - at, pa - at).Length() / area),
                     (c, Vector3.Cross(pa - at, pb - at).Length() / area),
                 })
            foreach (var (bone, w) in m.Weights(v))
                if (bone < m.Bones.Count)
                    r.Add((m.Bones[bone], w * share));
        return r;
    }

    private static float Winding(IEnumerable<Mesh> meshes)
    {
        var s = 0f;
        foreach (var m in meshes)
            for (var t = 0; t < m.TriCount; ++t)
            {
                int a = m.Tris[3 * t], b = m.Tris[3 * t + 1], c = m.Tris[3 * t + 2];
                s += Vector3.Dot(Vector3.Cross(m.Position(b) - m.Position(a), m.Position(c) - m.Position(a)), m.Normal(a));
            }
        return s < 0 ? -1 : 1;
    }

    private static Bvh Surface(IEnumerable<Mesh> meshes, float sign)
    {
        List<Vector3> p = [];
        List<int> t = [];
        foreach (var m in meshes)
            new ClothCutter(m, sign).Collect(p, t);
        return new Bvh(p, t);
    }

    /// <summary> A random rip sized so that about <paramref name="total"/> of them use up the piece. </summary>
    public Rip? NextRip(Random rng, int done, int total, float destroyedAt, float sizeFactor, RipStyle style = RipStyle.Hole)
    {
        // Late or overlapping rips remove less than planned, so each one also makes up for what is missing.
        var goal = 1 - (1 - destroyedAt) * Math.Min(1, (done + 1) / (float)Math.Max(1, total));
        var area = MathF.Max(Remaining - goal, 0.06f * (1 - destroyedAt) / Math.Max(1, total)) * _wholeArea;
        var radius = Math.Clamp(MathF.Sqrt(area / MathF.PI) * sizeFactor, 0.012f, 0.2f);
        return style is RipStyle.Claw && Claw(rng, radius) is { } claw ? claw : RandomRip(rng, radius * 0.85f, radius * 1.15f, style is not RipStyle.Hole);
    }

    /// <summary> Random spots on cloth that is still there, starting with ones visible from outside. </summary>
    private IEnumerable<(Vector3 At, Vector3 Normal)> Spots(Random rng, int tries)
    {
        var n = _left.Triangles.Length / 3;
        var sum = new float[n];
        var total = 0f;
        for (var i = 0; i < n; ++i)
            sum[i] = total += Vector3.Cross(P(i, 1) - P(i, 0), P(i, 2) - P(i, 0)).Length() / 2;
        for (var k = 0; k < tries && total > 0; ++k)
        {
            var i = Math.Clamp(Array.BinarySearch(sum, rng.NextSingle() * total) is var x && x < 0 ? ~x : x, 0, n - 1);
            float u = rng.NextSingle(), v = rng.NextSingle();
            if (u + v > 1)
                (u, v) = (1 - u, 1 - v);
            var at = P(i, 0) + (P(i, 1) - P(i, 0)) * u + (P(i, 2) - P(i, 0)) * v;
            var normal = Vector3.Cross(P(i, 1) - P(i, 0), P(i, 2) - P(i, 0));
            if (normal.LengthSquared() < 1e-20f)
                continue;
            normal = Vector3.Normalize(normal);
            if (k < tries * 3 / 4 && _left.Cast(at + normal * 5e-4f, normal, 0.5f) != null)
                continue;
            yield return (at, normal);
        }

        Vector3 P(int t, int c) => _left.Points[_left.Triangles[3 * t + c]];
    }

    /// <summary> The outermost cloth near a point, seen from outside. </summary>
    private (Vector3 At, Vector3 Normal)? Outside(Vector3 near, Vector3 normal)
    {
        var o = near + normal * 0.025f;
        var left = 0.05f;
        for (var i = 0; i < 6 && left > 0; ++i)
        {
            if (_left.Cast(o, -normal, left) is not { } h)
                return null;
            if (Vector3.Dot(h.Normal, normal) > 0.3f)
                return (h.Point, h.Normal);
            o = h.Point - normal * 1e-4f;
            left -= h.Distance + 1e-4f;
        }
        return null;
    }

    /// <summary> Three to five long, pointed cuts side by side that follow the surface. Null if there is no room. </summary>
    private Rip? Claw(Random rng, float size)
    {
        float Between(float a, float b) => a + (b - a) * rng.NextSingle();
        foreach (var fit in new[] { 1f, 0.75f, 0.55f, 0.4f })
        {
            var length = Math.Clamp(size * 3.5f, 0.1f, 0.28f) * fit;
            var width = Math.Clamp(size * 0.11f, 0.004f, 0.009f) * MathF.Sqrt(fit);
            var spacing = Math.Clamp(length * 0.17f, 0.012f, 0.04f);
            foreach (var (at, normal) in Spots(rng, 24))
            {
                // Swipes run diagonally downwards, to either side.
                var side = Vector3.Cross(normal, Vector3.UnitY);
                side = side.LengthSquared() > 0.01f ? Vector3.Normalize(side) : Vector3.Normalize(Vector3.Cross(normal, Vector3.UnitZ));
                var down = Vector3.Cross(side, normal);
                var angle = Between(0.35f, 1.1f) * (rng.Next(2) == 0 ? 1 : -1);
                var way = down * MathF.Cos(angle) + side * MathF.Sin(angle);
                var across = Vector3.Cross(normal, way);
                var bend = Between(-1.2f, 1.2f);
                var count = rng.Next(3, 6);
                List<List<(Vector3, Vector3, float)>> cuts = [];
                for (var c = 0; c < count; ++c)
                {
                    var off = c - (count - 1) / 2f;
                    // Outer claws reach less far, and none line up exactly.
                    var own = length * (1 - 0.35f * MathF.Abs(off) / Math.Max(1, (count - 1) / 2f)) * Between(0.85f, 1.1f);
                    if (Outside(at + across * off * spacing * Between(0.9f, 1.1f) + way * Between(-0.12f, 0.12f) * length, normal) is not { } start)
                        continue;
                    var half = Walk(start, -way, own / 2, bend);
                    half.Reverse();
                    var line = half.Concat(Walk(start, way, own / 2, -bend).Skip(1)).ToList();
                    if (line.Count < 4 || (line.Count - 1) * 0.01f < own * 0.7f)
                        continue;
                    var thick = width * Between(0.8f, 1.2f);
                    // Pointed at both ends and widest a little before the middle.
                    cuts.Add(line.Select((p, i) => (p.At, p.Normal, thick * MathF.Max(0.12f, MathF.Pow(MathF.Max(0, MathF.Sin(MathF.PI * MathF.Pow(i / (line.Count - 1f), 0.8f))), 0.7f)))).ToList());
                }
                if (cuts.Count >= 3)
                    return new Rip { Seed = rng.Next(1, 100000), Rough = 0.45f, Detail = 0.009f, Path = cuts[0], More = cuts.Skip(1).ToList() };
            }
        }
        return null;
    }

    private List<(Vector3 At, Vector3 Normal)> Walk((Vector3 At, Vector3 Normal) from, Vector3 way, float length, float bend)
    {
        const float step = 0.01f;
        List<(Vector3 At, Vector3 Normal)> r = [from];
        for (var gone = step; gone <= length + 1e-4f; gone += step)
        {
            var (at, n) = r[^1];
            way -= n * Vector3.Dot(way, n);
            if (way.LengthSquared() < 1e-6f)
                break;
            way = Vector3.Normalize(Vector3.Normalize(way) + Vector3.Cross(n, way) * bend * step);
            if (Outside(at + way * step, n) is not { } next)
                break;
            r.Add(next);
        }
        return r;
    }

    /// <summary> Pick a random spot on cloth that is still there and visible from outside. </summary>
    public Rip? RandomRip(Random rng, float minRadius, float maxRadius, bool slash = false)
    {
        foreach (var (at, normal) in Spots(rng, 200))
        {
            var r = float.Lerp(minRadius, maxRadius, rng.NextSingle());
            var rip = new Rip { Seed = rng.Next(1, 100000), Rough = 0.35f + 0.35f * rng.NextSingle(), Depth = MathF.Max(0.04f, r * 0.6f), Detail = Math.Clamp(r * 0.45f, 0.007f, 0.02f) };
            List<(Vector3 P, Vector3 N)> path = [(at, normal)];
            if (slash)
            {
                var way = Vector3.Cross(normal, new Vector3(rng.NextSingle() - 0.5f, rng.NextSingle() - 0.5f, rng.NextSingle() - 0.5f));
                if (way.LengthSquared() > 1e-8f)
                    for (var k = 1; k < 5; ++k)
                    {
                        if (_left.Nearest(at + Vector3.Normalize(way) * r * 0.7f * k, 0.03f) is not { } h)
                            break;
                        path.Add((h.Point, h.Normal));
                    }
            }
            for (var k = 0; k < path.Count; ++k)
                rip.Path.Add((path[k].P, path[k].N, path.Count == 1 ? r : r * (0.25f + 0.75f * MathF.Sin(MathF.PI * k / (path.Count - 1)))));
            return rip;
        }
        return null;
    }

    /// <summary>
    /// Long boots and gloves make the game hide the limb parts they cover. Those parts belong to another slot's model,
    /// so holes would show nothing. They are carried along here instead, without the attribute that hides them.
    /// </summary>
    private bool TakeHidden(Mesh m, IReadOnlySet<string> hidden, Bvh? bare)
    {
        var use = new bool[m.Subs.Count];
        for (var s = 0; s < use.Length; ++s)
        {
            var limb = m.Subs[s].Attributes.Any(Body.Swapped.Contains);
            if (!limb && !m.Subs[s].Attributes.Any(hidden.Contains))
                continue;
            // Something else can hide parts too, such as a coat hiding the waist, so it has to be near this piece.
            var verts = Enumerable.Range(0, m.TriCount).Where(x => m.TriSub[x] == s).SelectMany(x => new[] { m.Tris[3 * x], m.Tris[3 * x + 1], m.Tris[3 * x + 2] }).Distinct().ToList();
            use[s] = verts.Count > 0 && m.Subs[s].Attributes.Any(hidden.Contains) && verts.Count(v => _left.Nearest(m.Position(v), 0.06f) != null) >= 0.3f * verts.Count
                // Gloves and boots often bring a plain arm or leg of their own. The installed body's has to replace it, or the two won't meet.
             || verts.Count > 0 && limb && bare != null && verts.Count(v => bare.Nearest(m.Position(v), 0.02f) != null) >= 0.6f * verts.Count;
            if (use[s])
                m.Subs[s].Attributes.Clear();
        }
        m.Filter(x => use[m.TriSub[x]]);
        return m.TriCount > 0;
    }

    /// <summary> How often nearby rips had to be merged to stay within the game's limits. </summary>
    public int Merged { get; private set; }

    public int Vertices => _cut.Length == 0 ? 0 : _cut.Max(c => c.Vertices);

    // Torn edges get an inside, which can nearly double the count, so this stays well below the limit of 65535.
    private int Budget(int mesh)
        => Math.Min(65300, Math.Max(_cloth[mesh].Count + 1500, Math.Clamp(_cloth[mesh].Count + 14000, 26000, 58000)));

    private void Restart()
    {
        _cut = _cloth.Select(m =>
        {
            var copy = m.Clone();
            copy.Limit = 400000;
            return new ClothCutter(copy, _sign);
        }).ToArray();
        _loose = _dropLoose ? new LooseCloth(_cut) : null;
    }

    /// <summary> Cut one rip. False if a mesh got too detailed. </summary>
    private bool Cut(Rip rip)
    {
        var field = new RipField(rip, 1);
        var fine = true;
        Parallel.For(0, _cut.Length, i =>
        {
            try
            {
                _cut[i].Cut(field);
                _cut[i].DropScraps(_settings.ScrapArea);
                if (_cut[i].Wasteful || _cut[i].Vertices > Budget(i))
                    _cut[i].Compact();
                if (_cut[i].Vertices > Budget(i))
                    fine = false;
            }
            catch (TooManyVertices)
            {
                fine = false;
            }
        });
        if (fine && _dropLoose)
            _loose?.Drop(_cut);
        return fine;
    }

    /// <summary>
    /// Bring the cloth to exactly these rips. Only new ones are cut; taking rips back starts over.
    /// The list itself is never changed, so rips merged here still count and heal one by one.
    /// </summary>
    public void SetRips(IReadOnlyList<Rip> rips)
    {
        if (_cut.Length == 0 || rips.Count < _applied.Count || _applied.Where((x, i) => !ReferenceEquals(x, rips[i])).Any())
        {
            Restart();
            _applied.Clear();
            Merged = 0;
        }
        foreach (var rip in rips.Skip(_applied.Count).ToList())
        {
            _applied.Add(rip);
            var fine = Cut(rip);
            while (!fine && Merged < 10)
            {
                ++Merged;
                Restart();
                fine = RipMerger.Merge(_applied, (int)(_applied.Count * MathF.Pow(0.65f, Merged)), Merged > 2).All(Cut);
            }
            if (!fine)
                throw new TooManyVertices();
        }
        List<Vector3> p = [];
        List<int> t = [];
        var area = _cut.Sum(c => c.Collect(p, t));
        _left = new Bvh(p, t);
        Remaining = _wholeArea > 0 ? area / _wholeArea : 0;
    }

    /// <summary> The torn model as it is now, or null once no cloth is left. </summary>
    public byte[]? Model()
    {
        if (_left.Count == 0)
            return null;
        var result = new Mesh[_cut.Length];
        Parallel.For(0, _cut.Length, i =>
        {
            // Insides of torn edges get narrower if there is no room for them, down to none at all.
            foreach (var width in new[] { 1f, 0.5f, 0.2f, 0f })
            {
                var c = _cut[i].Clone();
                c.Compact();
                try
                {
                    c.Finish(_settings.LiningWidth * width, _settings.Thickness, _left);
                    result[i] = c.Mesh;
                    break;
                }
                catch (TooManyVertices) when (width > 0) { }
            }
        });
        var layer = _layer?.Build(_left, _settings.Release, whole: true) ?? [];
        var skin = _body?.Build(_left, _settings.Release, above: _layer) ?? [];
        // Whatever skin the outfit showed has to stay in some form. Where the body turned out not to cover it, it comes back.
        if (_replaced.Count > 0)
        {
            var now = Surface(skin, _bodySign);
            foreach (var m in _replaced.Select(m => m.Clone()))
            {
                m.Filter(x => Enumerable.Range(0, 3).Any(k => !Over(now, m.Position(m.Tris[3 * x + k]))));
                if (m.TriCount > 0)
                    skin.Add(m);
            }
        }
        skin.AddRange(_joints.Select(j => j.Build(_left)).Where(m => m != null)!);
        skin.AddRange(layer);
        return Like([..skin, .._keptSkin, ..result.Where(m => m.TriCount > 0)]);
    }

    private byte[] Like(List<Mesh> meshes)
        => new Mdl
        {
            Radius = _gear.Radius, ModelClip = _gear.ModelClip, ShadowClip = _gear.ShadowClip, Flags1 = _gear.Flags1, Flags2 = _gear.Flags2,
            Flags3 = _gear.Flags3, BgMat = _gear.BgMat, BgCrest = _gear.BgCrest, Culling = _gear.Culling, Unknown8 = _gear.Unknown8,
            Unknown9 = _gear.Unknown9, IndexStreaming = _gear.IndexStreaming, EdgeGeometry = _gear.EdgeGeometry, ModelRange = _gear.ModelRange,
            TextureRange = _gear.TextureRange, ElementIds = _gear.ElementIds, Bones = _gear.Bones,
            Meshes = meshes,
        }.Write();

    /// <summary> A valid model that shows nothing, for pieces with no bare body beneath them. </summary>
    public byte[] Nothing()
    {
        var m = _cloth.First(c => c.TriCount > 0).Clone();
        m.Shapes.Clear();
        m.Filter(t => t == 0);
        foreach (var v in m.Tris.ToArray())
            m.SetPosition(v, m.Position(m.Tris[0]));
        return new Mdl
        {
            Radius = _gear.Radius, ModelClip = _gear.ModelClip, ShadowClip = _gear.ShadowClip, Flags1 = _gear.Flags1, Flags2 = _gear.Flags2,
            Flags3 = _gear.Flags3, Culling = _gear.Culling, Unknown8 = _gear.Unknown8, Unknown9 = _gear.Unknown9, IndexStreaming = _gear.IndexStreaming,
            ModelRange = _gear.ModelRange, TextureRange = _gear.TextureRange, ElementIds = _gear.ElementIds, Bones = _gear.Bones, Meshes = [m],
        }.Write();
    }

    public byte[]? Build(IReadOnlyList<Rip> rips)
    {
        SetRips(rips);
        return Model();
    }
}
