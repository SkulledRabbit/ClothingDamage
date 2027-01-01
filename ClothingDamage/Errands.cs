using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Game.DutyState;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using Lumina.Excel.Sheets;
using ClothingDamage.Core;
using Action = System.Action;
using Quest = ClothingDamage.Core.Quest;

namespace ClothingDamage;

/// <summary> Keeps the player's thread, and watches for the things that earn more. Only reads from the game. </summary>
public sealed class Errands : IDisposable
{
    public const int Most = 999;

    private readonly Config _config;
    private readonly Destroyer _destroyer;
    private readonly IFramework _framework;
    private readonly IObjectTable _objects;
    private readonly IClientState _client;
    private readonly IDutyState _duty;
    private readonly IFateTable _fates;
    private readonly IAetheryteList _aetherytes;
    private readonly IDataManager _data;
    private readonly IGameGui _gui;
    private readonly IChatGui _chat;
    private readonly IPluginLog _log;
    private readonly Action _save;
    private readonly Random _rng = new();
    private readonly Func<(Sanctuary Now, bool Home)> _place = () => (Game.InSanctuary, Game.AtHome);
    private readonly HashSet<uint> _fighting = [];
    private readonly HashSet<ushort> _inFate = [];
    private List<Spot>? _spots;
    private int _frame;
    private bool _failed;

    public Errands(Config config, Destroyer destroyer, IFramework framework, IObjectTable objects, IClientState client, IDutyState duty, IFateTable fates,
        IAetheryteList aetherytes, IDataManager data, IGameGui gui, IChatGui chat, IPluginLog log, Action save)
    {
        (_config, _destroyer, _framework, _objects, _client, _duty, _fates) = (config, destroyer, framework, objects, client, duty, fates);
        (_aetherytes, _data, _gui, _chat, _log, _save) = (aetherytes, data, gui, chat, log, save);
        framework.Update += Tick;
        duty.DutyCompleted += DutyCompleted;
        destroyer.ItemRepaired += Refill;
    }

    private bool On => _config is { Sewing: true, NeedThread: true };

    // ---- Using it ----

    public bool Threaded(Rip rip) => !On || rip.Threaded;
    public bool CanSew(Rip rip) => Threaded(rip) || _config.Thread > 0;

    /// <summary> Use a spool for this rip, or for everything torn on the piece right now. </summary>
    public bool Use(int slot, Rip rip)
    {
        if (Threaded(rip))
            return true;
        if (_config.Thread <= 0)
            return false;
        --_config.Thread;
        // Remembered, so that stopping halfway doesn't cost another one.
        rip.Threaded = true;
        if (!_config.ThreadPerRip)
            _destroyer.Slots[slot].Rips.ForEach(r => r.Threaded = true);
        _destroyer.Keep();
        _save();
        return true;
    }

    // Making a piece again is paid for once, however often it's tried.
    public bool Cut(int slot) => !On || _config.RemakeThread <= 0 || _destroyer.Slots[slot].Rips is { Count: > 0 } all && all.All(r => r.Cut);
    public bool CanRemake(int slot) => Cut(slot) || _config.Thread >= _config.RemakeThread;

    public void UseForRemake(int slot)
    {
        if (Cut(slot) || _config.Thread < _config.RemakeThread)
            return;
        _config.Thread -= _config.RemakeThread;
        // What is still open afterwards can be sewn with what is left over.
        _destroyer.Slots[slot].Rips.ForEach(r => r.Cut = r.Threaded = true);
        _destroyer.Keep();
        _save();
    }

    /// <summary> It went so badly that the cloth can't be used again. </summary>
    public void Spoil(int slot)
    {
        _destroyer.Slots[slot].Rips.ForEach(r => r.Cut = false);
        _destroyer.Keep();
    }

    /// <summary> Why gear can't be made again right now, or null if it can. </summary>
    public string? WhyNotRemake()
        => _place() is var (now, home) ? RemakeRules.Why(_config.RemakePlace, now, home, _config.RemakeNotFighting && _destroyer.Fighting, _config.RemakeNotInDuty && _destroyer.InDuty,
            _config.LastRemake + TimeSpan.FromMinutes(_config.RemakeWait) - DateTime.UtcNow) : null;

    public void Remade()
    {
        _config.LastRemake = DateTime.UtcNow;
        _save();
    }

    public void Give(int amount)
    {
        _config.Thread = Math.Clamp(_config.Thread + amount, 0, Most);
        _save();
    }

    /// <summary> Paying for a repair fills the thread up, but never takes any away. </summary>
    private void Refill()
    {
        if (!On || _config.Thread >= _config.ThreadRefill)
            return;
        _config.Thread = _config.ThreadRefill;
        _save();
        _chat.Print($"Clothing Damage: your gear was repaired, and you have {Spools(_config.Thread)} again.");
    }

    public static string Spools(int n) => n == 1 ? "1 thread" : $"{n} threads";

    // ---- Quests ----

    public int RewardOf(Quest q) => q.Reward * Math.Clamp(_config.ThreadReward, 1, 10);

    private List<QuestKind> Kinds()
    {
        var level = _objects.LocalPlayer?.Level ?? 0;
        List<QuestKind> r = [];
        if (_config.QuestDuties && level >= 16)
            r.Add(QuestKind.Dungeon);
        if (_config.QuestDuties && level >= 50)
            r.Add(QuestKind.Trial);
        if (_config.QuestPlaces)
            r.Add(QuestKind.Place);
        if (_config.QuestEnemies)
            r.Add(QuestKind.Enemies);
        if (_config.QuestFates)
            r.Add(QuestKind.Fate);
        return r;
    }

    /// <summary> Fill empty places, and drop quests of a kind that was turned off. </summary>
    public void Fill(QuestKind? not = null)
    {
        if (_objects.LocalPlayer == null)
            return;
        var kinds = Kinds();
        var changed = _config.Quests.RemoveAll(q => !kinds.Contains(q.Kind) && !(q.Kind is QuestKind.Dungeon or QuestKind.Trial && _config.QuestDuties) || q is { Kind: QuestKind.Place, Spot: null }) > 0;
        while (_config.Quests.Count < QuestBoard.Size && QuestBoard.Make(_rng, kinds, _config.Quests, AnySpot, not) is { } q)
        {
            _config.Quests.Add(q);
            changed = true;
        }
        if (changed)
            _save();
    }

    /// <summary> Get another quest for this one. Costs nothing if there is no other to get. </summary>
    public void Swap(Quest q)
    {
        _config.Swaps.Refresh(DateTime.UtcNow);
        var at = _config.Quests.IndexOf(q);
        if (at < 0 || _config.Swaps.Left <= 0)
            return;
        var others = _config.Quests.Where(o => o != q).ToList();
        if (QuestBoard.Make(_rng, Kinds(), others, AnySpot, q.Kind) is not { } other || other.Kind == q.Kind && (q.Kind is not QuestKind.Place || other.Spot == q.Spot))
            return;
        _config.Quests[at] = other;
        --_config.Swaps.Left;
        _save();
    }

    public void ShowOnMap(Quest q)
    {
        if (q.Spot is { } s)
            _gui.OpenMapWithMapLink(s.Territory, s.Map, new System.Numerics.Vector3(s.X, s.Y, s.Z));
    }

    /// <summary> A place from the game's sightseeing log, in a zone this character can teleport to. </summary>
    private Spot? AnySpot()
    {
        try
        {
            _spots ??= _data.GetExcelSheet<Adventure>().Where(a => a.Level.IsValid && !a.Name.IsEmpty).Select(a =>
            {
                var l = a.Level.Value;
                return new Spot(a.Name.ExtractText(), a.PlaceName.ValueNullable?.Name.ExtractText() ?? "", l.Territory.RowId, l.Map.RowId, l.X, l.Y, l.Z);
            }).Where(s => s is { Territory: > 0, Zone.Length: > 0 }).ToList();
            var known = _aetherytes.Select(a => a.TerritoryId).ToHashSet();
            var open = _spots.Where(s => known.Contains(s.Territory) && s.Territory != _client.TerritoryType).ToList();
            return open.Count == 0 ? null : open[_rng.Next(open.Count)];
        }
        catch (Exception e)
        {
            _log.Warning(e, "Could not look for places to visit");
            _spots ??= [];
            return null;
        }
    }

    private void Progress(QuestKind kind, int by = 1)
    {
        foreach (var q in _config.Quests.Where(q => q.Kind == kind).ToList())
            Progress(q, by);
    }

    private void Progress(Quest q, int by)
    {
        q.Done = Math.Min(q.Goal, q.Done + by);
        if (!q.Finished)
        {
            _save();
            return;
        }
        _config.Quests.Remove(q);
        _config.Swaps.Finished();
        Give(RewardOf(q));
        _chat.Print($"Clothing Damage: {q.Text}: done! You got {Spools(RewardOf(q))} and now have {_config.Thread}.");
        Fill(q.Kind);
    }

    private void DutyCompleted(IDutyStateEventArgs args)
    {
        if (!On)
            return;
        // Dungeons and variant dungeons, then trials, raids, ultimates and chaotic raids.
        switch (args.ContentFinderCondition.ValueNullable?.ContentType.RowId)
        {
            case 2 or 30:           Progress(QuestKind.Dungeon); break;
            case 4 or 5 or 28 or 37: Progress(QuestKind.Trial); break;
        }
    }

    private void Tick(IFramework _)
    {
        if (++_frame % 15 != 0 || !On || _objects.LocalPlayer is not { } me)
            return;
        try
        {
            if (_frame % 300 == 0)
            {
                Fill();
                if (_config.Swaps.Refresh(DateTime.UtcNow))
                    _save();
            }
            foreach (var q in _config.Quests.Where(q => q.Kind is QuestKind.Place && q.Reached(_client.TerritoryType, me.Position)).ToList())
                Progress(q, 1);
            WatchEnemies();
            WatchFates(me);
            _failed = false;
        }
        catch (Exception e)
        {
            // Once is enough. This runs several times a second.
            if (!_failed)
                _log.Warning(e, "Could not check the quests");
            _failed = true;
        }
    }

    private unsafe void WatchEnemies()
    {
        if (_config.Quests.All(q => q.Kind is not QuestKind.Enemies))
        {
            _fighting.Clear();
            return;
        }
        // Everything that is or was fighting you, until it dies or is gone.
        var hater = UIState.Instance()->Hater;
        for (var i = 0; i < Math.Min(hater.HaterCount, hater.Haters.Length); ++i)
            _fighting.Add(hater.Haters[i].EntityId);
        var dead = 0;
        foreach (var id in _fighting.ToArray())
        {
            var it = _objects.SearchByEntityId(id);
            if (it is IBattleNpc { IsDead: false })
                continue;
            _fighting.Remove(id);
            if (it is IBattleNpc)
                ++dead;
        }
        if (dead > 0)
            Progress(QuestKind.Enemies, dead);
    }

    private void WatchFates(IGameObject me)
    {
        if (_config.Quests.All(q => q.Kind is not QuestKind.Fate))
        {
            _inFate.Clear();
            return;
        }
        foreach (var f in _fates)
        {
            if (f == null)
                continue;
            if (f.Progress < 100)
            {
                // Has to be joined while it's still going.
                if (System.Numerics.Vector3.Distance(f.Position, me.Position) <= f.Radius)
                    _inFate.Add(f.FateId);
            }
            else if (_inFate.Remove(f.FateId) && System.Numerics.Vector3.Distance(f.Position, me.Position) <= f.Radius + 30)
            {
                Progress(QuestKind.Fate);
            }
        }
    }

    public void Dispose()
    {
        _framework.Update -= Tick;
        _duty.DutyCompleted -= DutyCompleted;
        _destroyer.ItemRepaired -= Refill;
    }
}
