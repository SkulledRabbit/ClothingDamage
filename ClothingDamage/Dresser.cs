using ClothingDamage.Core;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;
using Newtonsoft.Json.Linq;
using ModSetting = System.ValueTuple<bool, bool, int, System.Collections.Generic.IReadOnlyDictionary<string, System.Collections.Generic.IReadOnlyList<string>>>;
using CurrentSetting = System.ValueTuple<int, System.ValueTuple<bool, int, System.Collections.Generic.Dictionary<string, System.Collections.Generic.List<string>>, bool>?>;

namespace ClothingDamage;

/// <summary> Changes clothes with Glamourer, and turns mods on for a while with Penumbra. Nothing of the player's own settings is changed. </summary>
public sealed class Dresser(IDalamudPluginInterface pi, IObjectTable objects, IDataManager data, IPluginLog log) : IDresser
{
    public sealed record Gear(uint Id, string Name, uint Icon, int Dyes);

    public sealed record Mod(string Folder, string Name, List<Gear>[] Changes);

    // So that only this plugin takes back what it turned on.
    private const int Lock = 0x43444C59;
    private const string Source = "Clothing Damage";
    private static readonly byte[] GlamourerSlot = [3, 4, 5, 7, 8];
    private static readonly string[] GlamourerName = ["Head", "Body", "Hands", "Legs", "Feet"];

    private readonly Dictionary<string, string> _on = [];
    private Guid _collection;
    private Gear[][]? _gear;
    private Dictionary<string, (int Slot, Gear Gear)>? _byName;

    public bool Ready => pi.InstalledPlugins.Any(p => p is { InternalName: "Glamourer", IsLoaded: true }) && objects.LocalPlayer != null;

    // ---- Glamourer ----

    public (ulong, byte[])? Worn(int slot)
    {
        if (objects.LocalPlayer is not { } me)
            return null;
        try
        {
            var (ec, state) = pi.GetIpcSubscriber<int, uint, (int, JObject?)>("Glamourer.GetState").InvokeFunc(me.ObjectIndex, 0);
            if (ec != 0 || state?["Equipment"]?[GlamourerName[slot]] is not JObject worn || worn["ItemId"] is not { } id)
                return null;
            return (id.Value<ulong>(), [worn["Stain"]?.Value<byte>() ?? 0, worn["Stain2"]?.Value<byte>() ?? 0]);
        }
        catch (Exception e)
        {
            log.Warning(e, "Glamourer didn't say what is worn");
            return null;
        }
    }

    public string? Put(int slot, ulong item, byte[] dyes)
    {
        if (objects.LocalPlayer is not { } me)
            return "Your character isn't there.";
        try
        {
            // Once: if the player changes gear or job, Glamourer shows the new gear by itself.
            const ulong once = 1;
            // A list and not an array, because Dalamud turns arrays of bytes into text on the way to another plugin.
            return pi.GetIpcSubscriber<int, byte, ulong, IReadOnlyList<byte>, uint, ulong, int>("Glamourer.SetItem.V3").InvokeFunc(me.ObjectIndex, GlamourerSlot[slot], item, dyes.ToList(), 0, once) switch
            {
                0 or 1 => null,
                5      => "Glamourer can't put that item in this slot.",
                6      => "Glamourer is locked by another plugin.",
                var ec => $"Glamourer refused (code {ec}).",
            };
        }
        catch (Exception e)
        {
            log.Warning(e, "Glamourer didn't change the gear");
            return $"Glamourer couldn't be reached: {e.Message.Split('\n')[0]}";
        }
    }

    // ---- Penumbra ----

    public string? Use(IReadOnlyList<LayerMod> mods)
    {
        string? wrong = null;
        try
        {
            if (objects.LocalPlayer is { } me && mods.Count > 0)
            {
                var (_, _, c) = pi.GetIpcSubscriber<int, (bool, bool, (Guid Id, string Name))>("Penumbra.GetCollectionForObject.V5").InvokeFunc(me.ObjectIndex);
                if (c.Id == Guid.Empty)
                    return "Your character uses Penumbra's empty collection. Assign a collection first.";
                if (c.Id != _collection)
                    TakeBack(_on.Keys.ToList());
                _collection = c.Id;
            }
            TakeBack(_on.Keys.Where(f => mods.All(m => m.Folder != f)).ToList());
            if (_collection == Guid.Empty)
                return null;
            foreach (var m in mods)
            {
                // Everything that isn't chosen for the layer stays as the player has it.
                var (_, now) = pi.GetIpcSubscriber<Guid, string, string, bool, CurrentSetting>("Penumbra.GetCurrentModSettings.V5").InvokeFunc(_collection, m.Folder, m.Name, false);
                var options = (now?.Item3 ?? []).ToDictionary(o => o.Key, o => (IReadOnlyList<string>)o.Value);
                foreach (var (group, chosen) in m.Options)
                    options[group] = chosen;
                var ec = pi.GetIpcSubscriber<Guid, string, string, ModSetting, string, int, int>("Penumbra.SetTemporaryModSettings.V5")
                    .InvokeFunc(_collection, m.Folder, m.Name, (false, true, m.Priority, options), Source, Lock);
                if (ec is 0 or 1)
                    _on[m.Folder] = m.Name;
                else
                    wrong = ec switch
                    {
                        3       => $"The mod {m.Name} isn't there anymore.",
                        4 or 5  => $"An option chosen for {m.Name} isn't there anymore.",
                        19 or 20 or 21 => $"Another plugin is using the mod {m.Name} right now.",
                        _       => $"Penumbra refused the mod {m.Name} (code {ec}).",
                    };
            }
        }
        catch (Exception e)
        {
            log.Warning(e, "Could not turn on the mods of a layer");
            wrong = $"Penumbra couldn't be reached: {e.Message.Split('\n')[0]}";
        }
        return wrong;
    }

    private void TakeBack(List<string> folders)
    {
        foreach (var f in folders)
        {
            pi.GetIpcSubscriber<Guid, string, string, int, int>("Penumbra.RemoveTemporaryModSettings.V5").InvokeFunc(_collection, f, _on[f], Lock);
            _on.Remove(f);
        }
    }

    /// <summary> The groups of a mod with their options, and whether only one of them can be chosen. </summary>
    public List<(string Group, string[] Options, bool One)> Options(string folder, string name)
    {
        try
        {
            return pi.GetIpcSubscriber<string, string, IReadOnlyDictionary<string, (string[], int)>?>("Penumbra.GetAvailableModSettings.V5").InvokeFunc(folder, name)?
                .Select(g => (g.Key, g.Value.Item1, g.Value.Item2 == 0)).ToList() ?? [];
        }
        catch (Exception e)
        {
            log.Warning(e, "Could not get the options of a mod");
            return [];
        }
    }

    /// <summary> All mods with the gear they change, by slot. Takes a moment. </summary>
    public List<Mod> Mods()
    {
        List<Mod> all = [];
        try
        {
            var gear = ByName;
            var changed = pi.GetIpcSubscriber<IReadOnlyDictionary<string, IReadOnlyDictionary<string, object?>>>("Penumbra.GetChangedItemAdapterDictionary").InvokeFunc();
            foreach (var (folder, name) in pi.GetIpcSubscriber<Dictionary<string, string>>("Penumbra.GetModList").InvokeFunc())
            {
                var by = Enumerable.Range(0, 5).Select(_ => new List<Gear>()).ToArray();
                foreach (var item in changed.TryGetValue(folder, out var items) ? items.Keys : [])
                    if (gear.TryGetValue(item, out var g))
                        by[g.Slot].Add(g.Gear);
                all.Add(new Mod(folder, name, by));
            }
        }
        catch (Exception e)
        {
            log.Warning(e, "Could not get the list of mods");
        }
        return all.OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    // ---- The game's items ----

    public uint Look(uint item) => data.GetExcelSheet<Item>().GetRowOrDefault(item) is { } i ? (uint)(i.ModelMain & 0xFFFF) | (uint)(i.ModelMain >> 16 & 0xFF) << 16 : 0;

    /// <summary> Everything that can be worn in a slot. </summary>
    public IReadOnlyList<Gear> For(int slot) => (_gear ??= Sort())[slot];

    private Dictionary<string, (int Slot, Gear Gear)> ByName
    {
        get
        {
            if (_byName != null)
                return _byName;
            _byName = new(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < 5; ++i)
                foreach (var g in For(i))
                    _byName.TryAdd(g.Name, (i, g));
            return _byName;
        }
    }

    private Gear[][] Sort()
    {
        var all = Enumerable.Range(0, 5).Select(_ => new List<Gear>()).ToArray();
        foreach (var item in data.GetExcelSheet<Item>())
        {
            if (item.EquipSlotCategory.ValueNullable is not { RowId: > 0 } c || item.ModelMain == 0)
                continue;
            var slot = c.Head > 0 ? 0 : c.Body > 0 ? 1 : c.Gloves > 0 ? 2 : c.Legs > 0 ? 3 : c.Feet > 0 ? 4 : -1;
            if (slot >= 0 && item.Name.ExtractText() is { Length: > 0 } name)
                all[slot].Add(new Gear(item.RowId, name, item.Icon, item.DyeCount));
        }
        return all.Select(l => l.OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase).ToArray()).ToArray();
    }
}
