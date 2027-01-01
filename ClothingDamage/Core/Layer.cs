namespace ClothingDamage.Core;

/// <summary> A mod that is turned on while a layer is worn. Options that aren't in here stay as the player has them. </summary>
public sealed class LayerMod
{
    public string Folder = "", Name = "";
    public int Priority;
    public Dictionary<string, List<string>> Options = [];
}

/// <summary> Something beneath a piece of gear, which shows once that is destroyed. </summary>
public sealed class Layer
{
    public uint Item;
    public byte Dye, SecondDye;
    /// <summary> Small clothes instead of an item. </summary>
    public bool Small;
    /// <summary> Only in settings from version 0.11.0, where the last layer didn't always stay on. </summary>
    public bool Solid;
    public List<LayerMod> Mods = [];
}
