namespace ClothingDamage.Core;

/// <summary> Where destroyed gear can be made again. </summary>
public enum RemakePlace { Anywhere, Sanctuary, Town, Home }

public static class RemakeRules
{
    /// <summary> Why gear can't be made again right now, or null if it can. </summary>
    /// <param name="home"> In an inn room, a house or the barracks. </param>
    /// <param name="fighting"> Only if that matters to the player. </param>
    /// <param name="duty"> Only if that matters to the player. </param>
    /// <param name="wait"> What is left of the pause after the last one. </param>
    public static string? Why(RemakePlace place, Sanctuary now, bool home, bool fighting, bool duty, TimeSpan wait)
        => fighting ? "Not while you're fighting."
            : duty ? "Not during a duty."
            : place switch
            {
                RemakePlace.Sanctuary when now is Sanctuary.None && !home  => "You need a quiet place for this. Go to a town or an outpost.",
                RemakePlace.Town when now is not Sanctuary.Town && !home   => "You need a proper workplace for this. Go to a town.",
                RemakePlace.Home when !home                                => "You need a table for this. Go to an inn room, a house or your barracks.",
                _                                                          => wait <= TimeSpan.Zero ? null
                    : $"Your hands need a rest. You can do this again in {(wait.TotalMinutes > 1 ? $"{Math.Ceiling(wait.TotalMinutes):0} minutes" : $"{Math.Max(1, Math.Ceiling(wait.TotalSeconds)):0} s")}.",
            };
}
