using Dalamud.Configuration;
using Newtonsoft.Json.Linq;
using ClothingDamage.Core;

namespace ClothingDamage;

public enum Role { Tank, Healer, Melee, PhysicalRanged, Caster, CraftingGathering }

/// <summary> A status shown once this much of the gear is torn. </summary>
public sealed class Message
{
    public int AtPercent = 1;
    public uint Icon;
    public string Title = "";
    public string Text = "";
}

[Serializable]
public sealed class Config : IPluginConfiguration
{
    public int Version { get; set; } = 2;
    public bool Enabled = true;
    public bool OnlyInCombat;
    public bool RepairOnZoneChange = true;
    public bool RepairInSanctuary;
    public bool RepairWithItem;
    public bool RepairOnDeath;
    public int RepairAfterCombatSeconds;
    public bool AllowRedraw = true;
    public int DestroyedAtPercent = 25;
    public float SpringBack = 0.5f;
    public bool FlatHair;
    public RipMix Mix = new();
    public bool[] Slots = [false, true, true, true, true];
    public Dictionary<Role, Profile> Roles = [];
    public Dictionary<uint, Profile> Jobs = [];
    public bool UseMoodles;
    public bool Share = true;
    public float ShareSeconds = 3;
    public List<Message> Messages = [];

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
        => Jobs.TryGetValue(job, out var p) ? p : Roles[role];

    public void Fill()
    {
        // Tanks lose far more health in total, so they start with a wider step.
        foreach (var r in Enum.GetValues<Role>())
            Roles.TryAdd(r, new Profile { StepPercent = r is Role.Tank ? 50 : 25, Enabled = r is not Role.CraftingGathering });
        if (Slots.Length != 5)
            Slots = [false, true, true, true, true];
        if (Messages.Count == 0)
            Messages =
            [
                new Message { AtPercent = 1, Title = "Scuffed Gear", Text = "A few tears are starting to show." },
                new Message { AtPercent = 30, Title = "Torn Gear", Text = "{torn}% of this outfit is gone." },
                new Message { AtPercent = 65, Title = "Gear in Tatters", Text = "Barely holding together. Destroyed: {destroyed}." },
                new Message { AtPercent = 100, Title = "Gear Destroyed", Text = "There is nothing left to repair." },
            ];
        Version = 2;
    }
}
