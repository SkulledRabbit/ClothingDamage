using System.Numerics;

namespace ClothingDamage.Core;

public enum QuestKind { Dungeon, Trial, Place, Enemies, Fate }

/// <summary> Somewhere worth going, with its position in the world. </summary>
public sealed record Spot(string Name, string Zone, uint Territory, uint Map, float X, float Y, float Z);

/// <summary> A small errand that earns thread. </summary>
public sealed class Quest
{
    public QuestKind Kind;
    public int Goal = 1, Done;
    /// <summary> Spools of thread, before the player's own multiplier. </summary>
    public int Reward = 1;
    public Spot? Spot;

    public bool Finished => Done >= Goal;

    public string Text => Kind switch
    {
        QuestKind.Dungeon => "Finish any dungeon",
        QuestKind.Trial   => "Finish any trial or raid",
        QuestKind.Place   => $"Go to {Spot?.Name}, in {Spot?.Zone}",
        QuestKind.Enemies => $"Defeat {Goal} enemies",
        _                 => Goal == 1 ? "Complete a FATE" : $"Complete {Goal} FATEs",
    };

    /// <summary> Whether someone standing here has arrived. Many of these spots are up on something, so height matters less. </summary>
    public bool Reached(uint territory, Vector3 at)
        => Spot is { } s && s.Territory == territory && new Vector2(at.X - s.X, at.Z - s.Z).Length() < 20 && MathF.Abs(at.Y - s.Y) < 30;
}

/// <summary> How often quests can still be swapped. Fills up once a day, and every finished quest gives one back. </summary>
public sealed class SwapCount
{
    public int Most = 2, Left = 2;
    /// <summary> The day it was last filled up, or 0 for never. </summary>
    public int Day;

    /// <summary> Days change when the game's own daily things do, at 15:00 UTC. </summary>
    public static int DayOf(DateTime utc) => (int)Math.Floor((utc - new DateTime(2020, 1, 1, 15, 0, 0, DateTimeKind.Utc)).TotalDays);

    public static TimeSpan UntilNext(DateTime utc) => new DateTime(2020, 1, 1, 15, 0, 0, DateTimeKind.Utc).AddDays(DayOf(utc) + 1) - utc;

    /// <summary> Returns whether anything changed. </summary>
    public bool Refresh(DateTime utc)
    {
        var (left, day) = (Left, Day);
        // Only forwards, so a clock that was set back doesn't give more.
        if (DayOf(utc) > Day)
            (Left, Day) = (Most, DayOf(utc));
        Left = Math.Clamp(Left, 0, Math.Max(0, Most));
        return (left, day) != (Left, Day);
    }

    public void Finished() => Left = Math.Min(Most, Left + 1);
}

/// <summary> The errands on offer. All of them count at the same time, and a finished one makes room for another. </summary>
public static class QuestBoard
{
    public const int Size = 3;

    /// <param name="allowed"> Kinds the player wants and is able to do. </param>
    /// <param name="spot"> Picks a place, or null if none is known. </param>
    /// <param name="not"> A kind to avoid if there is any other, such as one that was just swapped away. </param>
    public static Quest? Make(Random rng, IReadOnlyCollection<QuestKind> allowed, IReadOnlyList<Quest> there, Func<Spot?> spot, QuestKind? not = null)
    {
        var kinds = allowed.OrderBy(k => (k == not ? 2 : 0) + (there.Any(q => q.Kind == k) ? 1 : 0)).ThenBy(_ => rng.Next()).ToList();
        foreach (var k in kinds)
        {
            // Two of the same kind would be finished by the same thing. Two different places are fine.
            if (k is not QuestKind.Place && there.Any(q => q.Kind == k))
                continue;
            switch (k)
            {
                case QuestKind.Place:
                    if (spot() is { } s && there.All(q => q.Spot != s))
                        return new Quest { Kind = k, Spot = s, Reward = 1 };
                    continue;
                case QuestKind.Enemies: return new Quest { Kind = k, Goal = rng.Next(2, 5) * 5, Reward = 1 };
                case QuestKind.Fate:    return new Quest { Kind = k, Reward = 2 };
                default:                return new Quest { Kind = k, Reward = 3 };
            }
        }
        return null;
    }
}
