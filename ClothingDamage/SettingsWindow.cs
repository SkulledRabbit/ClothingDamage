using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin.Services;
using ClothingDamage.Core;
using Dalamud.Interface.Utility.Raii;
using Lumina.Excel.Sheets;
using static ClothingDamage.Style;

namespace ClothingDamage;

public sealed class SettingsWindow : Window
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
    private Tab _tab;

    public SettingsWindow(Config config, Destroyer destroyer, Errands errands, Figure figure, Game game, IDataManager data, ITextureProvider textures, System.Action save, Pedal pedal)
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
        Size = new Vector2(820, 720);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(620, 480), MaximumSize = new Vector2(2000, 1800) };
    }

    private enum Tab { Status, Damage, Gear, Tears, Sewing, Others, Moodles }

    private void Check(string label, ref bool value, string? help = null)
    {
        if (Switch(label, ref value, help))
            _save();
    }

    /// <summary> The name on the left and the control filling the rest, up to a point. </summary>
    private static void Row(string label, string? help)
    {
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(label.Split("##")[0]);
        Tip(help);
        ImGui.SameLine(MathF.Max(ImGui.GetCursorPosX() + 185 * U, 0));
        ImGui.SetNextItemWidth(MathF.Min(ImGui.GetContentRegionAvail().X, 340 * U));
    }

    private void Slider(string label, ref int value, int min, int max, string format, string? help = null)
    {
        Row(label, help);
        if (ImGui.SliderInt($"##{label}", ref value, min, max, format, ImGuiSliderFlags.AlwaysClamp))
            _save();
        Tip(help);
    }

    private void Slider(string label, ref float value, float min, float max, string? help = null, string format = "%.2f")
    {
        Row(label, help);
        if (ImGui.SliderFloat($"##{label}", ref value, min, max, format, ImGuiSliderFlags.AlwaysClamp))
            _save();
        Tip(help);
    }

    private bool Pick(string label, ref int value, string options)
    {
        Row(label, null);
        return ImGui.Combo($"##{label}", ref value, options);
    }

    public override void OnClose()
    {
        _sewing.Stop();
        _tears.Stop();
    }

    public override void Draw()
    {
        Push();
        try
        {
            if (_game.PenumbraVersion() == null)
                Say("Penumbra isn't running. Clothing Damage needs it to change your gear.", Warn);
            if (_tab is Tab.Sewing && !_config.Sewing)
                _tab = Tab.Gear;
            if (_config.Sewing)
                Choice("tabs", ref _tab, (Tab.Status, "Status"), (Tab.Damage, "Damage"), (Tab.Gear, "Gear and repair"), (Tab.Tears, "Draw tears"), (Tab.Sewing, "Sewing"), (Tab.Others, "Sharing"), (Tab.Moodles, "Moodles"));
            else
                Choice("tabs", ref _tab, (Tab.Status, "Status"), (Tab.Damage, "Damage"), (Tab.Gear, "Gear and repair"), (Tab.Tears, "Draw tears"), (Tab.Others, "Sharing"), (Tab.Moodles, "Moodles"));
            if (_tab is not Tab.Sewing)
                _sewing.Stop();
            if (_tab is not Tab.Tears)
                _tears.Stop();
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
            }
            using var page = ImRaii.Child("page", new Vector2(-1, -1), true);
            if (!page)
                return;
            switch (_tab)
            {
                case Tab.Status: ShowStatus(); break;
                case Tab.Damage: Damage(); break;
                case Tab.Gear:   Gear(); break;
                case Tab.Others: Sharing(); break;
                default:         Moodles(); break;
            }
        }
        finally
        {
            Pop();
        }
    }

    private static void Wrapped(string text) => Say(text);

    private void ShowStatus()
    {
        Check("Rip gear when I lose health", ref _config.Enabled);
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
            Bar(s.Destroyed ? 0 : s.Remaining, s.Destroyed ? "destroyed" : $"{s.Remaining:P0}", s.Remaining > 0.6f ? Good : s.Remaining > 0.4f ? Warn : Accent, MathF.Min(ImGui.GetContentRegionAvail().X - 130 * U, 340 * U));
            ImGui.SameLine();
            ImGui.TextColored(Dim, s.Rips.Count switch { 0 => "no rips", 1 => "1 rip", var n => $"{n} rips" });
            if (MathF.Abs(strength - 1) < 0.005f)
                continue;
            ImGui.SameLine();
            ImGui.TextColored(strength > 1 ? Good : Warn, $"{strength - 1:+0%;-0%}");
            Tip("How much more or less damage it takes to rip this piece, from sewing");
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
        Title("Gear display");
        var shows = (int)_config.BarShows;
        if (Pick("Follows", ref shows, "How much material is left\0Item durability\0Whichever is lower\0"))
        {
            _config.BarShows = (BarShows)shows;
            _save();
        }
        Tip("What the numbers and colours below are about");
        Check("Show my gear in the server info bar", ref _config.InfoBar, "Adds an entry next to the clock with the condition of your worst piece. Click it to open this window");
        if (_config.InfoBar)
        {
            ImGui.Indent();
            Check("Show details when I point at it", ref _config.BarFigure, "A figure and the condition of every piece. Pieces turn yellow, then orange and red, and blink once they're destroyed or broken");
            ImGui.Unindent();
        }
        Check("Show the figure on screen when my gear gets low", ref _config.OnScreen);
        if (_config.OnScreen)
        {
            ImGui.Indent();
            Slider("All gear below", ref _config.OnScreenTotal, 0, 100, _config.OnScreenTotal == 0 ? "off" : "%d%%", "The average of everything you're wearing");
            Slider("Any piece below", ref _config.OnScreenPiece, 0, 100, _config.OnScreenPiece == 0 ? "off" : "%d%%", "Either of these two is enough to make it appear");
            Check("Click through", ref _config.OnScreenLocked, "Turn this on once the figure is where you want it. The mouse then goes right through it, and it only appears when your gear is low");
            if (!_config.OnScreenLocked)
                Wrapped("The figure is on screen now. Drag it where you want it, pull its corner to resize it, then turn on Click through.");
            ImGui.Unindent();
        }
    }

    private void Sharing()
    {
        Check("Let sync plugins share my torn gear", ref _config.Share, "Applies from the next rip");
        if (!_config.Share)
            return;
        Slider("Seconds between updates", ref _config.ShareSeconds, 0.75f, 30, "Every update uploads the pieces that changed.\nRips that happen in between are added together at the next update", "%.1f");
        ImGui.Separator();
        var found = _game.SyncPlugins;
        if (found.Length > 0)
            Wrapped($"Running: {found}. Players you're paired with there can see your torn gear.");
        else
            Say("Neither Lightless Sync nor Sundouleia is running.", Warn);
        Wrapped("The torn models are kept in Penumbra's mod folder, because sync plugins only share files from there. Penumbra may list them as \"Clothing Damage (torn gear)\". You can leave that disabled.");
        if (_destroyer.Store.Problem.Length > 0)
            Say($"Not shared: {_destroyer.Store.Problem}", Warn);
    }

    private void FitToSize(Profile p)
    {
        Check("Fewer rips for smaller gear", ref p.FitToSize, "The number above is then for something like a full coat or a robe.\nThe less a piece covers, the fewer rips it takes to destroy it");
        if (!p.FitToSize)
            return;
        var now = Enumerable.Range(0, 5).Where(i => (_destroyer.Slots[i].Equipped & 0xFFFF) != 0 && _destroyer.Slots[i] is { Problem: null, Covered: not null })
            .Select(i => $"{Game.SlotNames[i]} {p.Rips(_destroyer.Slots[i].Covered)}").ToList();
        ImGui.Indent();
        Wrapped(now.Count > 0 ? $"What you're wearing now: {string.Join(", ", now)}" : "This shows the numbers for your gear once this setting is used by your current job.");
        ImGui.Unindent();
    }

    private void Edit(Profile p)
    {
        Check("Rip this gear", ref p.Enabled);
        if (!p.Enabled)
            return;
        var mode = (int)p.Mode;
        if (Pick("Rip by", ref mode, "Total health lost\0Health level reached\0Item durability\0"))
        {
            p.Mode = (TriggerMode)mode;
            _save();
        }
        if (p.Mode is TriggerMode.Durability)
        {
            Slider("Rips to destroy a piece", ref p.RipsToDestroy, 1, 100, p.FitToSize ? "up to %d" : "%d", "With 8, a piece at 75% durability has 2 rips, and at 0% it's gone");
            FitToSize(p);
            Slider("Size of rips", ref p.SizeFactor, 0.4f, 2, "Above 1 destroys gear sooner");
            ImGui.Spacing();
            Wrapped(p.Describe());
            return;
        }
        var levels = p.Mode is TriggerMode.HealthLevel;
        // Marks can't go past 100%, but the setting for lost health is kept if the mode is only being tried out.
        var every = p.Range is var (low, high) && levels ? low : p.StepPercent;
        Row("Every", null);
        if (ImGui.SliderInt("##every", ref every, 1, levels ? 100 : Profile.MostLost, "%d%% of max health", ImGuiSliderFlags.AlwaysClamp))
        {
            p.StepPercent = every;
            _save();
        }
        Tip(levels ? "The gap between marks. With 25%, the marks are 75%, 50%, 25% and 0%"
                : "How much health you lose for each step.\nAbove 100% means losing more than your whole health bar, with healing in between");
        if (!levels)
            Slider("Jitter", ref p.Jitter, 0, Profile.MostLost, p.Jitter == 0 ? "none" : $"{low}%% to {high}%%",
                "Makes the amount random for every step.\nWith 200% and a jitter of 50%, each one takes between 150% and 250%");
        if (levels)
            Check("Marks count again as soon as I heal above them", ref p.RearmAbove, "When off, marks only count again after you heal to full");
        Slider("Rips each time", ref p.RipsPerStep, 1, 20, "%d");
        Slider("Show after", ref p.ShowAfter, 1, 30, p.ShowAfter == 1 ? "every rip" : "%d saved-up rips",
            "Saves rips up and shows them together, so your gear changes less often.\nAny left over appear when combat ends");
        Slider("Rips when I die", ref p.DeathRips, 0, 30, p.DeathRips == 0 ? "none" : "%d", "Added on top of the rips from the health you lost");
        Slider("Rips to destroy a piece", ref p.RipsToDestroy, 1, 100, p.FitToSize ? "up to %d" : "about %d", "Rips are sized so a piece is gone after roughly this many");
        FitToSize(p);
        Slider("Size of rips", ref p.SizeFactor, 0.4f, 2, "Above 1 destroys gear sooner");
        Check("Healing repairs gear", ref p.HealRepairs, "Counts health you actually regain, so overhealing doesn't count. Being raised doesn't either");
        if (p.HealRepairs)
        {
            ImGui.Indent();
            Slider("Healing needed", ref p.HealStepPercent, 1, 500, "%d%% of max health");
            Slider("Rips repaired", ref p.HealedPerStep, 1, 20, "%d each time");
            ImGui.Unindent();
        }
        ImGui.Spacing();
        Wrapped(p.Describe());
    }

    private void Moodles()
    {
        Check("Show statuses with Moodles", ref _config.UseMoodles);
        if (_config.UseMoodles && _destroyer.MoodlesProblem.Length > 0)
        {
            Say(_destroyer.MoodlesProblem, Warn);
        }
        Wrapped("Choose what each message follows. All gear, the most torn piece and every single piece can each show one status at the same time: "
          + "the message with the highest percentage reached. 50% is halfway to destroyed, and 100% is destroyed.");
        Wrapped("You can use {torn}, {rips}, {piece} and {destroyed}, for example \"{piece}: {torn}% torn\". Moodles' own formatting tags work too.");
        
        for (var i = 0; i < _config.Messages.Count; ++i)
        {
            var m = _config.Messages[i];
            ImGui.PushID(i);
            ImGui.Separator();
            var follows = (int)m.Follows;
            if (Pick("Follows", ref follows, "All gear together\0Head\0Body\0Hands\0Legs\0Feet\0Most torn piece\0"))
            {
                m.Follows = (Follows)follows;
                _save();
            }
            Slider("When this much is torn", ref m.AtPercent, 1, 100, m.AtPercent == 100 ? "100%% (destroyed)" : "%d%%");
            IconPicker(m);
            ImGui.SetNextItemWidth(320);
            if (ImGui.InputText("Title", ref m.Title, 120))
                _save();
            if (ImGui.InputTextMultiline("Text", ref m.Text, 600, new Vector2(320, 50)))
                _save();
            if (ImGui.Button("Remove message"))
            {
                _config.Messages.RemoveAt(i--);
                _save();
            }
            ImGui.PopID();
        }
        ImGui.Separator();
        if (ImGui.Button("Add message"))
        {
            _config.Messages.Add(new Message { AtPercent = 50, Title = "Torn Gear" });
            _save();
        }
    }

    private void Icon(uint id, float height)
    {
        if (_textures.GetFromGameIcon(new Dalamud.Interface.Textures.GameIconLookup(id)).GetWrapOrDefault() is { } t)
            ImGui.Image(t.Handle, new Vector2(height * t.Width / Math.Max(1, t.Height), height));
        else
            ImGui.Dummy(new Vector2(height * 0.75f, height));
    }

    private void IconPicker(Message m)
    {
        Icon(m.Icon == 0 ? _destroyer.DefaultIcon : m.Icon, 32);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(260);
        if (!ImGui.BeginCombo("Icon", m.Icon == 0 ? "Default" : _icons.FirstOrDefault(s => s.Icon == m.Icon).Name ?? m.Icon.ToString()))
            return;
        ImGui.SetNextItemWidth(240);
        ImGui.InputTextWithHint("##search", "Search status names", ref _iconSearch, 60);
        foreach (var (icon, name) in _icons.Where(s => s.Name.Contains(_iconSearch, StringComparison.OrdinalIgnoreCase)).Take(60))
        {
            Icon(icon, 24);
            ImGui.SameLine();
            if (!ImGui.Selectable($"{name}##{icon}", icon == m.Icon))
                continue;
            m.Icon = icon;
            _save();
        }
        ImGui.EndCombo();
    }

    private void Damage()
    {
        Title("Default for everyone");
        ImGui.PushID("default");
        ImGui.Indent();
        Edit(_config.Default);
        ImGui.Unindent();
        ImGui.PopID();
        Check("Leave crafters and gatherers alone", ref _config.SkipCrafters, "Unless you add settings for them below");
        Title("Roles and jobs with their own settings");
        Tip("A job's own settings come first, then those of its role, then the default");
        if (_config.Jobs.Count + _config.ByRole.Count == 0)
            ImGui.TextDisabled("None. Everyone uses the default.");
        var used = _destroyer.Profile;
        foreach (var (role, p) in _config.ByRole.OrderBy(r => r.Key).ToArray())
            Own($"role{role}", RoleNames[(int)role], p, used, () => _config.ByRole.Remove(role));
        foreach (var (id, p) in _config.Jobs.OrderBy(j => _jobs.FindIndex(x => x.Id == j.Key)).ToArray())
            Own($"job{id}", JobName(id), p, used, () => _config.Jobs.Remove(id));

        ImGui.Spacing();
        if (_addRole == null && _addJob == 0)
            _addRole = Role.Tank;
        ImGui.SetNextItemWidth(220);
        if (ImGui.BeginCombo("##add", _addRole is { } chosen ? RoleNames[(int)chosen] : JobName(_addJob)))
        {
            ImGui.TextDisabled("Roles");
            for (var i = 0; i < RoleNames.Length; ++i)
                if (ImGui.Selectable(RoleNames[i], _addRole == (Role)i))
                    (_addRole, _addJob) = ((Role)i, 0);
            ImGui.Separator();
            ImGui.TextDisabled("Jobs");
            foreach (var j in _jobs)
                if (ImGui.Selectable($"{j.Name}##{j.Id}", _addRole == null && j.Id == _addJob))
                    (_addRole, _addJob) = (null, j.Id);
            ImGui.EndCombo();
        }
        ImGui.SameLine();
        var there = _addRole is { } r ? _config.ByRole.ContainsKey(r) : _config.Jobs.ContainsKey(_addJob);
        ImGui.BeginDisabled(there);
        if (ImGui.Button(there ? "Already added" : "Add"))
        {
            // Starts as a copy of what applies now, but switched on, since that's why someone adds it.
            var own = (_addRole == null && _config.ByRole.TryGetValue(_jobs.First(j => j.Id == _addJob).Role, out var from) ? from : _config.Default).Clone();
            own.Enabled = true;
            if (_addRole is { } role)
                _config.ByRole[role] = own;
            else
                _config.Jobs[_addJob] = own;
            _save();
        }
        ImGui.EndDisabled();
    }

    private string JobName(uint id) => _jobs.FirstOrDefault(j => j.Id == id).Name ?? $"Job {id}";

    private void Own(string id, string name, Profile p, Profile used, System.Action remove)
    {
        ImGui.PushID(id);
        if (ImGui.CollapsingHeader($"{name}{(ReferenceEquals(p, used) ? " (in use now)" : "")}###header"))
        {
            ImGui.Indent();
            Edit(p);
            if (ImGui.Button("Remove these settings"))
            {
                remove();
                _save();
            }
            ImGui.Unindent();
        }
        ImGui.PopID();
    }

    private void Gear()
    {
        Title("Gear that can be ripped");
        for (var i = 0; i < 5; ++i)
        {
            if (i > 0)
                ImGui.SameLine();
            Check(Game.SlotNames[i], ref _config.Slots[i]);
        }
        Title("Kinds of rips");
        var mix = _config.Mix;
        var all = Math.Max(1, mix.Holes + mix.Slashes + mix.Claws);
        Slider("Holes", ref mix.Holes, 0, 100, $"{mix.Holes * 100 / all}%%");
        Slider("Slashes", ref mix.Slashes, 0, 100, $"{mix.Slashes * 100 / all}%%");
        Slider("Claw marks", ref mix.Claws, 0, 100, $"{mix.Claws * 100 / all}%%", "Three to five long scratches side by side.\nThey shrink on small pieces, and turn into a slash where there's no room");
        ImGui.Separator();
        Slider("Destroyed when", ref _config.DestroyedAtPercent, 5, 60, "%d%% is left", "The rest of the piece disappears at this point");
        Check("Remove loose cloth", ref _config.DropLoose, "Cloth that was cut free on every side falls off, along with buckles and buttons on it.\nSleeves and trouser legs that were cut through stay, because they still go around you.\nApplies from the next rip");
        Slider("Body springs back", ref _config.SpringBack, 0, 1, "How easily skin returns to its natural shape under large rips. Applies after a repair");
        Check("Flatten hair under torn helmets", ref _config.FlatHair, "Uses the version of your hair made for hats, so less of it pokes through.\nLeave this off if part of your head is missing. Applies from the next rip");
        Check("Only rip in combat", ref _config.OnlyInCombat, "Turn off to include falls and other damage");
        Title("Repair");
        if (_config.RepairWithItem && (_config.RepairOnZoneChange || _config.RepairInSanctuary || _config.RepairInOutposts || _config.RepairOnDeath || _config.RepairAfterCombatSeconds > 0))
            Wrapped("To make paying for repairs the only way, turn the other options off.");
        if (_destroyer.Profile.Mode is TriggerMode.Durability)
            Wrapped($"{_destroyer.CurrentJobName} uses item durability, so only repairing the item itself fixes its gear.");
        Check("When I change zone", ref _config.RepairOnZoneChange);
        const string zones = "\nTurn off \"When I change zone\" so moving between combat zones doesn't repair anything";
        Check("When I enter a town", ref _config.RepairInSanctuary, "Cities, inns, housing areas and similar places" + zones);
        Check("When I enter an outpost", ref _config.RepairInOutposts, "Settlements and camps out in the field where you get rested experience, such as Camp Dragonhead.\nRevenant's Toll counts too, because it's part of Mor Dhona" + zones);
        Check("When I repair the item", ref _config.RepairWithItem, "Repairing an item at a mender or with dark matter fixes that piece.");
        if (_config.RepairWithItem || _destroyer.FollowsItems)
        {
            ImGui.Indent();
            var full = (int)_config.FullItems;
            if (Pick("Items at 100% or more", ref full, "Button in the repair window\0Repair rips when the window opens\0Wait until below 100%\0"))
            {
                _config.FullItems = (FullItems)full;
                _save();
            }
            Tip("Repairing items yourself takes them up to 199%, and the game doesn't repair them again until they're below 100%.\nThis lets you repair their rips in the game's repair window anyway, whether it's your own or a mender's");
            ImGui.Unindent();
        }
        Check("When I die", ref _config.RepairOnDeath, "Also cancels \"Rips when I die\"");
        Slider("After combat", ref _config.RepairAfterCombatSeconds, 0, 600, _config.RepairAfterCombatSeconds == 0 ? "never" : "%d seconds later");
        if (Switch("Sew rips up by hand", ref _config.Sewing, "Adds a Sewing tab with a small game. How well you sew changes how much damage the piece can take afterwards"))
        {
            if (!_config.Sewing)
                _destroyer.ForgetSeams();
            _save();
        }
        if (_config.Sewing)
        {
            ImGui.Indent();
            Check("Easy sewing", ref _config.EasySewing, "Larger marks, fewer stitches, no clock, and the cloth holds still");
            Slider("Best seam", ref _config.SewBest, 0, 200, "%d%% harder to rip");
            Slider("Worst seam", ref _config.SewWorst, 0, 75, "%d%% easier to rip");
            Check("Remake destroyed gear", ref _config.Remake, "A destroyed piece can't be sewn rip by rip. Instead you lay out its parts and sew them together, which is harder.\nYou turn the cloth beneath the needle, with the mouse or with Space, A and D. Seams that don't hold come back as rips");
            if (_config.Remake)
            {
                ImGui.Indent();
                Check("Click to start and stop", ref _config.SewByClick, "While sewing the parts together, click once to start and once to stop, so you don't have to hold the button");
                ImGui.Unindent();
            }
            Check("Requires thread", ref _config.NeedThread, "Sewing uses up thread. Earn more with the quests in the Sewing tab, or by repairing your items");
            if (_config.NeedThread)
            {
                ImGui.Indent();
                var one = _config.ThreadPerRip ? 1 : 0;
                if (Pick("One thread sews", ref one, "All rips on one piece\0A single rip\0"))
                {
                    _config.ThreadPerRip = one == 1;
                    _save();
                }
                if (_config.Remake)
                    Slider("Remaking a piece uses", ref _config.RemakeThread, 0, 20, _config.RemakeThread == 0 ? "nothing" : _config.RemakeThread == 1 ? "1 thread" : "%d threads", "For a destroyed piece as a whole, however many rips it has");
                Slider("Repairing items fills up to", ref _config.ThreadRefill, 0, 100, _config.ThreadRefill == 0 ? "off" : _config.ThreadRefill == 1 ? "1 thread" : "%d threads", "When you repair worn gear at a mender or with dark matter, your thread goes up to this.\nIf you already have more, nothing changes");
                Slider("Quest rewards", ref _config.ThreadReward, 1, 10, _config.ThreadReward == 1 ? "normal" : "%d times as much");
                Slider("Quest swaps each day", ref _config.Swaps.Most, 0, 10, _config.Swaps.Most == 0 ? "none" : "%d", "How often you can trade a quest for a different one.\nThey fill up at the daily reset, and every quest you finish gives one back");
                ImGui.TextUnformatted("Quests I want");
                Check("Duties", ref _config.QuestDuties, "Dungeons, trials and raids");
                ImGui.SameLine();
                Check("Places", ref _config.QuestPlaces, "Spots from the sightseeing log, in zones you can teleport to");
                ImGui.SameLine();
                Check("Enemies", ref _config.QuestEnemies);
                ImGui.SameLine();
                Check("FATEs", ref _config.QuestFates);
                ImGui.Unindent();
            }
            ImGui.Unindent();
            if (_config.RepairOnZoneChange || _config.RepairInSanctuary || _config.RepairInOutposts || _config.RepairOnDeath || _config.RepairAfterCombatSeconds > 0)
                Wrapped("The options above still repair gear for you. Turn them off if you want to sew everything yourself.");
        }
        ImGui.Separator();
        Check("Let other plugins tear and repair my gear", ref _config.AllowPlugins, "Only plugins that were made to work with this one do that");
        Check("Allow a full redraw outside combat", ref _config.AllowRedraw, "Used only if the game doesn't show a torn piece by itself. Your character blinks once");
    }
}
