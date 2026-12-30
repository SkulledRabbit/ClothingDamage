using System.Numerics;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using ClothingDamage.Core;

namespace ClothingDamage;

/// <summary>
/// What other plugins can ask for. Slots are 0 to 4 for head, body, hands, legs and feet. Everything only uses types that
/// come with .NET, so nothing has to be referenced. The README describes each one.
/// </summary>
public sealed class Ipc : IDisposable
{
    public const int Major = 1, Minor = 1;
    private const string Name = "ClothingDamage.";
    private const int MostAtOnce = 20, MostPoints = 200;

    private readonly Config _config;
    private readonly Destroyer _destroyer;
    private readonly IFramework _framework;
    private readonly IPluginLog _log;
    private readonly Random _rng = new();
    private readonly List<Action> _undo = [];
    private readonly Action<int> _tell;

    public Ipc(IDalamudPluginInterface pi, Config config, Destroyer destroyer, Errands errands, IFramework framework, IPluginLog log)
    {
        (_config, _destroyer, _framework, _log) = (config, destroyer, framework, log);

        var version = pi.GetIpcProvider<(int Major, int Minor)>(Name + "ApiVersion");
        version.RegisterFunc(() => (Major, Minor));
        _undo.Add(version.UnregisterFunc);

        var allowed = pi.GetIpcProvider<bool>(Name + "IsAllowed");
        allowed.RegisterFunc(() => _config.AllowPlugins);
        _undo.Add(allowed.UnregisterFunc);

        var state = pi.GetIpcProvider<int, (bool Worn, int Rips, float Left, bool Destroyed, float Strength)>(Name + "GetPiece");
        state.RegisterFunc(slot => Slot(slot) is { } s ? ((s.Equipped & 0xFFFF) != 0, s.Rips.Count, s.Destroyed ? 0 : s.Remaining, s.Destroyed, destroyer.Strength(slot)) : (false, 0, 1, false, 1));
        _undo.Add(state.UnregisterFunc);

        var rips = pi.GetIpcProvider<int, List<List<(Vector3 Point, Vector3 Normal, float Radius)>>>(Name + "GetRips");
        rips.RegisterFunc(slot => Slot(slot) is { } s ? s.Rips.Select(r => r.More.Prepend(r.Path).SelectMany(c => c).ToList()).ToList() : []);
        _undo.Add(rips.UnregisterFunc);

        var add = pi.GetIpcProvider<int, int, int, bool>(Name + "AddRips");
        add.RegisterFunc((slot, count, style) => Allowed(slot, -1) && count > 0 && style is >= -1 and <= 2
         && Do(() => destroyer.AddRips(Math.Min(count, MostAtOnce), slot < 0 ? null : slot, style < 0 ? null : (RipStyle)style, true)));
        _undo.Add(add.UnregisterFunc);

        var draw = pi.GetIpcProvider<int, List<List<(Vector3 Point, Vector3 Normal, float Radius)>>, float, bool>(Name + "AddRip");
        draw.RegisterFunc((slot, cuts, rough) =>
        {
            if (!Allowed(slot) || Rip(cuts, rough) is not { } rip)
                return false;
            return Do(() => destroyer.AddRip(slot, rip));
        });
        _undo.Add(draw.UnregisterFunc);

        var mend = pi.GetIpcProvider<int, int, bool>(Name + "MendRips");
        mend.RegisterFunc((slot, count) => Allowed(slot, -1) && count > 0 && Do(() => destroyer.CloseRandom(count, slot < 0 ? null : slot)));
        _undo.Add(mend.UnregisterFunc);

        var sew = pi.GetIpcProvider<int, int, float, bool>(Name + "SewRip");
        sew.RegisterFunc((slot, index, bonus) =>
        {
            // Look the rip up now, because the numbers shift when one is closed.
            if (!Allowed(slot) || !float.IsFinite(bonus) || Slot(slot)!.Rips is var all && (index < 0 || index >= all.Count))
                return false;
            var rip = Slot(slot)!.Rips.ElementAtOrDefault(index);
            return rip != null && Do(() => destroyer.Sew(slot, rip, bonus));
        });
        _undo.Add(sew.UnregisterFunc);

        var repair = pi.GetIpcProvider<int, bool>(Name + "Repair");
        repair.RegisterFunc(slot => Allowed(slot, -1) && Do(() =>
        {
            if (slot < 0)
                destroyer.Repair();
            else
                destroyer.RepairSlot(slot);
        }));
        _undo.Add(repair.UnregisterFunc);

        var thread = pi.GetIpcProvider<int>(Name + "GetThread");
        thread.RegisterFunc(() => config.Thread);
        _undo.Add(thread.UnregisterFunc);

        var give = pi.GetIpcProvider<int, bool>(Name + "AddThread");
        give.RegisterFunc(amount => _config.AllowPlugins && Do(() => errands.Give(Math.Clamp(amount, -Errands.Most, Errands.Most))));
        _undo.Add(give.UnregisterFunc);

        var changed = pi.GetIpcProvider<int, object?>(Name + "Changed");
        _tell = slot =>
        {
            try { changed.SendMessage(slot); }
            catch (Exception e) { log.Verbose($"A plugin failed to handle a change: {e.Message}"); }
        };
        destroyer.Changed += _tell;
    }

    private Destroyer.Slot? Slot(int slot) => slot is >= 0 and < 5 ? _destroyer.Slots[slot] : null;

    private bool Allowed(int slot, int least = 0) => _config.AllowPlugins && slot >= least && slot < 5;

    /// <summary> Other plugins may call from any thread. </summary>
    private bool Do(Action what)
    {
        _framework.RunOnFrameworkThread(() =>
        {
            try { what(); }
            catch (Exception e) { _log.Warning(e, "A request from another plugin failed"); }
        });
        return true;
    }

    private Rip? Rip(List<List<(Vector3 Point, Vector3 Normal, float Radius)>>? cuts, float rough)
    {
        static bool Fine(Vector3 v) => float.IsFinite(v.X + v.Y + v.Z) && v.LengthSquared() < 100;
        if (cuts == null || cuts.Sum(c => c?.Count ?? 0) > MostPoints || !float.IsFinite(rough))
            return null;
        var good = cuts.Select(c => (c ?? []).Where(p => Fine(p.Point) && Fine(p.Normal) && p.Normal.LengthSquared() > 1e-6f && float.IsFinite(p.Radius) && p.Radius > 0)
            .Select(p => (p.Point, Vector3.Normalize(p.Normal), Math.Clamp(p.Radius, 0.001f, 0.2f))).ToList()).Where(c => c.Count > 0).ToList();
        if (good.Count == 0)
            return null;
        var widest = good.SelectMany(c => c).Max(p => p.Item3);
        return new Rip
        {
            Path = good[0], More = good.Skip(1).ToList(), Rough = 0.8f * Math.Clamp(rough, 0, 1), Seed = _rng.Next(1, 100000), Drawn = true,
            Depth = MathF.Max(0.04f, widest * 0.6f), Detail = Math.Clamp(widest * 0.45f, 0.005f, 0.02f),
        };
    }

    public void Dispose()
    {
        _destroyer.Changed -= _tell;
        foreach (var u in _undo)
            u();
    }
}
