using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace ClothingDamage;

/// <summary> Colours and small building blocks that make up the look of the window. </summary>
public static class Style
{
    public static readonly Vector4 Accent = new(0.88f, 0.36f, 0.38f, 1), Gold = new(1, 0.80f, 0.42f, 1), Dim = new(0.66f, 0.65f, 0.70f, 1), Warn = new(1, 0.66f, 0.35f, 1),
        Good = new(0.50f, 0.82f, 0.60f, 1), Text = new(0.94f, 0.93f, 0.96f, 1), Back = new(0.095f, 0.09f, 0.115f, 1), Card = new(0.14f, 0.135f, 0.17f, 1),
        Field = new(0.21f, 0.20f, 0.25f, 1), FieldHot = new(0.28f, 0.265f, 0.33f, 1), Ink = new(0.13f, 0.06f, 0.07f, 1);
    private static readonly Vector4 AccentHot = new(0.96f, 0.47f, 0.48f, 1);

    /// <summary> Everything is measured in this, so it grows with the font size the player chose. </summary>
    public static float U { get; private set; } = 1;

    private static readonly (ImGuiCol, Vector4)[] Colors =
    [
        (ImGuiCol.ChildBg, Card), (ImGuiCol.FrameBg, Field), (ImGuiCol.FrameBgHovered, FieldHot), (ImGuiCol.FrameBgActive, FieldHot),
        (ImGuiCol.Button, Field), (ImGuiCol.ButtonHovered, FieldHot), (ImGuiCol.ButtonActive, Accent with { W = 0.6f }),
        (ImGuiCol.SliderGrab, Accent), (ImGuiCol.SliderGrabActive, AccentHot), (ImGuiCol.CheckMark, Accent), (ImGuiCol.PlotHistogram, Accent),
        (ImGuiCol.Header, Field), (ImGuiCol.HeaderHovered, FieldHot), (ImGuiCol.HeaderActive, FieldHot), (ImGuiCol.PopupBg, Back), (ImGuiCol.Text, Text), (ImGuiCol.TextDisabled, Dim),
        (ImGuiCol.Separator, Field), (ImGuiCol.Border, Field),
    ];

    public static void Push()
    {
        U = ImGui.GetFontSize() / 17;
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 6 * U);
        ImGui.PushStyleVar(ImGuiStyleVar.GrabRounding, 6 * U);
        ImGui.PushStyleVar(ImGuiStyleVar.ChildRounding, 10 * U);
        ImGui.PushStyleVar(ImGuiStyleVar.PopupRounding, 6 * U);
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(9, 5) * U);
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(8, 7) * U);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(12, 10) * U);
        foreach (var (c, v) in Colors)
            ImGui.PushStyleColor(c, v);
    }

    public static void Pop()
    {
        ImGui.PopStyleColor(Colors.Length);
        ImGui.PopStyleVar(7);
    }

    public static uint C(Vector4 c) => ImGui.GetColorU32(c);

    public static void Tip(string? text)
    {
        if (text != null && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            Hint(text);
    }

    public static void Hint(string text)
    {
        ImGui.BeginTooltip();
        ImGui.PushTextWrapPos(340 * U);
        ImGui.TextUnformatted(text);
        ImGui.PopTextWrapPos();
        ImGui.EndTooltip();
    }

    public static void Say(string text, Vector4? color = null)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, color ?? Dim);
        ImGui.PushTextWrapPos();
        ImGui.TextUnformatted(text);
        ImGui.PopTextWrapPos();
        ImGui.PopStyleColor();
    }

    public static void Title(string text)
    {
        ImGui.Dummy(new Vector2(0, 3 * U));
        ImGui.TextColored(Accent, text);
    }

    public static bool Switch(string label, ref bool on, string? tip = null)
    {
        var size = new Vector2(34, 19) * U;
        var at = ImGui.GetCursorScreenPos();
        var text = ImGui.CalcTextSize(label, true);
        var high = MathF.Max(size.Y, text.Y);
        var hit = ImGui.InvisibleButton(label, new Vector2(size.X + 8 * U + text.X, high));
        if (hit)
            on = !on;
        var hot = ImGui.IsItemHovered();
        Tip(tip);
        var draw = ImGui.GetWindowDrawList();
        Knob(draw, at + new Vector2(0, (high - size.Y) / 2), on, hot);
        draw.AddText(at + new Vector2(size.X + 8 * U, (high - text.Y) / 2), C(on ? Text : Dim), label.Split("##")[0]);
        return hit;
    }

    public static void Knob(ImDrawListPtr draw, Vector2 a, bool on, bool hot)
    {
        var size = new Vector2(34, 19) * U;
        draw.AddRectFilled(a, a + size, C(on ? Accent : hot ? FieldHot : Field), size.Y / 2);
        draw.AddCircleFilled(a + new Vector2(on ? size.X - size.Y / 2 : size.Y / 2, size.Y / 2), size.Y / 2 - 3 * U, C(on ? Vector4.One : Dim));
    }

    /// <summary> A title with a line behind it that goes all the way across. </summary>
    public static void Section(string text)
    {
        // Not at the very top, where there is enough room already.
        if (ImGui.GetCursorPosY() > 24 * U)
            ImGui.Dummy(new Vector2(0, 5 * U));
        var at = ImGui.GetCursorScreenPos();
        var size = new Vector2(ImGui.GetContentRegionAvail().X, ImGui.GetTextLineHeight() + 6 * U);
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(at, at + new Vector2(3 * U, size.Y), C(Accent), 1.5f * U);
        draw.AddText(at + new Vector2(11 * U, 3 * U), C(Text), text);
        var from = at + new Vector2(21 * U + ImGui.CalcTextSize(text).X, size.Y / 2);
        draw.AddLine(from, at + new Vector2(size.X, size.Y / 2), C(FieldHot), 1);
        ImGui.Dummy(size);
    }

    /// <summary> The font with icons, if there is one. </summary>
    public static Func<ImFontPtr>? Icons;

    public static void Icon(ImDrawListPtr draw, Dalamud.Interface.FontAwesomeIcon icon, Vector2 middle, Vector4 color)
    {
        if (Icons == null)
            return;
        ImGui.PushFont(Icons());
        var text = ((char)icon).ToString();
        draw.AddText(middle - ImGui.CalcTextSize(text) / 2, C(color), text);
        ImGui.PopFont();
    }

    /// <summary> The one button that matters most. </summary>
    public static bool Main(string label, Vector2 size = default)
    {
        ImGui.PushStyleColor(ImGuiCol.Button, Accent);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, AccentHot);
        ImGui.PushStyleColor(ImGuiCol.Text, Ink);
        var hit = ImGui.Button(label, size);
        ImGui.PopStyleColor(3);
        return hit;
    }

    /// <summary> Buttons that belong together, of which one is chosen. They wrap onto more lines when there is no room. </summary>
    public static bool Choice<T>(string id, ref T value, params ReadOnlySpan<(T Value, string Name)> options)
    {
        var draw = ImGui.GetWindowDrawList();
        var start = ImGui.GetCursorScreenPos();
        var room = ImGui.GetContentRegionAvail().X;
        var gap = 5 * U;
        var high = ImGui.GetFrameHeight() + 2 * U;
        var at = Vector2.Zero;
        var hit = false;
        for (var i = 0; i < options.Length; ++i)
        {
            var text = ImGui.CalcTextSize(options[i].Name);
            var size = new Vector2(text.X + 24 * U, high);
            if (at.X > 0 && at.X + size.X > room)
                at = new Vector2(0, at.Y + high + gap);
            var a = start + at;
            ImGui.SetCursorScreenPos(a);
            if (ImGui.InvisibleButton($"##{id}{i}", size))
                (value, hit) = (options[i].Value, true);
            var on = EqualityComparer<T>.Default.Equals(value, options[i].Value);
            draw.AddRectFilled(a, a + size, C(on ? Accent : ImGui.IsItemHovered() ? FieldHot : Field), size.Y / 2);
            draw.AddText(a + (size - text) / 2, C(on ? Ink : Text), options[i].Name);
            at.X += size.X + gap;
        }
        ImGui.SetCursorScreenPos(start);
        ImGui.Dummy(new Vector2(room, at.Y + high));
        return hit;
    }

    public static void Bar(float part, string text, Vector4 color, float width = -1)
    {
        var size = new Vector2(width < 0 ? ImGui.GetContentRegionAvail().X : width, ImGui.GetFrameHeight());
        var at = ImGui.GetCursorScreenPos();
        ImGui.Dummy(size);
        var draw = ImGui.GetWindowDrawList();
        // A little lower than a button, but in line with one.
        Vector2 a = at + new Vector2(0, 3 * U), b = at + size - new Vector2(0, 3 * U);
        var round = (b.Y - a.Y) / 2;
        draw.AddRectFilled(a, b, C(Field), round);
        part = Math.Clamp(float.IsFinite(part) ? part : 0, 0, 1);
        if (part > 0.001f)
        {
            // Cut off instead of squeezed, so that the round end keeps its shape.
            draw.PushClipRect(a, new Vector2(a.X + (b.X - a.X) * part, b.Y), true);
            draw.AddRectFilled(a, b, C(color with { W = 0.62f }), round);
            draw.PopClipRect();
        }
        var t = a + (b - a - ImGui.CalcTextSize(text)) / 2;
        draw.AddText(t + new Vector2(1), C(new Vector4(0, 0, 0, 0.7f)), text);
        draw.AddText(t, C(Text), text);
    }
}

/// <summary> Draws the sewing game into the window. </summary>
public readonly struct ImPaint(ImDrawListPtr draw, Vector2 at) : Core.IPaint
{
    public void Shape(ReadOnlySpan<Vector2> convex, Vector4 color)
    {
        // Smoothed edges would leave a gap between neighbours.
        var flags = draw.Flags;
        draw.Flags &= ~ImDrawListFlags.AntiAliasedFill;
        for (var i = 2; i < convex.Length; ++i)
            draw.AddTriangleFilled(at + convex[0], at + convex[i - 1], at + convex[i], Style.C(color));
        draw.Flags = flags;
    }

    public void Line(Vector2 a, Vector2 b, Vector4 color, float thick) => draw.AddLine(at + a, at + b, Style.C(color), thick);
    public void Dot(Vector2 p, float radius, Vector4 color) => draw.AddCircleFilled(at + p, radius, Style.C(color));
    public void Ring(Vector2 p, float radius, Vector4 color, float thick) => draw.AddCircle(at + p, radius, Style.C(color), 0, thick);
}
