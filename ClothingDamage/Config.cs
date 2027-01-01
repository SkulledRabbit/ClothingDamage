using Dalamud.Configuration;
using Newtonsoft.Json.Linq;
using ClothingDamage.Core;

namespace ClothingDamage;

/// <summary> What to do in the repair window about torn items at 100% or more: show a button, repair when it opens, or wait. </summary>
public enum FullItems { Button, Open, Wait }

/// <summary> What the entry in the server info bar and the figure follow. </summary>
public enum BarShows { Clothing, Durability, Lower }

/// <summary> What destroys a piece, and what its percentage is about: the number of rips, or how much cloth they took away. </summary>
public enum DestroyedBy { Count, Area }

/// <summary> Keys to hold while clicking. </summary>
public enum Held { Off, Ctrl, Shift, Alt, CtrlShift, CtrlAlt, ShiftAlt, All }

public enum Role { Tank, Healer, Melee, PhysicalRanged, Caster, CraftingGathering }

/// <summary> A status shown once this much of the gear, or of one piece, is torn. </summary>
public sealed class Message
{
    public Follows Follows;
    public int AtPercent = 1;
    public uint Icon;
    public string Title = "";
    public string Text = "";
}

[Serializable]
public sealed class Config : IPluginConfiguration
{
    public int Version { get; set; } = 6;
    public bool Enabled = true;
    public bool OnlyInCombat;
    public bool RepairOnZoneChange = true;
    /// <summary> In towns only since version 4. Before that it included outposts. </summary>
    public bool RepairInSanctuary;
    public bool RepairInOutposts;
    public bool RepairWithItem;
    public FullItems FullItems = FullItems.Button;
    public bool RepairOnDeath;
    /// <summary> Also when the game is closed. Otherwise torn gear is saved for the next time. </summary>
    public bool RepairOnLogout;
    public int RepairAfterCombatSeconds;
    public bool AllowRedraw = true;
    public DestroyedBy DestroyedBy;
    /// <summary> The share of cloth that is left. Only when the area counts. </summary>
    public int DestroyedAtPercent = 25;
    public float SpringBack = 0.5f;
    public bool FlatHair;
    public RipMix Mix = new();
    public bool[] Slots = [false, true, true, true, true];
    /// <summary> Remove cloth that was cut free on every side. </summary>
    public bool DropLoose = true;
    public Profile Default = new();
    public bool SkipCrafters = true;
    /// <summary> Roles that don't use the default. </summary>
    public Dictionary<Role, Profile> ByRole = [];
    /// <summary> Jobs that use neither the default nor their role's settings. </summary>
    public Dictionary<uint, Profile> Jobs = [];
    /// <summary> Only in settings from before version 3, which had a profile for each role. </summary>
    public Dictionary<Role, Profile>? Roles;
    public bool UseMoodles;
    public bool Share = true;
    public float ShareSeconds = 30;
    public const float LeastShareSeconds = 10, MostShareSeconds = 180;
    public List<Message> Messages = [];
    /// <summary> Rips can be sewn up by hand, and how well that goes changes how much the piece can take. </summary>
    public bool Sewing;
    public bool EasySewing;
    /// <summary> Start and stop with a click each, so that no button has to be held. </summary>
    public bool SewByClick;
    /// <summary> The most a seam can add to or take away from what a piece can take, in percent. </summary>
    public int SewBest = 50, SewWorst = 25;
    /// <summary> Destroyed pieces can't be sewn rip by rip, and have to be made again in a harder game. </summary>
    public bool Remake = true;
    /// <summary> With layers, each one has to be made again, from the bottom up. Otherwise the gear itself comes back at once. </summary>
    public bool RemakeByLayer = true;
    public int RemakeThread = 3;
    public RemakePlace RemakePlace = RemakePlace.Sanctuary;
    public bool RemakeNotFighting = true, RemakeNotInDuty = true;
    /// <summary> Minutes between two of them. </summary>
    public int RemakeWait;
    public DateTime LastRemake;
    /// <summary> Below this, the piece stays destroyed. 0 is never. </summary>
    public int RemakeFails;
    /// <summary> In percent of normal. </summary>
    public int RemakeSpeed = 100, RemakeTime = 100;
    /// <summary> Sewing uses up thread, which is earned with quests. </summary>
    public bool NeedThread;
    /// <summary> A thread is only good for one rip instead of everything torn on a piece. </summary>
    public bool ThreadPerRip;
    public int Thread = 3;
    /// <summary> Repairing an item fills the thread up to this. </summary>
    public int ThreadRefill = 3;
    public int ThreadReward = 1;
    public bool QuestDuties = true, QuestPlaces = true, QuestEnemies = true, QuestFates = true;
    public List<Quest> Quests = [];
    public SwapCount Swaps = new();
    public bool Highlight = true;
    /// <summary> What shows when a piece is destroyed, for each slot from the outside in. The last one always stays on. </summary>
    public bool UseLayers;
    public List<Layer>[] Layers = SmallClothes();

    private static List<Layer>[] SmallClothes() => Enumerable.Range(0, 5).Select(_ => new List<Layer> { new() { Small = true } }).ToArray();
    /// <summary> An entry in the server info bar that opens the window. </summary>
    public bool InfoBar;
    public BarShows BarShows;
    /// <summary> The entry shows the most torn piece instead of all gear together. </summary>
    public bool BarWorst;
    /// <summary> Show a panel while the mouse is over the entry. </summary>
    public bool BarFigure = true;
    /// <summary> Show the figure on screen when gear gets low. </summary>
    public bool OnScreen;
    /// <summary> Done placing it, so the mouse goes through and it only appears when it should. </summary>
    public bool OnScreenLocked;
    /// <summary> In percent, for the average of all pieces and for each single one. 0 is never. </summary>
    public int OnScreenTotal = 60, OnScreenPiece = 40;
    /// <summary> Clicking the figure with these opens the window. The button is 0 for left, 1 for right and 2 for the middle. </summary>
    public Held OnScreenKeys = Held.Ctrl;
    public int OnScreenButton;
    /// <summary> Let other plugins tear and repair gear. </summary>
    public bool AllowPlugins = true;

    /// <summary> Settings from before the plugin was renamed. </summary>
    public static Config? FromOldName(FileInfo now)
    {
        try
        {
            var old = Path.Combine(now.DirectoryName ?? "", "GearRipper.json");
            if (!File.Exists(old))
                return null;
            var json = JObject.Parse(File.ReadAllText(old));
            // These name types from the old plugin.
            foreach (var type in json.Descendants().OfType<JProperty>().Where(p => p.Name == "$type").ToList())
                type.Remove();
            return json.ToObject<Config>();
        }
        catch (Exception)
        {
            return null;
        }
    }

    public Profile For(uint job, Role role)
        => Jobs.TryGetValue(job, out var p) || ByRole.TryGetValue(role, out p) ? p : SkipCrafters && role is Role.CraftingGathering ? Off : Default;

    private static readonly Profile Off = new() { Enabled = false };

    /// <summary>
    /// Turn the old settings, one for each role, into a default and exceptions. Only roles the player changed matter:
    /// the first becomes the default, and any that differ from it keep their own.
    /// </summary>
    private void UpgradeRoles()
    {
        if (Roles is not { } roles)
            return;
        static Profile Factory(Role r) => new() { StepPercent = r is Role.Tank ? 50 : 25, Enabled = r is not Role.CraftingGathering };
        var changed = new[] { Role.Melee, Role.PhysicalRanged, Role.Caster, Role.Healer, Role.Tank, Role.CraftingGathering }
            .Where(r => roles.TryGetValue(r, out var p) && !p.Same(Factory(r))).ToList();
        if (changed.FindIndex(r => r is not Role.CraftingGathering) is >= 0 and var first)
            Default = roles[changed[first]].Clone();
        foreach (var r in changed.Where(r => !roles[r].Same(Default) && (roles[r].Enabled || r is not Role.CraftingGathering)))
            ByRole.TryAdd(r, roles[r].Clone());
        // Tanks used to start with a wider step. Keep it for everyone who never touched any of this.
        if (changed.Count == 0)
            ByRole.TryAdd(Role.Tank, Factory(Role.Tank));
        SkipCrafters = !roles.TryGetValue(Role.CraftingGathering, out var c) || !c.Enabled;
        Roles = null;
    }

    public void Fill()
    {
        if (Slots.Length != 5)
            Slots = [false, true, true, true, true];
        if (Layers is not { Length: 5 } || Layers.Any(l => l == null))
            Layers = SmallClothes();
        if (Messages.Count == 0)
            Messages =
            [
                new Message { AtPercent = 1, Title = "Scuffed Gear", Text = "A few tears are starting to show." },
                new Message { AtPercent = 30, Title = "Torn Gear", Text = "{torn}% of this outfit is gone." },
                new Message { AtPercent = 65, Title = "Gear in Tatters", Text = "Barely holding together. Destroyed: {destroyed}." },
                new Message { AtPercent = 100, Title = "Gear Destroyed", Text = "There is nothing left to repair." },
            ];
        UpgradeRoles();
        if (Version < 4)
            RepairInOutposts = RepairInSanctuary;
        // Small clothes used to come after the last layer, unless that one couldn't be ripped.
        if (Version < 5)
            foreach (var l in Layers)
            {
                if (l.FindIndex(x => x.Solid) is >= 0 and var end)
                    l.RemoveRange(end + 1, l.Count - end - 1);
                else if (!l.Any(x => x.Small))
                    l.Add(new Layer { Small = true });
                l.ForEach(x => x.Solid = false);
            }
        // It used to be 3 seconds at first, and as low as 0.75.
        if (Version < 6 && ShareSeconds == 3)
            ShareSeconds = 30;
        ShareSeconds = Math.Clamp(ShareSeconds, LeastShareSeconds, MostShareSeconds);
        Version = 6;
    }
}
