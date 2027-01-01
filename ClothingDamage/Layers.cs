using ClothingDamage.Core;
using Dalamud.Plugin.Services;

namespace ClothingDamage;

/// <summary> What puts clothes on the character. </summary>
public interface IDresser
{
    bool Ready { get; }
    /// <summary> What is worn in a slot, with its dyes. </summary>
    (ulong Item, byte[] Dyes)? Worn(int slot);
    /// <returns> What went wrong, or null. </returns>
    string? Put(int slot, ulong item, byte[] dyes);
    /// <summary> Turn on exactly these mods, on top of what the player has. </summary>
    /// <returns> What went wrong, or null. </returns>
    string? Use(IReadOnlyList<LayerMod> mods);
    /// <summary> What the game calls the looks of an item, as in <see cref="Game.Equipped"/>. 0 if there is no such item. </summary>
    uint Look(uint item);
    /// <summary> Everything that can be worn in a slot. </summary>
    IReadOnlyList<Dresser.Gear> For(int slot);
    /// <summary> All mods that change gear, by slot. Takes a moment. </summary>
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
    private string _mods = "";

    /// <summary> What went wrong the last time, or empty. </summary>
    public string Problem { get; private set; } = "";

    private List<Layer> Of(int slot) => config.UseLayers ? config.Layers[slot] : [];

    private uint Key(Layer l) => l.Item == 0 ? 0 : dresser.Look(l.Item);

    // ---- What others want to know ----

    /// <summary> Which layer shows, from 0 for the gear itself, and how many can be destroyed, the gear included. </summary>
    public (int Now, int Of) Depth(int slot)
    {
        var top = _on[slot] is { } s ? s.Top.Equipped : destroyer.Slots[slot].Equipped;
        var all = Of(slot).Where(l => Key(l) is not 0 and var k && k != top).ToList();
        if (all.FindIndex(l => l.Solid) is >= 0 and var end)
            all.RemoveRange(end, all.Count - end);
        var now = _on[slot] is { Trying: false } on ? on.Level < Of(slot).Count && Of(slot)[on.Level].Solid ? all.Count + 1 : 1 + Of(slot).Take(on.Level).Count(all.Contains) : 0;
        return (now, all.Count + 1);
    }

    public Layer? Now(int slot) => _on[slot] is { } s && s.Level < Of(slot).Count ? Of(slot)[s.Level] : null;
    public bool Has(int slot, uint look) => Of(slot).Any(l => Key(l) == look);
    public bool Solid(int slot) => Now(slot) is { Solid: true };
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

    // ---- Changing clothes ----

    /// <summary> A piece or a layer was just destroyed. </summary>
    public void Fell(int slot)
    {
        if (_on[slot] is { Trying: true })
            return;
        Down(slot);
    }

    /// <summary> Show the next layer that isn't destroyed yet. If all of them are, the last one stays. </summary>
    private void Down(int slot)
    {
        var all = Of(slot);
        if (all.Count == 0 || !dresser.Ready)
            return;
        var on = _on[slot];
        var top = on?.Top.Equipped ?? destroyer.Slots[slot].Equipped;
        if (_failed[slot].Gear == top && _failed[slot].Times >= 4)
            return;
        int next = -1, last = -1;
        for (var i = on == null ? 0 : on.Level + 1; i < all.Count && next < 0; ++i)
        {
            // Nothing would change if it looks the same.
            if (Key(all[i]) is var key && (key == 0 || key == top))
                continue;
            last = i;
            if (!destroyer.IsGone(slot, key))
                next = i;
        }
        if (next < 0)
            next = last;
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
        _on[slot] = new State { Level = level, Key = Key(l), Top = top, Trying = trying };
        // The mods first, so that the right model is there when the item is loaded.
        UseMods();
        if (dresser.Put(slot, l.Item, [l.Dye, l.SecondDye]) is { } wrong)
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
            destroyer.Drop(slot, config.Layers[slot].Select(Key).Append(on.Key).Where(k => k != 0 && k != on.Top.Equipped).ToHashSet());
        if (dresser.Put(slot, on.Top.Item, on.Top.Dyes) is { } wrong)
            Fail(slot, on.Top.Equipped, wrong);
        destroyer.Keep();
    }

    /// <summary> Repaired as a whole. </summary>
    public void Mended(int slot)
    {
        _failed[slot] = default;
        _before[slot] = null;
        if (_on[slot] is not { } on)
            return;
        destroyer.Drop(slot, new HashSet<uint> { on.Top.Equipped });
        Up(slot);
    }

    /// <summary> Call regularly, once the slots are up to date. </summary>
    public void Look()
    {
        for (var i = 0; i < 5; ++i)
        {
            var worn = destroyer.Slots[i].Equipped;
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
        if (_on[slot] is not { } on)
            return;
        if (on.Level >= Of(slot).Count || Key(Of(slot)[on.Level]) == 0)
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
        if (_on[slot] is { Trying: false } || !dresser.Ready || Key(Of(slot)[level]) == 0)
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
            foreach (var m in Now(i)?.Mods ?? [])
                all[m.Folder] = m;
        var now = string.Join("|", all.Values.Select(m => $"{m.Folder}:{m.Priority}:{string.Join(",", m.Options.Select(o => $"{o.Key}={string.Join("+", o.Value)}"))}"));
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
        UseMods();
    }

    /// <summary> The plugin is being turned off. </summary>
    public void Stop()
    {
        for (var i = 0; i < 5; ++i)
            Up(i, false);
    }
}
