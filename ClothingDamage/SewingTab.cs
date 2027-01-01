using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using ClothingDamage.Core;
using static ClothingDamage.Style;

namespace ClothingDamage;

/// <summary> Pick a rip on the picture, then sew it up. </summary>
public sealed class SewingTab(Config config, Destroyer destroyer, Errands errands, Figure figure, Action save, Func<(float Turn, bool Sew)>? keys = null)
{
    private static readonly (int?, string)[] Views = [(null, "All"), (0, "Head"), (1, "Body"), (2, "Hands"), (3, "Legs"), (4, "Feet")];
    private static readonly string[] Praise = ["Poor", "Rough", "Good", "Flawless"];

    private int _slot = -1;
    private Rip? _rip;
    private SewingGame? _game;
    private RemakeGame? _remake;
    private Destroyer.Slot? _remaking;
    private bool _gripping;
    private string _result = "";
    private Vector4 _resultColor;
    private bool _back;

    /// <summary> The pieces to choose from, for the picture. </summary>
    public static void ChooseView(Figure figure)
    {
        var only = figure.Only;
        if (Choice("view", ref only, Views))
            figure.Only = only;
    }

    public void Draw()
    {
        if (_rip != null && !destroyer.Slots[_slot].Rips.Contains(_rip))
        {
            // Repaired some other way, or by the seam that was just finished.
            _rip = null;
            if (_game is { Finished: false })
                _game = null;
        }
        // Repaired some other way, or something else is worn now.
        if (_remake is { Finished: false } unfinished && destroyer.Ruin(unfinished.Slot) != _remaking)
            _remake = null;
        if (_remake != null)
            PlayRemake(_remake);
        else if (_game != null)
            Play(_game);
        else
            Overview();
    }

    private void Overview()
    {
        var room = ImGui.GetContentRegionAvail();
        var side = 250 * U;
        ChooseView(figure);
        (figure.Highlight, figure.Chosen) = (config.Highlight, _rip);
        var high = ImGui.GetContentRegionAvail().Y - ImGui.GetTextLineHeight() - 8 * U;
        using (ImRaii.Group())
        {
            var (mouse, clicked) = figure.Draw(new Vector2(room.X - side - 10 * U, high), true);
            if (mouse is { } m && figure.RipAt(m) is { } on)
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                if (clicked)
                    (_slot, _rip, _result) = (on.Piece.Slot, on.Piece.Rips[on.Rip], "");
            }
            else if (clicked)
                _rip = null;
            ImGui.TextColored(Dim, "Click a rip to choose it. Drag to turn, scroll to zoom.");
        }
        ImGui.SameLine(0, 10 * U);
        using var panel = ImRaii.Child("side", new Vector2(side, high), true);
        if (!panel)
            return;

        if (Switch("Show rips", ref config.Highlight, "Outline every rip in the picture"))
            save();
        if (ImGui.Button(_back ? "See the front" : "See the back", new Vector2(-1, 0)))
        {
            _back = !_back;
            figure.Face(_back);
        }

        Title("Chosen rip");
        if (_rip != null)
        {
            Say($"{Game.SlotNames[_slot]}{(destroyer.Slots[_slot].Destroyed ? ", destroyed" : "")}", Text);
            if (Gone(_slot))
                Say("There is nothing left to sew up. It has to be made again.");
            else
                using (ImRaii.Disabled(destroyer.Closing(_rip) || !errands.CanSew(_rip)))
                    if (Main("Sew it up", new Vector2(-1, 0)))
                        Start();
            if (config.NeedThread && !Gone(_slot))
                Say(errands.Threaded(_rip) ? "Already threaded, so this one is free." : config.Thread == 0 ? "You're out of thread. Finish a quest below, or repair your items."
                    : config.ThreadPerRip ? "Uses 1 thread." : "Uses 1 thread, for every rip this piece has now.", config.Thread == 0 && !errands.Threaded(_rip) ? Warn : null);
        }
        else if (Enumerable.Range(0, 5).Any(i => destroyer.Slots[i].Rips.Count > 0 && !Gone(i)))
            Say("None. Click one in the picture, or take the next one:");
        else
            Say(Enumerable.Range(0, 5).Any(Gone) ? "No rips to sew." : "Nothing is torn right now.");
        var open = Open();
        using (ImRaii.Disabled(open.Length == 0))
        {
            if (ImGui.Button("Choose the next rip", new Vector2(-1, 0)))
                ChooseNext();
            using (ImRaii.Disabled(!open.Any(x => errands.CanSew(x.Rip))))
                if (ImGui.Button("Sew a random rip", new Vector2(-1, 0)))
                {
                    // Those that are already paid for come first.
                    Random.Shared.Shuffle(open);
                    (_slot, _rip) = open.OrderByDescending(x => errands.Threaded(x.Rip)).First();
                    Start();
                }
            Tip("Picks one and starts sewing right away. Only picks from the piece you're looking at");
        }
        if (Enumerable.Range(0, 5).Any(Ruined))
        {
            Title("Destroyed");
            var why = errands.WhyNotRemake();
            if (why != null)
                Say(why, Warn);
            // The one that is being looked at comes first.
            foreach (var i in Enumerable.Range(0, 5).OrderBy(i => i != figure.Only))
            {
                if (!Ruined(i))
                    continue;
                using var id = ImRaii.PushId(i);
                ImGui.AlignTextToFramePadding();
                ImGui.TextUnformatted(Game.SlotNames[i]);
                ImGui.SameLine(66 * U);
                using (ImRaii.Disabled(why != null || !errands.CanRemake(i) || destroyer.Ruin(i)!.Rips.Any(destroyer.Closing)))
                    if (Main(destroyer.Ruins(i) is > 1 and var more ? $"Remake (1 of {more})" : "Remake", new Vector2(-1, 0)))
                        StartRemake(i);
                Tip($"Lay out the parts and sew them together{(destroyer.Ruins(i) > 1 ? ".\nThis brings back the layer you lost last. The one above it comes next" : "")}{(errands.Cut(i) ? "" : $".\nUses {Errands.Spools(config.RemakeThread)}. You have {config.Thread}")}");
            }
            if (config.NeedThread && config.RemakeThread > 0)
                Say($"Each uses {Errands.Spools(config.RemakeThread)}. You have {config.Thread}.", config.Thread < config.RemakeThread ? Warn : null);
        }
        if (_result.Length > 0)
            Say(_result, _resultColor);
        else if (destroyer.Pending > 0)
            Say($"{(destroyer.Progress.Length > 0 ? destroyer.Progress : "Waiting")}...");

        if (config.NeedThread)
            Quests();

        Title("Your gear");
        for (var i = 0; i < 5; ++i)
        {
            var s = destroyer.Slots[i];
            if ((s.Equipped & 0xFFFF) == 0 || s.Problem != null)
                continue;
            ImGui.TextUnformatted(Game.SlotNames[i]);
            ImGui.SameLine(66 * U);
            ImGui.TextColored(s.Rips.Count > 0 ? Gold : Dim, s.Destroyed ? "destroyed" : s.Rips.Count switch { 0 => "no rips", 1 => "1 rip", var n => $"{n} rips" });
            var strength = destroyer.Strength(i);
            if (MathF.Abs(strength - 1) < 0.005f)
                continue;
            ImGui.SameLine(140 * U);
            ImGui.TextColored(strength > 1 ? Good : Warn, $"{strength - 1:+0%;-0%}");
            Tip($"It takes {MathF.Abs(strength - 1) * 100:0}% {(strength > 1 ? "more" : "less")} damage than usual to rip this piece.\nThis is the average of the last few seams");
        }
    }

    private void Quests()
    {
        Title($"Thread: {config.Thread}");
        var swaps = config.Swaps;
        var wait = SwapCount.UntilNext(DateTime.UtcNow);
        ImGui.TextColored(Dim, $"Swaps left: {Math.Min(swaps.Left, swaps.Most)} of {swaps.Most}");
        Tip($"Every quest you finish gives one back, up to {swaps.Most}.\nAll of them come back at the daily reset, in {(wait.TotalHours >= 1 ? $"{(int)wait.TotalHours} h {wait.Minutes} min" : $"{Math.Max(1, wait.Minutes)} min")}");
        if (config.Quests.Count == 0)
        {
            Say("No quests right now. Choose which ones you want in Settings.");
            errands.Fill();
        }
        foreach (var q in config.Quests.ToArray())
        {
            using var id = ImRaii.PushId(q.GetHashCode());
            Say(q.Text, Text);
            if (q.Goal > 1)
                Bar(q.Done / (float)q.Goal, $"{q.Done} of {q.Goal}", Gold);
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(Gold, $"+{Errands.Spools(errands.RewardOf(q))}");
            ImGui.SameLine(MathF.Max(0, ImGui.GetContentRegionMax().X - (q.Spot != null ? 114 : 54) * U));
            if (q.Spot != null)
            {
                if (ImGui.Button("Map", new Vector2(54 * U, 0)))
                    errands.ShowOnMap(q);
                Tip("Get within 20 yalms of the flag");
                ImGui.SameLine(0, 6 * U);
            }
            using (ImRaii.Disabled(swaps.Left <= 0 || swaps.Most <= 0))
                if (ImGui.Button("Swap", new Vector2(54 * U, 0)))
                    errands.Swap(q);
            Tip(swaps.Left > 0 && swaps.Most > 0 ? "Get a different quest instead" : "No swaps left. Finish a quest to get one back, or wait for the daily reset");
        }
    }

    /// <summary> Rips that are still open, on what is being looked at. </summary>
    private (int Slot, Rip Rip)[] Open()
        => Enumerable.Range(0, 5).Where(i => figure.Only is not { } one || one == i).Where(i => !Gone(i)).SelectMany(i => destroyer.Slots[i].Rips.Select(r => (Slot: i, Rip: r))).Where(x => !destroyer.Closing(x.Rip)).ToArray();

    /// <param name="sewable"> Skip those there is no thread for. </param>
    private void ChooseNext(bool sewable = false)
    {
        var all = Open().Where(x => !sewable || errands.CanSew(x.Rip)).ToList();
        if (all.Count == 0)
            return;
        (_slot, _rip) = all[(all.FindIndex(x => x.Rip == _rip) + 1) % all.Count];
        _result = "";
        if (figure.Now?.Frame.Pieces.FirstOrDefault(p => p.Slot == _slot) is { } piece && piece.Rips.ToList().IndexOf(_rip) is >= 0 and var at)
            figure.LookAt(piece, at);
    }

    private void Start()
    {
        if (_rip == null || !errands.CanSew(_rip))
        {
            _rip = null;
            return;
        }
        _game = new SewingGame(_slot, _rip, config.EasySewing, Random.Shared.Next());
        _result = "";
    }

    /// <summary> Look at one piece, or all of them, with its first rip chosen. A game that is still going stays. </summary>
    public void Show(int? slot)
    {
        if (_game is { Finished: false } || _remake is { Finished: false })
            return;
        (_game, _remake, _rip, _result, _told) = (null, null, null, "", false);
        figure.Only = slot;
        ChooseNext();
    }

    /// <summary> Closing the window in the middle leaves the rip as it was. </summary>
    public void Stop() => (_game, _remake) = (null, null);

    /// <summary> Destroyed, and can't be sewn rip by rip. </summary>
    private bool Ruined(int slot) => config.Remake && destroyer.Ruin(slot) != null;

    private bool Gone(int slot) => config.Remake && destroyer.Slots[slot] is { Destroyed: true, Rips.Count: > 0 };

    private void StartRemake(int slot)
    {
        if (!Ruined(slot) || !errands.CanRemake(slot) || errands.WhyNotRemake() != null)
            return;
        (_remaking, _remake, _rip, _result, _told) = (destroyer.Ruin(slot), new RemakeGame(slot, config.EasySewing, Random.Shared.Next(), config.SewByClick, config.RemakeSpeed / 100f, config.RemakeTime / 100f), null, "", false);
    }

    private void PlayRemake(RemakeGame game)
    {
        if (!game.Finished && errands.WhyNotRemake() is { } why)
        {
            (_remake, _result, _resultColor) = (null, $"{why} You can go on later without using more thread.", Warn);
            return;
        }
        ImGui.AlignTextToFramePadding();
        if (game.Finished)
        {
            ImGui.TextColored(_resultColor, _result);
            ImGui.SameLine(MathF.Max(0, ImGui.GetContentRegionMax().X - 80 * U));
            if (ImGui.Button("Done", new Vector2(80 * U, 0)))
            {
                (_remake, _told) = (null, false);
                return;
            }
        }
        else
        {
            ImGui.TextUnformatted(game.Laying ? $"{Game.SlotNames[game.Slot]}: part {game.Placed + 1} of {game.Pattern.Parts.Count}" : $"{Game.SlotNames[game.Slot]}: seam {game.Route + 1} of {game.Pattern.Routes.Count}{(game.Now is { } now ? $", {now:0}%" : "")}");
            if (game.Left is { } left)
            {
                ImGui.SameLine(200 * U);
                Bar(left / game.Limit, $"{left:0} s", left < game.Limit * 0.25f ? Accent : Gold, MathF.Max(80, ImGui.GetContentRegionAvail().X - 90 * U));
            }
            ImGui.SameLine(ImGui.GetContentRegionMax().X - 80 * U);
            if (ImGui.Button("Stop", new Vector2(80 * U, 0)))
            {
                _remake = null;
                return;
            }
            Tip("The piece stays destroyed. Trying again doesn't use more thread");
        }

        var size = ImGui.GetContentRegionAvail() - new Vector2(0, ImGui.GetFrameHeight() + 10 * U);
        if (size.X < 60 || size.Y < 60)
            return;
        var at = ImGui.GetCursorScreenPos();
        ImGui.InvisibleButton("table", size);
        var over = ImGui.IsItemHovered();
        var io = ImGui.GetIO();
        var turn = over || ImGui.IsItemActive() ? Math.Sign(io.MouseWheel) + (ImGui.IsMouseClicked(ImGuiMouseButton.Right) ? 1 : 0) : 0;
        // The right button only counts if it went down on the table.
        if (ImGui.IsMouseClicked(ImGuiMouseButton.Right))
            _gripping = over;
        _gripping &= ImGui.IsMouseDown(ImGuiMouseButton.Right);
        if (!game.Laying)
            turn = over ? Math.Sign(io.MouseWheel) : 0;
        var (push, pedal) = !game.Laying && !game.Finished && ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows) && keys != null ? keys() : default;
        game.Step(io.DeltaTime, size, new Hands(io.MousePos - at, ImGui.IsItemActivated(), ImGui.IsItemActive(), _gripping, turn, push, pedal));
        if (!game.Finished && over)
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        // Only looking at it is free.
        if (game.Started)
            errands.UseForRemake(game.Slot);
        var draw = ImGui.GetWindowDrawList();
        draw.PushClipRect(at, at + size, true);
        game.Draw(new ImPaint(draw, at), size, Frame.Tint(game.Slot), over || ImGui.IsItemActive());
        if (game.Last is { Ago: < 1 } last && !game.Finished && !game.Laying)
        {
            var text = last.Score >= 88 ? "Perfect seam!" : last.Score >= 65 ? "Good seam" : last.Score >= 35 ? "Loose seam" : "That won't hold";
            draw.AddText(at + new Vector2((size.X - ImGui.CalcTextSize(text).X) / 2, 16 * U - last.Ago * 12 * U), C(SewingGame.Color(last.Score) with { W = 1 - last.Ago }), text);
        }
        draw.PopClipRect();
        if (game.Finished && !_told)
            FinishRemake(game);

        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(game.Twisted || game.Snagged ? Warn : Dim, game.Finished ? "" : game.Twisted ? "That's the right place, but it's turned the wrong way. Scroll to turn it."
            : game.Laying ? config.EasySewing ? "Drag every part to where it belongs." : "Drag every part to where it belongs. Scroll or right-click to turn it. The clock starts when you pick one up."
            : game.Snagged ? "You lost the line, so this seam starts again."
            : $"{(config.SewByClick ? "Click to start and stop, and move the mouse" : "Hold the left button to sew, and drag")} to turn the cloth. Right button: only turn. Keys: Space, A and D.");
    }

    private void FinishRemake(RemakeGame game)
    {
        _told = true;
        errands.Remade();
        if (game.Quality < config.RemakeFails)
        {
            errands.Spoil(game.Slot);
            (_resultColor, _result) = (Warn, $"{(game.RanOut ? "Out of time. " : "")}{game.Quality:0} of 100, and it takes {config.RemakeFails}. It fell apart, so the piece stays destroyed.");
            return;
        }
        var layers = destroyer.Ruins(game.Slot);
        var made = destroyer.Remake(game.Slot, game.Failed, SewingGame.Bonus(game.Quality, config.SewBest, config.SewWorst));
        var open = made?.Open;
        var grade = SewingGame.GradeOf(game.Quality);
        _resultColor = open != null && grade >= Grade.Good ? Good : Warn;
        var piece = (made?.Strength ?? 1) - 1;
        _result = open == null ? "This piece was already repaired."
            : $"{(game.RanOut ? "Out of time. " : "")}{Praise[(int)grade]} work, {game.Quality:0} of 100. "
            + (open > 0 ? $"{(open == 1 ? "1 rip is" : $"{open} rips are")} still open. " : "")
            + (MathF.Abs(piece) < 0.005f ? "As strong as usual." : $"Takes {MathF.Abs(piece) * 100:0}% {(piece > 0 ? "more" : "less")} damage to rip.")
            + (layers > 1 ? $" {layers - 1} more to remake." : "");
    }

    private void Play(SewingGame game)
    {
        var bar = ImGui.GetFrameHeight() + 10 * U;
        if (game.Finished)
            Result(game);
        else
        {
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted($"{Game.SlotNames[game.Slot]}: stitch {game.Sewn + 1} of {game.Stitches}");
            if (game.Left is { } left)
            {
                ImGui.SameLine(200 * U);
                Bar(left / game.Limit, $"{left:0} s", left < game.Limit * 0.25f ? Accent : Gold, MathF.Max(80, ImGui.GetContentRegionAvail().X - 90 * U));
                ImGui.SameLine(ImGui.GetContentRegionMax().X - 80 * U);
            }
            else
                ImGui.SameLine(ImGui.GetContentRegionMax().X - 80 * U);
            if (ImGui.Button("Stop", new Vector2(80 * U, 0)))
            {
                _game = null;
                return;
            }
            Tip("Leaves the rip as it was");
        }

        var size = ImGui.GetContentRegionAvail() - new Vector2(0, bar);
        if (size.X < 60 || size.Y < 60)
            return;
        var at = ImGui.GetCursorScreenPos();
        ImGui.InvisibleButton("cloth", size);
        var over = ImGui.IsItemHovered();
        var hit = ImGui.IsItemActivated();
        var mouse = ImGui.GetIO().MousePos - at;
        var draw = ImGui.GetWindowDrawList();
        draw.PushClipRect(at, at + size, true);
        game.Tick(ImGui.GetIO().DeltaTime);
        if (over && !game.Finished)
            ImGui.SetMouseCursor(ImGuiMouseCursor.None);
        game.Draw(new ImPaint(draw, at), size, Frame.Tint(game.Slot), Frame.Flesh, over ? mouse : null);
        // After drawing, because that is what the player aimed at.
        if (hit && !game.Finished)
            game.Click(mouse);
        // Only looking at it is free.
        if (game.Sewn + game.Pricks > 0)
            errands.Use(game.Slot, game.Rip);
        if (game.Last is { Ago: < 0.8f } last && !game.Finished)
        {
            var text = last.Score >= 90 ? "Perfect!" : last.Score >= 65 ? "Good" : last.Score >= 35 ? "Loose" : "Sloppy";
            draw.AddText(at + new Vector2((size.X - ImGui.CalcTextSize(text).X) / 2, 14 * U - last.Ago * 12 * U), C(SewingGame.Color(last.Score) with { W = 1 - last.Ago / 0.8f }), text);
        }
        draw.PopClipRect();
        if (game.Finished && !_told)
            Finish(game);
        _told = game.Finished;

        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Dim, game.Finished ? "" : game.Pricks > 0 ? $"Pricked yourself {(game.Pricks == 1 ? "once" : $"{game.Pricks} times")}. Click inside the ring." : config.EasySewing
            ? "Click as close to the middle of the ring as you can." : "Click as close to the middle of the ring as you can. The clock starts with your first stitch.");
    }

    private bool _told;

    private void Finish(SewingGame game)
    {
        var bonus = SewingGame.Bonus(game.Quality, config.SewBest, config.SewWorst);
        _told = true;
        var done = destroyer.Sew(game.Slot, game.Rip, bonus);
        var grade = SewingGame.GradeOf(game.Quality);
        _resultColor = !done ? Warn : grade >= Grade.Good ? Good : Warn;
        // What counts is the piece as a whole, which is the average of its last few seams.
        var piece = destroyer.Strength(game.Slot) - 1;
        _result = !done ? "This rip was already gone." : $"{(game.RanOut ? "Out of time. " : "")}{Praise[(int)grade]} seam, {game.Quality:0} of 100. "
          + (MathF.Abs(piece) < 0.005f ? "This piece is as strong as usual." : $"This piece now takes {MathF.Abs(piece) * 100:0}% {(piece > 0 ? "more" : "less")} damage to rip.");
    }

    private void Result(SewingGame game)
    {
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(_resultColor, _result);
        var more = Open().Any(x => x.Rip != game.Rip && errands.CanSew(x.Rip));
        ImGui.SameLine(MathF.Max(0, ImGui.GetContentRegionMax().X - (more ? 190 : 80) * U));
        if (more)
        {
            if (Main("Next rip", new Vector2(100 * U, 0)))
            {
                ChooseNext(true);
                if (_rip == game.Rip)
                    _rip = null;
                _told = false;
                Start();
                if (_rip == null)
                    _game = null;
                return;
            }
            ImGui.SameLine();
        }
        if (ImGui.Button("Done", new Vector2(80 * U, 0)))
            (_game, _rip, _told) = (null, null, false);
    }
}
