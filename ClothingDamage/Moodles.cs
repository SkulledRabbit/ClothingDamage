using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using StatusInfo = (int Version, System.Guid Id, int Icon, string Title, string Description, string Effect, long ExpireTicks, int Type, int Stacks,
    int StackSteps, uint Modifiers, System.Guid Chained, int ChainTrigger, string Applier, string Dispeller, bool Permanent);

namespace ClothingDamage;

/// <summary> Shows statuses through Moodles that follow how torn the gear is, one for each thing followed. Framework thread only. </summary>
public sealed class Moodles(IDalamudPluginInterface pi, IObjectTable objects, IPluginLog log)
{
    private readonly Dictionary<Follows, Statuses.Shown> _shown = [];
    private readonly HashSet<Follows> _unconfirmed = [];
    private int _checkIn = -1;

    // Moodles replaces a status that has the same ID, so each one needs its own.
    private static Guid Id(Follows f) => new($"6f0b7c1e-3d5a-4c55-9d0c-7e1f6a2b9c{0x41 + (int)f:x2}");

    public bool Loaded => pi.InstalledPlugins.Any(p => p is { InternalName: "Moodles", IsLoaded: true });

    /// <summary> Why a status isn't showing, or empty. </summary>
    public string Problem { get; private set; } = "";

    /// <summary> Show exactly these. </summary>
    public void Show(IReadOnlyDictionary<Follows, Statuses.Shown> wanted)
    {
        Remove(_shown.Keys.Where(f => !wanted.ContainsKey(f)).ToList());
        var changed = wanted.Where(w => !_shown.TryGetValue(w.Key, out var now) || now != w.Value).ToList();
        if (changed.Count == 0 || objects.LocalPlayer is not { } me)
            return;
        if (!Loaded)
        {
            Problem = "Moodles isn't running.";
            return;
        }
        try
        {
            var name = $"{me.Name.TextValue}@{me.HomeWorld.Value.Name}";
            var version = Version();
            foreach (var (follows, s) in changed.OrderBy(c => c.Key))
            {
                StatusInfo info = (version, Id(follows), (int)s.Icon, s.Title, s.Text, "", -1, 1, 1, 0, 0, Guid.Empty, 0, name, "", false);
                pi.GetIpcSubscriber<StatusInfo, nint, object?>("Moodles.AddOrUpdateMoodleByDataByPtrV2").InvokeAction(info, me.Address);
                _shown[follows] = s;
                _unconfirmed.Add(follows);
            }
            _checkIn = 30;
        }
        catch (Exception e)
        {
            Problem = $"Moodles didn't accept the status: {e.Message}";
            log.Warning(e, "Moodles call failed");
        }
    }

    private int Version()
        => pi.GetIpcSubscriber<int>("Moodles.Version").InvokeFunc();

    /// <summary> Moodles turns requests down silently, so look whether the statuses arrived. </summary>
    public void Tick()
    {
        if (_checkIn < 0 || --_checkIn >= 0 || _unconfirmed.Count == 0 || objects.LocalPlayer is not { } me)
            return;
        try
        {
            var there = pi.GetIpcSubscriber<nint, List<StatusInfo>>("Moodles.GetStatusManagerInfoByPtrV2").InvokeFunc(me.Address).Select(s => s.Id).ToHashSet();
            // Only the ones just sent. Others may have been clicked off on purpose.
            var missing = _unconfirmed.Where(f => _shown.ContainsKey(f) && !there.Contains(Id(f))).ToList();
            _unconfirmed.Clear();
            Problem = missing.Count == 0 ? "" : "Moodles blocked the status. In Moodles' settings, turn on \"Allow other plugins apply Moodles\" and "
              + "\"Allow applying moodles from party members\". If it's still blocked, it also needs \"from everyone\".";
            foreach (var f in missing)
                _shown.Remove(f);
        }
        catch (Exception e)
        {
            log.Verbose($"Could not check Moodles: {e.Message}");
        }
    }

    public void Hide() => Remove(_shown.Keys.ToList());

    private void Remove(List<Follows> which)
    {
        if (which.Count == 0)
            return;
        foreach (var f in which)
        {
            _shown.Remove(f);
            _unconfirmed.Remove(f);
        }
        if (!Loaded || objects.LocalPlayer is not { } me)
            return;
        try { pi.GetIpcSubscriber<List<Guid>, nint, object?>("Moodles.RemoveMoodlesByPtrV2").InvokeAction(which.Select(Id).ToList(), me.Address); }
        catch (Exception e) { log.Warning(e, "Could not remove the Moodles status"); }
    }

    /// <summary> Zone changes and logins can drop statuses, so send them again next time. </summary>
    public void Forget()
    {
        _shown.Clear();
        _unconfirmed.Clear();
    }
}
