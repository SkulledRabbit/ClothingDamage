namespace ClothingDamage.Core;

public enum Sanctuary
{
    None,
    /// <summary> Cities, inns, housing and the like. </summary>
    Town,
    /// <summary> Settlements and camps in the field. </summary>
    Outpost,
}

/// <summary> Notices when the player arrives in a sanctuary. </summary>
public sealed class SanctuaryWatch
{
    private Sanctuary? _in;
    private Sanctuary _last;

    public Sanctuary Now => _in ?? Sanctuary.None;

    /// <summary> The game marks every zone with what it is for. These are the ones out in the field. </summary>
    public static Sanctuary Kind(bool sanctuary, byte zoneUse)
        => !sanctuary ? Sanctuary.None
            // Open world, the Diadem in both forms, solo zones of the story, Eureka, Bozja, Cosmic Exploration, Occult Crescent.
            : zoneUse is 1 or 26 or 38 or 41 or 47 or 48 or 54 or 60 or 61 ? Sanctuary.Outpost : Sanctuary.Town;

    /// <summary> Feed what it looks like now. Returns the kind just entered, or none. </summary>
    public Sanctuary Update(Sanctuary now)
    {
        // The zone and the sanctuary flag don't change at the same moment, so only believe what is seen twice in a row.
        var sure = now == _last;
        _last = now;
        if (!sure || now == _in)
            return Sanctuary.None;
        var first = _in == null;
        _in = now;
        // Being in one already when the plugin starts isn't entering it.
        return first ? Sanctuary.None : now;
    }
}
