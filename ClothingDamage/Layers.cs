using ClothingDamage.Core;
using Dalamud.Plugin.Services;

namespace ClothingDamage;

/// <summary> What puts clothes on the character. </summary>
public interface IDresser
{
    bool Ready { get; }
    /// <summary> What is worn in a slot, with its dyes. </summary>
    (ulong Item, byte[] Dyes)? Worn(int slot);
    /// <param name="item"> 0 for small clothes. </param>
    /// <returns> What went wrong, or null. </returns>
    string? Put(int slot, ulong item, byte[] dyes);
    /// <summary> Turn on exactly these mods, on top of what the player has. </summary>
    /// <returns> What went wrong, or null. </returns>
    string? Use(IReadOnlyList<LayerMod> mods);
    /// <summary> What the game calls the looks of an item, as in <see cref="Game.Equipped"/>. 0 if there is no such item. </summary>
    uint Look(uint item);
    /// <summary> Everything that can be worn in a slot. </summary>
    IReadOnlyList<Dresser.Gear> For(int slot);
    /// <summary> All mods with the gear they change, by slot. Takes a moment. </summary>
    List<Dresser.Mod> Mods();
    /// <summary> The groups of a mod with their options, and whether only one of them can be chosen. </summary>
    List<(string Group, string[] Options, bool One)> Options(string folder, string name);
}

/// <summary> Shows the next layer when a piece is destroyed, and puts the real one back on when it's repaired. </summary>
public sealed class Layers(Config config, Destroyer destroyer, IDresser dresser, IPluginLog log)
{
    private sealed class State
    {
        public required int Level;
        // What was worn before, to put it back on.
        public required Worn Top;
        public required uint Key;
        public DateTime Since = DateTime.UtcNow;
        public bool Seen, Trying;
        public int Missing;
    }

    /// <summary> What a layer took the place of. Also saved, because Glamourer can still show the layer after logging out and in again. </summary>
    public readonly record struct Worn(uint Equipped, ushort Race, ulong Item, byte[] Dyes);

    private readonly State?[] _on = new State?[5];
    private readonly (int Level, uint Key, Worn Top)?[] _before = new (int, uint, Worn)?[5];
    private readonly (uint Gear, int Times)[] _failed = new (uint, int)[5];
    // Torn pieces that the next layer already shows through.
    private readonly bool[] _through = new bool[5];
    private string _mods = "";

    /// <summary> What went wrong the last time, or empty. </summary>
    public string Problem { get; private set; } = "";

    private List<Layer> Of(int slot) => config.UseLayers ? config.Layers[slot] : [];

    /// <summary> What a layer looks like to the game, or null if nothing is chosen for it yet. Small clothes are 0. </summary>
    private uint? Key(Layer l) => l.Small ? 0 : l.Item != 0 && dresser.Look(l.Item) is not 0 and var k ? k : null;

    /// <summary> The layer that stays on. There is nothing to rip on small clothes, so they're always the end. </summary>
    private int Base(int slot) => Of(slot) is var all && all.FindIndex(l => l.Small) is >= 0 and var small ? small : all.FindLastIndex(l => Key(l) != null);

    // ---- What others want to know ----

    /// <summary> Which layer shows, from 0 for the gear itself, and how many can be destroyed, the gear included. </summary>
    public (int Now, int Of) Depth(int slot)
    {
        var top = _on[slot] is { } s ? s.Top.Equipped : destroyer.Slots[slot].Equipped;
        var all = Of(slot).Take(Math.Max(0, Base(slot))).Where(l => Key(l) is { } k && k != top).ToList();
        var now = _on[slot] is { Trying: false } on ? Solid(slot) ? all.Count + 1 : 1 + Of(slot).Take(on.Level).Count(all.Contains) : 0;
        return (now, all.Count + 1);
    }

    public Layer? Now(int slot) => _on[slot] is { } s && s.Level < Of(slot).Count ? Of(slot)[s.Level] : null;
    public bool Has(int slot, uint look) => look != 0 && Of(slot).Any(l => Key(l) == look);
    /// <summary> The last layer is showing, which can't be ripped. </summary>
    public bool Solid(int slot) => _on[slot] is { } s && s.Level >= Base(slot);
    /// <summary> Being tried on from the window, without anything being destroyed. </summary>
    public int? Trying(int slot) => _on[slot] is { Trying: true } s ? s.Level : null;
    /// <summary> The gear that a layer is standing in for. </summary>
    public (uint Equipped, ushort Race)? Top(int slot) => _on[slot] is { Trying: false } s ? (s.Top.Equipped, s.Top.Race) : null;

    public IEnumerable<(int Slot, int Level, uint Key, Worn Top)> Saved
        => Enumerable.Range(0, 5).Where(i => _on[i] is { Trying: false }).Select(i => (i, _on[i]!.Level, _on[i]!.Key, _on[i]!.Top));

    public void Load(IEnumerable<(int Slot, int Level, uint Key, Worn Top)> saved)
    {
        foreach (var (slot, level, key, top) in saved)
            _before[slot] = (level, key, top);
    }

    /// <summary> The next layer that isn't destroyed yet, or else the last one. -1 if there is none. </summary>
    private int After(int slot, int level, uint top)
    {
        var all = Of(slot);
        var end = Base(slot);
        for (var i = level + 1; i <= end; ++i)
            // Nothing would change if it looks the same.
            if (Key(all[i]) is { } key && (key != top || i == end) && (i == end || !destroyer.IsGone(slot, key)))
                return i;
        return -1;
    }

    private Layer? Next(int slot)
        => !dresser.Ready || _on[slot] is { Trying: true } ? null
            : After(slot, _on[slot]?.Level ?? -1, _on[slot]?.Top.Equipped ?? destroyer.Slots[slot].Equipped) is >= 0 and var next ? Of(slot)[next] : null;

    /// <summary> What shows through holes in the gear of a slot: its looks, and something that changes whenever it has to be made anew. Null for the plain body. </summary>
    public (uint Look, string Id)? Beneath(int slot)
        => Next(slot) is { } l && Key(l) is { } look && (look != 0 || l.Mods.Count > 0) ? (look, $"{look}|{Describe(l.Mods)}") : null;

    /// <summary> Turn on the mods of what shows through the holes. </summary>
    public void Ready(int slot)
    {
        _through[slot] = true;
        UseMods();
    }

    private static string Describe(IEnumerable<LayerMod> mods)
        => string.Join("|", mods.Select(m => $"{m.Folder}:{m.Priority}:{string.Join(",", m.Options.Select(o => $"{o.Key}={string.Join("+", o.Value)}"))}"));

    // ---- Changing clothes ----

    /// <summary> A piece or a layer was just destroyed. </summary>
    public void Fell(int slot)
    {
        if (_on[slot] is { Trying: true })
            return;
        Down(slot);
    }

    /// <summary> Show the next layer that isn't destroyed yet, or else the last one. </summary>
    private void Down(int slot)
    {
        var all = Of(slot);
        if (all.Count == 0 || !dresser.Ready)
            return;
        var on = _on[slot];
        var top = on?.Top.Equipped ?? destroyer.Slots[slot].Equipped;
        if (_failed[slot].Gear == top && _failed[slot].Times >= 4)
            return;
        var next = After(slot, on?.Level ?? -1, top);
        if (next < 0)
            return;
        if (on == null)
        {
            if (dresser.Worn(slot) is not { } now)
            {
                Fail(slot, top, "Glamourer didn't say what you're wearing.");
                return;
            }
            on = new State { Level = next, Key = 0, Top = new Worn(top, destroyer.Race, now.Item, now.Dyes) };
        }
        Put(slot, next, on.Top, false);
    }

    private void Put(int slot, int level, Worn top, bool trying)
    {
        var l = Of(slot)[level];
        _on[slot] = new State { Level = level, Key = Key(l) ?? 0, Top = top, Trying = trying };
        _through[slot] = false;
        // The mods first, so that the right model is there when the item is loaded.
        UseMods();
        if (dresser.Put(slot, l.Small ? 0 : l.Item, [l.Dye, l.SecondDye]) is { } wrong)
        {
            _on[slot] = null;
            UseMods();
            Fail(slot, top.Equipped, wrong);
        }
        destroyer.Keep();
    }

    private void Fail(int slot, uint gear, string why)
    {
        _failed[slot] = (gear, _failed[slot].Gear == gear ? _failed[slot].Times + 1 : 1);
        Problem = $"{Game.SlotNames[slot]}: {why}";
        log.Information($"Layer not shown. {Problem}");
    }

    /// <summary> Put the real gear back on. </summary>
    /// <param name="fresh"> The layers beneath are whole again the next time. </param>
    public void Up(int slot, bool fresh = true)
    {
        if (_on[slot] is not { } on)
            return;
        _on[slot] = null;
        UseMods();
        if (fresh)
            destroyer.Drop(slot, config.Layers[slot].Select(l => Key(l) ?? 0).Append(on.Key).Where(k => k != 0 && k != on.Top.Equipped).ToHashSet());
        if (dresser.Put(slot, on.Top.Item, on.Top.Dyes) is { } wrong)
            Fail(slot, on.Top.Equipped, wrong);
        destroyer.Keep();
    }

    /// <summary> What can be brought back, in that order: destroyed layers from the bottom up, then the gear itself with level -1. </summary>
    public IEnumerable<(uint Equipped, ushort Race, int Level)> Lost(int slot)
    {
        if (_on[slot] is not { Trying: false } on)
            yield break;
        if (config.RemakeByLayer)
            for (var i = Math.Min(on.Level, Of(slot).Count) - 1; i >= 0; --i)
                if (Key(Of(slot)[i]) is { } k && k != 0 && k != on.Key && k != on.Top.Equipped && destroyer.IsGone(slot, k))
                    yield return (k, destroyer.Race, i);
        yield return (on.Top.Equipped, on.Top.Race, -1);
    }

    /// <summary> Go back to a layer further up, or to the gear itself. Everything beneath it is whole again. </summary>
    public void Climb(int slot, int level)
    {
        if (_on[slot] is not { } on)
            return;
        if (level < 0)
        {
            Up(slot);
            return;
        }
        var all = Of(slot);
        var stay = all.Take(level + 1).Select(Key).Append(on.Top.Equipped).ToHashSet();
        destroyer.Drop(slot, all.Skip(level + 1).Select(l => Key(l) ?? 0).Where(k => k != 0 && !stay.Contains(k)).ToHashSet());
        Put(slot, level, on.Top, false);
    }

    /// <summary> Repaired as a whole. </summary>
    public void Mended(int slot)
    {
        _failed[slot] = default;
        _before[slot] = null;
        _through[slot] = false;
        if (_on[slot] is not { } on)
        {
            UseMods();
            return;
        }
        destroyer.Drop(slot, new HashSet<uint> { on.Top.Equipped });
        Up(slot);
    }

    /// <summary> Call regularly, once the slots are up to date. </summary>
    public void Look()
    {
        for (var i = 0; i < 5; ++i)
        {
            var worn = destroyer.Slots[i].Equipped;
            if (_through[i] && destroyer.Slots[i].Beneath.Length == 0)
            {
                // Other gear, or repaired.
                _through[i] = false;
                UseMods();
            }
            else if (!_through[i] && destroyer.Slots[i] is { Destroyed: false, Rips.Count: > 0, Beneath.Length: > 0 })
                // Torn gear that was put back on.
                Ready(i);
            if (_before[i] is { } b)
            {
                _before[i] = null;
                if (_on[i] == null && worn == b.Key && worn != b.Top.Equipped)
                {
                    _on[i] = new State { Level = b.Level, Key = b.Key, Top = b.Top, Seen = true };
                    UseMods();
                }
            }
            if (_on[i] is not { } on)
            {
                if (destroyer.Slots[i].Destroyed)
                    Down(i);
                continue;
            }
            if (on.Level >= Of(i).Count)
            {
                Up(i);
                continue;
            }
            if (worn == on.Key)
            {
                (on.Seen, on.Missing) = (true, 0);
                _failed[i] = default;
                if (destroyer.Slots[i].Destroyed && !on.Trying)
                    Down(i);
                continue;
            }
            // Give it a moment to load. A zone change can also show the old gear for a bit.
            if (++on.Missing < 4 || DateTime.UtcNow - on.Since < TimeSpan.FromSeconds(3))
                continue;
            _on[i] = null;
            UseMods();
            destroyer.Keep();
            // Something else put the gear back on. That isn't fought over for long.
            if (worn == on.Top.Equipped && !on.Trying)
                Fail(i, worn, "Something else keeps changing this slot, such as a fixed design in Glamourer.");
        }
    }

    /// <summary> Layers were changed in the window. </summary>
    public void Edited(int slot)
    {
        _failed[slot] = default;
        Problem = "";
        destroyer.Refit(slot);
        if (_on[slot] is not { } on)
            return;
        if (on.Level >= Of(slot).Count || Key(Of(slot)[on.Level]) == null)
            Up(slot, on.Trying);
        else
        {
            Put(slot, on.Level, on.Top, on.Trying);
            // Even if it's still the same item, other mods can have changed its model.
            destroyer.Renew(slot);
        }
    }

    public void Try(int slot, int level)
    {
        if (_on[slot] is { Trying: false } || !dresser.Ready || Key(Of(slot)[level]) == null)
            return;
        Problem = "";
        if (_on[slot] is { } on)
            Put(slot, level, on.Top, true);
        else if (dresser.Worn(slot) is { } now)
            Put(slot, level, new Worn(destroyer.Slots[slot].Equipped, destroyer.Race, now.Item, now.Dyes), true);
    }

    public void StopTrying()
    {
        for (var i = 0; i < 5; ++i)
            if (_on[i] is { Trying: true })
                Up(i);
    }

    private void UseMods()
    {
        // If two layers use the same mod, the one further down the body decides.
        var all = new Dictionary<string, LayerMod>();
        for (var i = 0; i < 5; ++i)
            foreach (var m in (_through[i] ? Next(i)?.Mods ?? [] : []).Concat(Now(i)?.Mods ?? []))
                all[m.Folder] = m;
        var now = Describe(all.Values);
        if (now == _mods)
            return;
        _mods = now;
        if (dresser.Use(all.Values.ToList()) is { } wrong)
            Problem = wrong;
    }

    /// <summary> Logged out. Glamourer can't be reached anymore, so what it still shows is remembered instead. </summary>
    public void Leave()
    {
        Array.Clear(_on);
        Array.Clear(_before);
        Array.Clear(_failed);
        Array.Clear(_through);
        UseMods();
    }

    public string Report()
        => $"Layers: {string.Join(", ", Enumerable.Range(0, 5).Select(i => $"{Game.SlotNames[i]} {Depth(i).Now} of {Depth(i).Of}{(_on[i] is { } s ? $" (layer {s.Level + 1}, e{s.Key & 0xFFFF:D4} for e{s.Top.Equipped & 0xFFFF:D4}{(s.Trying ? ", trying on" : "")}{(s.Seen ? "" : ", not seen yet")})" : "")}"))}, problem: {(Problem.Length > 0 ? Problem : "none")}";

    /// <summary> The plugin is being turned off. </summary>
    public void Stop()
    {
        Array.Clear(_through);
        for (var i = 0; i < 5; ++i)
            Up(i, false);
        UseMods();
    }
}
