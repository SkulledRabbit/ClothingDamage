using Dalamud.Interface;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Command;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using ClothingDamage.Core;

namespace ClothingDamage;

public sealed class Plugin : IDalamudPlugin
{
    private const string Command = "/clothingdamage";

    [PluginService] internal static IDalamudPluginInterface Interface { get; private set; } = null!;
    [PluginService] internal static ICommandManager Commands { get; private set; } = null!;
    [PluginService] internal static IFramework Framework { get; private set; } = null!;
    [PluginService] internal static IObjectTable Objects { get; private set; } = null!;
    [PluginService] internal static IClientState Client { get; private set; } = null!;
    [PluginService] internal static ICondition Condition { get; private set; } = null!;
    [PluginService] internal static IDataManager Data { get; private set; } = null!;
    [PluginService] internal static IChatGui Chat { get; private set; } = null!;
    [PluginService] internal static IDutyState Duty { get; private set; } = null!;
    [PluginService] internal static IFateTable Fates { get; private set; } = null!;
    [PluginService] internal static IAetheryteList Aetherytes { get; private set; } = null!;
    [PluginService] internal static IGameGui Gui { get; private set; } = null!;
    [PluginService] internal static IDtrBar Bar { get; private set; } = null!;
    [PluginService] internal static ITextureProvider Textures { get; private set; } = null!;
    [PluginService] internal static IPlayerState Player { get; private set; } = null!;
    [PluginService] internal static IKeyState Keys { get; private set; } = null!;
    [PluginService] internal static IPluginLog Log { get; private set; } = null!;

    private readonly WindowSystem _windows = new("ClothingDamage");
    private readonly Destroyer _destroyer;
    private readonly SettingsWindow _settings;
    private readonly Figure _figure;
    private readonly Ipc _ipc;
    private readonly Errands _errands;
    private readonly InfoBar _bar;
    private readonly Pedal _pedal;
    private readonly RepairButton _repair;

    public Plugin()
    {
        var config = Interface.GetPluginConfig() as Config ?? Config.FromOldName(Interface.ConfigFile) ?? new Config();
        config.Fill();
        var game = new Game(Interface, Objects, Data, Log);
        _destroyer = new Destroyer(config, game, new Moodles(Interface, Objects, Log), Framework, Objects, Client, Condition, Log, Interface.GetPluginConfigDirectory(), () => Player.ContentId);
        _errands = new Errands(config, _destroyer, Framework, Objects, Client, Duty, Fates, Aetherytes, Data, Gui, Chat, Log, () => Interface.SavePluginConfig(config));
        _ipc = new Ipc(Interface, config, _destroyer, _errands, Framework, Log);
        _figure = new Figure(_destroyer, (w, h, p) => Textures.CreateFromRaw(RawImageSpecification.Rgba32(w, h), p, "Clothing Damage picture"), Log);
        var dresser = new Dresser(Interface, Objects, Data, Log);
        _destroyer.Layers = new Layers(config, _destroyer, dresser, Log);
        var layers = new LayersTab(config, _destroyer.Layers, dresser, Data, Textures, () => Interface.SavePluginConfig(config));
        _settings = new SettingsWindow(config, _destroyer, _errands, _figure, game, Data, Textures, () => Interface.SavePluginConfig(config), _pedal = new Pedal(Keys, Framework), layers);
        _windows.AddWindow(_settings);
        Style.Icons = () => UiBuilder.IconFont;
        _bar = new InfoBar(config, _destroyer, Bar, Framework, Client, Log, () => Gui.GetAddonByName("_DTR") is { IsNull: false } d && d.Scale > 0 ? d.Scale : 1,
            _settings.Toggle, _settings.OpenStatus);
        Interface.UiBuilder.Draw += _windows.Draw;
        _repair = new RepairButton(config, _destroyer, () => Gui.GetAddonByName("Repair") is { IsNull: false, IsReady: true, IsVisible: true } r
            ? (ImGui.GetMainViewport().Pos + r.Position, r.ScaledSize) : null, Game.Full);
        Interface.UiBuilder.Draw += _bar.Draw;
        Interface.UiBuilder.Draw += _repair.Draw;
        Interface.UiBuilder.OpenConfigUi += _settings.Toggle;
        Interface.UiBuilder.OpenMainUi += _settings.Toggle;
        Commands.AddHandler(Command, new CommandInfo(OnCommand)
        {
            HelpMessage = "Open settings. Also: rip, claw, slash or hole [head|body|hands|legs|feet] [count], repair, report",
        });
    }

    private void OnCommand(string _, string args)
    {
        var a = args.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        switch (a.FirstOrDefault())
        {
            case "rip" or "claw" or "hole" or "slash":
                var slot = Array.FindIndex(Game.SlotNames, n => a.Contains(n.ToLowerInvariant()));
                var count = a.Select(x => int.TryParse(x, out var n) ? n : 0).Max();
                _destroyer.AddRips(Math.Clamp(count, 1, 20), slot >= 0 ? slot : null, a[0] switch { "claw" => RipStyle.Claw, "hole" => RipStyle.Hole, "slash" => RipStyle.Slash, _ => null }, true);
                break;
            case "repair":
                _destroyer.Repair();
                break;
            case "report":
                Log.Information(_destroyer.Report());
                Chat.Print("Clothing Damage: the report is in /xllog.");
                break;
            default:
                _settings.Toggle();
                break;
        }
    }

    public void Dispose()
    {
        Commands.RemoveHandler(Command);
        Interface.UiBuilder.Draw -= _windows.Draw;
        Interface.UiBuilder.Draw -= _bar.Draw;
        Interface.UiBuilder.Draw -= _repair.Draw;
        _bar.Dispose();
        Interface.UiBuilder.OpenConfigUi -= _settings.Toggle;
        Interface.UiBuilder.OpenMainUi -= _settings.Toggle;
        _windows.RemoveAllWindows();
        _pedal.Dispose();
        _ipc.Dispose();
        _errands.Dispose();
        _figure.Dispose();
        _destroyer.Layers?.Stop();
        _destroyer.Dispose();
    }
}
