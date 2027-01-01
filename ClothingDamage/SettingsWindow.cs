using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin.Services;
using ClothingDamage.Core;
using Dalamud.Interface.Utility.Raii;
using Lumina.Excel.Sheets;
using static ClothingDamage.Style;

namespace ClothingDamage;

public sealed partial class SettingsWindow : Window
{
    private static readonly string[] RoleNames = ["Tanks", "Healers", "Melee DPS", "Physical ranged DPS", "Casters", "Crafters and gatherers"];

    private readonly Config _config;
    private readonly Destroyer _destroyer;
    private readonly Game _game;
    private readonly System.Action _save;
    private readonly List<(uint Id, string Name, Role Role)> _jobs;
    private readonly List<(uint Icon, string Name)> _icons;
    private readonly ITextureProvider _textures;
    // Chosen in the dropdown: a role, or a job if there is no role.
    private Role? _addRole = Role.Tank;
    private uint _addJob;
    private string _iconSearch = "";
    private readonly SewingTab _sewing;
    private readonly TearTab _tears;
    private readonly LayersTab _layers;
    private Tab _tab;

    public SettingsWindow(Config config, Destroyer destroyer, Errands errands, Figure figure, Game game, IDataManager data, ITextureProvider textures, System.Action save, Pedal pedal, LayersTab layers)
        : base("Clothing Damage###ClothingDamage", ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse)
    {
        (_config, _destroyer, _game, _textures, _save) = (config, destroyer, game, textures, save);
        _icons = data.GetExcelSheet<Status>().Where(s => s.Icon > 0 && s.Name.ToString().Length > 0)
            .Select(s => (s.Icon, Name: s.Name.ToString())).DistinctBy(s => s.Icon).OrderBy(s => s.Name).ToList();
        // Any harmful-looking status works as a starting icon; the player can pick another.
        destroyer.DefaultIcon = data.GetExcelSheet<Status>().FirstOrDefault(s => s.Icon > 0 && s.StatusCategory == 2).Icon;
        _jobs = data.GetExcelSheet<ClassJob>().Where(j => j.RowId > 0 && j.Abbreviation.ToString().Length > 0)
            .Select(j => (j.RowId, j.Abbreviation.ToString(), Destroyer.RoleOf(j))).OrderBy(j => j.Item3).ThenBy(j => j.Item2).ToList();
        (_sewing, _tears) = (new SewingTab(config, destroyer, errands, figure, save, pedal.Read), new TearTab(config, destroyer, figure, save));
        _layers = layers;
        Size = new Vector2(820, 720);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(620, 480), MaximumSize = new Vector2(2000, 1800) };
    }

    /// <summary> Open the window where something can be done about a piece: the sewing tab, or the first one without sewing. </summary>
    public void OpenPiece(int? slot)
    {
        (IsOpen, _tab) = (true, _config.Sewing ? Tab.Sewing : Tab.Status);
        if (_config.Sewing)
            _sewing.Show(slot);
        BringToFront();
    }

    private enum Tab { Status, Tears, Sewing, Settings, Layers }

    public override void OnClose()
    {
        _sewing.Stop();
        _tears.Stop();
        _layers.Stop();
    }

    public override void Draw()
    {
        Push();
        try
        {
            if (_game.PenumbraVersion() == null)
                Say("Penumbra isn't running. Clothing Damage needs it to change your gear.", Warn);
            if (_tab is Tab.Sewing && !_config.Sewing)
                _tab = Tab.Settings;
            if (_config.Sewing)
                Choice("tabs", ref _tab, (Tab.Status, "Status"), (Tab.Layers, "Layers"), (Tab.Tears, "Draw tears"), (Tab.Sewing, "Sewing"), (Tab.Settings, "Settings"));
            else
                Choice("tabs", ref _tab, (Tab.Status, "Status"), (Tab.Layers, "Layers"), (Tab.Tears, "Draw tears"), (Tab.Settings, "Settings"));
            if (_tab is not Tab.Sewing)
                _sewing.Stop();
            if (_tab is not Tab.Tears)
                _tears.Stop();
            if (_tab is not Tab.Layers)
                _layers.Stop();
            ImGui.Dummy(new Vector2(0, U));
            // Each has its own identity, so that they don't share a scroll position.
            using var id = ImRaii.PushId((int)_tab);
            switch (_tab)
            {
                case Tab.Tears:
                    _tears.Draw();
                    return;
                case Tab.Sewing:
                    _sewing.Draw();
                    return;
                case Tab.Layers:
                    _layers.Draw();
                    return;
                case Tab.Settings:
                    Settings();
                    return;
            }
            using var page = ImRaii.Child("page", new Vector2(-1, -1), true);
            if (page)
                ShowStatus();
        }
        finally
        {
            Pop();
        }
    }

    private void ShowStatus()
    {
        if (Switch(OnOff, ref _config.Enabled))
            _save();
        var p = _destroyer.Profile;
        Wrapped($"{_destroyer.CurrentJobName}: {p.Describe()}");
        if (p.Mode is not TriggerMode.Durability)
            Bar(_destroyer.Health.Progress, "Next rip", Accent);
        if (p is { HealRepairs: true, Mode: not TriggerMode.Durability })
            Bar(_destroyer.Health.HealProgress, "Next rip healed", Good);
        if (p.ShowAfter > 1)
            ImGui.TextUnformatted($"Saved up: {_destroyer.Batch.Waiting} of {p.ShowAfter}");
        Title("Your gear");
        for (var i = 0; i < 5; ++i)
        {
            var s = _destroyer.Slots[i];
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted(Game.SlotNames[i]);
            ImGui.SameLine(70 * U);
            if (s.Problem != null)
            {
                Say(s.Problem);
                continue;
            }
            if (ImGui.Button($"Rip##{i}"))
                _destroyer.AddRips(1, i, byHand: true);
            ImGui.SameLine();
            var strength = _destroyer.Strength(i);
            var (left, shade) = (_destroyer.Left(i), _destroyer.Left(i, true));
            Bar(left, s.Destroyed ? "destroyed" : $"{left:P0}", shade > 0.6f ? Good : shade > 0.3f ? Warn : Accent, MathF.Min(ImGui.GetContentRegionAvail().X - 130 * U, 340 * U));
            ImGui.SameLine();
            ImGui.TextColored(Dim, s.Rips.Count switch { 0 => "no rips", 1 => "1 rip", var n => $"{n} rips" });
            if (_destroyer.Layers?.Depth(i) is (> 0 and var now, _) && _destroyer.Layers.Top(i) != null)
            {
                ImGui.SameLine();
                ImGui.TextColored(Gold, $"layer {now}");
                Tip("The gear itself is destroyed, and this is beneath it");
            }
            if (MathF.Abs(strength - 1) < 0.005f)
                continue;
            ImGui.SameLine();
            ImGui.TextColored(strength > 1 ? Good : Warn, $"{strength - 1:+0%;-0%}");
            Tip("How much more or less damage it takes to rip this piece, from sewing");
        }
        if (_destroyer.Stored.GroupBy(k => k.Slot).OrderBy(g => g.Key).Select(g => $"{Game.SlotNames[g.Key].ToLowerInvariant()}{(g.Count() > 1 ? $" ({g.Count()})" : "")}").ToList() is { Count: > 0 } stored)
        {
            Say($"Also torn, but not worn right now: {string.Join(", ", stored)}");
            Tip("Other outfits and jobs. They're still torn when you put them on again");
        }
        Title("By hand");
        if (ImGui.Button("Random rip"))
            _destroyer.AddRips(1, byHand: true);
        ImGui.SameLine();
        if (ImGui.Button("Claw marks"))
            _destroyer.AddRips(1, null, RipStyle.Claw, true);
        ImGui.SameLine();
        if (ImGui.Button("Mend one rip"))
            _destroyer.CloseRandom(1);
        ImGui.SameLine();
        if (Main("Repair everything"))
            _destroyer.Repair();
        ImGui.SameLine();
        if (ImGui.Button("Copy report"))
            ImGui.SetClipboardText(_destroyer.Report());
        Tip("Technical details to paste when something looks wrong");
        // Always takes up its line, so the window doesn't jump.
        var (count, doing) = (_destroyer.Pending, _destroyer.Progress);
        ImGui.TextUnformatted(count > 0 ? $"Pending: {count} {(count == 1 ? "rip" : "rips")}{(doing.Length > 0 ? $". {doing}..." : "")}" : doing.Length > 0 ? $"{doing}..." : "Nothing pending");
        if (_destroyer.LastError.Length > 0)
        {
            Say(_destroyer.LastError, Warn);
        }
    }
}
