using System.Diagnostics;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Plugin.Services;
using ClothingDamage.Core;

namespace ClothingDamage;

/// <summary> Turns lost health or durability into rips and keeps the character's gear in step with them. </summary>
public sealed class Destroyer : IDisposable
{
    public sealed class Slot
    {
        public uint Equipped;
        public Game.Source? Source;
        public Garment? Garment;
        public List<Rip> Rips = [];
        public string? File;
        public bool Destroyed;
        public string? Problem;
        public float Remaining = 1;
        public long BuildMs;
        public string Reload = "";
        // Counts up while waiting for the game to show File, or the original when File is null.
        public int WaitFrames = -1;
        // Gear in the slot this one is fitted together with, or 0. See Partners.
        public uint TuckedWith;
        // Whether this top or these trousers have cloth where gloves or boots go. Null until someone looked.
        public bool? HasLimbs;
        // The area it covers, in square metres. Null until someone looked.
        public float? Covered;
        // Its rips are from the last time the game ran, so the torn model has to be made again.
        public bool Restore;
        // The layer that shows through the holes, and the files it needs: what the game asks for, and what it gets.
        public string Beneath = "";
        public Dictionary<string, string>? Files;
        public int Tries;
        // The item it belongs to and how durable that was, also above 100%. This is how a repair is noticed while it isn't worn.
        public uint Item;
        public float Condition;
    }

    // Torn gloves show the sleeves inside them, and torn boots the trouser legs. For that the piece beneath is tucked in
    // under them, and the gloves or boots leave the arm or leg to it.
    private static readonly (int Under, int Over)[] Partners = [(1, 2), (3, 4)];

    private static readonly int[] Weight = [1, 4, 1, 3, 1];

    private readonly Config _config;
    private readonly Game _game;
    private readonly Moodles _moodles;
    private readonly IFramework _framework;
    private readonly IObjectTable _objects;
    private readonly IClientState _client;
    private readonly ICondition _condition;
    private readonly IPluginLog _log;
    public readonly Store Store;

    /// <summary> What is beneath the gear, if the player uses that. </summary>
    public Layers? Layers { get; set; }
    public ushort Race => _race;
    private readonly Random _rng = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly Func<ulong> _character;
    private readonly Func<int, uint, float?> _lowest = Game.Lowest;
    private readonly (uint Item, int Times)[] _same = new (uint, int)[5];
    private readonly string _folder;
    // Whose gear this is. 0 until the character is there and what was saved for it is loaded.
    private ulong _who;
    private bool _dirty, _seen, _zoned;
    private DateTime _saved, _entered;
    private Task _saving = Task.CompletedTask;

    public readonly Slot[] Slots = [new(), new(), new(), new(), new()];
    public readonly HealthTracker Health = new();
    public readonly RipBatch Batch = new();
    // Taking torn gear off doesn't mend it.
    private readonly Dictionary<(int Slot, uint Equipped, ushort Race), Slot> _wardrobe = [];
    // Pairs that couldn't be fitted together, so that it isn't tried over and over.
    private readonly HashSet<(uint, uint)> _apart = [];
    private readonly Queue<(int? Slot, RipStyle? Style, Rip? Own)> _pending = [];      // null means random
    // Particular rips to take back.
    private readonly List<(Slot Slot, Rip Rip)> _close = [];
    private readonly Seams _seams = new();
    private Task? _measuring;
    // How many rips fewer than its durability asks for a piece has, because of sewing or tearing by hand.
    private readonly Dictionary<(int, uint), int> _offset = [];
    private readonly (uint Item, float Durability)?[] _worn = new (uint, float)?[5];
    private int _heal;
    private Task<Action>? _job;
    private uint _jobId;
    private ushort _race;
    private int _generation, _frame, _reloadAll = -1;
    private string _hiding = "";
    private bool _fought, _dead, _wasFighting;
    private SanctuaryWatch _sanctuary = new();
    // Rips asked for by hand don't have to wait for the pause between updates.
    private bool _byHand;
    private int _making;
    private DateTime _calmSince = DateTime.UtcNow, _lastBuild, _changed = DateTime.UtcNow;

    public string LastError { get; private set; } = "";
    public string MoodlesProblem => _moodles.Problem;
    public Role CurrentRole { get; private set; }
    public uint CurrentJob => _jobId;
    public string CurrentJobName { get; private set; } = "";
    public Profile Profile => _config.For(_jobId, CurrentRole);

    public bool FollowsItems => Active && Profile.Mode is TriggerMode.Durability;

    private bool Active => _config.Enabled && Profile.Enabled && !_client.IsPvP;

    public Destroyer(Config config, Game game, Moodles moodles, IFramework framework, IObjectTable objects, IClientState client, ICondition condition,
        IPluginLog log, string folder, Func<ulong> character)
    {
        (_character, _folder) = (character, Path.Combine(folder, "torn"));
        (_config, _game, _moodles, _framework, _objects, _client, _condition, _log) = (config, game, moodles, framework, objects, client, condition, log);
        Store = new Store(Path.Combine(folder, "cache"), m => log.Verbose(m));
        framework.Update += Tick;
        client.TerritoryChanged += ZoneChanged;
        client.Logout += LoggedOut;
    }

    public static Role RoleOf(Lumina.Excel.Sheets.ClassJob job)
        => job.Role switch
        {
            1                           => Role.Tank,
            2                           => Role.Melee,
            3 when job.PrimaryStat is 4 => Role.Caster,
            3                           => Role.PhysicalRanged,
            4                           => Role.Healer,
            _                           => Role.CraftingGathering,
        };

    private void ZoneChanged(uint _)
    {
        Health.Reset();
        _moodles.Forget();
        // Logging in and out looks like this as well. So it only counts once the character is there again.
        _zoned = true;
    }

    private void LoggedOut(int _, int __)
    {
        Leave();
        Health.Reset();
        _moodles.Forget();
    }

    // ---- Remembering it all ----

    /// <summary> Save soon, because something changed. </summary>
    public void Keep() => _dirty = true;

    private string FileOf(ulong who) => Path.Combine(_folder, $"{who:x16}.bin");

    /// <summary> Bring back what this character's gear looked like the last time. </summary>
    private void Enter(ulong who)
    {
        if (_who != 0)
            Leave();
        (_who, _entered, _zoned, _seen, _dirty) = (who, DateTime.UtcNow, false, false, false);
        try
        {
            _saving.Wait();
            var file = FileOf(who);
            if (!File.Exists(file))
                return;
            if (_config.RepairOnLogout)
            {
                File.Delete(file);
                return;
            }
            var m = Memory.Read(File.ReadAllBytes(file));
            foreach (var p in m.Pieces.Where(p => p.Rips.Count > 0))
                _wardrobe[(p.Slot, p.Equipped, p.Race)] = new Slot { Equipped = p.Equipped, Rips = p.Rips, Destroyed = p.Destroyed, Remaining = p.Remaining, Covered = p.Covered, Restore = true, Item = p.Item, Condition = p.Condition };
            foreach (var (slot, gear, bonus) in m.Seams)
                foreach (var b in bonus)
                    _seams.Add(slot, gear, b);
            foreach (var (slot, gear, by) in m.Offsets)
                _offset[(slot, gear)] = by;
            m.Worn.CopyTo(_worn, 0);
            Layers?.Load(m.Layers.Select(l => (l.Slot, l.Level, l.Key, new Layers.Worn(l.Equipped, l.Race, l.Item, l.Dyes))));
            _log.Information($"Torn gear from last time: {m.Pieces.Count} pieces");
        }
        catch (Exception e)
        {
            _log.Warning(e, "Could not load the torn gear from last time");
        }
    }

    private void Leave()
    {
        if (_who != 0)
            Save(true);
        _who = 0;
        _seen = _zoned = false;
        Layers?.Leave();
        Repair();
        _seams.Clear();
        _sanctuary = new SanctuaryWatch();
        Array.Clear(_worn);
        for (var i = 0; i < 5; ++i)
            Slots[i] = new Slot();
        _race = 0;
        _dirty = false;
    }

    private void Save(bool now = false)
    {
        (_dirty, _saved) = (false, DateTime.UtcNow);
        var file = FileOf(_who);
        var m = new Memory();
        if (!_config.RepairOnLogout)
        {
            var all = _wardrobe.Select(w => (w.Key.Slot, w.Key.Equipped, w.Key.Race, Piece: w.Value)).Concat(Slots.Select((s, i) => (Slot: i, s.Equipped, Race: _race, Piece: s)));
            foreach (var (slot, gear, race, s) in all)
                if (s.Rips.Count > 0)
                    m.Pieces.Add(new Memory.Piece(slot, gear, race, s.Destroyed, s.Remaining, s.Covered, s.Rips, s.Item, s.Condition));
            m.Seams.AddRange(_seams.All);
            m.Offsets.AddRange(_offset.Where(o => o.Value != 0).Select(o => (o.Key.Item1, o.Key.Item2, o.Value)));
            _worn.CopyTo(m.Worn, 0);
            m.Layers.AddRange(Layers?.Saved.Select(l => (l.Slot, l.Level, l.Key, l.Top.Equipped, l.Top.Race, l.Top.Item, l.Top.Dyes)) ?? []);
        }
        var data = m.Pieces.Count + m.Seams.Count + m.Offsets.Count + m.Layers.Count > 0 ? m.Write() : null;
        _saving = _saving.ContinueWith(_ =>
        {
            try
            {
                if (data == null)
                {
                    File.Delete(file);
                    return;
                }
                Directory.CreateDirectory(_folder);
                // Never leaves half a file behind, whatever happens in between.
                File.WriteAllBytes(file + ".new", data);
                File.Move(file + ".new", file, true);
            }
            catch (DirectoryNotFoundException) { }
            catch (Exception e) { _log.Warning(e, "Could not save the torn gear"); }
        }, TaskScheduler.Default);
        if (now)
            _saving.Wait(3000);
    }

    public bool Fighting => _condition[ConditionFlag.InCombat];
    public bool InDuty => _condition[ConditionFlag.BoundByDuty] || _condition[ConditionFlag.BoundByDuty56] || _condition[ConditionFlag.BoundByDuty95];

    public void AddRips(int count, int? slot = null, RipStyle? style = null, bool byHand = false)
    {
        for (var i = 0; i < count && _pending.Count < 100; ++i)
            _pending.Enqueue((slot, style, null));
        _byHand |= byHand;
    }

    /// <summary> The rips of a slot changed, or something else is worn in it. </summary>
    public event Action<int>? Changed;

    /// <summary> A worn item itself was repaired. </summary>
    public event Action? ItemRepaired;

    /// <summary> Add exactly this rip. </summary>
    public void AddRip(int slot, Rip rip)
    {
        if (_pending.Count < 100)
            _pending.Enqueue((slot, null, rip));
        _byHand = true;
    }

    /// <summary> Take back one particular rip. </summary>
    public bool Close(int slot, Rip rip)
    {
        var s = Slots[slot];
        if (!s.Rips.Contains(rip) || Closing(rip))
            return false;
        _close.Add((s, rip));
        _byHand = true;
        return true;
    }

    public bool Closing(Rip rip) => _close.Any(c => c.Rip == rip);

    /// <summary> Take back random rips, from one piece or from all of them. Returns how many. </summary>
    public int CloseRandom(int count, int? slot = null)
    {
        var all = Enumerable.Range(0, 5).Where(i => slot == null || slot == i).SelectMany(i => Slots[i].Rips.Where(r => !Closing(r)).Select(r => (Slot: i, Rip: r))).ToArray();
        _rng.Shuffle(all);
        return all.Take(Math.Max(0, count)).Count(r => Close(r.Slot, r.Rip));
    }

    /// <summary> Close a rip with a seam that changes how much the piece can take. </summary>
    /// <param name="bonus"> 0.5 for half as much more, negative for less. </param>
    public bool Sew(int slot, Rip rip, float bonus)
    {
        if (!Close(slot, rip))
            return false;
        // With durability, only this rip should go now. The new strength counts for what is lost from here on.
        int Asked() => _worn[slot] is { } w ? Profile.RipsAt(Share(slot, w.Durability), Strength(slot), Slots[slot].Covered) : 0;
        var before = Asked();
        _seams.Add(slot, Slots[slot].Equipped, bonus);
        Keep();
        Shift(slot, Asked() - before);
        return true;
    }

    /// <summary> Bring a destroyed piece back as if it was made again. </summary>
    /// <param name="open"> How many rips stay, because that many seams didn't hold. Never so many that it's nearly gone again. </param>
    /// <returns> How many rips stay, or null if it isn't destroyed anymore. </returns>
    public (int Open, float Strength)? Remake(int slot, int open, float bonus)
    {
        if (Ruin(slot) is not { } s || s.Rips.Any(Closing))
            return null;
        // The smallest ones, which look the most like a seam that came apart.
        static float Size(Rip r) => r.More.Prepend(r.Path).Sum(l => l.Sum(p => p.Radius * p.Radius) + l.Zip(l.Skip(1)).Sum(p => System.Numerics.Vector3.Distance(p.First.Point, p.Second.Point) * p.First.Radius));
        open = Math.Clamp(open, 0, s.Rips.Count / 3);
        if (Lost(slot) is var (gear, _, _))
        {
            var rest = s.Rips.OrderBy(Size).Take(open).ToList();
            Revive(slot, rest);
            _byHand = true;
            _seams.Forget(slot, gear);
            _seams.Add(slot, gear, bonus);
            if (FollowsItems && _worn[slot] is { } at)
                _offset[(slot, gear)] = Profile.RipsAt(Share(slot, at.Durability), _seams.Strength(slot, gear), s.Covered) - open;
            return (open, _seams.Strength(slot, gear));
        }
        var close = s.Rips.OrderBy(Size).Skip(open).ToList();
        _close.AddRange(close.Select(r => (s, r)));
        _byHand = true;
        _seams.Forget(slot, s.Equipped);
        _seams.Add(slot, s.Equipped, bonus);
        // With durability, it stays like this until more is lost. Every closed rip is counted once more when it's taken out.
        if (FollowsItems && _worn[slot] is { } w)
            _offset[(slot, s.Equipped)] = Profile.RipsAt(w.Durability, Strength(slot), s.Covered) - open - close.Count;
        return (open, Strength(slot));
    }

    /// <summary> How much damage it takes to rip this piece, compared to normal. </summary>
    public float Strength(int slot) => _seams.Strength(slot, Slots[slot].Equipped);

    private bool ByArea => _config.DestroyedBy is DestroyedBy.Area;

    /// <summary> How much is left of what is showing in a slot, from 1 to 0. Layers above and below it don't count. </summary>
    /// <param name="scaled"> Reach 0 at the point where the piece is destroyed. By the number of rips, it always does. </param>
    public float Left(int slot, bool scaled = false)
    {
        var s = Slots[slot];
        return s.Destroyed ? 0 : !ByArea ? Profile.Left(s.Rips.Count(r => !r.Drawn), s.Covered ?? s.Garment?.Covered)
            : scaled ? Math.Clamp(1 - (1 - s.Remaining) / (1 - _config.DestroyedAtPercent / 100f), 0.01f, 1) : s.Remaining;
    }

    /// <summary> How much of a piece is left, from 1 to 0, or null if there is nothing that could be torn. </summary>
    /// <param name="scaled"> Reach 0 at the point where the piece is destroyed. </param>
    public float? Cloth(int slot, bool scaled = false)
    {
        var s = Slots[slot];
        // Down to the last layer, which can be small clothes that don't count as gear.
        if (Layers?.Top(slot) != null && Layers.Solid(slot))
            return 0;
        if ((s.Equipped & 0xFFFF) == 0 || s.Problem != null)
            return null;
        var left = Left(slot, scaled);
        // With layers, it's how much of all of them together.
        return Layers?.Depth(slot) is (var now, > 1 and var of) ? now >= of ? 0 : (of - 1 - now + left) / of : left;
    }

    public void ForgetSeams() => _seams.Clear();

    private void Shift(int slot, int by)
    {
        var key = (slot, Slots[slot].Equipped);
        if (FollowsItems && by != 0)
            _offset[key] = _offset.GetValueOrDefault(key) + by;
    }

    /// <summary> What to draw for a slot. </summary>
    /// <param name="Fit"> Finds how it's reshaped when worn. Can take a while, so not for the framework thread. </param>
    public sealed record Look(int Slot, string Path, HashSet<string> Hidden, IReadOnlyList<Rip> Rips, Func<Reshape?> Fit, Lazy<IReadOnlySet<string>>? Skins = null)
    {
        public bool Same(Look? o) => o != null && o.Path == Path && ReferenceEquals(o.Rips, Rips) && o.Hidden.SetEquals(Hidden);
    }

    private static readonly List<Rip> NoRips = [];

    /// <summary> Everything worn right now, with null for slots that show nothing. Null as a whole while clothes are changing. </summary>
    public Look?[]? Looks()
    {
        if (_objects.LocalPlayer is not { } me || !Game.Ready(me.Address) || DateTime.UtcNow - _changed < TimeSpan.FromSeconds(0.5) || Game.Loading(me.Address))
            return null;
        var r = new Look?[5];
        for (var i = 0; i < 5; ++i)
        {
            var s = Slots[i];
            if (s.Equipped != Game.Equipped(me.Address, i))
                return null;
            if ((s.Equipped & 0xFFFF) == 0)
            {
                if (_game.BareSlot(me.Address, i) is { } b)
                    r[i] = new Look(i, b.Model.Path, Game.HiddenAttributes(me.Address, i), NoRips, () => _game.Worn(b.Shapes, b.Model.Race, b.Wearer, b.Bones));
                continue;
            }
            if (Usable(me.Address, i) && s.Source is { } source && Game.HasModel(me.Address, i))
                r[i] = new Look(i, s.File ?? source.ActualPath, Game.HiddenAttributes(me.Address, i), s.Rips, () => _game.Worn(source.Shapes, source.Race.Gear, source.Race.Wearer, source.Bones), source.Skins);
        }
        return r;
    }

    public byte[] Load(string path) => _game.Load(path);

    /// <summary> Take some rips back, one random torn piece at a time. </summary>
    public void Mend(int count, bool byHand = false)
    {
        _heal = Math.Min(100, _heal + count);
        _byHand |= byHand;
    }

    private void Fail(string where, Exception e)
    {
        LastError = $"{where}: {e.Message}";
        _log.Error(e, where);
    }

    private void Tick(IFramework _)
    {
        try
        {
            ++_frame;
            if (_job is { IsCompleted: true } done)
            {
                _job = null;
                _making = 0;
                if (done.IsCompletedSuccessfully)
                    done.Result();
                else if (done.Exception != null)
                    Fail("Building the torn gear failed", done.Exception.GetBaseException());
            }
            if (_objects.LocalPlayer is not { } player || !_client.IsLoggedIn)
            {
                _changed = DateTime.UtcNow;
                return;
            }

            if (_character() is not 0 and var who && who != _who)
                Enter(who);
            if (_who == 0)
                return;
            if (_zoned)
            {
                _zoned = false;
                // A change right after logging in belongs to that.
                if (_config.RepairOnZoneChange && DateTime.UtcNow - _entered > TimeSpan.FromSeconds(3))
                    AutoRepair();
            }
            if (_dirty && DateTime.UtcNow - _saved > TimeSpan.FromSeconds(2))
                Save();

            WatchHealth(player);
            // Not before the gear from last time is back, or a repair in the meantime would go unnoticed.
            if (_seen && _frame % 15 == 0)
                WatchDurability();
            if (_seen && _frame % 60 == 30)
                WatchStored();
            if (!Game.Ready(player.Address))
            {
                _changed = DateTime.UtcNow;
                return;
            }
            if (_frame % 20 == 0)
            {
                WatchGear(player.Address);
                // Other plugins need a moment to dress the character after logging in.
                if (DateTime.UtcNow - _entered > TimeSpan.FromSeconds(2))
                    Layers?.Look();
                WatchSanctuary();
                UpdateStatus();
            }
            if (_frame % 20 == 10)
                Measure(player.Address);
            _moodles.Tick();
            WatchReload(player.Address);
            Next(player.Address);
        }
        catch (Exception e)
        {
            Fail("Update failed", e);
            _pending.Clear();
            _close.Clear();
            _heal = 0;
        }
    }

    private void WatchHealth(IPlayerCharacter player)
    {
        if (_jobId != player.ClassJob.RowId)
        {
            _jobId = player.ClassJob.RowId;
            CurrentRole = RoleOf(player.ClassJob.Value);
            CurrentJobName = player.ClassJob.Value.Abbreviation.ToString();
            Health.Reset();
        }

        var fighting = _condition[ConditionFlag.InCombat];
        if (fighting)
            (_fought, _calmSince) = (true, DateTime.UtcNow);
        else if (_fought && _config.RepairAfterCombatSeconds > 0 && DateTime.UtcNow - _calmSince > TimeSpan.FromSeconds(_config.RepairAfterCombatSeconds))
        {
            _fought = false;
            AutoRepair();
        }

        var p = Profile;
        var (hurt, healed) = Health.Update(player.CurrentHp, player.MaxHp, p, Seams.Share(Enumerable.Range(0, 5)
            .Where(i => _config.Slots[i] && !Slots[i].Destroyed && Layers?.Solid(i) is not true && Slots[i].Problem == null && (Slots[i].Equipped & 0xFFFF) != 0).Select(i => ((float)Weight[i], Strength(i)))));
        var dead = player.CurrentHp == 0;
        var died = dead && !_dead;
        _dead = dead;
        if (died && _config.RepairOnDeath)
        {
            AutoRepair();
            return;
        }

        if (Active && p.Mode is not TriggerMode.Durability && (fighting || _wasFighting || !_config.OnlyInCombat))
        {
            if (hurt > 0)
                AddRips(Batch.Add(hurt * p.RipsPerStep, p.ShowAfter));
            if (died)
                AddRips(p.DeathRips + Batch.Flush());
            if (healed > 0)
                Mend(healed * p.HealedPerStep);
        }
        // Don't leave saved-up rips hanging once the fight is over.
        if (!fighting && _wasFighting && Batch.Waiting > 0)
            AddRips(Batch.Flush());
        _wasFighting = fighting;
    }

    private void WatchDurability()
    {
        var repaired = false;
        for (var i = 0; i < 5; ++i)
        {
            var now = Game.Durability(i);
            if ((FollowsItems ? Layers?.Top(i) != null : _config.RepairWithItem) && now is { } n && _worn[i] is { } w && n.Item == w.Item && n.Durability > w.Durability + 0.001f)
                RepairSlot(i);
            if (now is { } x && _worn[i] is { } y && (x.Item != y.Item || x.Durability > y.Durability + 0.001f))
                _offset.Remove((i, Slots[i].Equipped));
            repaired |= now is { } after && _worn[i] is { } earlier && after.Item == earlier.Item && after.Durability > earlier.Durability + 0.001f;
            if (now != null)
                _worn[i] = now;
            // While changing clothes, the new item can be there before its looks. So only believe what stays.
            var item = Game.Condition(i);
            _same[i] = item is { } it && it.Item == _same[i].Item ? (it.Item, _same[i].Times + 1) : (item?.Item ?? 0, 0);
            if (item is { } sure && _same[i].Times >= 5)
                (Slots[i].Item, Slots[i].Condition) = sure;
        }
        if (repaired)
            ItemRepaired?.Invoke();
    }

    /// <summary> Torn gear that isn't worn right now. </summary>
    public IEnumerable<(int Slot, uint Equipped, ushort Race)> Stored => _wardrobe.Where(w => w.Value.Rips.Count > 0 && Layers?.Top(w.Key.Slot) != (w.Key.Equipped, w.Key.Race) && !IsLayer(w.Key)).Select(w => w.Key);

    private bool IsLayer((int Slot, uint Equipped, ushort Race) k) => Layers?.Has(k.Slot, k.Equipped) is true;

    /// <summary> Those of them that the game has nothing to repair on, because the item is at 100% or more. </summary>
    public List<(int Slot, uint Equipped, ushort Race)> StoredFull() => Stored.Where(k => _lowest(k.Slot, _wardrobe[k].Item) >= 1).ToList();

    /// <summary> Notice when an item is repaired that isn't worn, such as the gear of another job. </summary>
    private void WatchStored()
    {
        foreach (var k in Stored.ToList())
        {
            var s = _wardrobe[k];
            if (_lowest(k.Slot, s.Item) is not { } now)
                continue;
            if (_config.RepairWithItem && now > s.Condition + 0.001f)
                RepairStored(k);
            else
                s.Condition = MathF.Min(s.Condition, now);
        }
    }

    public void RepairStored((int Slot, uint Equipped, ushort Race) k)
    {
        if (!_wardrobe.Remove(k))
            return;
        _offset.Remove((k.Slot, k.Equipped));
        _seams.Repaired(k.Slot, k.Equipped);
        Keep();
    }

    private void WatchSanctuary()
    {
        if (_sanctuary.Update(Game.InSanctuary) switch { Sanctuary.Town => _config.RepairInSanctuary, Sanctuary.Outpost => _config.RepairInOutposts, _ => false })
            AutoRepair();
    }

    private void WatchGear(nint player)
    {
        var race = Game.Race(player);
        var changed = false;
        if (Enumerable.Range(0, 5).Any(i => Slots[i].Equipped != Game.Equipped(player, i)) || _race != race)
        {
            _changed = DateTime.UtcNow;
            // One piece can hide another, so a piece that couldn't be torn before may be fine now.
            foreach (var s in Slots.Where(s => s.Source == null))
                s.Problem = null;
        }
        for (var i = 0; i < 5; ++i)
        {
            var now = Game.Equipped(player, i);
            if (Slots[i].Equipped == now && _race == race)
                continue;
            if (Slots[i].File != null || Slots[i].Restore)
            {
                _wardrobe[(i, Slots[i].Equipped, _race)] = Slots[i];
                changed = true;
            }
            if (_wardrobe.Remove((i, now, race), out var old))
            {
                old.WaitFrames = 0;
                changed = true;
            }
            Slots[i] = old ?? new Slot { Equipped = now };
            ++_generation;
            Changed?.Invoke(i);
        }
        _race = race;
        _seen = true;
        if (!changed)
            return;
        Keep();
        Publish();
    }

    private void UpdateStatus()
    {
        if (!_config.UseMoodles)
        {
            _moodles.Hide();
            return;
        }
        // A piece counts as fully torn at the point where it is destroyed, with everything beneath it.
        var pieces = Slots.Select((s, i) => Cloth(i, true) is not { } left ? (Statuses.Piece?)null
            : new Statuses.Piece(Game.SlotNames[i], _config.Slots[i], s.Rips.Count == 0 && left >= 1 ? 0 : 1 - left, left <= 0, s.Rips.Count)).ToList();
        _moodles.Show(Statuses.Pick(_config.Messages, pieces, DefaultIcon));
    }

    /// <summary> Used for messages without an icon of their own. </summary>
    public uint DefaultIcon { get; set; }

    private void Publish()
    {
        var torn = Enumerable.Range(0, 5).Where(i => Slots[i] is { File: not null, Source: not null }).ToList();
        List<(ushort, int, ulong)> rules = [];
        foreach (var i in torn)
        {
            var set = (ushort)(Slots[i].Equipped & 0xFFFF);
            if (Slots[i].Destroyed)
                rules.Add((set, i, EquipParameters.Gone(i)));
            else if (i == 0)
                rules.Add((set, i, EquipParameters.TornHelmet(_game.Rules(set), _config.FlatHair)));
            else if (Together(i))
                rules.Add((set, i, EquipParameters.ShowLimbs(i, _game.Rules(set))));
        }
        if (torn.Count > 0)
        {
            var files = torn.GroupBy(i => Slots[i].Source!.GamePath).ToDictionary(g => g.Key, g => Slots[g.First()].File!);
            foreach (var (asked, file) in torn.SelectMany(i => Slots[i].Files ?? []))
                files[asked] = file;
            _game.Apply(files, rules);
        }
        else
            _game.Remove();
        // When gear stops hiding other parts, those have to be loaded again as well.
        var hiding = string.Join(",", rules);
        if (hiding != _hiding)
            _reloadAll = 0;
        _hiding = hiding;
    }

    /// <summary> Whether these gloves or boots and the piece beneath are both on, and made to show together. </summary>
    private bool Together(int over)
        => Partners.FirstOrDefault(p => p.Over == over) is { Over: > 0 } p
         && Slots[over] is { File: not null } o && o.TuckedWith == Slots[p.Under].Equipped && Slots[p.Under] is { File: not null } u && u.TuckedWith == o.Equipped;

    private bool HidesLimbs(int over) => EquipParameters.HidesLimbs(over, _game.Rules((ushort)(Slots[over].Equipped & 0xFFFF)));

    /// <summary> Whether a pair has to be made again because one of them was torn, destroyed, repaired or changed. </summary>
    private bool OutOfStep((int Under, int Over) p, nint player)
    {
        Slot u = Slots[p.Under], o = Slots[p.Over];
        if (_apart.Contains((u.Equipped, o.Equipped)))
            return false;
        var torn = o is { File: not null, Destroyed: false, Source: not null } && u is { Destroyed: false, HasLimbs: not false } && HidesLimbs(p.Over)
         && Usable(player, p.Under);
        return torn ? !Together(p.Over) : u.TuckedWith != 0 || o.TuckedWith != 0;
    }

    /// <summary>
    /// While clothes are being changed, the game and Penumbra can still report the old model for the new gear.
    /// Rips wait until everything worn has been on screen for a moment.
    /// </summary>
    private bool Settled(nint player)
    {
        if (_pending.Count == 0 && _heal == 0 && _close.Count == 0 && !FollowsItems && !Slots.Any(s => s.Restore) && !Partners.Any(p => OutOfStep(p, player)))
            return true;
        var since = DateTime.UtcNow - _changed;
        for (var i = 0; i < 5; ++i)
            if (Slots[i].Equipped != Game.Equipped(player, i) || Slots[i] is { File: null, WaitFrames: >= 0 and < 240 })
                return false;
        // Don't wait long for a model that never arrives.
        return since > TimeSpan.FromSeconds(0.5) && (!Game.Loading(player) || since > TimeSpan.FromSeconds(3));
    }

    public int Pending => _pending.Count + _close.Count + _making;

    /// <summary> What is happening with rips that aren't visible yet, or why they have to wait. </summary>
    public string Progress { get; private set; } = "";

    private double Pause => _config.Share && !_byHand ? _config.ShareSeconds : 0.75;

    /// <summary> Work on the next rips if nothing stands in the way. </summary>
    private void Next(nint player)
    {
        var asked = _pending.Count > 0 || _heal > 0 || _close.Count > 0;
        var left = Pause - (DateTime.UtcNow - _lastBuild).TotalSeconds;
        if (_job != null)
            Progress = "Tearing cloth";
        else if (left > 0)
            Progress = !asked ? Appearing : _config.Share && !_byHand ? $"Next update in {Math.Ceiling(left):0} s" : "Almost there";
        else if (!Settled(player))
            Progress = asked ? "Waiting for your clothes to finish loading" : "";
        else
        {
            Progress = Appearing;
            StartJob(player);
        }
    }

    private string Appearing => Slots.Any(s => s is { File: not null, WaitFrames: >= 0 }) ? "Waiting for the game to show it" : "";

    private bool Usable(nint player, int i)
    {
        var s = Slots[i];
        if (s.Problem != null || (Game.Equipped(player, i) & 0xFFFF) == 0)
            return false;
        if (s.Source != null)
            return true;
        try
        {
            var source = _game.Find(i);
            // A piece that was just repaired can still have its torn model loaded.
            if (Store.Owns(source.ActualPath))
                return false;
            s.Source = source;
            return true;
        }
        catch (Exception e)
        {
            s.Problem = e.Message;
            _log.Information($"{Game.SlotNames[i]} can't be torn: {e.Message}");
            return false;
        }
    }

    /// <summary> Find out how large each piece is, for profiles that need it. </summary>
    private void Measure(nint player)
    {
        if (!Profile.FitToSize || _measuring is { IsCompleted: false } || DateTime.UtcNow - _changed < TimeSpan.FromSeconds(0.5) || Game.Loading(player))
            return;
        var todo = Enumerable.Range(0, 5).Where(i => Slots[i].Covered == null && Slots[i].Equipped == Game.Equipped(player, i) && Slots[i].WaitFrames < 0 && Usable(player, i)).Select(i => Slots[i]).ToArray();
        if (todo.Length == 0)
            return;
        _measuring = Task.Run(() =>
        {
            foreach (var s in todo)
                try { s.Covered = Garment.CoveredBy(_game.Load(s.Source!.ActualPath), s.Source.Skins.Value); }
                catch (Exception e)
                {
                    _log.Warning(e, "Could not measure a piece of gear, so it counts as a large one");
                    s.Covered = Size.Full;
                }
        });
    }

    /// <param name="damage"> Well sewn pieces are damaged less often. </param>
    private int Pick(IEnumerable<int> options, bool damage = false)
    {
        var all = options.Select(i => (Slot: i, Weight: Weight[i] / (damage ? Strength(i) : 1))).ToList();
        var at = _rng.NextSingle() * all.Sum(a => a.Weight);
        foreach (var (slot, weight) in all)
            if ((at -= weight) < 0)
                return slot;
        return all.Count == 0 ? -1 : all[^1].Slot;
    }

    private sealed record Work(int Index, Slot Slot, string File, string? Mods = null)
    {
        public readonly List<RipStyle?> Add = [];
        public readonly List<Rip> Own = [], Close = [];
        public int Heal;
        public int? Target;
        // The gear to fit this together with, if any.
        public Slot? Partner;
        // An earlier try in the same go, whose rips are kept.
        public Result? Before;
        public bool OnlyRefit => Add.Count == 0 && Own.Count == 0 && Close.Count == 0 && Heal == 0 && Target == null;
    }

    private void StartJob(nint player)
    {
        Dictionary<int, Work> plan = [];
        var mods = _config.Share ? _game.ModFolder : null;
        Work For(int i) => plan.TryGetValue(i, out var w) ? w : plan[i] = new Work(i, Slots[i], Store.NewFile(Game.SlotNames[i], mods), mods);

        var profile = Profile.Clone();
        _byHand = false;
        while (_pending.TryDequeue(out var wanted))
        {
            var i = Pick(Enumerable.Range(0, 5).Where(k => (wanted.Slot is { } w ? w == k : _config.Slots[k]) && !Slots[k].Destroyed && Layers?.Solid(k) is not true && Usable(player, k)), wanted.Slot == null);
            if (i < 0)
                continue;
            if (wanted.Own is { } own)
                For(i).Own.Add(own);
            else
                For(i).Add.Add(wanted.Style);
            Shift(i, -1);
        }
        foreach (var (slot, rip) in _close)
        {
            // The piece may have been taken off or repaired since.
            var i = Array.IndexOf(Slots, slot);
            if (i < 0 || !slot.Rips.Contains(rip))
                continue;
            For(i).Close.Add(rip);
            Shift(i, 1);
        }
        _close.Clear();
        for (; _heal > 0; --_heal)
        {
            var i = Pick(Enumerable.Range(0, 5).Where(k => Slots[k].Rips.Count > (plan.GetValueOrDefault(k) is { } w ? w.Heal + w.Close.Count : 0)));
            if (i < 0)
            {
                // The layers are whole. So what was destroyed above them comes back next, with part of its rips.
                if (Enumerable.Range(0, 5).Where(k => Layers?.Top(k) != null && Ruin(k) != null).ToList() is { Count: > 0 } gone && gone[_rng.Next(gone.Count)] is var k2)
                    Revive(k2, Ruin(k2)!.Rips.Take(Ruin(k2)!.Rips.Count * 3 / 4).ToList());
                break;
            }
            ++For(i).Heal;
            Shift(i, 1);
        }
        // Gear from last time. Penumbra has to be there first, and other plugins need a moment to dress the character.
        if (Slots.Any(s => s.Restore) && _game.PenumbraVersion() != null && DateTime.UtcNow - _entered > TimeSpan.FromSeconds(2))
            for (var i = 0; i < 5; ++i)
            {
                var s = Slots[i];
                if (s is { Restore: true, Problem: not null, Tries: < 5 } && DateTime.UtcNow - _entered > TimeSpan.FromSeconds(5 * (s.Tries + 1)))
                    (s.Problem, s.Tries) = (null, s.Tries + 1);
                if (s.Restore && Usable(player, i))
                    For(i);
            }
        if (FollowsItems)
            for (var i = 0; i < 5; ++i)
            {
                if (!_config.Slots[i] || Layers?.Solid(i) is true || _worn[i] is not { } worn || profile.FitToSize && Slots[i].Covered == null)
                    continue;
                var want = Math.Clamp(profile.RipsAt(Share(i, worn.Durability), Strength(i), Slots[i].Covered) - _offset.GetValueOrDefault((i, Slots[i].Equipped)), 0, 200);
                var s = Slots[i];
                // Comes back as it was, destroyed or not.
                if (s.Restore && want == s.Rips.Count)
                    continue;
                if ((want != s.Rips.Count || plan.ContainsKey(i)) && !(s.Destroyed && want > s.Rips.Count) && Usable(player, i))
                    For(i).Target = want;
            }
        _heal = 0;
        // What shows through the holes is the next layer, with its mods.
        foreach (var i in plan.Keys)
        {
            var (s, next) = (Slots[i], Layers?.Beneath(i));
            if (s.Source == null || s.Beneath == (next?.Id ?? ""))
                continue;
            (s.Beneath, s.Garment, s.Files) = (next?.Id ?? "", null, null);
            try
            {
                Layers?.Ready(i);
                s.Source = _game.Beneath(s.Source, i, next?.Look);
            }
            catch (Exception e)
            {
                // Then it's the body as always.
                _log.Warning(e, $"{Game.SlotNames[i]}: the layer beneath can't be shown through the holes");
                LastError = $"{Game.SlotNames[i]}: the layer beneath can't be shown through the holes. {e.Message}";
            }
        }
        // Look at the pieces beneath gloves and boots here, because it can't be done in the background.
        var pairs = Partners.Where(p => (plan.ContainsKey(p.Under) || plan.ContainsKey(p.Over) || OutOfStep(p, player)) && Slots[p.Under].Equipped != 0)
            .Select(p => (p.Under, p.Over, Possible: Slots[p.Over].Source != null && !_apart.Contains((Slots[p.Under].Equipped, Slots[p.Over].Equipped)) && HidesLimbs(p.Over) && Slots[p.Under].HasLimbs != false && Usable(player, p.Under))).ToList();
        if (plan.Count == 0 && !pairs.Any(p => OutOfStep((p.Under, p.Over), player)))
            return;

        _lastBuild = DateTime.UtcNow;
        _making = plan.Values.Sum(w => w.Add.Count + w.Own.Count + w.Close.Count);
        var generation = _generation;
        // By the number of rips, this is only for how large they get.
        var destroyedAt = ByArea ? _config.DestroyedAtPercent / 100f : 0.25f;
        var release = _config.SpringBack;
        var loose = _config.DropLoose;
        var seed = _rng.Next();
        var mix = new RipMix { Holes = _config.Mix.Holes, Slashes = _config.Mix.Slashes, Claws = _config.Mix.Claws };
        var slots = Slots.ToArray();
        _job = Task.Run(() =>
        {
            Result Do(Work w) => Tear(w, profile, mix, destroyedAt, release, loose, new Random(seed + w.Index));
            Dictionary<int, bool> limbs = [];
            foreach (var p in pairs)
            {
                limbs[p.Under] = p.Possible && (slots[p.Under].HasLimbs ?? HasLimbs(slots[p.Under]));
                // Guess how it will turn out, so that most of the time nothing has to be made twice.
                Slot u = slots[p.Under], o = slots[p.Over];
                var likely = limbs[p.Under] && !u.Destroyed && !o.Destroyed && (o.Rips.Count > 0 || plan.TryGetValue(p.Over, out var w) && (w.Add.Count > 0 || w.Own.Count > 0 || w.Target > 0));
                foreach (var (i, partner) in new[] { (p.Under, p.Over), (p.Over, p.Under) })
                    if (plan.TryGetValue(i, out var work))
                        work.Partner = likely ? slots[partner] : null;
            }
            var results = plan.Values.Select(Do).ToDictionary(x => x.Index);
            foreach (var p in pairs)
            {
                (bool Torn, bool Gone, uint With) State(int i) => results.TryGetValue(i, out var x) ? (x.Rips.Count > 0, x.Destroyed, x.TuckedWith) : (slots[i].Rips.Count > 0, slots[i].Destroyed, slots[i].TuckedWith);
                var over = State(p.Over);
                var together = limbs[p.Under] && over is { Torn: true, Gone: false } && !State(p.Under).Gone;
                foreach (var (i, partner) in new[] { (p.Under, p.Over), (p.Over, p.Under) })
                {
                    if (State(i).With == (together ? slots[partner].Equipped : 0))
                        continue;
                    // Same rips, fitted anew.
                    var again = new Work(i, slots[i], Store.NewFile(Game.SlotNames[i], mods), mods) { Partner = together ? slots[partner] : null, Before = results.GetValueOrDefault(i) };
                    results[i] = Do(again);
                }
            }
            return (Action)(() =>
            {
                foreach (var p in pairs.Where(p => p.Possible && generation == _generation))
                    slots[p.Under].HasLimbs = limbs[p.Under];
                Finish(generation, results.Values.ToList());
            });
        }, _stop.Token);
    }

    private sealed record Result(int Index, Slot Slot, Garment? Garment, List<Rip> Rips, string? File, bool Destroyed, float Remaining, long Ms, string? Problem, uint TuckedWith = 0, Dictionary<string, string>? Files = null);

    private bool HasLimbs(Slot slot)
    {
        try { return Tuck.HasCloth(_game.Load(slot.Source!.ActualPath), slot.Source.Skins.Value); }
        catch (Exception e)
        {
            _log.Warning(e, "Could not look for sleeves or trouser legs");
            return false;
        }
    }

    private byte[] Bare(Game.Source source)
    {
        var data = _game.Load(source.Bodies[0].Path);
        return _game.ReshapeFor(source, source.Bodies[0])?.Apply(data) ?? data;
    }

    /// <summary> Runs in the background and only reads the slot. </summary>
    private Result Tear(Work work, Profile profile, RipMix mix, float destroyedAt, float release, bool loose, Random rng)
    {
        var watch = Stopwatch.StartNew();
        var (index, slot, file, _) = work;
        var rips = (work.Before?.Rips ?? slot.Rips).ToList();
        var with = work.Partner?.Equipped ?? 0;
        try
        {
            var garment = slot.TuckedWith == with ? slot.Garment : null;
            if (garment == null)
            {
                var bodies = slot.Source!.Bodies.Select(b => new BodySource(_game.Load(b.Path), null, _game.ReshapeFor(slot.Source, b)))
                    .Concat(slot.Source.Hidden.Select(h => new BodySource(_game.Load(h.Model.Path), h.Attributes, _game.ReshapeFor(slot.Source, h.Model)))).ToList();
                garment = new Garment(_game.Load(slot.Source.ActualPath), bodies, index == 1, new TearSettings { Release = release },
                    index is 1 or 3 && work.Partner?.Source is { } over ? new OverGear(_game.Load(over.ActualPath), _game.ReshapeFor(slot.Source, over.Race.Gear), over.Skins.Value) : null,
                    index is 2 or 4 && with != 0, slot.Source.Skins.Value,
                    slot.Source.Under is { } inner ? new UnderGear(_game.Load(inner.Path), _game.ReshapeFor(slot.Source, inner.Race), inner.Hidden,
                        inner.Materials.ToDictionary(m => m.Name, m => m.Asked[m.Asked.LastIndexOf('/')..])) : null);
                if (!garment.HasCloth)
                    return new Result(index, slot, null, rips, null, false, 1, watch.ElapsedMilliseconds, "This piece has no clothing to tear.");
            }

            var files = slot.Files;
            if (files == null && slot.Source!.Under is { } layer)
            {
                files = [];
                foreach (var (_, asked, from) in layer.Materials.DistinctBy(m => m.Asked))
                {
                    var to = Store.NewFile(Game.SlotNames[index], work.Mods, "mtrl");
                    File.WriteAllBytes(to, UnderGear.Undyed(_game.Load(from)));
                    files[asked] = to;
                }
            }

            garment.DropLoose = loose;
            // Durability has to match exactly. Otherwise a few extra rips are allowed, because the last bits can be stubborn.
            // Measured before for durability, because the target depends on it. It has to be the same number here.
            var planned = profile.Rips(slot.Covered ?? garment.Covered);
            var byArea = ByArea;
            var most = work.Target != null || !byArea ? planned : planned * 3 / 2 + 1;
            // Those drawn by hand can be tiny, and nothing should fall apart while drawing, so only what they take away counts.
            int Usual() => rips.Count(r => !r.Drawn);
            // By the number of rips, the area only matters once there is hardly anything left to rip.
            bool Gone() => Usual() >= most || garment.Remaining <= (byArea ? destroyedAt : 0.03f);

            var closed = rips.RemoveAll(work.Close.Contains);
            garment.SetRips(rips);
            var remove = work.Target is { } t ? Math.Max(0, rips.Count + work.Own.Count - t) : work.Heal;
            var add = work.Target is { } u ? Math.Max(0, u - rips.Count - work.Own.Count) : work.Add.Count;
            if (remove > 0 || closed > 0)
            {
                if (remove > 0)
                {
                    rips.RemoveRange(rips.Count - Math.Min(remove, rips.Count), Math.Min(remove, rips.Count));
                    garment.SetRips(rips);
                }
                // A destroyed piece comes back with the last rips that used it up.
                while (work.Target == null && rips.Count > 0 && Gone())
                {
                    rips.RemoveAt(rips.Count - 1);
                    garment.SetRips(rips);
                }
            }
            var gone = work.OnlyRefit ? work.Before?.Destroyed ?? slot.Destroyed : rips.Count > 0 && Gone();
            foreach (var own in work.Own)
            {
                if (gone)
                    break;
                rips.Add(own);
                garment.SetRips(rips);
                gone = Gone();
            }
            for (var i = 0; i < add && !gone; ++i)
            {
                if (garment.NextRip(rng, Usual(), planned, destroyedAt, profile.SizeFactor,
                        (i < work.Add.Count ? work.Add[i] : null) ?? mix.Pick(rng)) is { } rip)
                {
                    rips.Add(rip);
                    garment.SetRips(rips);
                    gone = Gone();
                }
                else
                {
                    gone = true;
                }
            }

            if (rips.Count == 0 && (with == 0 || index is 2 or 4))
                return new Result(index, slot, garment, rips, null, false, 1, watch.ElapsedMilliseconds, null, with, files);
            var model = gone ? null : garment.Model();
            gone |= model == null;
            model ??= garment.Shell();
            model ??= slot.Source!.Bodies.Count > 0 ? Bare(slot.Source) : garment.Nothing();
            File.WriteAllBytes(file, model);
            return new Result(index, slot, garment, rips, file, gone, gone ? 0 : garment.Remaining, watch.ElapsedMilliseconds, null, with, files);
        }
        catch (Exception e)
        {
            _log.Error(e, $"Tearing {Game.SlotNames[index]} failed");
            return new Result(index, slot, slot.Garment, slot.Rips, slot.File, slot.Destroyed, slot.Remaining, watch.ElapsedMilliseconds, e.Message, slot.TuckedWith);
        }
    }

    private void Finish(int generation, List<Result> results)
    {
        if (generation != _generation)
        {
            // Repaired or changed clothes in the meantime. The next clean up removes the unused files.
            return;
        }
        foreach (var r in results)
        {
            var old = r.Slot.File;
            (r.Slot.Garment, r.Slot.Rips, r.Slot.File, r.Slot.Destroyed, r.Slot.Remaining, r.Slot.BuildMs, r.Slot.Problem, r.Slot.TuckedWith)
                = (r.Garment, r.Rips, r.File, r.Destroyed, r.Remaining, r.Ms, r.Problem, r.TuckedWith);
            r.Slot.Restore = false;
            r.Slot.Files = r.Files ?? r.Slot.Files;
            if (r.Problem != null)
                LastError = $"{Game.SlotNames[r.Index]}: {r.Problem}";
            if (r.File != old)
                r.Slot.WaitFrames = 0;
            if (r.Destroyed)
                _seams.Forget(r.Index, r.Slot.Equipped);
            Changed?.Invoke(r.Index);
        }
        foreach (var p in Partners)
            if (results.Any(r => r.Problem != null && (r.Index == p.Under || r.Index == p.Over)))
                _apart.Add((Slots[p.Under].Equipped, Slots[p.Over].Equipped));
        Keep();
        Publish();
        // Right away, so that the next layer loads instead of nothing.
        foreach (var r in results.Where(r => r.Destroyed && Slots[r.Index] == r.Slot))
            Layers?.Fell(r.Index);
    }

    private void WatchReload(nint player)
    {
        // Penumbra needs a few frames to update before the game can pick up a new model.
        const int settle = 6, retry = 45, giveUp = 240;
        if (_reloadAll >= 0 && ++_reloadAll == settle)
        {
            _reloadAll = -1;
            for (var i = 0; i < 5; ++i)
                if (Slots[i].WaitFrames is < 0 or > settle)
                    Game.ReloadSlot(player, i);
        }
        for (var i = 0; i < 5; ++i)
        {
            var s = Slots[i];
            if (s.WaitFrames < 0)
                continue;
            var loaded = Game.LoadedModel(player, i).Replace('\\', '/');
            var good = s.File != null ? loaded.Contains(Path.GetFileName(s.File), StringComparison.OrdinalIgnoreCase)
                : !Store.Owns(loaded);
            if (good && s.WaitFrames > 0)
            {
                // Sync plugins look about a second after the change, which is too early for a model that loaded this late.
                if (s.WaitFrames > 40)
                    _game.Announce();
                s.Reload = $"shown after {s.WaitFrames} frames{(s.Reload.Length > 0 ? $" ({s.Reload})" : "")}";
                s.WaitFrames = -1;
                CleanUp();
                continue;
            }
            if (s.WaitFrames == 0)
                s.Reload = "";
            ++s.WaitFrames;
            if (s.WaitFrames is settle or retry)
            {
                s.Reload = s.WaitFrames == settle ? "slot reload" : "second slot reload";
                Game.ReloadSlot(player, i);
            }
            else if (s.WaitFrames >= giveUp)
            {
                if (_config.AllowRedraw && !_condition[ConditionFlag.InCombat])
                {
                    _game.Redraw();
                    s.Reload = "needed a full redraw";
                    s.WaitFrames = -1;
                }
                else
                {
                    s.Reload = "not shown yet, waiting for the fight to end";
                    s.WaitFrames = giveUp;
                }
            }
        }
    }

    private void CleanUp()
    {
        var used = Slots.Concat(_wardrobe.Values).SelectMany(s => (s.Files?.Values ?? Enumerable.Empty<string>()).Append(s.File)).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        Store.CleanUp(used);
    }

    private bool Reset(int i)
    {
        var had = Slots[i].File != null;
        Slots[i] = new Slot { Equipped = Slots[i].Equipped, WaitFrames = had ? 0 : -1 };
        return had;
    }

    public void RepairSlot(int i)
    {
        ++_generation;
        _wardrobe.Remove((i, Slots[i].Equipped, _race));
        _offset.Remove((i, Slots[i].Equipped));
        _seams.Repaired(i, Slots[i].Equipped);
        Keep();
        if (Reset(i))
            Publish();
        Changed?.Invoke(i);
        Layers?.Mended(i);
    }

    // ---- Layers ----

    /// <summary> Whether gear that looks like this is destroyed, worn or not. </summary>
    public bool IsGone(int slot, uint equipped)
        => Slots[slot].Equipped == equipped ? Slots[slot].Destroyed : _wardrobe.TryGetValue((slot, equipped, _race), out var s) && s.Destroyed;

    /// <summary> Forget the damage of some gear in a slot. </summary>
    public void Drop(int slot, IReadOnlySet<uint> looks)
    {
        foreach (var k in _wardrobe.Keys.Where(k => k.Slot == slot && looks.Contains(k.Equipped)).ToList())
            _wardrobe.Remove(k);
        foreach (var l in looks)
        {
            _offset.Remove((slot, l));
            _seams.Forget(slot, l);
        }
        Keep();
        if (!looks.Contains(Slots[slot].Equipped) || Slots[slot] is { File: null, Rips.Count: 0 })
            return;
        ++_generation;
        if (Reset(slot))
            Publish();
        Changed?.Invoke(slot);
    }

    /// <summary> Make a torn piece again, because the layer that shows through its holes has changed. </summary>
    public void Refit(int slot)
    {
        if (Slots[slot] is { Rips.Count: > 0 } s)
            s.Restore = true;
    }

    /// <summary> Load a piece anew, because other mods are on now. </summary>
    public void Renew(int slot)
    {
        ++_generation;
        if (Reset(slot))
            Publish();
        Changed?.Invoke(slot);
        if (_objects.LocalPlayer is { } me)
            Game.ReloadSlot(me.Address, slot);
    }

    /// <summary> What comes back next while a layer is showing. </summary>
    private (uint Equipped, ushort Race, int Level)? Lost(int slot) => Layers?.Lost(slot).Cast<(uint, ushort, int)?>().FirstOrDefault();

    /// <summary> How many pieces have to be made again until the gear itself is back. </summary>
    public int Ruins(int slot) => Ruin(slot) == null ? 0 : Math.Max(1, Layers?.Lost(slot).Count() ?? 1);

    /// <summary> The destroyed piece that can be made again: what was lost last while a layer is showing, or what is worn. </summary>
    public Slot? Ruin(int slot)
        => Lost(slot) is var (gear, race, _) ? _wardrobe.GetValueOrDefault((slot, gear, race)) is { Destroyed: true, Rips.Count: > 0 } top ? top : null
            : Slots[slot] is { Destroyed: true, Rips.Count: > 0 } s ? s : null;

    /// <summary> Bring back what was lost last. </summary>
    /// <param name="keep"> The rips it still has. </param>
    private void Revive(int slot, List<Rip> keep)
    {
        if (Lost(slot) is not var (gear, race, level))
            return;
        if (keep.Count == 0)
            _wardrobe.Remove((slot, gear, race));
        else
        {
            var old = _wardrobe[(slot, gear, race)];
            _wardrobe[(slot, gear, race)] = new Slot { Equipped = gear, Rips = keep, Covered = old.Covered, Item = old.Item, Condition = old.Condition, Restore = true };
        }
        Layers!.Climb(slot, level);
    }

    /// <summary> Durability counts for all layers together, so each one gets its share of it. </summary>
    private float Share(int slot, float durability)
        => Layers?.Depth(slot) is (var now, > 1 and var of) ? Math.Clamp(durability * of - (of - 1 - now), 0, 1) : durability;

    /// <summary> With durability, only repairing the item itself counts. </summary>
    private void AutoRepair()
    {
        if (!FollowsItems)
            Repair();
    }

    public void Repair()
    {
        ++_generation;
        _pending.Clear();
        _close.Clear();
        _offset.Clear();
        _seams.Repaired();
        Keep();
        _heal = 0;
        Batch.Flush();
        _wardrobe.Clear();
        _apart.Clear();
        var torn = false;
        for (var i = 0; i < 5; ++i)
            torn |= Reset(i);
        if (torn)
        {
            try { Publish(); }
            catch (Exception e) { Fail("Repairing failed", e); }
            for (var i = 0; i < 5; ++i)
                Changed?.Invoke(i);
        }
        for (var i = 0; i < 5; ++i)
            Layers?.Mended(i);
    }

    public string Report()
    {
        var p = _objects.LocalPlayer?.Address ?? 0;
        var lines = new List<string>
        {
            $"Clothing Damage {typeof(Destroyer).Assembly.GetName().Version}, Penumbra API {_game.PenumbraVersion()?.ToString() ?? "not found"}, Glamourer {(_game.GlamourerLoaded ? "loaded" : "not loaded")}, Moodles {(!_config.UseMoodles ? "off" : _moodles.Problem.Length > 0 ? _moodles.Problem : "on")}",
            $"Job {CurrentJobName} ({CurrentRole}), {Profile.Mode}, race c{_race:D4}, pending {_pending.Count}, saved up {Batch.Waiting}, busy {_job != null}, {(Progress.Length > 0 ? Progress.ToLowerInvariant() : "nothing to wait for")}, sanctuary {_sanctuary.Now.ToString().ToLowerInvariant()}, last error: {(LastError.Length > 0 ? LastError : "none")}",
        };
        lines.Add($"Sharing {(!_config.Share ? "off" : Store.Problem.Length > 0 ? $"failed: {Store.Problem}" : "on")}, sync plugins: {(_game.SyncPlugins is { Length: > 0 } n ? n : "none found")}, torn files: {string.Join(", ", Slots.Where(s => s.File != null).Select(s => $"{Path.GetFileName(s.File)} {(File.Exists(s.File) ? $"{new FileInfo(s.File!).Length / 1024} KB" : "missing")}"))}");
        for (var i = 0; i < 5; ++i)
        {
            var s = Slots[i];
            lines.Add($"{Game.SlotNames[i]}: e{Game.Equipped(p, i) & 0xFFFF:D4}, durability {(_worn[i] is { } w ? $"{w.Durability:P1}" : "?")}, {s.Rips.Count} rips{(s.Garment != null ? $" ({s.Garment.Vertices} vertices, merged {s.Garment.Merged}x)" : "")}, {Left(i):P0} left ({s.Remaining:P1} of the cloth), covers {((s.Covered ?? s.Garment?.Covered) is { } area ? $"{area:F2} m2, {Profile.Rips(area)} to destroy" : "?")}, strength {Strength(i):P0}{(s.Destroyed ? ", destroyed" : "")}{(s.TuckedWith != 0 ? ", fitted together" : "")}, built in {s.BuildMs} ms, {(s.Reload.Length > 0 ? s.Reload : "no reload yet")}{(s.Garment != null ? $", squeeze {s.Garment.Squeeze * 1000:F1} mm" : "")}{(s.Problem != null ? $", problem: {s.Problem}" : "")}");
            if (s.Source != null)
                lines.Add($"    {s.Source.GamePath} | {Path.GetFileName(s.Source.ActualPath)} | bodies: {string.Join(", ", s.Source.Bodies.Select(b => $"{Path.GetFileName(b.Path)} (c{b.Race:D4})"))} | hidden: {(s.Source.Hidden.Count == 0 ? "none" : string.Join(", ", s.Source.Hidden.Select(h => $"{Path.GetFileName(h.Model.Path)} (c{h.Model.Race:D4}) [{string.Join(" ", h.Attributes)}]")))}");
            if (s.Garment != null)
                lines.Add($"    {s.Garment.Parts}");
            if (s.Source?.Under is { } u)
                lines.Add($"    layer beneath: {Path.GetFileName(u.Path)} (c{u.Race:D4}), {u.Materials.Count} materials{(u.Lost.Length > 0 ? $", not found: {u.Lost}" : "")}, without [{string.Join(" ", u.Hidden)}]");
        }
        if (_config.UseLayers && Layers != null)
            lines.Add(Layers.Report());
        return string.Join("\n", lines);
    }

    public void Dispose()
    {
        _framework.Update -= Tick;
        _client.TerritoryChanged -= ZoneChanged;
        _client.Logout -= LoggedOut;
        _stop.Cancel();
        if (_who != 0)
            Save(true);
        _moodles.Hide();
        Store.Dispose();
        if (Slots.All(s => s.File == null))
            return;
        try
        {
            _game.Remove();
            _game.Redraw();
        }
        catch (Exception e)
        {
            _log.Warning(e, "Could not restore the gear while unloading");
        }
    }
}
