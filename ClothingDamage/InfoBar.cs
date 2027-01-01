using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Gui.Dtr;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Plugin.Services;
using ClothingDamage.Core;
using static ClothingDamage.Style;

namespace ClothingDamage;

/// <summary> The entry in the server info bar, and the panel that appears when the mouse is over it. </summary>
public sealed partial class InfoBar : IDisposable
{
    private readonly Config _config;
    private readonly Destroyer _destroyer;
    private readonly IDtrBar _bar;
    private readonly IFramework _framework;
    private readonly IClientState _client;
    private readonly IPluginLog _log;
    private readonly Func<float> _scale;
    private readonly Action _open;
    private readonly Action<int?> _piece;
    private readonly float?[] _item = new float?[5];
    private IDtrBarEntry? _entry;
    private DateTime _next;
    private string _text = "";
    private bool _failed;

    public InfoBar(Config config, Destroyer destroyer, IDtrBar bar, IFramework framework, IClientState client, IPluginLog log, Func<float> scale, Action open, Action<int?> piece)
    {
        (_config, _destroyer, _bar, _framework, _client, _log) = (config, destroyer, bar, framework, client, log);
        (_scale, _open, _piece) = (scale, open, piece);
        framework.Update += Tick;
    }

    private void Tick(IFramework _)
    {
        if (DateTime.UtcNow < _next || _failed)
            return;
        _next = DateTime.UtcNow.AddSeconds(0.5);
        try
        {
            for (var i = 0; i < 5; ++i)
                _item[i] = Game.Durability(i)?.Durability;
            if (!_config.InfoBar)
            {
                Remove();
                return;
            }
            if (_entry == null)
            {
                _entry = _bar.Get("Clothing Damage");
                _entry.OnClick = _ => _open();
                _text = "";
            }
            _entry.Shown = _client.IsLoggedIn;
            var text = Text();
            if (text != _text)
                _entry.Text = _text = text;
        }
        catch (Exception e)
        {
            _failed = true;
            _log.Warning(e, "Could not show the entry in the server info bar");
        }
    }

    /// <summary> Clothing counts as a whole, unless the player wants the worst piece. With durability, the lowest item is the one to know about. </summary>
    private string Text()
    {
        var what = _config.BarShows;
        // Say which of the two it is.
        if (what is BarShows.Lower)
            what = Overall(BarShows.Durability) is { } d && (Overall(BarShows.Clothing) is not { } m || d < m) ? BarShows.Durability : BarShows.Clothing;
        return Overall(what) is { } all ? $"{what} {Percent(all)}" : "Clothing Damage";
    }

    private float? Overall(BarShows what)
    {
        var all = Enumerable.Range(0, 5).Select(i => Value(i, what, false));
        return what is BarShows.Clothing && !_config.BarWorst ? all.Average() : all.Min();
    }

    /// <summary> Rounded down, so that 100% means nothing is wrong and 0% that it's really gone. </summary>
    private static string Percent(float v) => $"{(int)MathF.Floor(v * 100 + 0.01f)}%";

    /// <param name="scaled"> Count cloth from whole to destroyed instead of from whole to nothing. </param>
    private float? Value(int slot, BarShows what, bool scaled)
    {
        var item = _item[slot];
        var cloth = _destroyer.Cloth(slot, scaled);
        return what switch
        {
            BarShows.Durability => item,
            BarShows.Clothing   => cloth,
            _                   => item is { } a && cloth is { } b ? MathF.Min(a, b) : item ?? cloth,
        };
    }

    /// <summary> Call while drawing windows. </summary>
    public void Draw()
    {
        DrawOnScreen();
        if (!_config.InfoBar || !_config.BarFigure || _entry is not { Shown: true, UserHidden: false } entry)
            return;
        var (low, high) = entry.ScreenBounds;
        // The size leaves out the scale from the HUD layout, and windows can be measured from the corner of the screen.
        var corner = ImGui.GetMainViewport().Pos;
        (low, high) = (corner + low, corner + low + (high - low) * _scale());
        var mouse = ImGui.GetMousePos();
        // Not while something of the player's lies on top of it.
        if (high.X <= low.X || mouse.X < low.X || mouse.Y < low.Y || mouse.X > high.X || mouse.Y > high.Y || ImGui.GetIO().WantCaptureMouse)
            return;
        Show(low, high);
    }

    // ---- The panel ----

    public void Show(Vector2 low, Vector2 high)
    {
        Push();
        try
        {
            var size = new Vector2(384, 194) * U;
            var view = ImGui.GetMainViewport();
            Vector2 from = view.Pos + new Vector2(4 * U), to = view.Pos + view.Size - size - new Vector2(4 * U);
            // The bar can be anywhere, so open towards the side with more room.
            var below = (low.Y + high.Y) / 2 < view.Pos.Y + view.Size.Y / 2;
            var at = new Vector2((low.X + high.X - size.X) / 2, below ? high.Y + 6 * U : low.Y - size.Y - 6 * U);
            ImGui.SetNextWindowPos(Vector2.Max(from, Vector2.Min(to, at)));
            ImGui.SetNextWindowSize(size);
            ImGui.PushStyleColor(ImGuiCol.WindowBg, Card with { W = 0.97f });
            ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 10 * U);
            if (ImGui.Begin("###ClothingDamageGear", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoInputs | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoMove
              | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoDocking))
                Contents(ImGui.GetWindowDrawList(), ImGui.GetWindowPos(), size);
            ImGui.End();
            ImGui.PopStyleVar();
            ImGui.PopStyleColor();
        }
        finally
        {
            Pop();
        }
    }

    private void Contents(ImDrawListPtr draw, Vector2 at, Vector2 size)
    {
        var blink = 0.5f + 0.5f * MathF.Sin((float)(ImGui.GetTime() % 1000) * 4);
        var pad = 14 * U;
        var tall = size.Y - 2 * pad;
        var wide = tall * Person.Size.X / Person.Size.Y;
        DrawFigure(draw, at + new Vector2(pad), tall);

        // What the player chose comes first, with bars and colours. The other is there to compare, and stays plain.
        var second = _config.BarShows is BarShows.Durability ? BarShows.Clothing : BarShows.Durability;
        var first = _config.BarShows is BarShows.Durability ? BarShows.Durability : BarShows.Clothing;
        float names = at.X + pad + wide + 16 * U, left = names + 58 * U, right = at.X + size.X - pad, bar = 116 * U;
        var row = (size.Y - 2 * pad) / 6;
        var text = ImGui.GetTextLineHeight();
        float Middle(int line) => at.Y + pad + row * line + (row - text) / 2;
        draw.AddText(new Vector2(left, Middle(0)), C(Accent), first.ToString());
        Right(draw, right, Middle(0), second.ToString(), Dim);
        for (var i = 0; i < 5; ++i)
        {
            var y = Middle(i + 1);
            draw.AddText(new Vector2(names, y), C(Value(i, BarShows.Lower, false) == null ? Dim : Style.Text), Game.SlotNames[i]);
            Meter(draw, new Vector2(left, y - 1 * U), new Vector2(bar, text + 2 * U), Text(i, first), Value(i, first, false), Value(i, first, true), blink);
            // Both count when it's about the lower one.
            var shade = Value(i, second, true);
            Right(draw, right, y, Text(i, second), shade == null || _config.BarShows is not BarShows.Lower || shade >= 0.75f ? Dim : shade <= 0 ? Doll.Red : Doll.Color(shade));
        }
    }

    private static void Right(ImDrawListPtr draw, float x, float y, string text, Vector4 color)
        => draw.AddText(new Vector2(x - ImGui.CalcTextSize(text).X, y), C(color), text);

    private string Text(int slot, BarShows what)
        => what is BarShows.Clothing && _destroyer.Cloth(slot) <= 0 ? "destroyed"
            : what is BarShows.Clothing && Hidden(slot) ? "hidden"
            : Value(slot, what, false) is { } v ? Percent(v) : "-";

    /// <summary> Something is equipped here, but the character doesn't show it, so there is nothing to tear either. </summary>
    private bool Hidden(int slot) => _item[slot] != null && (_destroyer.Slots[slot].Equipped & 0xFFFF) == 0;

    /// <param name="real"> The number the length stands for. </param>
    /// <param name="shade"> The number that decides the colour. </param>
    private static void Meter(ImDrawListPtr draw, Vector2 at, Vector2 size, string text, float? real, float? shade, float blink)
    {
        var width = ImGui.CalcTextSize(text);
        var color = shade >= 0.75f ? Good : Doll.Color(shade, blink);
        var round = size.Y / 2;
        if (real is { } part)
        {
            draw.AddRectFilled(at, at + size, C(part <= 0 ? color with { W = 0.45f } : Field), round);
            if (part > 0.001f)
            {
                // Cut off instead of squeezed, so that the round end keeps its shape.
                draw.PushClipRect(at, at + new Vector2(size.X * Math.Min(1, part), size.Y), true);
                draw.AddRectFilled(at, at + size, C(color with { W = 0.62f }), round);
                draw.PopClipRect();
            }
            var t = at + (size - width) / 2;
            draw.AddText(t + new Vector2(1), C(new Vector4(0, 0, 0, 0.7f)), text);
            draw.AddText(t, C(Style.Text), text);
        }
        else
            draw.AddText(at + new Vector2(2 * U, (size.Y - width.Y) / 2), C(Dim), text);
    }

    private void Remove()
    {
        _entry?.Remove();
        _entry = null;
    }

    public void Dispose()
    {
        _framework.Update -= Tick;
        Remove();
    }
}
