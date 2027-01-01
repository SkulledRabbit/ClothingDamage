using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using ClothingDamage.Core;
using static ClothingDamage.Style;

namespace ClothingDamage;

/// <summary> The Settings tab: pages in groups on the left, and a search through all of them. </summary>
public sealed partial class SettingsWindow
{
    private enum Page { When, How, Repair, Sewing, Remake, Thread, Screen, Moodles, Sharing }

    private static readonly (string Group, (Page Page, string Name, FontAwesomeIcon Icon)[] Pages)[] Groups =
    [
        ("Damage", [(Page.When, "When gear rips", FontAwesomeIcon.HeartBroken), (Page.How, "How it rips", FontAwesomeIcon.Cut)]),
        ("Repairs", [(Page.Repair, "Automatic repairs", FontAwesomeIcon.Wrench), (Page.Sewing, "Sewing rips", FontAwesomeIcon.BandAid), (Page.Remake, "Remaking gear", FontAwesomeIcon.Tshirt), (Page.Thread, "Thread and quests", FontAwesomeIcon.Scroll)]),
        ("Display", [(Page.Screen, "On screen", FontAwesomeIcon.Desktop), (Page.Moodles, "Moodles", FontAwesomeIcon.Smile)]),
        ("Other", [(Page.Sharing, "Sharing and plugins", FontAwesomeIcon.ShareAlt)]),
    ];

    private const string OnOff = "Rip gear when I lose health";
    private Page _page;
    private string? _search;
    // While searching: the page that is being looked through, and whether its name is already there.
    private string _among = "";
    private bool _named, _found;

    private bool Finding => !string.IsNullOrWhiteSpace(_search);

    /// <summary> Settings that depend on another one are hidden while that is off, but a search still finds them. </summary>
    private bool Open(bool on) => on || Finding;

    private bool Wanted(string label, string? help)
    {
        if (!Finding)
            return true;
        var all = $"{_among} {label} {help}";
        if (!_search!.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(w => all.Contains(w, StringComparison.OrdinalIgnoreCase)))
            return false;
        if (!_named)
            Section(_among);
        return _named = _found = true;
    }

    private void Settings()
    {
        var clear = ImGui.GetFrameHeight();
        ImGui.SetNextItemWidth(Finding ? -clear - 6 * U : -1);
        var text = _search ?? "";
        if (ImGui.InputTextWithHint("##find", "Search settings...", ref text, 60))
            _search = text;
        if (Finding)
        {
            ImGui.SameLine(0, 6 * U);
            if (ImGui.Button("X", new Vector2(clear)))
                _search = "";
            Tip("Clear the search");
        }

        using (ImRaii.Child("pages", new Vector2(200 * U, -1), true))
            foreach (var (group, pages) in Groups)
            {
                ImGui.TextColored(Dim, group);
                foreach (var (page, name, icon) in pages)
                    if (Entry(name, icon, !Finding && _page == page))
                        (_page, _search) = (page, "");
                ImGui.Dummy(new Vector2(0, 2 * U));
            }
        ImGui.SameLine(0, 8 * U);
        // Each has its own identity, so that they don't share a scroll position.
        using var room = ImRaii.Child(Finding ? "found" : $"page{_page}", new Vector2(-1, -1), true);
        if (!room)
            return;
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(8, 4) * U);
        if (Finding)
            Results();
        else
            Show(_page);
        ImGui.PopStyleVar();
    }

    private void Results()
    {
        _found = false;
        foreach (var (group, pages) in Groups)
            foreach (var (page, name, _) in pages)
            {
                (_among, _named) = ($"{group}: {name}", false);
                using var id = ImRaii.PushId((int)page);
                Show(page);
            }
        if (!_found)
            Say("No setting matches that.");
    }

    private static bool Entry(string name, FontAwesomeIcon icon, bool on)
    {
        var size = new Vector2(ImGui.GetContentRegionAvail().X, ImGui.GetFrameHeight());
        var at = ImGui.GetCursorScreenPos();
        var hit = ImGui.InvisibleButton(name, size);
        var draw = ImGui.GetWindowDrawList();
        if (on || ImGui.IsItemHovered())
            draw.AddRectFilled(at, at + size, C(on ? FieldHot : Field), 5 * U);
        if (on)
            draw.AddRectFilled(at, at + new Vector2(3 * U, size.Y), C(Accent), 2 * U);
        Icon(draw, icon, at + new Vector2(18 * U, size.Y / 2), on ? Accent : Dim);
        draw.AddText(at + new Vector2(34 * U, (size.Y - ImGui.GetTextLineHeight()) / 2), C(Style.Text), name);
        return hit;
    }

    private void Show(Page page)
    {
        switch (page)
        {
            case Page.When:    WhenItRips(); break;
            case Page.How:     HowItRips(); break;
            case Page.Repair:  Repairs(); break;
            case Page.Sewing:  SewingRips(); break;
            case Page.Remake:  Remaking(); break;
            case Page.Thread:  Threads(); break;
            case Page.Screen:  OnScreen(); break;
            case Page.Moodles: Moodles(); break;
            default:           Sharing(); break;
        }
    }

    // ---- Building blocks ----

    /// <summary>
    /// One setting: its name with a short explanation beneath on the left, and room for the control on the right.
    /// If the explanation has more lines, all of it shows when pointing at it.
    /// </summary>
    /// <param name="control"> How wide the control is. </param>
    /// <param name="button"> Click anywhere on it. </param>
    /// <returns> Where the control goes and whether it was clicked, or null if it isn't wanted. </returns>
    private (Vector2 At, Vector2 Size, Vector2 Control, bool Clicked)? Line(string label, string? help, float control, bool button = false)
    {
        if (!Wanted(label, help))
            return null;
        var pad = new Vector2(11, 7) * U;
        var at = ImGui.GetCursorScreenPos();
        var wide = ImGui.GetContentRegionAvail().X;
        control = MathF.Min(control, wide * 0.55f);
        var room = wide - control - 3 * pad.X;
        var note = help?.Split('\n')[0];
        // A single sentence does without a full stop.
        if (note != null && note.IndexOf(". ", StringComparison.Ordinal) < 0)
            note = note.TrimEnd('.');
        var text = ImGui.GetTextLineHeight();
        var words = text + (note != null ? 2 * U + ImGui.CalcTextSize(note, false, room).Y : 0);
        var size = new Vector2(wide, MathF.Max(words, button ? 19 * U : ImGui.GetFrameHeight()) + 2 * pad.Y);
        var clicked = button && ImGui.InvisibleButton(label, size);
        var hot = button ? ImGui.IsItemHovered() : ImGui.IsWindowHovered() && ImGui.IsMouseHoveringRect(at, at + size);
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(at, at + size, C(Field with { W = hot ? 0.75f : 0.45f }), 6 * U);

        var start = at + new Vector2(pad.X, (size.Y - words) / 2);
        draw.AddText(start, C(Style.Text), label.Split("##")[0]);
        if (note != null)
        {
            ImGui.SetCursorScreenPos(start + new Vector2(0, text + 2 * U));
            ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + room);
            ImGui.PushStyleColor(ImGuiCol.Text, Dim);
            ImGui.TextUnformatted(note);
            ImGui.PopStyleColor();
            ImGui.PopTextWrapPos();
        }
        if (hot && help?.Contains('\n') is true && ImGui.GetMousePos().X < at.X + wide - control - 2 * pad.X)
            Hint(help);
        return (at, size, new Vector2(at.X + wide - pad.X - control, at.Y + size.Y / 2), clicked);
    }

    /// <summary> Go on beneath it. </summary>
    private static void Next((Vector2 At, Vector2 Size, Vector2 Control, bool Clicked) line)
    {
        ImGui.SetCursorScreenPos(line.At);
        ImGui.Dummy(line.Size);
    }

    private bool Flip(string label, ref bool value, string? help = null)
    {
        if (Line(label, help, 36 * U, true) is not { } line)
            return false;
        if (line.Clicked)
            value = !value;
        Knob(ImGui.GetWindowDrawList(), line.Control - new Vector2(0, 9.5f * U), value, false);
        Next(line);
        return line.Clicked;
    }

    private void Check(string label, ref bool value, string? help = null)
    {
        if (Flip(label, ref value, help))
            _save();
    }

    /// <summary> Several of a kind that can each be on or off. </summary>
    private void Several(string label, string? help, params ReadOnlySpan<(string Name, bool On, System.Action<bool> Set)> all)
    {
        var names = "";
        foreach (var (name, _, _) in all)
            names += $" {name}";
        if (!Wanted(label, help + names))
            return;
        var at = ImGui.GetCursorScreenPos();
        var pad = new Vector2(11, 8) * U;
        var size = new Vector2(ImGui.GetContentRegionAvail().X, ImGui.GetTextLineHeight() * (help != null ? 2 : 1) + 19 * U + 2 * pad.Y + 8 * U);
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(at, at + size, C(Field with { W = 0.45f }), 6 * U);
        draw.AddText(at + pad, C(Style.Text), label);
        if (help != null)
            draw.AddText(at + pad + new Vector2(0, ImGui.GetTextLineHeight() + 2 * U), C(Dim), help);
        ImGui.SetCursorScreenPos(at + new Vector2(pad.X, size.Y - pad.Y - 19 * U));
        for (var i = 0; i < all.Length; ++i)
        {
            if (i > 0)
                ImGui.SameLine(0, 14 * U);
            var on = all[i].On;
            if (!Switch(all[i].Name, ref on))
                continue;
            all[i].Set(on);
            _save();
        }
        ImGui.SetCursorScreenPos(at);
        ImGui.Dummy(size);
    }

    private const float Wide = 236;

    private static void Ready((Vector2 At, Vector2 Size, Vector2 Control, bool Clicked) line)
    {
        ImGui.SetCursorScreenPos(line.Control - new Vector2(0, ImGui.GetFrameHeight() / 2));
        ImGui.SetNextItemWidth(line.At.X + line.Size.X - 11 * U - line.Control.X);
    }

    private bool Slide(string label, ref int value, int min, int max, string format, string? help = null)
    {
        if (Line(label, help, Wide * U) is not { } line)
            return false;
        Ready(line);
        var hit = ImGui.SliderInt($"##{label}", ref value, min, max, format, ImGuiSliderFlags.AlwaysClamp);
        Next(line);
        return hit;
    }

    private void Slider(string label, ref int value, int min, int max, string format, string? help = null)
    {
        if (Slide(label, ref value, min, max, format, help))
            _save();
    }

    private void Slider(string label, ref float value, float min, float max, string? help = null, string format = "%.2f")
    {
        if (Line(label, help, Wide * U) is not { } line)
            return;
        Ready(line);
        if (ImGui.SliderFloat($"##{label}", ref value, min, max, format, ImGuiSliderFlags.AlwaysClamp))
            _save();
        Next(line);
    }

    private bool Pick(string label, ref int value, string options, string? help = null)
    {
        // What can be chosen is found as well.
        if (!Wanted(label, $"{help} {options.Replace('\0', ' ')}"))
            return false;
        var among = (_search, _search = null).Item1;
        var line = Line(label, help, Wide * U)!.Value;
        _search = among;
        Ready(line);
        var hit = ImGui.Combo($"##{label}", ref value, options);
        Next(line);
        return hit;
    }

    private void Heading(string text)
    {
        if (!Finding)
            Section(text);
    }

    private void Wrapped(string text)
    {
        if (!Finding)
            Say(text);
    }

    // ---- Damage ----

    private void WhenItRips()
    {
        Check(OnOff, ref _config.Enabled);
        Check("Only rip in combat", ref _config.OnlyInCombat, "Turn off to include falls and other damage");
        Check("Leave crafters and gatherers alone", ref _config.SkipCrafters, "Unless you add settings for them below");
        Heading("Default for everyone");
        ImGui.PushID("default");
        Edit(_config.Default);
        ImGui.PopID();
        if (Finding)
            return;
        Section("Roles and jobs with their own settings");
        Say("A job's own settings come first, then those of its role, then the default.");
        if (_config.Jobs.Count + _config.ByRole.Count == 0)
            Say("None yet. Everyone uses the default.");
        var used = _destroyer.Profile;
        foreach (var (role, p) in _config.ByRole.OrderBy(r => r.Key).ToArray())
            Own($"role{role}", RoleNames[(int)role], p, used, () => _config.ByRole.Remove(role));
        foreach (var (id, p) in _config.Jobs.OrderBy(j => _jobs.FindIndex(x => x.Id == j.Key)).ToArray())
            Own($"job{id}", JobName(id), p, used, () => _config.Jobs.Remove(id));

        ImGui.Spacing();
        if (_addRole == null && _addJob == 0)
            _addRole = Role.Tank;
        ImGui.SetNextItemWidth(220 * U);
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

    private void FitToSize(Profile p)
    {
        Check("Fewer rips for smaller gear", ref p.FitToSize, "The number above is then for something like a full coat or a robe.\nThe less a piece covers, the fewer rips it takes to destroy it");
        if (!p.FitToSize || Finding)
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
        if (!Open(p.Enabled))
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
            Wrapped(p.Describe());
            return;
        }
        var levels = p.Mode is TriggerMode.HealthLevel;
        // Marks can't go past 100%, but the setting for lost health is kept if the mode is only being tried out.
        var every = p.Range is var (low, high) && levels ? low : p.StepPercent;
        if (Slide("Every", ref every, 1, levels ? 100 : Profile.MostLost, "%d%% of max health", levels ? "The gap between marks. With 25%, the marks are 75%, 50%, 25% and 0%"
                : "How much health you lose for each step.\nAbove 100% means losing more than your whole health bar, with healing in between"))
        {
            p.StepPercent = every;
            _save();
        }
        if (!levels)
            Slider("Jitter", ref p.Jitter, 0, Profile.MostLost, p.Jitter == 0 ? "none" : $"{low}%% to {high}%%",
                "Makes the amount random for every step.\nWith 200% and a jitter of 50%, each one takes between 150% and 250%");
        if (levels)
            Check("Marks count again as soon as I heal above them", ref p.RearmAbove, "When off, marks only count again after you heal to full");
        Slider("Rips each time", ref p.RipsPerStep, 1, 20, "%d");
        Slider("Show after", ref p.ShowAfter, 1, 30, p.ShowAfter == 1 ? "every rip" : "%d saved-up rips",
            "Saves rips up and shows them together, so your gear changes less often.\nAny left over appear when combat ends");
        Slider("Rips when I die", ref p.DeathRips, 0, 30, p.DeathRips == 0 ? "none" : "%d", "Added on top of the rips from the health you lost");
        Slider("Rips to destroy a piece", ref p.RipsToDestroy, 1, 100, p.FitToSize ? "up to %d" : _config.DestroyedBy is DestroyedBy.Area ? "about %d" : "%d",
            _config.DestroyedBy is DestroyedBy.Area ? "Rips are sized so a piece is gone after roughly this many" : "A piece is gone after this many. The more it takes, the smaller the rips");
        FitToSize(p);
        Slider("Size of rips", ref p.SizeFactor, 0.4f, 2, "Above 1 destroys gear sooner");
        Check("Healing repairs gear", ref p.HealRepairs, "Counts health you actually regain, so overhealing doesn't count. Being raised doesn't either");
        if (Open(p.HealRepairs))
        {
            ImGui.Indent();
            Slider("Healing needed", ref p.HealStepPercent, 1, 500, "%d%% of max health");
            Slider("Rips repaired", ref p.HealedPerStep, 1, 20, "%d each time");
            ImGui.Unindent();
        }
        Wrapped(p.Describe());
    }

    private void HowItRips()
    {
        Several("Gear that can be ripped", null, Enumerable.Range(0, 5).Select(i => (Game.SlotNames[i], _config.Slots[i], (System.Action<bool>)(on => _config.Slots[i] = on))).ToArray());
        Heading("Kinds of rips");
        var mix = _config.Mix;
        var all = Math.Max(1, mix.Holes + mix.Slashes + mix.Claws);
        Slider("Holes", ref mix.Holes, 0, 100, $"{mix.Holes * 100 / all}%%");
        Slider("Slashes", ref mix.Slashes, 0, 100, $"{mix.Slashes * 100 / all}%%");
        Slider("Claw marks", ref mix.Claws, 0, 100, $"{mix.Claws * 100 / all}%%", "Three to five long scratches side by side.\nThey shrink on small pieces, and turn into a slash where there's no room");
        Heading("Falling apart");
        var by = (int)_config.DestroyedBy;
        if (Pick("Gear is destroyed by", ref by, "Number of rips\0Cloth torn away\0", "What destroys a piece, and what its percentage shows.\nNumber of rips: every rip counts the same, up to Rips to destroy a piece in When gear rips. Tears you draw yourself don't count.\nCloth torn away: how much of the cloth is left, so large holes count for more than thin cuts"))
        {
            _config.DestroyedBy = (DestroyedBy)by;
            _save();
        }
        if (_config.DestroyedBy is DestroyedBy.Area || Finding)
            Slider("Destroyed when", ref _config.DestroyedAtPercent, 5, 60, "%d%% is left", "The rest of the piece disappears at this point. Only when cloth torn away counts");
        Check("Remove loose cloth", ref _config.DropLoose, "Cloth that was cut free on every side falls off, along with buckles and buttons on it.\nSleeves and trouser legs that were cut through stay, because they still go around you.\nApplies from the next rip");
        Heading("Fit");
        Slider("Body springs back", ref _config.SpringBack, 0, 1, "How easily skin returns to its natural shape under large rips. Applies after a repair");
        Check("Flatten hair under torn helmets", ref _config.FlatHair, "Uses the version of your hair made for hats, so less of it pokes through.\nLeave this off if part of your head is missing. Applies from the next rip");
    }

    // ---- Repairs ----

    private bool RepairsByItself => _config.RepairOnZoneChange || _config.RepairInSanctuary || _config.RepairInOutposts || _config.RepairOnDeath || _config.RepairOnLogout || _config.RepairAfterCombatSeconds > 0;

    private void Repairs()
    {
        if (_destroyer.Profile.Mode is TriggerMode.Durability)
            Wrapped($"{_destroyer.CurrentJobName} uses item durability, so only repairing the item itself fixes its gear.");
        Heading("Repair everything");
        Check("When I change zone", ref _config.RepairOnZoneChange, "Any loading screen, such as teleporting or entering a duty");
        const string zones = "\nTurn off \"When I change zone\" so moving between combat zones doesn't repair anything";
        Check("When I enter a town", ref _config.RepairInSanctuary, "Cities, inns, housing areas and similar places" + zones);
        Check("When I enter an outpost", ref _config.RepairInOutposts, "Settlements and camps out in the field where you get rested experience, such as Camp Dragonhead.\nRevenant's Toll counts too, because it's part of Mor Dhona" + zones);
        Check("When I die", ref _config.RepairOnDeath, "Also cancels \"Rips when I die\"");
        Check("When I log out or close the game", ref _config.RepairOnLogout, "When off, torn gear is saved for each character and is still torn the next time you play");
        Slider("After combat", ref _config.RepairAfterCombatSeconds, 0, 600, _config.RepairAfterCombatSeconds == 0 ? "never" : "%d seconds later");
        Heading("Repair a piece");
        Check("When I repair the item", ref _config.RepairWithItem, "Repairing an item at a mender or with dark matter fixes that piece, even if you're not wearing it.\nFor gear you're not wearing, the item has to be in your armoury chest or inventory");
        if (Open(_config.RepairWithItem || _destroyer.FollowsItems))
        {
            ImGui.Indent();
            var full = (int)_config.FullItems;
            if (Pick("Items at 100% or more", ref full, "Button in the repair window\0Repair rips when the window opens\0Wait until below 100%\0",
                    "Repairing items yourself takes them up to 199%, and the game doesn't repair them again until they're below 100%.\nThis lets you repair their rips in the game's repair window anyway, whether it's your own or a mender's"))
            {
                _config.FullItems = (FullItems)full;
                _save();
            }
            ImGui.Unindent();
        }
        if (_config.RepairWithItem && RepairsByItself)
            Wrapped("To make paying for repairs the only way, turn the options above off.");
    }

    /// <returns> Whether the settings that need sewing should be there. </returns>
    private bool SewingSwitch()
    {
        // Only once in the results.
        if (Finding && _named)
            return true;
        if (Flip("Sew rips up by hand", ref _config.Sewing, "Adds a Sewing tab with a small game. How well you sew changes how much damage the piece can take afterwards"))
        {
            if (!_config.Sewing)
                _destroyer.ForgetSeams();
            _save();
        }
        return Open(_config.Sewing);
    }

    private void SewingRips()
    {
        if (!SewingSwitch())
            return;
        if (RepairsByItself)
            Wrapped("Some automatic repairs are on, so gear also fixes itself. Turn those off if you want to sew everything.");
        Heading("Difficulty");
        Check("Easy sewing", ref _config.EasySewing, "For rips: larger marks, fewer stitches, no clock, and the cloth holds still.\nFor remaking gear: parts start the right way round, help around curves, and no clock");
        Heading("What a seam does to the piece");
        Slider("Best seam", ref _config.SewBest, 0, 200, "%d%% harder to rip");
        Slider("Worst seam", ref _config.SewWorst, 0, 75, "%d%% easier to rip");
    }

    private void Remaking()
    {
        if (!Finding && !_config.Sewing)
        {
            Wrapped("This is part of sewing, which is turned off.");
            SewingSwitch();
            return;
        }
        Check("Remake destroyed gear", ref _config.Remake, "A destroyed piece can't be sewn rip by rip. Instead you lay out its parts and sew them together, which is harder");
        if (!Open(_config.Remake))
            return;
        if (_config.UseLayers || Finding)
            Check("One layer at a time", ref _config.RemakeByLayer, "With layers, remaking brings back the one you lost last, and you work your way up to the gear itself. Turned off, remaking once brings the gear back right away.\nHealing that repairs gear follows this too");
        Heading("When it's possible");
        var place = (int)_config.RemakePlace;
        if (Pick("Where", ref place, "Anywhere\0In towns and outposts\0In towns\0In an inn room, house or barracks\0", "Where destroyed gear can be remade. Sewing up single rips works anywhere.\nTowns include housing areas. Inn rooms, houses and barracks always count"))
        {
            _config.RemakePlace = (RemakePlace)place;
            _save();
        }
        Check("Not while fighting", ref _config.RemakeNotFighting, "No remaking in combat");
        Check("Not during duties", ref _config.RemakeNotInDuty, "No remaking in dungeons, trials, raids and other duties");
        Slider("Rest in between", ref _config.RemakeWait, 0, 180, _config.RemakeWait == 0 ? "none" : _config.RemakeWait == 1 ? "1 minute" : "%d minutes", "How long you have to wait after remaking a piece before you can remake another one");
        Heading("Cost");
        if (_config.NeedThread || Finding)
            Slider("Thread for a piece", ref _config.RemakeThread, 0, 20, _config.RemakeThread == 0 ? "none" : _config.RemakeThread == 1 ? "1 thread" : "%d threads", "For remaking a destroyed piece as a whole, however many rips it has");
        else
            Wrapped("Free, because \"Requires thread\" is off in Thread and quests.");
        Slider("Falls apart below", ref _config.RemakeFails, 0, 90, _config.RemakeFails == 0 ? "never" : "%d of 100", "With a worse result than this, the piece stays destroyed and the thread is lost.\nWith \"never\" you always get the piece back, and only seams that didn't hold come back as rips");
        Heading("The game");
        Slider("Sewing speed", ref _config.RemakeSpeed, 40, 200, "%d%%", "How fast the cloth is pulled through while remaking gear");
        if (!_config.EasySewing || Finding)
            Slider("Time limit", ref _config.RemakeTime, 50, 300, "%d%%", "How much time you have for remaking a piece. Slower sewing already gets more time. Easy sewing has no limit");
        Check("Click to start and stop", ref _config.SewByClick, "Click once to start sewing and once to stop, so you don't have to hold the button");
    }

    private void Threads()
    {
        if (!Finding && !_config.Sewing)
        {
            Wrapped("This is part of sewing, which is turned off.");
            SewingSwitch();
            return;
        }
        Check("Requires thread", ref _config.NeedThread, "Sewing uses up thread. Earn more with the quests in the Sewing tab, or by repairing your items");
        if (!Open(_config.NeedThread))
            return;
        Heading("Using it");
        var one = _config.ThreadPerRip ? 1 : 0;
        if (Pick("One thread sews", ref one, "All rips on one piece\0A single rip\0"))
        {
            _config.ThreadPerRip = one == 1;
            _save();
        }
        Wrapped("How much it takes to remake a destroyed piece is in Remaking gear.");
        Heading("Getting more");
        Slider("Repairing items fills up to", ref _config.ThreadRefill, 0, 100, _config.ThreadRefill == 0 ? "off" : _config.ThreadRefill == 1 ? "1 thread" : "%d threads", "When you repair worn gear at a mender or with dark matter, your thread goes up to this.\nIf you already have more, nothing changes");
        Slider("Quest rewards", ref _config.ThreadReward, 1, 10, _config.ThreadReward == 1 ? "normal" : "%d times as much");
        Slider("Quest swaps each day", ref _config.Swaps.Most, 0, 10, _config.Swaps.Most == 0 ? "none" : "%d", "How often you can trade a quest for a different one.\nThey fill up at the daily reset, and every quest you finish gives one back");
        Several("Quests I want", "Places are spots from the sightseeing log, in zones you can teleport to", ("Duties", _config.QuestDuties, on => _config.QuestDuties = on), ("Places", _config.QuestPlaces, on => _config.QuestPlaces = on),
            ("Enemies", _config.QuestEnemies, on => _config.QuestEnemies = on), ("FATEs", _config.QuestFates, on => _config.QuestFates = on));
    }

    // ---- Display ----

    private void OnScreen()
    {
        var shows = (int)_config.BarShows;
        if (Pick("Based on", ref shows, "How much clothing is left\0Item durability\0Whichever is lower\0", "What the numbers and colours below are about"))
        {
            _config.BarShows = (BarShows)shows;
            _save();
        }
        Heading("Server info bar");
        Check("Show my gear in the server info bar", ref _config.InfoBar, "Adds an entry next to the clock with the condition of your gear. Click it to open this window");
        if (Open(_config.InfoBar))
        {
            ImGui.Indent();
            var worst = _config.BarWorst ? 1 : 0;
            if (Pick("Clothing shows", ref worst, "All gear together\0Most torn piece\0", "Together is the average of everything you're wearing, so losing one of four pieces leaves 75%. Durability is always that of the lowest item, because that's the one to repair"))
            {
                _config.BarWorst = worst == 1;
                _save();
            }
            Check("Show details when I point at it", ref _config.BarFigure, "A figure and the condition of every piece. Pieces turn yellow, then orange and red, and blink once they're destroyed or broken");
            ImGui.Unindent();
        }
        Heading("Figure on screen");
        Check("Show the figure on screen when my gear gets low", ref _config.OnScreen, "You can place it anywhere");
        if (Open(_config.OnScreen))
        {
            ImGui.Indent();
            Slider("All gear below", ref _config.OnScreenTotal, 0, 100, _config.OnScreenTotal == 0 ? "off" : "%d%%", "When the figure appears: the average of everything you're wearing");
            Slider("Any piece below", ref _config.OnScreenPiece, 0, 100, _config.OnScreenPiece == 0 ? "off" : "%d%%", "When the figure appears: any single piece. Either of these two is enough");
            Check("Click through", ref _config.OnScreenLocked, "Turn this on once the figure is where you want it. The mouse then goes right through it, and it only appears when your gear is low");
            var keys = (int)_config.OnScreenKeys;
            if (Pick("Hold to open the window", ref keys, "Off\0Ctrl\0Shift\0Alt\0Ctrl + Shift\0Ctrl + Alt\0Shift + Alt\0Ctrl + Shift + Alt\0", "Hold this and click a piece on the figure to sew it, or to open the Status tab if sewing is off. Also works with Click through"))
            {
                _config.OnScreenKeys = (Held)keys;
                _save();
            }
            if (_config.OnScreenKeys is not Held.Off || Finding)
                if (Pick("Mouse button for it", ref _config.OnScreenButton, "Left click\0Right click\0Middle click\0"))
                    _save();
            if (!_config.OnScreenLocked)
                Wrapped("The figure is on screen now. Drag it where you want it, pull its corner to resize it, then turn on Click through.");
            ImGui.Unindent();
        }
    }

    private void Moodles()
    {
        Check("Show statuses with Moodles", ref _config.UseMoodles);
        if (Finding)
            return;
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
            ImGui.SetNextItemWidth(320 * U);
            if (ImGui.InputText("Title", ref m.Title, 120))
                _save();
            if (ImGui.InputTextMultiline("Text", ref m.Text, 600, new Vector2(320, 50) * U))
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

    private void Picture(uint id, float height)
    {
        if (_textures.GetFromGameIcon(new Dalamud.Interface.Textures.GameIconLookup(id)).GetWrapOrDefault() is { } t)
            ImGui.Image(t.Handle, new Vector2(height * t.Width / Math.Max(1, t.Height), height));
        else
            ImGui.Dummy(new Vector2(height * 0.75f, height));
    }

    private void IconPicker(Message m)
    {
        Picture(m.Icon == 0 ? _destroyer.DefaultIcon : m.Icon, 32 * U);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(260 * U);
        if (!ImGui.BeginCombo("Icon", m.Icon == 0 ? "Default" : _icons.FirstOrDefault(s => s.Icon == m.Icon).Name ?? m.Icon.ToString()))
            return;
        ImGui.SetNextItemWidth(240 * U);
        ImGui.InputTextWithHint("##search", "Search status names", ref _iconSearch, 60);
        foreach (var (icon, name) in _icons.Where(s => s.Name.Contains(_iconSearch, StringComparison.OrdinalIgnoreCase)).Take(60))
        {
            Picture(icon, 24 * U);
            ImGui.SameLine();
            if (!ImGui.Selectable($"{name}##{icon}", icon == m.Icon))
                continue;
            m.Icon = icon;
            _save();
        }
        ImGui.EndCombo();
    }

    // ---- Other ----

    private void Sharing()
    {
        Heading("Other players");
        Check("Let sync plugins share my torn gear", ref _config.Share, "Players you're paired with in Lightless Sync or Sundouleia can see your torn gear. Applies from the next rip");
        if (Open(_config.Share))
        {
            Slider("Seconds between updates", ref _config.ShareSeconds, Config.LeastShareSeconds, Config.MostShareSeconds, "Every update uploads the pieces that changed.\nRips that happen in between are added together at the next update, for you as well. Rips you add or sew by hand don't wait", "%.0f s");
            if (!Finding)
            {
                var found = _game.SyncPlugins;
                if (found.Length > 0)
                    Say($"Running: {found}. Players you're paired with there can see your torn gear.");
                else
                    Say("Neither Lightless Sync nor Sundouleia is running.", Warn);
                Say("The torn models are kept in Penumbra's mod folder, because sync plugins only share files from there. Penumbra may list them as \"Clothing Damage (torn gear)\". You can leave that disabled.");
                if (_destroyer.Store.Problem.Length > 0)
                    Say($"Not shared: {_destroyer.Store.Problem}", Warn);
            }
        }
        Heading("Other plugins");
        Check("Let other plugins tear and repair my gear", ref _config.AllowPlugins, "Only plugins that were made to work with this one do that");
        Heading("If torn gear doesn't show up");
        Check("Allow a full redraw outside combat", ref _config.AllowRedraw, "Used only if the game doesn't show a torn piece by itself. Your character blinks once");
    }
}
