using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin.Services;
using ClothingDamage.Core;
using Lumina.Excel.Sheets;

namespace ClothingDamage;

public sealed class SettingsWindow : Window
{
    private static readonly string[] RoleNames = ["Tanks", "Healers", "Melee DPS", "Physical ranged DPS", "Casters", "Crafters and gatherers"];
    private static readonly Vector4 Warn = new(1, 0.6f, 0.3f, 1);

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

    public SettingsWindow(Config config, Destroyer destroyer, Game game, IDataManager data, ITextureProvider textures, System.Action save)
        : base("Clothing Damage###ClothingDamage")
    {
        (_config, _destroyer, _game, _textures, _save) = (config, destroyer, game, textures, save);
        _icons = data.GetExcelSheet<Status>().Where(s => s.Icon > 0 && s.Name.ToString().Length > 0)
            .Select(s => (s.Icon, Name: s.Name.ToString())).DistinctBy(s => s.Icon).OrderBy(s => s.Name).ToList();
        // Any harmful-looking status works as a starting icon; the player can pick another.
        destroyer.DefaultIcon = data.GetExcelSheet<Status>().FirstOrDefault(s => s.Icon > 0 && s.StatusCategory == 2).Icon;
        _jobs = data.GetExcelSheet<ClassJob>().Where(j => j.RowId > 0 && j.Abbreviation.ToString().Length > 0)
            .Select(j => (j.RowId, j.Abbreviation.ToString(), Destroyer.RoleOf(j))).OrderBy(j => j.Item3).ThenBy(j => j.Item2).ToList();
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(460, 380), MaximumSize = new Vector2(1200, 1400) };
    }

    private void Check(string label, ref bool value, string? help = null)
    {
        if (ImGui.Checkbox(label, ref value))
            _save();
        if (help != null && ImGui.IsItemHovered())
            ImGui.SetTooltip(help);
    }

    private void Slider(string label, ref int value, int min, int max, string format, string? help = null)
    {
        ImGui.SetNextItemWidth(220);
        if (ImGui.SliderInt(label, ref value, min, max, format, ImGuiSliderFlags.AlwaysClamp))
            _save();
        if (help != null && ImGui.IsItemHovered())
            ImGui.SetTooltip(help);
    }

    private void Slider(string label, ref float value, float min, float max, string? help = null)
    {
        ImGui.SetNextItemWidth(220);
        if (ImGui.SliderFloat(label, ref value, min, max, "%.2f", ImGuiSliderFlags.AlwaysClamp))
            _save();
        if (help != null && ImGui.IsItemHovered())
            ImGui.SetTooltip(help);
    }

    public override void Draw()
    {
        if (_game.PenumbraVersion() == null)
            ImGui.TextColored(Warn, "Penumbra isn't running. Clothing Damage needs it to change your gear.");
        if (!ImGui.BeginTabBar("tabs"))
            return;
        if (ImGui.BeginTabItem("Status"))
        {
            ShowStatus();
            ImGui.EndTabItem();
        }
        if (ImGui.BeginTabItem("Damage"))
        {
            Damage();
            ImGui.EndTabItem();
        }
        if (ImGui.BeginTabItem("Gear and repair"))
        {
            Gear();
            ImGui.EndTabItem();
        }
        if (ImGui.BeginTabItem("Other players"))
        {
            Sharing();
            ImGui.EndTabItem();
        }
        if (ImGui.BeginTabItem("Moodles"))
        {
            Moodles();
            ImGui.EndTabItem();
        }
        ImGui.EndTabBar();
    }

    private static void Wrapped(string text)
    {
        ImGui.PushTextWrapPos();
        ImGui.TextUnformatted(text);
        ImGui.PopTextWrapPos();
    }

    private void ShowStatus()
    {
        Check("Rip gear when I lose health", ref _config.Enabled);
        var p = _destroyer.Profile;
        Wrapped($"{_destroyer.CurrentJobName}: {p.Describe()}");
        if (p.Mode is not TriggerMode.Durability)
            ImGui.ProgressBar(_destroyer.Health.Progress, new Vector2(-1, 0), "Next rip");
        if (p is { HealRepairs: true, Mode: not TriggerMode.Durability })
            ImGui.ProgressBar(_destroyer.Health.HealProgress, new Vector2(-1, 0), "Next rip healed");
        if (p.ShowAfter > 1)
            ImGui.TextUnformatted($"Saved up: {_destroyer.Batch.Waiting} of {p.ShowAfter}");
        ImGui.Separator();
        for (var i = 0; i < 5; ++i)
        {
            var s = _destroyer.Slots[i];
            if (ImGui.Button($"Rip##{i}"))
                _destroyer.AddRips(1, i, byHand: true);
            ImGui.SameLine();
            ImGui.ProgressBar(s.Destroyed ? 0 : s.Remaining, new Vector2(160, 0), s.Destroyed ? "destroyed" : $"{s.Remaining:P0}");
            ImGui.SameLine();
            ImGui.TextUnformatted(Game.SlotNames[i]);
            if (s.Problem != null)
            {
                ImGui.SameLine();
                ImGui.TextColored(Warn, s.Problem);
            }
        }
        ImGui.Separator();
        if (ImGui.Button("Random rip"))
            _destroyer.AddRips(1, byHand: true);
        ImGui.SameLine();
        if (ImGui.Button("Claw marks"))
            _destroyer.AddRips(1, null, RipStyle.Claw, true);
        ImGui.SameLine();
        if (ImGui.Button("Mend one rip"))
            _destroyer.Mend(1, true);
        ImGui.SameLine();
        if (ImGui.Button("Repair everything"))
            _destroyer.Repair();
        ImGui.SameLine();
        if (ImGui.Button("Copy report"))
            ImGui.SetClipboardText(_destroyer.Report());
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Technical details to paste when something looks wrong");
        // Always takes up its line, so the window doesn't jump.
        var (count, doing) = (_destroyer.Pending, _destroyer.Progress);
        ImGui.TextUnformatted(count > 0 ? $"Pending: {count} {(count == 1 ? "rip" : "rips")}{(doing.Length > 0 ? $". {doing}..." : "")}" : doing.Length > 0 ? $"{doing}..." : "Nothing pending");
        if (_destroyer.LastError.Length > 0)
        {
            ImGui.PushTextWrapPos();
            ImGui.TextColored(Warn, _destroyer.LastError);
            ImGui.PopTextWrapPos();
        }
    }

    private void Sharing()
    {
        Check("Let sync plugins share my torn gear", ref _config.Share, "Applies from the next rip");
        if (!_config.Share)
            return;
        ImGui.SetNextItemWidth(220);
        if (ImGui.SliderFloat("Seconds between updates", ref _config.ShareSeconds, 0.75f, 30, "%.1f", ImGuiSliderFlags.AlwaysClamp))
            _save();
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Every update uploads the pieces that changed.\nRips that happen in between are added together at the next update");
        ImGui.Separator();
        var found = _game.SyncPlugins;
        if (found.Length > 0)
            Wrapped($"Running: {found}. Players you're paired with there can see your torn gear.");
        else
            ImGui.TextColored(Warn, "Neither Lightless Sync nor Sundouleia is running.");
        Wrapped("The torn models are kept in Penumbra's mod folder, because sync plugins only share files from there. Penumbra may list them as \"Clothing Damage (torn gear)\". You can leave that disabled.");
        if (_destroyer.Store.Problem.Length > 0)
            ImGui.TextColored(Warn, $"Not shared: {_destroyer.Store.Problem}");
    }

    private void Edit(Profile p)
    {
        Check("Rip this gear", ref p.Enabled);
        if (!p.Enabled)
            return;
        ImGui.SetNextItemWidth(220);
        var mode = (int)p.Mode;
        if (ImGui.Combo("Rip by", ref mode, "Total health lost\0Health level reached\0Item durability\0"))
        {
            p.Mode = (TriggerMode)mode;
            _save();
        }
        if (p.Mode is TriggerMode.Durability)
        {
            Slider("Rips to destroy a piece", ref p.RipsToDestroy, 1, 60, "%d", "With 8, a piece at 75% durability has 2 rips, and at 0% it's gone");
            Slider("Size of rips", ref p.SizeFactor, 0.4f, 2, "Above 1 destroys gear sooner");
            ImGui.Spacing();
            Wrapped(p.Describe());
            return;
        }
        var levels = p.Mode is TriggerMode.HealthLevel;
        // Marks can't go past 100%, but the setting for lost health is kept if the mode is only being tried out.
        var every = p.Range is var (low, high) && levels ? low : p.StepPercent;
        ImGui.SetNextItemWidth(220);
        if (ImGui.SliderInt("Every", ref every, 1, levels ? 100 : Profile.MostLost, "%d%% of max health", ImGuiSliderFlags.AlwaysClamp))
        {
            p.StepPercent = every;
            _save();
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(levels ? "The gap between marks. With 25%, the marks are 75%, 50%, 25% and 0%"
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
        Slider("Rips to destroy a piece", ref p.RipsToDestroy, 1, 60, "about %d", "Rips are sized so a piece is gone after roughly this many");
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
            ImGui.PushTextWrapPos();
            ImGui.TextColored(Warn, _destroyer.MoodlesProblem);
            ImGui.PopTextWrapPos();
        }
        Wrapped("Choose what each message follows. All gear, the most torn piece and every single piece can each show one status at the same time: "
          + "the message with the highest percentage reached. 50% is halfway to destroyed, and 100% is destroyed.");
        Wrapped("You can use {torn}, {rips}, {piece} and {destroyed}, for example \"{piece}: {torn}% torn\". Moodles' own formatting tags work too.");
        ImGui.BeginChild("messages");
        for (var i = 0; i < _config.Messages.Count; ++i)
        {
            var m = _config.Messages[i];
            ImGui.PushID(i);
            ImGui.Separator();
            ImGui.SetNextItemWidth(220);
            var follows = (int)m.Follows;
            if (ImGui.Combo("Follows", ref follows, "All gear together\0Head\0Body\0Hands\0Legs\0Feet\0Most torn piece\0"))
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
        ImGui.EndChild();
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
        ImGui.BeginChild("damage");
        ImGui.TextUnformatted("Default for everyone");
        ImGui.PushID("default");
        ImGui.Indent();
        Edit(_config.Default);
        ImGui.Unindent();
        ImGui.PopID();
        Check("Leave crafters and gatherers alone", ref _config.SkipCrafters, "Unless you add settings for them below");
        ImGui.Separator();
        ImGui.TextUnformatted("Roles and jobs with their own settings");
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("A job's own settings come first, then those of its role, then the default");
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
        ImGui.EndChild();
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
        ImGui.TextUnformatted("Gear that can be ripped");
        for (var i = 0; i < 5; ++i)
        {
            if (i > 0)
                ImGui.SameLine();
            Check(Game.SlotNames[i], ref _config.Slots[i]);
        }
        ImGui.Separator();
        ImGui.TextUnformatted("Kinds of rips");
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
        ImGui.Separator();
        ImGui.TextUnformatted("Repair");
        if (_config.RepairWithItem && (_config.RepairOnZoneChange || _config.RepairInSanctuary || _config.RepairInOutposts || _config.RepairOnDeath || _config.RepairAfterCombatSeconds > 0))
            Wrapped("To make paying for repairs the only way, turn the other options off.");
        if (_destroyer.Profile.Mode is TriggerMode.Durability)
            Wrapped($"{_destroyer.CurrentJobName} uses item durability, so only repairing the item itself fixes its gear.");
        Check("When I change zone", ref _config.RepairOnZoneChange);
        const string zones = "\nTurn off \"When I change zone\" so moving between combat zones doesn't repair anything";
        Check("When I enter a town", ref _config.RepairInSanctuary, "Cities, inns, housing areas and similar places" + zones);
        Check("When I enter an outpost", ref _config.RepairInOutposts, "Settlements and camps out in the field where you get rested experience, such as Camp Dragonhead.\nRevenant's Toll counts too, because it's part of Mor Dhona" + zones);
        Check("When I repair the item", ref _config.RepairWithItem, "Repairing an item at a mender or with dark matter fixes that piece.\nThe item has to be below 100% durability, or there is nothing to repair");
        Check("When I die", ref _config.RepairOnDeath, "Also cancels \"Rips when I die\"");
        Slider("After combat", ref _config.RepairAfterCombatSeconds, 0, 600, _config.RepairAfterCombatSeconds == 0 ? "never" : "%d seconds later");
        ImGui.Separator();
        Check("Allow a full redraw outside combat", ref _config.AllowRedraw, "Used only if the game doesn't show a torn piece by itself. Your character blinks once");
    }
}
