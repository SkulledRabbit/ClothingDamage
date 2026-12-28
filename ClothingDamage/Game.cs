using System.Text.RegularExpressions;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using ClothingDamage.Core;
using CsObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace ClothingDamage;

/// <summary> Everything that touches Penumbra or the game's own character. Call from the framework thread only. </summary>
public sealed partial class Game(IDalamudPluginInterface pi, IObjectTable objects, IDataManager data, IPluginLog log)
{
    public static readonly string[] SlotNames = ["Head", "Body", "Hands", "Legs", "Feet"];
    private static readonly string[] Suffix = ["met", "top", "glv", "dwn", "sho"];
    private const string Tag = "ClothingDamage";
    private const int Priority = 9999;
    private Guid _collection;

    [GeneratedRegex(@"^chara/equipment/e(\d{4})/model/c(\d{4})e\d{4}_(met|top|glv|dwn|sho)\.mdl$", RegexOptions.IgnoreCase)]
    private static partial Regex GearPath();

    /// <param name="Hidden"> Body models of other slots, with the attributes this gear makes the game hide on them. </param>
    public sealed record Source(string GamePath, string ActualPath, List<string> Bodies, List<(string Path, HashSet<string> Attributes)> Hidden);

    // Which slots each slot's gear can hide parts of.
    private static readonly int[][] Hides = [[], [2, 3, 4], [1], [4], [3]];

    public static uint Equipped(nint player, int slot)
    {
        unsafe
        {
            var h = GetHuman(player);
            return h == null ? 0 : h->EquipmentModels[slot].Id | (uint)h->EquipmentModels[slot].Variant << 16;
        }
    }

    private static unsafe Human* GetHuman(nint player)
    {
        if (player == 0)
            return null;
        var draw = ((CsObject*)player)->DrawObject;
        if (draw == null || draw->Object.GetObjectType() != ObjectType.CharacterBase)
            return null;
        var c = (CharacterBase*)draw;
        return c->GetModelType() == CharacterBase.ModelType.Human ? (Human*)c : null;
    }

    public static unsafe bool Ready(nint player)
    {
        var h = GetHuman(player);
        return h != null && ((CsObject*)player)->RenderFlags == 0;
    }

    public static unsafe ushort Race(nint player)
    {
        var h = GetHuman(player);
        return h == null ? (ushort)0 : h->RaceSexId;
    }

    /// <summary> Whether some of the character's models are still on their way in, so what is shown doesn't match what is worn. </summary>
    public static unsafe bool Loading(nint player)
    {
        var h = GetHuman(player);
        return h == null || h->HasModelInSlotLoaded != 0 || h->HasModelFilesInSlotLoaded != 0;
    }

    /// <summary> File the game has loaded in a slot right now. </summary>
    public static unsafe string LoadedModel(nint player, int slot)
    {
        var h = GetHuman(player);
        if (h == null || slot >= h->SlotCount || h->Models == null)
            return "";
        var m = h->Models[slot];
        return m == null || m->ModelResourceHandle == null ? "" : m->ModelResourceHandle->ResourceHandle.FileName.ToString();
    }

    /// <summary> Load one slot again. The old model stays visible until the new one is ready. </summary>
    public static unsafe void ReloadSlot(nint player, int slot)
    {
        var h = GetHuman(player);
        if (h == null)
            return;
        var model = h->EquipmentModels[slot];
        h->SetEquipmentSlotModel((uint)slot, &model);
    }

    public (int Breaking, int Features)? PenumbraVersion()
    {
        try { return pi.GetIpcSubscriber<(int, int)>("Penumbra.ApiVersion.V5").InvokeFunc(); }
        catch { return null; }
    }

    public bool GlamourerLoaded => pi.InstalledPlugins.Any(p => p is { InternalName: "Glamourer", IsLoaded: true });

    /// <summary> Penumbra's mod folder, or empty when it can't be found. </summary>
    public string ModFolder
    {
        get
        {
            try { return pi.GetIpcSubscriber<string>("Penumbra.GetModDirectory").InvokeFunc() ?? ""; }
            catch { return ""; }
        }
    }

    /// <summary> Names of the running plugins that can show this character to others. </summary>
    public string SyncPlugins
        => string.Join(", ", pi.InstalledPlugins.Where(p => p.IsLoaded && SyncNames.Any(n => p.InternalName.Contains(n, StringComparison.OrdinalIgnoreCase))).Select(p => p.Name));

    private static readonly string[] SyncNames = ["Lightless", "Sundouleia"];

    /// <summary> Have Glamourer reapply the current look, which sync plugins take as a sign to check for changes. </summary>
    public void Announce()
    {
        if (!GlamourerLoaded || objects.LocalPlayer is not { } p)
            return;
        try { pi.GetIpcSubscriber<int, uint, ulong, int>("Glamourer.ReapplyState").InvokeFunc(p.ObjectIndex, 0, 0); }
        catch (Exception e) { log.Verbose($"Glamourer did not reapply: {e.Message}"); }
    }

    /// <summary> Find the files behind the gear in a slot and behind the bare body under it. </summary>
    public Source Find(int slot)
    {
        var player = objects.LocalPlayer ?? throw new InvalidOperationException("No character is loaded.");
        var paths = pi.GetIpcSubscriber<ushort[], Dictionary<string, HashSet<string>>?[]>("Penumbra.GetGameObjectResourcePaths.V5")
            .InvokeFunc([player.ObjectIndex])[0] ?? throw new InvalidOperationException("Penumbra has no files for your character.");
        foreach (var (actual, games) in paths)
            foreach (var game in games)
            {
                var m = GearPath().Match(game.Replace('\\', '/'));
                if (!m.Success || !m.Groups[3].Value.Equals(Suffix[slot], StringComparison.OrdinalIgnoreCase))
                    continue;
                if (m.Groups[1].Value == "0000")
                    throw new InvalidOperationException("Nothing is worn in this slot.");
                List<string> bodies = [];
                foreach (var s in BodySlots(player.Address, slot))
                    if (BodyFile(m.Groups[2].Value, s) is { } b)
                        bodies.Add(b);
                List<(string, HashSet<string>)> hidden = [];
                foreach (var other in Hides[slot])
                    if (HiddenAttributes(player.Address, other) is { Count: > 0 } names && BodyFile(m.Groups[2].Value, other) is { } o && !bodies.Contains(o))
                        hidden.Add((o, names));
                // The listed file is the one on screen, which can lag behind the gear. Ask which file belongs to this gear instead.
                var wanted = pi.GetIpcSubscriber<string, string>("Penumbra.ResolvePlayerPath").InvokeFunc(game);
                return new Source(game, string.IsNullOrEmpty(wanted) ? actual : wanted, bodies, hidden);
            }
        throw new InvalidOperationException("No model found in this slot.");
    }

    /// <summary> Long coats and robes hide the slots below them, so those bodies are needed too. </summary>
    private static unsafe List<int> BodySlots(nint player, int slot)
    {
        List<int> r = slot == 0 ? [] : [slot];
        var h = GetHuman(player);
        if (h != null)
            foreach (var other in slot == 1 ? [2, 3, 4] : slot == 3 ? new[] { 4 } : [])
                if (h->Models[other] == null)
                    r.Add(other);
        return r;
    }

    /// <summary> Attributes of a slot's model that the game has switched off at the moment. </summary>
    private static unsafe HashSet<string> HiddenAttributes(nint player, int slot)
    {
        HashSet<string> r = [];
        var h = GetHuman(player);
        if (h == null || h->Models[slot] == null || h->Models[slot]->ModelResourceHandle == null)
            return r;
        var model = h->Models[slot];
        foreach (var (name, index) in model->ModelResourceHandle->Attributes)
            if (index is >= 0 and < 32 && (model->EnabledAttributeIndexMask >> index & 1) == 0)
                r.Add(name.ToString());
        return r;
    }

    /// <summary> Durability of the item worn in a slot from 0 to 1, and which item it is. </summary>
    public static unsafe (uint Item, float Durability)? Durability(int slot)
    {
        var m = InventoryManager.Instance();
        var c = m == null ? null : m->GetInventoryContainer(InventoryType.EquippedItems);
        if (c == null || !c->IsLoaded)
            return null;
        // Weapon, shield, head, body, hands, belt (no longer used), legs, feet.
        var item = c->GetInventorySlot(slot switch { 0 => 2, 1 => 3, 2 => 4, 3 => 6, _ => 7 });
        return item == null || item->ItemId == 0 ? null : (item->ItemId, Math.Min(1, item->Condition / 30000f));
    }

    public static unsafe bool InSanctuary
    {
        get
        {
            var t = TerritoryInfo.Instance();
            return t != null && t->InSanctuary;
        }
    }

    private string? BodyFile(string race, int slot)
    {
        var fallback = int.Parse(race) / 100 % 2 == 0 ? "0201" : "0101";
        foreach (var c in new[] { race, fallback })
        {
            var game = $"chara/equipment/e0000/model/c{c}e0000_{Suffix[slot]}.mdl";
            var actual = pi.GetIpcSubscriber<string, string>("Penumbra.ResolvePlayerPath").InvokeFunc(game);
            if (Path.IsPathRooted(actual) ? File.Exists(actual) : data.FileExists(actual))
                return actual;
        }
        return null;
    }

    /// <summary> Safe on any thread. </summary>
    public byte[] Load(string path)
        => Path.IsPathRooted(path) ? File.ReadAllBytes(path)
            : data.GetFile(path)?.Data ?? throw new FileNotFoundException($"The game has no file {path}");

    private byte[]? _rules;

    /// <summary> The game's own rules for what a set hides. </summary>
    public ulong Rules(ushort set)
        => EquipParameters.Read(_rules ??= Load("chara/xls/equipmentparameter/equipmentparameter.eqp"), set);

    /// <param name="rules"> New rules for gear that no longer covers everything it used to. </param>
    public void Apply(Dictionary<string, string> files, List<(ushort, int, ulong)> rules)
    {
        var player = objects.LocalPlayer ?? throw new InvalidOperationException("No character is loaded.");
        var (_, _, c) = pi.GetIpcSubscriber<int, (bool, bool, (Guid Id, string Name))>("Penumbra.GetCollectionForObject.V5").InvokeFunc(player.ObjectIndex);
        if (c.Id == Guid.Empty)
            throw new InvalidOperationException("Your character uses Penumbra's empty collection. Assign a collection first.");
        if (_collection != Guid.Empty && _collection != c.Id)
            Remove();
        _collection = c.Id;
        var add = pi.GetIpcSubscriber<string, Guid, Dictionary<string, string>, string, int, int>("Penumbra.AddTemporaryMod.V5");
        var ec = add.InvokeFunc(Tag, c.Id, files, EquipParameters.Pack(rules), Priority);
        if (ec != 0 && rules.Count > 0)
        {
            // A Penumbra update could change this format. Torn gear still works without it.
            log.Warning($"Penumbra refused the equipment parameters (code {ec}), so limbs under destroyed gear may be missing");
            ec = add.InvokeFunc(Tag, c.Id, files, "", Priority);
        }
        if (ec != 0)
            throw new InvalidOperationException($"Penumbra refused the torn model (code {ec}).");
    }

    public void Remove()
    {
        if (_collection == Guid.Empty)
            return;
        try { pi.GetIpcSubscriber<string, Guid, int, int>("Penumbra.RemoveTemporaryMod.V5").InvokeFunc(Tag, _collection, Priority); }
        finally { _collection = Guid.Empty; }
    }

    public void Redraw()
    {
        if (objects.LocalPlayer is { } p)
            pi.GetIpcSubscriber<int, int, object?>("Penumbra.RedrawObject.V5").InvokeAction(p.ObjectIndex, 0);
    }
}
