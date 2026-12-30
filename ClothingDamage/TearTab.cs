using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using ClothingDamage.Core;
using static ClothingDamage.Style;

namespace ClothingDamage;

/// <summary> Draw rips onto the picture of the gear by hand. </summary>
public sealed class TearTab(Config config, Destroyer destroyer, Figure figure, Action save)
{
    private sealed record Drawn(int Slot, uint Gear, Rip Rip, List<List<Vector3>> Lines, Vector3 Normal, float Radius, bool Hole);

    private readonly List<Drawn> _drafts = [];
    private readonly List<Vector2> _stroke = [];
    private RipStyle _style = RipStyle.Slash;
    private float _width = 3, _rough = 0.5f;
    private bool _atOnce, _drawing, _back;
    private string _note = "";

    public void Draw()
    {
        // Drawn for gear that is no longer worn.
        _drafts.RemoveAll(d => destroyer.Slots[d.Slot].Equipped != d.Gear);
        var room = ImGui.GetContentRegionAvail();
        var side = 250 * U;
        SewingTab.ChooseView(figure);
        (figure.Highlight, figure.Chosen) = (config.Highlight, null);
        var high = ImGui.GetContentRegionAvail().Y - ImGui.GetTextLineHeight() - 8 * U;
        using (ImRaii.Group())
        {
            var at = ImGui.GetCursorScreenPos();
            var size = new Vector2(room.X - side - 10 * U, high);
            var (mouse, _) = figure.Draw(size, false);
            var active = ImGui.IsItemActive();
            var began = ImGui.IsItemActivated();
            ImGui.GetWindowDrawList().PushClipRect(at, at + size, true);
            Brush(at, mouse, began, active);
            Preview(at);
            ImGui.GetWindowDrawList().PopClipRect();
            ImGui.TextColored(Dim, "Draw with the left button. Turn with the right one, scroll to zoom, Shift + right to move.");
        }
        ImGui.SameLine(0, 10 * U);
        using var panel = ImRaii.Child("side", new Vector2(side, high), true);
        if (!panel)
            return;

        Title("Brush");
        Choice("style", ref _style, (RipStyle.Slash, "Slash"), (RipStyle.Claw, "Claws"), (RipStyle.Hole, "Hole"));
        Say(_style switch
        {
            RipStyle.Slash => "Drag for a cut that is pointed at both ends.",
            RipStyle.Claw => "Drag for three cuts side by side.",
            _ => "Click for a round hole, or drag for a long one.",
        });
        ImGui.TextUnformatted("Width");
        ImGui.SetNextItemWidth(-1);
        ImGui.SliderFloat("##width", ref _width, 0.5f, 20, "%.1f cm", ImGuiSliderFlags.AlwaysClamp | ImGuiSliderFlags.Logarithmic);
        ImGui.TextUnformatted("Ragged edges");
        ImGui.SetNextItemWidth(-1);
        ImGui.SliderFloat("##rough", ref _rough, 0, 1, _rough < 0.02f ? "clean cut" : "%.2f", ImGuiSliderFlags.AlwaysClamp);

        Title("Tear");
        Switch("Tear right away", ref _atOnce, "Otherwise you can draw several and tear them all at once, which is quicker and shares them only once");
        using (ImRaii.Disabled(_drafts.Count == 0))
        {
            if (Main(_drafts.Count switch { 0 => "Tear", 1 => "Tear 1 line", var n => $"Tear {n} lines" }, new Vector2(-1, 0)))
                TearAll();
            var half = new Vector2((ImGui.GetContentRegionAvail().X - ImGui.GetStyle().ItemSpacing.X) / 2, 0);
            if (ImGui.Button("Undo", half))
                _drafts.RemoveAt(_drafts.Count - 1);
            ImGui.SameLine();
            if (ImGui.Button("Clear", half))
                _drafts.Clear();
        }
        if (_note.Length > 0)
            Say(_note, Warn);
        else if (destroyer.Pending > 0)
            Say($"{(destroyer.Progress.Length > 0 ? destroyer.Progress : "Waiting")}...");

        Title("View");
        if (Switch("Show rips", ref config.Highlight, "Outline every rip in the picture"))
            save();
        if (ImGui.Button(_back ? "See the front" : "See the back", new Vector2(-1, 0)))
        {
            _back = !_back;
            figure.Face(_back);
        }
        if (ImGui.Button("Take back a random rip", new Vector2(-1, 0)))
            destroyer.CloseRandom(1, figure.Only);
    }

    public void Stop() => (_drawing, _note) = (false, "");

    private void Brush(Vector2 at, Vector2? mouse, bool began, bool active)
    {
        var draw = ImGui.GetWindowDrawList();
        var radius = _width / 200 * figure.Scale;
        if (mouse is { } m && !_drawing)
        {
            var on = figure.At(m) != null;
            draw.AddCircle(at + m, MathF.Max(2, radius), C(on ? Vector4.One : Dim), 0, 1.5f);
        }
        if (began && ImGui.IsMouseClicked(ImGuiMouseButton.Left) && mouse != null)
        {
            _stroke.Clear();
            (_drawing, _note) = (true, "");
        }
        if (!_drawing)
            return;
        if (ImGui.IsMouseClicked(ImGuiMouseButton.Right))
        {
            // Changed their mind.
            _drawing = false;
            return;
        }
        if (mouse is { } p && (_stroke.Count == 0 || Vector2.Distance(_stroke[^1], p) > 3) && _stroke.Count < 2000)
            _stroke.Add(p);
        for (var i = 1; i < _stroke.Count; ++i)
            draw.AddLine(at + _stroke[i - 1], at + _stroke[i], C(Accent with { W = 0.75f }), MathF.Max(2, _style is RipStyle.Hole ? radius * 2 : radius));
        if (active && ImGui.IsMouseDown(ImGuiMouseButton.Left))
            return;
        _drawing = false;
        Take(radius);
    }

    /// <summary> Turn the line that was drawn into a rip. </summary>
    private void Take(float radius)
    {
        // Where the line starts decides which piece it is for. If it starts beside the character, the first piece it reaches.
        if (_stroke.Select(p => figure.At(p)).FirstOrDefault(h => h is { } x && !Bare(x)) is not { } first)
        {
            _note = "There is no cloth there.";
            return;
        }
        var slot = first.Piece.Slot;
        if (destroyer.Slots[slot].Destroyed)
        {
            _note = "That piece is already destroyed.";
            return;
        }
        var line = _stroke.ToList();
        var length = 0f;
        for (var i = 1; i < line.Count; ++i)
            length += Vector2.Distance(line[i - 1], line[i]);
        // A click with a little shake is still a click.
        if (_style is RipStyle.Hole && length < 5)
            line = [line[0]];
        if (_style is not RipStyle.Hole && length < 8)
        {
            _note = "Drag to draw a cut, or choose Hole to click.";
            return;
        }
        // Claws are thinner than their paw is wide.
        var each = _style is RipStyle.Claw ? _width / 200 * 0.22f : _width / 200;
        List<List<Pick>> cuts = [];
        foreach (var side in _style is RipStyle.Claw ? [-1, 0, 1] : new[] { 0 })
        {
            List<Pick> cut = [];
            for (var i = 0; i < line.Count; ++i)
            {
                var way = line[Math.Min(line.Count - 1, i + 3)] - line[Math.Max(0, i - 3)];
                var off = way.LengthSquared() > 0.01f ? new Vector2(-way.Y, way.X) / way.Length() * side * radius * 0.9f : Vector2.Zero;
                // The outer ones reach less far.
                if (side != 0 && (i < line.Count * 0.12f || i > line.Count * 0.9f))
                    continue;
                if (figure.At(line[i] + off) is not { } h || h.Piece.Slot != slot)
                    continue;
                // Don't jump from an arm to the chest behind it.
                if (cut.Count > 0 && Vector3.Distance(cut[^1].At, h.At) > 0.06f + 0.02f * Vector2.Distance(line[Math.Max(0, i - 1)], line[i]) / MathF.Max(1, figure.Scale / 100))
                    continue;
                cut.Add(h);
            }
            if (cut.Count > 0)
                cuts.Add(cut);
        }
        if (Stroke.ToRip(_style, cuts.Select(c => c.Select(h => (h.Own, h.OwnNormal)).ToList()).ToList(), each, _rough, Random.Shared.Next(1, 100000)) is not { } rip)
        {
            _note = "There is no cloth there.";
            return;
        }
        var normal = figure.Now?.Frame.Camera.Axes.Near ?? Vector3.UnitZ;
        _drafts.Add(new Drawn(slot, destroyer.Slots[slot].Equipped, rip, cuts.Select(c => c.Select(h => h.At).ToList()).ToList(), normal, each, _style is RipStyle.Hole));
        if (_atOnce)
            TearAll();
    }

    /// <summary> Gear can bring skin of its own, and a hole shows the body. Neither can be torn. </summary>
    private static bool Bare(Pick p) => p.Skin && p.Rip < 0;

    private void TearAll()
    {
        foreach (var d in _drafts)
            destroyer.AddRip(d.Slot, d.Rip);
        _drafts.Clear();
    }

    private void Preview(Vector2 at)
    {
        if (!figure.Ready)
            return;
        var draw = ImGui.GetWindowDrawList();
        var near = figure.Now!.Value.Frame.Camera.Axes.Near;
        foreach (var d in _drafts)
        {
            if (figure.Only is { } only && only != d.Slot)
                continue;
            // Fainter from behind, where the cloth is in the way.
            var color = C(Accent with { W = Vector3.Dot(near, d.Normal) > 0 ? 0.8f : 0.2f });
            var thick = MathF.Max(2, d.Radius * figure.Scale * (d.Hole ? 2 : 1.4f));
            foreach (var line in d.Lines)
            {
                if (line.Count == 1)
                    draw.AddCircleFilled(at + figure.Project(line[0]), thick / 2, color);
                for (var i = 1; i < line.Count; ++i)
                    draw.AddLine(at + figure.Project(line[i - 1]), at + figure.Project(line[i]), color, thick);
            }
        }
    }
}
