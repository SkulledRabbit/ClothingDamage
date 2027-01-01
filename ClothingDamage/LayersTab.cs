using System.Numerics;
using ClothingDamage.Core;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;
using static ClothingDamage.Style;

namespace ClothingDamage;

/// <summary> Choose what shows beneath each piece of gear. </summary>
public sealed class LayersTab(Config config, Layers layers, IDresser dresser, IDataManager data, ITextureProvider textures, System.Action save)
{
    private int _slot = 1;
    private string _search = "";
    private List<Dresser.Mod>? _mods;
    private List<(byte Id, string Name, uint Color)>? _dyes;
    private readonly Dictionary<string, List<(string Group, string[] Options, bool One)>> _options = [];
    private bool _edited;

    /// <summary> Something else is on screen, so nothing is tried on anymore. </summary>
    public void Stop()
    {
        layers.StopTrying();
        // Mods may have been installed by the next time.
        _mods = null;
        _options.Clear();
    }

    private List<Layer> Mine => config.Layers[_slot];

    public void Draw()
    {
        if (Switch("Use layers", ref config.UseLayers, "When a piece is destroyed, the next layer shows and can be ripped as well. The last one in the list always stays on"))
        {
            if (!config.UseLayers)
                layers.StopTrying();
            save();
        }
        if (!dresser.Ready)
            Say("Glamourer isn't running. Layers need it to change what you wear.", Warn);
        if (layers.Problem.Length > 0)
            Say(layers.Problem, Warn);
        var slot = _slot;
        if (Choice("slot", ref slot, (0, "Head"), (1, "Body"), (2, "Hands"), (3, "Legs"), (4, "Feet")))
        {
            layers.StopTrying();
            _slot = slot;
        }

        using var page = ImRaii.Child($"layers{_slot}", new Vector2(-1, -1), true);
        if (!page)
            return;
        using var off = ImRaii.Disabled(!config.UseLayers);
        _edited = false;
        Step(1, "What you're wearing", layers.Top(_slot) != null ? "destroyed" : null, layers.Top(_slot) == null && layers.Trying(_slot) == null);
        for (var i = 0; i < Mine.Count; ++i)
        {
            Arrow();
            using var id = ImRaii.PushId(i);
            if (!Show(i))
                break;
        }
        if (Mine.Count == 0)
            Say("No layers, so your small clothes show when it's destroyed.");
        ImGui.Dummy(new Vector2(0, 4 * U));
        if (Main("+ Add a layer"))
        {
            layers.StopTrying();
            // Above the last one, because that is what stays on.
            Mine.Insert(Math.Max(0, Mine.Count - 1), new Layer());
            _edited = true;
        }
        if (!_edited)
            return;
        save();
        layers.Edited(_slot);
    }

    // ---- The chain ----

    private static void Number(int n, bool now)
    {
        var at = ImGui.GetCursorScreenPos();
        var size = ImGui.GetFrameHeight();
        var draw = ImGui.GetWindowDrawList();
        draw.AddCircleFilled(at + new Vector2(size / 2), size / 2 - U, C(now ? Accent : FieldHot));
        var text = n.ToString();
        draw.AddText(at + (new Vector2(size) - ImGui.CalcTextSize(text)) / 2, C(now ? Ink : Style.Text), text);
        ImGui.Dummy(new Vector2(size));
    }

    private static void Step(int n, string name, string? note, bool now)
    {
        Number(n, now);
        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(name);
        if (note == null)
            return;
        ImGui.SameLine();
        ImGui.TextColored(Dim, note);
    }

    private static void Arrow()
    {
        var at = ImGui.GetCursorScreenPos() + new Vector2(ImGui.GetFrameHeight() / 2, 0);
        ImGui.GetWindowDrawList().AddLine(at, at + new Vector2(0, 9 * U), C(FieldHot), 2 * U);
        ImGui.Dummy(new Vector2(0, 7 * U));
    }

    /// <returns> False if the list changed, so the rest has to wait for the next frame. </returns>
    private bool Show(int i)
    {
        var l = Mine[i];
        var gear = l.Small ? null : dresser.For(_slot).FirstOrDefault(g => g.Id == l.Item);
        var on = layers.Top(_slot) != null && layers.Now(_slot) == l;
        var trying = layers.Trying(_slot) == i;
        Number(i + 2, on || trying);
        ImGui.SameLine();
        var buttons = 3 * (ImGui.GetFrameHeight() + 4 * U) + 84 * U;
        var wide = ImGui.GetContentRegionAvail().X - buttons;
        if (ItemButton(l.Small ? "Small clothes" : gear?.Name ?? "Choose an item...", gear?.Icon ?? 0, new Vector2(wide, ImGui.GetFrameHeight())))
        {
            _search = "";
            ImGui.OpenPopup("item");
        }
        ChooseItem(l);

        ImGui.SameLine(0, 4 * U);
        using (ImRaii.Disabled(gear == null && !l.Small || layers.Top(_slot) != null || !dresser.Ready))
            if (ImGui.Button(trying ? "Take off" : "Try on", new Vector2(80 * U, 0)))
            {
                if (trying)
                    layers.StopTrying();
                else
                    layers.Try(_slot, i);
            }
        Tip(layers.Top(_slot) != null ? "Repair this piece first" : "Wear it now to see what it looks like. It comes off when you leave this tab");
        var square = new Vector2(ImGui.GetFrameHeight());
        ImGui.SameLine(0, 4 * U);
        using (ImRaii.Disabled(i == 0))
            if (ImGui.ArrowButton("up", ImGuiDir.Up))
                return Swap(i, i - 1);
        ImGui.SameLine(0, 4 * U);
        using (ImRaii.Disabled(i == Mine.Count - 1))
            if (ImGui.ArrowButton("down", ImGuiDir.Down))
                return Swap(i, i + 1);
        ImGui.SameLine(0, 4 * U);
        if (ImGui.Button("X", square))
        {
            layers.StopTrying();
            Mine.RemoveAt(i);
            _edited = true;
            return false;
        }
        Tip("Remove this layer");

        ImGui.Indent(ImGui.GetFrameHeight() + 8 * U);
        if (gear is { Dyes: > 0 })
        {
            Dye("Dye 1", ref l.Dye);
            if (gear.Dyes > 1)
            {
                ImGui.SameLine(0, 12 * U);
                Dye("Dye 2", ref l.SecondDye);
            }
        }
        if (i == Mine.Count - 1)
            ImGui.TextColored(Dim, "Stays on, whatever happens.");
        else if (l.Small)
            Say("There is nothing to rip on small clothes, so the layers after this never show.", Warn);
        ShowMods(l);
        ImGui.Unindent(ImGui.GetFrameHeight() + 8 * U);
        return true;
    }

    private bool Swap(int a, int b)
    {
        layers.StopTrying();
        (Mine[a], Mine[b]) = (Mine[b], Mine[a]);
        _edited = true;
        return false;
    }

    // ---- Items ----

    private void Picture(uint icon, Vector2 at, float size)
    {
        if (icon > 0 && textures.GetFromGameIcon(new GameIconLookup(icon)).GetWrapOrDefault() is { } t)
            ImGui.GetWindowDrawList().AddImageRounded(t.Handle, at, at + new Vector2(size), Vector2.Zero, Vector2.One, uint.MaxValue, 4 * U);
    }

    private bool ItemButton(string name, uint icon, Vector2 size)
    {
        var at = ImGui.GetCursorScreenPos();
        var hit = ImGui.InvisibleButton(name, size);
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(at, at + size, C(ImGui.IsItemHovered() ? FieldHot : Field), 6 * U);
        var room = icon > 0 ? size.Y + 4 * U : 9 * U;
        Picture(icon, at + new Vector2(2 * U), size.Y - 4 * U);
        draw.PushClipRect(at, at + size, true);
        draw.AddText(at + new Vector2(room, (size.Y - ImGui.GetTextLineHeight()) / 2), C(Style.Text), name);
        draw.PopClipRect();
        return hit;
    }

    private static bool Popup(string id, string hint, ref string search)
    {
        ImGui.SetNextWindowSize(new Vector2(420, 380) * U);
        if (!ImGui.BeginPopup(id))
            return false;
        if (ImGui.IsWindowAppearing())
            ImGui.SetKeyboardFocusHere();
        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##search", hint, ref search, 80);
        return true;
    }

    private void ChooseItem(Layer l)
    {
        if (!Popup("item", "Search items by name", ref _search))
            return;
        var some = dresser.For(_slot).Where(g => g.Name.Contains(_search, StringComparison.OrdinalIgnoreCase)).Take(101).ToList();
        using (ImRaii.Child("list"))
        {
            if ("Small clothes".Contains(_search, StringComparison.OrdinalIgnoreCase) && Entry(new Dresser.Gear(0, "Small clothes", 0, 0), l.Small))
            {
                (l.Small, l.Item, l.Dye, l.SecondDye, _edited) = (true, 0, 0, 0, true);
                ImGui.CloseCurrentPopup();
            }
            foreach (var g in some.Take(100))
                if (Entry(g, g.Id == l.Item))
                {
                    Wear(l, g);
                    ImGui.CloseCurrentPopup();
                }
            if (some.Count == 0)
                Say("Nothing matches that.");
            else if (some.Count > 100)
                Say("There are more. Type a longer name to find them.");
        }
        ImGui.EndPopup();
    }

    private void Wear(Layer l, Dresser.Gear g)
    {
        (l.Item, l.Small) = (g.Id, false);
        if (g.Dyes < 1)
            l.Dye = 0;
        if (g.Dyes < 2)
            l.SecondDye = 0;
        _edited = true;
    }

    private bool Entry(Dresser.Gear g, bool on)
    {
        using var id = ImRaii.PushId((int)g.Id);
        var size = new Vector2(ImGui.GetContentRegionAvail().X, 28 * U);
        var at = ImGui.GetCursorScreenPos();
        var hit = ImGui.InvisibleButton("entry", size);
        var draw = ImGui.GetWindowDrawList();
        if (on || ImGui.IsItemHovered())
            draw.AddRectFilled(at, at + size, C(on ? FieldHot : Field), 5 * U);
        Picture(g.Icon, at + new Vector2(2 * U), size.Y - 4 * U);
        draw.AddText(at + new Vector2(size.Y + 6 * U, (size.Y - ImGui.GetTextLineHeight()) / 2), C(on ? Accent : Style.Text), g.Name);
        return hit;
    }

    private void Dye(string label, ref byte dye)
    {
        _dyes ??= data.GetExcelSheet<Stain>().Where(s => s.RowId is > 0 and < 256 && s.Name.ExtractText().Length > 0).OrderBy(s => s.Shade).ThenBy(s => s.SubOrder)
            .Select(s => ((byte)s.RowId, s.Name.ExtractText(), s.Color)).ToList();
        var now = dye;
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Dim, label);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(170 * U);
        if (!ImGui.BeginCombo($"##{label}", _dyes.FirstOrDefault(d => d.Id == now).Name ?? "No dye"))
            return;
        if (ImGui.Selectable("No dye", now == 0))
            (dye, _edited) = (0, true);
        foreach (var (id, name, color) in _dyes)
        {
            ImGui.ColorButton($"##{id}", new Vector4((color >> 16 & 0xFF) / 255f, (color >> 8 & 0xFF) / 255f, (color & 0xFF) / 255f, 1), ImGuiColorEditFlags.NoTooltip, new Vector2(ImGui.GetTextLineHeight()));
            ImGui.SameLine();
            if (ImGui.Selectable($"{name}##{id}", id == now))
                (dye, _edited) = (id, true);
        }
        ImGui.EndCombo();
    }

    // ---- Mods ----

    private void ShowMods(Layer l)
    {
        _mods ??= dresser.Mods();
        for (var i = 0; i < l.Mods.Count; ++i)
        {
            using var id = ImRaii.PushId(l.Mods[i].Folder);
            if (!ShowMod(l, l.Mods[i]))
                break;
        }
        var some = _mods.Where(m => (m.Changes[_slot].Count > 0 || l.Small) && l.Mods.All(x => x.Folder != m.Folder)).ToList();
        if (ImGui.Button($"+ Add a mod ({some.Count} {(l.Small ? "installed" : $"change your {Game.SlotNames[_slot].ToLowerInvariant()}")})"))
        {
            _search = "";
            ImGui.OpenPopup("mod");
        }
        Tip("Turned on while this layer shows, and only for that time. Your own mod settings don't change");
        if (!Popup("mod", "Search mods, or the items they change", ref _search))
            return;
        using (ImRaii.Child("list"))
        {
            var found = some.Where(m => m.Name.Contains(_search, StringComparison.OrdinalIgnoreCase) || m.Changes[_slot].Any(g => g.Name.Contains(_search, StringComparison.OrdinalIgnoreCase))).ToList();
            foreach (var m in found)
                if (ImGui.Selectable($"{m.Name}##{m.Folder}"))
                {
                    l.Mods.Add(new LayerMod { Folder = m.Folder, Name = m.Name });
                    // If there is only one thing it can be for, that's what the layer is.
                    if (l is { Item: 0, Small: false } && m.Changes[_slot] is [var only])
                        Wear(l, only);
                    _edited = true;
                    ImGui.CloseCurrentPopup();
                }
                else
                    Tip(string.Join("\n", m.Changes[_slot].Take(12).Select(g => g.Name)) + (m.Changes[_slot].Count > 12 ? $"\nand {m.Changes[_slot].Count - 12} more" : ""));
            if (found.Count == 0)
                Say("Nothing matches that.");
        }
        ImGui.EndPopup();
    }

    private bool ShowMod(Layer l, LayerMod m)
    {
        var known = _mods!.FirstOrDefault(x => x.Folder == m.Folder);
        var open = ImGui.CollapsingHeader($"{m.Name}{(known == null ? " (not installed)" : "")}###mod", ImGuiTreeNodeFlags.DefaultOpen | ImGuiTreeNodeFlags.AllowItemOverlap);
        ImGui.SameLine(ImGui.GetContentRegionMax().X - ImGui.GetFrameHeight());
        if (ImGui.Button("X", new Vector2(ImGui.GetFrameHeight())))
        {
            l.Mods.Remove(m);
            _edited = true;
            return false;
        }
        Tip("Don't use this mod for the layer");
        if (!open || known == null)
            return true;

        ImGui.Indent(10 * U);
        foreach (var g in l.Small ? [] : known.Changes[_slot].Take(60))
        {
            if (Entry(g, g.Id == l.Item) && g.Id != l.Item)
                Wear(l, g);
            Tip(g.Id == l.Item ? "This is what the layer wears" : "Click to wear this on the layer");
        }
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Dim, "Priority");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(70 * U);
        if (ImGui.InputInt("##priority", ref m.Priority, 0))
            _edited = true;
        Tip("If two mods change the same thing, the one with the higher number wins");
        if (!_options.TryGetValue(m.Folder, out var groups))
            _options[m.Folder] = groups = dresser.Options(m.Folder, m.Name);
        if (groups.Count > 0 && ImGui.TreeNode($"Options ({groups.Count})###options"))
        {
            foreach (var (group, options, one) in groups)
            {
                using var id = ImRaii.PushId(group);
                Option(m, group, options, one);
            }
            ImGui.TreePop();
        }
        ImGui.Unindent(10 * U);
        return true;
    }

    private void Option(LayerMod m, string group, string[] options, bool one)
    {
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(group);
        ImGui.SameLine();
        if (!m.Options.TryGetValue(group, out var chosen))
        {
            if (ImGui.Button("Choose"))
            {
                m.Options[group] = one && options.Length > 0 ? [options[0]] : [];
                _edited = true;
            }
            ImGui.SameLine();
            ImGui.TextColored(Dim, "as in Penumbra");
            return;
        }
        if (ImGui.Button("Use Penumbra's"))
        {
            m.Options.Remove(group);
            _edited = true;
            return;
        }
        ImGui.Indent(10 * U);
        if (one)
        {
            ImGui.SetNextItemWidth(260 * U);
            if (ImGui.BeginCombo("##one", chosen.FirstOrDefault() ?? ""))
            {
                foreach (var o in options)
                    if (ImGui.Selectable(o, chosen.Contains(o)))
                    {
                        m.Options[group] = [o];
                        _edited = true;
                    }
                ImGui.EndCombo();
            }
        }
        else
            foreach (var o in options)
            {
                var on = chosen.Contains(o);
                if (!Switch(o, ref on))
                    continue;
                // A new list, because the old one may be in use.
                m.Options[group] = on ? [.. chosen, o] : chosen.Where(c => c != o).ToList();
                _edited = true;
            }
        ImGui.Unindent(10 * U);
    }
}
