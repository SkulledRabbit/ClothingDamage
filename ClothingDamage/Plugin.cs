using Dalamud.Game.Command;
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
    [PluginService] internal static ITextureProvider Textures { get; private set; } = null!;
    [PluginService] internal static IPluginLog Log { get; private set; } = null!;

    private readonly WindowSystem _windows = new("ClothingDamage");
    private readonly Destroyer _destroyer;
    private readonly SettingsWindow _settings;

    public Plugin()
    {
        var config = Interface.GetPluginConfig() as Config ?? Config.FromOldName(Interface.ConfigFile) ?? new Config();
        config.Fill();
        // Only full jobs, not the classes they grow out of, but crafters and gatherers have no job stone.
        config.DropRoles(Data.GetExcelSheet<Lumina.Excel.Sheets.ClassJob>().Where(j => j.RowId > 0 && j.Abbreviation.ToString().Length > 0)
            .Select(j => (j.RowId, Destroyer.RoleOf(j), j.JobIndex)).Where(j => j.JobIndex > 0 || j.Item2 is Role.CraftingGathering).Select(j => (j.RowId, j.Item2)).ToList());
        var game = new Game(Interface, Objects, Data, Log);
        _destroyer = new Destroyer(config, game, new Moodles(Interface, Objects, Log), Framework, Objects, Client, Condition, Log, Interface.GetPluginConfigDirectory());
        _settings = new SettingsWindow(config, _destroyer, game, Data, Textures, () => Interface.SavePluginConfig(config));
        _windows.AddWindow(_settings);
        Interface.UiBuilder.Draw += _windows.Draw;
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
                _destroyer.AddRips(Math.Clamp(count, 1, 20), slot >= 0 ? slot : null, a[0] switch { "claw" => RipStyle.Claw, "hole" => RipStyle.Hole, "slash" => RipStyle.Slash, _ => null });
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
        Interface.UiBuilder.OpenConfigUi -= _settings.Toggle;
        Interface.UiBuilder.OpenMainUi -= _settings.Toggle;
        _windows.RemoveAllWindows();
        _destroyer.Dispose();
    }
}
