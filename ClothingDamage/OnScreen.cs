using System.Numerics;
using Dalamud.Bindings.ImGui;
using ClothingDamage.Core;
using static ClothingDamage.Style;

namespace ClothingDamage;

/// <summary> The figure on its own, which appears on screen when gear gets low. </summary>
public sealed partial class InfoBar
{
    /// <summary> Whether all gear together, or any piece, is below what the player set. </summary>
    private bool Low()
    {
        var all = Enumerable.Range(0, 5).Select(i => Value(i, _config.BarShows, false)).OfType<float>().ToList();
        return all.Count > 0 && (all.Average() * 100 < _config.OnScreenTotal || all.Min() * 100 < _config.OnScreenPiece);
    }

    /// <summary> Whether exactly the keys that open the window are held. </summary>
    private bool Holding()
    {
        var io = ImGui.GetIO();
        return _config.OnScreenKeys is not Held.Off && _config.OnScreenKeys == (io.KeyCtrl, io.KeyShift, io.KeyAlt) switch
        {
            (true, false, false) => Held.Ctrl,
            (false, true, false) => Held.Shift,
            (false, false, true) => Held.Alt,
            (true, true, false)  => Held.CtrlShift,
            (true, false, true)  => Held.CtrlAlt,
            (false, true, true)  => Held.ShiftAlt,
            (true, true, true)   => Held.All,
            _                    => Held.Off,
        };
    }

    private void DrawOnScreen()
    {
        // While it isn't locked it's always there, so that it can be placed.
        var locked = _config.OnScreenLocked;
        if (!_config.OnScreen || !_client.IsLoggedIn || locked && !Low())
            return;
        Push();
        try
        {
            var view = ImGui.GetMainViewport();
            var size = new Vector2(120, 246) * U;
            // Where it's put and how large it is gets saved together with all other windows.
            ImGui.SetNextWindowPos(view.Pos + new Vector2(view.Size.X * 0.72f, view.Size.Y * 0.55f), ImGuiCond.FirstUseEver);
            ImGui.SetNextWindowSize(size, ImGuiCond.FirstUseEver);
            ImGui.SetNextWindowSizeConstraints(new Vector2(36, 70) * U, new Vector2(700, 1400) * U);
            ImGui.PushStyleColor(ImGuiCol.WindowBg, Card with { W = 0.55f });
            ImGui.PushStyleColor(ImGuiCol.Border, Accent with { W = 0.8f });
            ImGui.PushStyleColor(ImGuiCol.ResizeGrip, Accent);
            ImGui.PushStyleColor(ImGuiCol.ResizeGripHovered, Vector4.One);
            ImGui.PushStyleColor(ImGuiCol.ResizeGripActive, Vector4.One);
            ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 8 * U);
            ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, locked ? 0 : 1);
            ImGui.PushStyleVar(ImGuiStyleVar.WindowMinSize, new Vector2(36, 70) * U);
            var flags = ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoDocking
              | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoBringToFrontOnFocus;
            // The mouse only goes through as long as the keys aren't held, or the click would end up in the game.
            var holding = Holding();
            if (locked)
                flags |= ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoBackground | (holding ? 0 : ImGuiWindowFlags.NoInputs);
            else if (holding)
                flags |= ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoResize;
            if (ImGui.Begin("###ClothingDamageFigure", flags))
            {
                var at = ImGui.GetWindowPos();
                var room = ImGui.GetWindowSize();
                // As large as fits, whatever the shape of the window.
                var tall = MathF.Min(room.Y - 8 * U, (room.X - 8 * U) * Person.Size.Y / Person.Size.X);
                var wide = tall * Person.Size.X / Person.Size.Y;
                var corner = at + (room - new Vector2(wide, tall)) / 2;
                var choosing = holding && ImGui.IsWindowHovered();
                var mouse = ImGui.GetMousePos();
                var slot = choosing && _config.Sewing ? Person.SlotAt((mouse - corner) * (Person.Size.Y / tall)) : null;
                DrawFigure(ImGui.GetWindowDrawList(), corner, tall, true, slot);
                if (choosing)
                {
                    if (_config.Sewing)
                    {
                        ImGui.SetMouseCursor(ImGuiMouseCursor.None);
                        Needle.Draw(ImGui.GetForegroundDrawList(), mouse, 62 * U, ImGui.GetTime());
                    }
                    else
                        ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                    if (ImGui.IsMouseClicked((ImGuiMouseButton)Math.Clamp(_config.OnScreenButton, 0, 2)))
                        _piece(slot);
                }
                else if (!locked && ImGui.IsWindowHovered())
                {
                    ImGui.BeginTooltip();
                    ImGui.TextUnformatted("Drag to move, or pull the corner to resize.\nThen turn on \"Click through\" in Settings, On screen");
                    ImGui.EndTooltip();
                }
            }
            ImGui.End();
            ImGui.PopStyleVar(3);
            ImGui.PopStyleColor(5);
        }
        finally
        {
            Pop();
        }
    }

    private void DrawFigure(ImDrawListPtr draw, Vector2 at, float tall, bool shadow = false, int? chosen = null)
    {
        var blink = 0.5f + 0.5f * MathF.Sin((float)(ImGui.GetTime() % 1000) * 4);
        var scale = tall / Person.Size.Y;
        foreach (var shape in Person.Shapes)
        {
            // Gear that is hidden or not there is see-through.
            var color = shape.Slot is 0 && Hidden(0) ? Doll.Empty : Doll.Color(Value(shape.Slot, _config.BarShows, true), blink);
            // The piece the mouse is on stands out.
            if (chosen is { } c)
                color = shape.Slot == c ? Vector4.Lerp(color, Vector4.One, 0.35f) with { W = 1 } : color with { W = color.W * 0.45f };
            // Keeps it readable in front of bright scenery.
            if (shadow)
                DrawShape(draw, shape, at + new Vector2(1.5f * U), scale, new Vector4(0, 0, 0, 0.55f * color.W));
            DrawShape(draw, shape, at, scale, color);
        }
    }

    /// <summary> Filled, with an edge that fades out over one pixel so that it looks smooth. </summary>
    private static void DrawShape(ImDrawListPtr draw, Person.Shape shape, Vector2 at, float scale, Vector4 color)
    {
        var count = shape.Points.Length;
        draw.PrimReserve(shape.Triangles.Length + count * 6, count * 2);
        var first = draw.VtxCurrentIdx;
        var white = ImGui.GetFontTexUvWhitePixel();
        uint full = C(color), none = C(color with { W = 0 });
        for (var i = 0; i < count; ++i)
        {
            var p = at + shape.Points[i] * scale;
            draw.PrimWriteVtx(p - shape.Out[i] * 0.5f, white, full);
            draw.PrimWriteVtx(p + shape.Out[i] * 0.5f, white, none);
        }
        void Index(int i) => draw.PrimWriteIdx((ushort)(first + i));
        foreach (var i in shape.Triangles)
            Index(i * 2);
        foreach (var (from, to) in shape.Edges)
            for (var i = from; i < to; ++i)
            {
                int a = i * 2, b = (i + 1 == to ? from : i + 1) * 2;
                Index(a); Index(b); Index(b + 1);
                Index(a); Index(b + 1); Index(a + 1);
            }
    }
}
