using System.Text.RegularExpressions;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Enums;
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
    /// <param name="Race"> The race and gender the gear was made for, and the one that wears it. </param>
    /// <param name="Shapes"> The file that says how the game fits one to the other. </param>
    public sealed record Source(string GamePath, string ActualPath, List<BareModel> Bodies, List<(BareModel Model, HashSet<string> Attributes)> Hidden,
        (ushort Gear, ushort Wearer) Race, string Shapes, IReadOnlyDictionary<string, string> Bones)
    {
        /// <summary> Materials of worn gear that draw skin under a name of their own. Reads files the first time. </summary>
        public Lazy<IReadOnlySet<string>> Skins { get; init; } = new(() => new HashSet<string>());
        /// <summary> Where the game looks for the materials of this gear, if something worn told. </summary>
        public string? Materials { get; init; }
        /// <summary> The layer beneath, if there is one that isn't small clothes. </summary>
        public Under? Under { get; init; }
    }

    /// <summary> The files of a layer that isn't worn yet. </summary>
    /// <param name="Hidden"> Parts of the model that this version of the item doesn't have. </param>
    /// <param name="Materials"> Its materials: their names in the model, the path the game will ask for once they're part of the gear, and the file. </param>
    public sealed record Under(string Path, ushort Race, HashSet<string> Hidden, List<(string Name, string Asked, string File)> Materials, string Lost = "");

    /// <summary> Some outfits come with a body whose material belongs to the outfit. Safe on any thread. </summary>
    private HashSet<string> SkinMaterials(IEnumerable<(string Name, string Path)> materials)
    {
        HashSet<string> r = [];
        foreach (var (name, path) in materials)
            try
            {
                if (Garment.DrawsSkin(Load(path)))
                    r.Add(name);
            }
            catch (Exception)
            {
                // Can't be read, so it counts as cloth like before.
            }
        return r;
    }

    /// <param name="Race"> The race and gender this body model was made for. </param>
    public sealed record BareModel(string Path, ushort Race);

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
                var wearer = Race(player.Address);
                List<BareModel> bodies = [];
                foreach (var s in BodySlots(player.Address, slot))
                    if (BodyFile(wearer, s) is { } b)
                        bodies.Add(b);
                List<(BareModel, HashSet<string>)> hidden = [];
                foreach (var other in Hides[slot])
                    // Gloves and boots can also bring limbs of their own that the worn clothes don't have, so always look at those.
                    if (HiddenAttributes(player.Address, other).Where(a => !a.StartsWith("atrx_")).ToHashSet() is var names && (names.Count > 0 || slot is 2 or 4) && BodyFile(wearer, other) is { } o && !bodies.Contains(o))
                        hidden.Add((o, names));
                // The listed file is the one on screen, which can lag behind the gear. Ask which file belongs to this gear instead.
                var wanted = pi.GetIpcSubscriber<string, string>("Penumbra.ResolvePlayerPath").InvokeFunc(game);
                // Material names contain the number of the set, so those of other gear don't get in the way.
                var materials = paths.SelectMany(p => p.Value.Select(g => (Name: g[(g.LastIndexOfAny(['/', '\\']) + 1)..].ToLowerInvariant(), Path: p.Key)))
                    .Where(x => x.Name.StartsWith("mt_") && x.Name.EndsWith(".mtrl")).ToList();
                return new Source(game, string.IsNullOrEmpty(wanted) ? actual : wanted, bodies, hidden, (ushort.Parse(m.Groups[2].Value), wearer),
                    pi.GetIpcSubscriber<string, string>("Penumbra.ResolvePlayerPath").InvokeFunc("chara/xls/boneDeformer/human.pbd"), BoneParents(player.Address))
                {
                    Skins = new Lazy<IReadOnlySet<string>>(() => SkinMaterials(materials)),
                    Materials = paths.Values.SelectMany(g => g).Select(g => g.Replace('\\', '/')).Where(g => g.StartsWith($"chara/equipment/e{m.Groups[1].Value}/material/v", StringComparison.OrdinalIgnoreCase))
                        .Select(g => g[..g.LastIndexOf('/')]).GroupBy(g => g, StringComparer.OrdinalIgnoreCase).MaxBy(g => g.Count())?.Key,
                };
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
    public static unsafe HashSet<string> HiddenAttributes(nint player, int slot)
    {
        HashSet<string> r = [];
        var h = GetHuman(player);
        if (h == null || h->Models[slot] == null || h->Models[slot]->ModelResourceHandle == null)
            return r;
        var model = h->Models[slot];
        foreach (var (name, index) in model->ModelResourceHandle->Attributes)
            // Those starting with atrx_ are choices made in Penumbra, such as the shape of nails. They aren't hidden by gear.
            if (index is >= 0 and < 32 && (model->EnabledAttributeIndexMask >> index & 1) == 0)
                r.Add(name.ToString());
        return r;
    }

    /// <summary> Durability of the item worn in a slot from 0 to 1, and which item it is. </summary>
    public static (uint Item, float Durability)? Durability(int slot) => Condition(slot) is { } c ? (c.Item, Math.Min(1, c.Durability)) : null;

    private static readonly InventoryType[] Chests = [InventoryType.ArmoryHead, InventoryType.ArmoryBody, InventoryType.ArmoryHands, InventoryType.ArmoryLegs, InventoryType.ArmoryFeets];
    private static readonly InventoryType[] Bags = [InventoryType.Inventory1, InventoryType.Inventory2, InventoryType.Inventory3, InventoryType.Inventory4, InventoryType.EquippedItems];

    /// <summary> Durability of an item the player has with them, worn or not. If there are several of it, the most damaged one counts. Null if it isn't there. </summary>
    public static unsafe float? Lowest(int slot, uint item)
    {
        var m = InventoryManager.Instance();
        if (m == null || item == 0)
            return null;
        float? least = null;
        foreach (var type in Bags.Prepend(Chests[slot]))
        {
            var c = m->GetInventoryContainer(type);
            if (c == null || !c->IsLoaded)
                continue;
            for (var i = 0; i < c->Size; ++i)
                if (c->GetInventorySlot(i) is var x && x != null && x->ItemId == item)
                    least = MathF.Min(least ?? float.MaxValue, x->Condition / 30000f);
        }
        return least;
    }

    /// <summary> At 100% or more, the game has nothing to repair. </summary>
    public static bool Full(int slot) => Condition(slot) is { Durability: >= 1 };

    /// <summary> Up to 1.99, because items can be repaired beyond 100%. </summary>
    public static unsafe (uint Item, float Durability)? Condition(int slot)
    {
        var m = InventoryManager.Instance();
        var c = m == null ? null : m->GetInventoryContainer(InventoryType.EquippedItems);
        if (c == null || !c->IsLoaded)
            return null;
        // Weapon, shield, head, body, hands, belt (no longer used), legs, feet.
        var item = c->GetInventorySlot(slot switch { 0 => 2, 1 => 3, 2 => 4, 3 => 6, _ => 7 });
        return item == null || item->ItemId == 0 ? null : (item->ItemId, item->Condition / 30000f);
    }

    /// <summary> In an inn room, a house or the barracks. </summary>
    public static unsafe bool AtHome
        => GameMain.Instance() is var main && main != null && (TerritoryIntendedUse)main->CurrentTerritoryIntendedUseId is TerritoryIntendedUse.Inn or TerritoryIntendedUse.HousingIndoor or TerritoryIntendedUse.GrandCompanyBarracks;

    public static unsafe Sanctuary InSanctuary
    {
        get
        {
            var t = TerritoryInfo.Instance();
            var main = GameMain.Instance();
            return t == null || main == null ? Sanctuary.None : SanctuaryWatch.Kind(t->InSanctuary, (byte)main->CurrentTerritoryIntendedUseId);
        }
    }

    /// <summary> The bare body of a slot with nothing in it, or null if the game doesn't show that slot. </summary>
    public (BareModel Model, ushort Wearer, string Shapes, IReadOnlyDictionary<string, string> Bones)? BareSlot(nint player, int slot)
    {
        if (slot == 0 || !HasModel(player, slot))
            return null;
        var wearer = Race(player);
        return BodyFile(wearer, slot) is { } b
            ? (b, wearer, pi.GetIpcSubscriber<string, string>("Penumbra.ResolvePlayerPath").InvokeFunc("chara/xls/boneDeformer/human.pbd"), BoneParents(player)) : null;
    }

    public static unsafe bool HasModel(nint player, int slot)
    {
        var h = GetHuman(player);
        return h != null && slot < h->SlotCount && h->Models != null && h->Models[slot] != null;
    }

    // The races the game falls back to when one has no model of its own.
    private static ushort Fallback(ushort race)
        => race switch
        {
            0104 or 0201 => 0101,
            0904 or 1501 => 0901,
            1104 or 1201 or 1204 => 1101,
            1304 or 1404 => 1301,
            _ when race % 10 == 4 => 0104,
            _ when race / 100 % 2 == 0 => 0201,
            _ => 0101,
        };

    /// <summary> The bare body this character shows in a slot, which can be made for another race than the gear. </summary>
    private BareModel? BodyFile(ushort wearer, int slot)
    {
        for (var race = wearer;; race = Fallback(race))
        {
            var game = $"chara/equipment/e0000/model/c{race:D4}e0000_{Suffix[slot]}.mdl";
            var actual = pi.GetIpcSubscriber<string, string>("Penumbra.ResolvePlayerPath").InvokeFunc(game);
            var modded = Path.IsPathRooted(actual) && File.Exists(actual);
            if (modded || (race == 0101 || HasOwnBody(race, slot)) && data.FileExists(actual))
                return new BareModel(actual, race);
            if (race == 0101)
                return null;
        }
    }

    private string Resolve(string game) => pi.GetIpcSubscriber<string, string>("Penumbra.ResolvePlayerPath").InvokeFunc(game) is { Length: > 0 } r ? r : game;

    private bool Exists(string path) => Path.IsPathRooted(path) ? File.Exists(path) : data.FileExists(path);

    /// <summary> Put a layer beneath some gear. Its mods have to be on already. </summary>
    /// <param name="look"> What the layer looks like to the game, with 0 for small clothes, or null for the body as it was. </param>
    public Source Beneath(Source source, int slot, uint? look)
    {
        if (objects.LocalPlayer is not { } player)
            return source;
        var wearer = source.Race.Wearer;
        if (look is null or 0)
            // Other mods can be on now.
            return source with { Under = null, Bodies = BodySlots(player.Address, slot).Select(s => BodyFile(wearer, s)).OfType<BareModel>().ToList() };

        int set = (int)(look.Value & 0xFFFF), variant = (int)(look.Value >> 16);
        var folder = $"chara/equipment/e{set:D4}";
        BareModel? model = null;
        for (var race = wearer; model == null; race = Fallback(race))
        {
            var actual = Resolve($"{folder}/model/c{race:D4}e{set:D4}_{Suffix[slot]}.mdl");
            if (Path.IsPathRooted(actual) && File.Exists(actual) || (race == 0101 || HasOwnModel(race, slot, (ushort)set)) && data.FileExists(actual))
                model = new BareModel(actual, race);
            else if (race == 0101)
                throw new FileNotFoundException($"No model found for the layer e{set:D4}");
        }
        (int Material, int Parts) Version(int s, int v)
            => Resolve($"chara/equipment/e{s:D4}/e{s:D4}.imc") is var imc && Exists(imc) ? UnderGear.Version(Load(imc), slot, v) : (1, 0x3FF);
        var version = Version(set, variant);
        var into = source.Materials;
        if (into == null)
        {
            var mine = Equipped(player.Address, slot);
            into = $"chara/equipment/e{mine & 0xFFFF:D4}/material/v{Version((int)(mine & 0xFFFF), (int)(mine >> 16)).Material:D4}";
        }
        List<(string, string, string)> materials = [];
        List<string> lost = [];
        foreach (var name in Mdl.Read(Load(model.Path)).Meshes.Where(m => !Garment.IsSkin(m)).Select(m => m.Material).Where(n => n.StartsWith('/')).Distinct())
        {
            var file = Enumerable.Range(1, 30).Prepend(version.Material).Select(v => Resolve($"{folder}/material/v{v:D4}{name}")).FirstOrDefault(Exists);
            if (file != null)
                materials.Add((name, $"{into}{Path.ChangeExtension(name, null)}{UnderGear.Mark}", file));
            else
                lost.Add(name);
        }
        // Better in another material than not there at all.
        if (materials.Count > 0)
            foreach (var name in lost)
                materials.Add((name, materials[0].Item2, materials[0].Item3));
        return source with { Under = new Under(model.Path, model.Race, UnderGear.Missing(slot, version.Parts), materials, string.Join(" ", lost)) };
    }

    private readonly Dictionary<(ushort, ushort), ushort> _ownModels = [];

    /// <summary> Whether the game has a bare body of this race's own for a slot. </summary>
    private bool HasOwnBody(ushort race, int slot) => HasOwnModel(race, slot, 0);

    private bool HasOwnModel(ushort race, int slot, ushort set)
    {
        if (!_ownModels.TryGetValue((race, set), out var bits))
        {
            var f = data.GetFile($"chara/xls/charadb/equipmentdeformerparameter/c{race:D4}.eqdp")?.Data;
            // Two bytes of name, block size, block count, one offset for each block, then two bytes for each set. Bare skin is set 0.
            if (f is { Length: > 8 } && BitConverter.ToUInt16(f, 4) is var blocks and > 0 && BitConverter.ToUInt16(f, 2) is var size and > 0 && set / size < blocks
                && BitConverter.ToUInt16(f, 6 + 2 * (set / size)) is var first and not ushort.MaxValue && 6 + 2 * blocks + 2 * (first + set % size) is var at && at + 2 <= f.Length)
                bits = BitConverter.ToUInt16(f, at);
            _ownModels[(race, set)] = bits;
        }
        return (bits >> (2 * slot + 1) & 1) != 0;
    }

    /// <summary> Which bone each of the character's bones hangs from. </summary>
    private unsafe Dictionary<string, string> BoneParents(nint player)
    {
        Dictionary<string, string> r = [];
        try
        {
            var h = GetHuman(player);
            if (h == null || h->Skeleton == null)
                return r;
            for (var i = 0; i < h->Skeleton->PartialSkeletonCount; ++i)
            {
                var pose = h->Skeleton->PartialSkeletons[i].GetHavokPose(0);
                if (pose == null || pose->Skeleton == null)
                    continue;
                var s = pose->Skeleton;
                for (var b = 0; b < s->Bones.Length; ++b)
                    if (s->ParentIndices[b] is >= 0 and var p && s->Bones[b].Name.String is { } name && s->Bones[p].Name.String is { } parent)
                        r.TryAdd(name, parent);
            }
        }
        catch (Exception e)
        {
            log.Verbose($"Could not read the skeleton: {e.Message}");
        }
        return r;
    }

    private (string Path, RaceShapes Shapes)? _shapes;

    public Reshape? ReshapeFor(Source s, BareModel body) => ReshapeFor(s, body.Race);

    /// <summary> Safe on any thread. Null if something made for this race already has the gear's shape, or if the conversion isn't known. </summary>
    public Reshape? ReshapeFor(Source s, ushort race) => race == s.Race.Gear ? null : Between(s.Shapes, race, s.Race.Gear, s.Race.Wearer, s.Bones);

    /// <summary> Safe on any thread. What the game does to a model made for one race when another wears it, or null for nothing. </summary>
    public Reshape? Worn(string shapes, ushort race, ushort wearer, IReadOnlyDictionary<string, string> bones)
        => race == wearer ? null : Between(shapes, race, wearer, wearer, bones);

    private Reshape? Between(string shapes, ushort race, ushort goal, ushort wearer, IReadOnlyDictionary<string, string> bones)
    {
        if (_shapes is not { } known || known.Path != shapes)
            _shapes = known = (shapes, new RaceShapes(Load(shapes)));
        return Reshape.Between(known.Shapes, race, goal, wearer, bones);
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
