using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using StatusInfo = (int Version, System.Guid Id, int Icon, string Title, string Description, string Effect, long ExpireTicks, int Type, int Stacks,
    int StackSteps, uint Modifiers, System.Guid Chained, int ChainTrigger, string Applier, string Dispeller, bool Permanent);

namespace ClothingDamage;

/// <summary> Shows one status through Moodles that follows how torn the gear is. Framework thread only. </summary>
public sealed class Moodles(IDalamudPluginInterface pi, IObjectTable objects, IPluginLog log)
{
    private static readonly Guid Id = new("6f0b7c1e-3d5a-4c55-9d0c-7e1f6a2b9c41");
    private (uint, string, string)? _shown;
    private int _checkIn = -1;

    public bool Loaded => pi.InstalledPlugins.Any(p => p is { InternalName: "Moodles", IsLoaded: true });

    /// <summary> Why the status isn't showing, or empty. </summary>
    public string Problem { get; private set; } = "";

    public void Show(uint icon, string title, string text)
    {
        if (_shown == (icon, title, text) || objects.LocalPlayer is not { } me)
            return;
        if (!Loaded)
        {
            Problem = "Moodles isn't running.";
            return;
        }
        try
        {
            var name = $"{me.Name.TextValue}@{me.HomeWorld.Value.Name}";
            StatusInfo info = (2, Id, (int)icon, title, text, "", -1, 1, 1, 0, 0, Guid.Empty, 0, name, "", false);
            info.Version = Version();
            pi.GetIpcSubscriber<StatusInfo, nint, object?>("Moodles.AddOrUpdateMoodleByDataByPtrV2").InvokeAction(info, me.Address);
            _shown = (icon, title, text);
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

    /// <summary> Moodles turns requests down silently, so look whether the status arrived. </summary>
    public void Tick()
    {
        if (_checkIn < 0 || --_checkIn >= 0 || _shown == null || objects.LocalPlayer is not { } me)
            return;
        try
        {
            var list = pi.GetIpcSubscriber<nint, List<StatusInfo>>("Moodles.GetStatusManagerInfoByPtrV2").InvokeFunc(me.Address);
            Problem = list.Any(s => s.Id == Id) ? "" : "Moodles blocked the status. In Moodles' settings, turn on \"Allow other plugins apply Moodles\" and "
              + "\"Allow applying moodles from party members\". If it's still blocked, it also needs \"from everyone\".";
            if (Problem.Length > 0)
                _shown = null;
        }
        catch (Exception e)
        {
            log.Verbose($"Could not check Moodles: {e.Message}");
        }
    }

    public void Hide()
    {
        if (_shown == null)
            return;
        _shown = null;
        _checkIn = -1;
        if (!Loaded || objects.LocalPlayer is not { } me)
            return;
        try { pi.GetIpcSubscriber<List<Guid>, nint, object?>("Moodles.RemoveMoodlesByPtrV2").InvokeAction([Id], me.Address); }
        catch (Exception e) { log.Warning(e, "Could not remove the Moodles status"); }
    }

    /// <summary> Zone changes and logins can drop the status, so send it again next time. </summary>
    public void Forget() => _shown = null;
}
