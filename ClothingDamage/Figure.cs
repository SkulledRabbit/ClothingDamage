using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Plugin.Services;
using ClothingDamage.Core;

namespace ClothingDamage;

/// <summary> A picture of the worn gear that can be turned and clicked. Draw it from the window only. </summary>
/// <param name="upload"> Turns pixels (width, height, colours) into something the window can show. </param>
public sealed class Figure(Destroyer destroyer, Func<int, int, byte[], IDalamudTextureWrap> upload, IPluginLog log) : IDisposable
{
    private readonly record struct Wanted(object Pieces, Camera Camera, Vector2 Size, bool Highlight, Rip? Chosen);

    private readonly Destroyer.Look?[] _looks = new Destroyer.Look?[5];
    private readonly Piece?[] _pieces = new Piece?[5];
    private IReadOnlyList<Piece> _shown = [];
    private Task<(Destroyer.Look Look, Piece? Piece)[]>? _reading;
    private Task<(Frame Frame, Wanted For, float Sharp, float Ms)>? _drawing;
    private Frame? _frame;
    private IDalamudTextureWrap? _texture;
    private Wanted _has;
    private float _sharp, _cost = 20;
    private double _looked, _moved;
    private float _yaw = 0.35f, _pitch = 0.08f, _zoom = 1;
    private Vector3 _pan;
    private int? _only;
    private bool _dragged;

    /// <summary> One slot, or null for everything. </summary>
    public int? Only
    {
        get => _only;
        set
        {
            if (_only != value)
                (_zoom, _pan) = (1, Vector3.Zero);
            _only = value;
        }
    }

    public bool Highlight = true;
    public Rip? Chosen;

    public bool Ready => _frame != null;

    /// <summary> What the last picture shows, and how many of its pixels fit in one on screen. </summary>
    public (Frame Frame, float Sharp)? Now => _frame is { } f ? (f, _sharp) : null;

    public Pick? At(Vector2 mouse) => _frame?.At(mouse * _sharp);

    public (Piece Piece, int Rip)? RipAt(Vector2 mouse) => _frame?.RipAt(mouse * _sharp, 22 * Style.U * _sharp);

    /// <summary> Where a point of the worn gear is in the picture. </summary>
    public Vector2 Project(Vector3 p) => _frame == null ? Vector2.Zero : _frame.Camera.Project(p, new Vector2(_frame.Width, _frame.Height)) / _sharp;

    /// <summary> Pixels on screen for each metre. </summary>
    public float Scale => _frame == null ? 1 : _frame.Camera.Zoom / _sharp;

    public void Face(bool back) => (_yaw, _pitch, _pan) = (back ? MathF.PI + 0.35f : 0.35f, 0.08f, Vector3.Zero);

    /// <summary> Turn a rip towards the viewer. </summary>
    public void LookAt(Piece p, int rip)
    {
        var n = p.Marks[rip].Normal;
        if (n.X * n.X + n.Z * n.Z > 0.05f)
            _yaw = MathF.Atan2(n.X, n.Z);
    }

    private void Read()
    {
        if (_reading is { IsCompleted: true } done)
        {
            _reading = null;
            if (done.IsCompletedSuccessfully)
            {
                foreach (var (look, piece) in done.Result)
                    (_looks[look.Slot], _pieces[look.Slot]) = (look, piece);
                _shown = [.._pieces.OfType<Piece>()];
            }
            else
                log.Warning(done.Exception!.GetBaseException(), "Could not read the gear for the picture");
        }
        if (_reading != null || ImGui.GetTime() - _looked < 0.2)
            return;
        _looked = ImGui.GetTime();
        if (destroyer.Looks() is not { } now)
            return;
        for (var i = 0; i < 5; ++i)
            if (now[i] == null && _looks[i] != null)
            {
                (_looks[i], _pieces[i]) = (null, null);
                _shown = [.._pieces.OfType<Piece>()];
            }
        var todo = now.OfType<Destroyer.Look>().Where(l => !l.Same(_looks[l.Slot])).ToArray();
        if (todo.Length > 0)
            _reading = Task.Run(() => todo.Select(l =>
            {
                try { return (l, (Piece?)Piece.Make(l.Slot, destroyer.Load(l.Path), l.Hidden, l.Fit(), l.Rips, l.Skins?.Value)); }
                catch (Exception e)
                {
                    // One odd model shouldn't hide the others.
                    log.Warning(e, $"Could not draw {Game.SlotNames[l.Slot]}");
                    return (l, null);
                }
            }).ToArray());
    }

    private Camera Aim(IReadOnlyList<Piece> pieces, Vector2 size)
    {
        var (lo, hi) = Frame.Bounds(pieces) ?? (new Vector3(-0.5f, 0, -0.5f), new Vector3(0.5f, 1.7f, 0.5f));
        // The width depends on the angle, so use the widest to keep the size steady while turning.
        var wide = MathF.Max(new Vector2(hi.X - lo.X, hi.Z - lo.Z).Length() * 0.85f, 0.05f);
        var fit = MathF.Min(size.X * 0.92f / wide, size.Y * 0.92f / MathF.Max(hi.Y - lo.Y, 0.05f));
        return new Camera(_yaw, _pitch, fit * _zoom, (lo + hi) / 2 + _pan);
    }

    /// <summary> Show it, and handle turning, moving and zooming. </summary>
    /// <param name="turnWithLeft"> Whether the left button turns the picture too, or is needed for something else. </param>
    /// <returns> Where the mouse is in the picture if it's over it, and whether the left button was clicked without dragging. </returns>
    public (Vector2? Mouse, bool Clicked) Draw(Vector2 size, bool turnWithLeft)
    {
        Read();
        size = Vector2.Max(size, new Vector2(60));
        var at = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();
        ImGui.InvisibleButton("figure", size, ImGuiButtonFlags.MouseButtonLeft | ImGuiButtonFlags.MouseButtonRight | ImGuiButtonFlags.MouseButtonMiddle);
        var over = ImGui.IsItemHovered();
        var held = ImGui.IsItemActive();
        var io = ImGui.GetIO();
        draw.AddRectFilled(at, at + size, Style.C(new Vector4(0.115f, 0.11f, 0.14f, 1)), 10 * Style.U);

        var pieces = _only is { } one ? _shown.Where(p => p.Slot == one).ToList() : _shown;
        var camera = Aim(pieces, size);
        if (ImGui.IsItemActivated())
            _dragged = false;
        if (held && io.MouseDelta != Vector2.Zero)
        {
            var left = ImGui.IsMouseDown(ImGuiMouseButton.Left);
            if (ImGui.IsMouseDown(ImGuiMouseButton.Middle) || ImGui.IsMouseDown(ImGuiMouseButton.Right) && io.KeyShift)
            {
                var (right, up, _) = camera.Axes;
                _pan -= (right * io.MouseDelta.X - up * io.MouseDelta.Y) / camera.Zoom;
            }
            else if (ImGui.IsMouseDown(ImGuiMouseButton.Right) || left && turnWithLeft && (_dragged || ImGui.IsMouseDragging(ImGuiMouseButton.Left, 4)))
            {
                _yaw -= io.MouseDelta.X * 0.01f;
                _pitch = Math.Clamp(_pitch + io.MouseDelta.Y * 0.008f, -1.4f, 1.4f);
                _dragged |= left;
            }
        }
        if (over && io.MouseWheel != 0)
        {
            var old = _zoom;
            _zoom = Math.Clamp(_zoom * MathF.Pow(1.18f, io.MouseWheel), 0.6f, 12);
            // Keep what is under the mouse where it is.
            var (right, up, _) = camera.Axes;
            var off = io.MousePos - at - size / 2;
            _pan += (right * off.X - up * off.Y) * (1 / camera.Zoom - old / (camera.Zoom * _zoom));
        }
        camera = Aim(pieces, size);
        Update(new Wanted(_only is null ? _shown : (_shown, _only), camera, size, Highlight, Chosen), pieces);

        if (_texture != null && _frame != null)
        {
            draw.PushClipRect(at, at + size, true);
            draw.AddImageRounded(_texture.Handle, at, at + size, Vector2.Zero, Vector2.One, 0xFFFFFFFF, 10 * Style.U);
            draw.PopClipRect();
        }
        if (pieces.Count == 0)
        {
            var text = _reading != null || _looks.All(l => l == null) ? "Looking at your gear..." : "Nothing to show here";
            draw.AddText(at + (size - ImGui.CalcTextSize(text)) / 2, Style.C(Style.Dim), text);
        }
        var clicked = ImGui.IsItemDeactivated() && over && !_dragged && ImGui.IsMouseReleased(ImGuiMouseButton.Left);
        return (over || held ? io.MousePos - at : null, clicked);
    }

    private static bool Same(Wanted a, Wanted b)
        => Equals(a.Pieces, b.Pieces) && a.Camera == b.Camera && a.Size == b.Size && a.Highlight == b.Highlight && ReferenceEquals(a.Chosen, b.Chosen);

    private void Update(Wanted want, IReadOnlyList<Piece> pieces)
    {
        var time = ImGui.GetTime();
        if (_drawing is { IsCompleted: true } done)
        {
            _drawing = null;
            if (done.IsCompletedSuccessfully)
            {
                var (frame, made, sharp, ms) = done.Result;
                try
                {
                    var next = upload(frame.Width, frame.Height, frame.Pixels);
                    _texture?.Dispose();
                    (_texture, _frame, _has, _sharp) = (next, frame, made, sharp);
                    _cost = float.Lerp(_cost, ms / (sharp * sharp), 0.4f);
                }
                catch (Exception e) { log.Warning(e, "Could not show the picture"); }
            }
            else
                log.Warning(done.Exception!.GetBaseException(), "Could not draw the picture");
        }
        var same = _frame != null && Same(want, _has);
        if (!same)
            _moved = time;
        if (_drawing != null)
            return;
        // Twice as sharp once it stands still, and less sharp while turning if this PC would be too slow otherwise.
        var still = time - _moved > 0.15;
        var room = MathF.Sqrt(2.6e6f / MathF.Max(1, want.Size.X * want.Size.Y));
        var goal = MathF.Min(same && still ? 2 : Math.Clamp(MathF.Sqrt(22 / MathF.Max(1, _cost)), 0.45f, 1), room);
        if (same && (_sharp >= goal - 0.03f || !still))
            return;
        int w = Math.Max(8, (int)(want.Size.X * goal)), h = Math.Max(8, (int)(want.Size.Y * goal));
        var exact = w / want.Size.X;
        var list = pieces.ToArray();
        _drawing = Task.Run(() =>
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var f = Frame.Render(list, want.Camera with { Zoom = want.Camera.Zoom * exact }, w, h, want.Highlight, want.Chosen);
            return (f, want, exact, (float)watch.Elapsed.TotalMilliseconds);
        });
    }

    public void Dispose() => _texture?.Dispose();
}
