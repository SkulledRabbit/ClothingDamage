using System.Numerics;

namespace ClothingDamage.Core;

/// <summary> Colours for the condition of gear in the server info bar's panel. </summary>
public static class Doll
{
    public static readonly Vector4 Fine = new(0.74f, 0.70f, 0.62f, 1), Yellow = new(1f, 0.80f, 0.42f, 1), Orange = new(1f, 0.58f, 0.32f, 1), Red = new(0.88f, 0.36f, 0.38f, 1),
        Broken = new(0.46f, 0.15f, 0.18f, 1), Empty = Fine with { W = 0.2f };

    /// <param name="condition"> From 1 for perfect to 0 for broken, or null if nothing is worn. </param>
    /// <param name="blink"> 0 to 1, how much broken pieces light up right now. </param>
    public static Vector4 Color(float? condition, float blink = 0)
        => condition switch
        {
            null     => Empty,
            <= 0     => Vector4.Lerp(Broken, Red, blink),
            >= 0.75f => Fine,
            >= 0.5f  => Vector4.Lerp(Yellow, Fine, (condition.Value - 0.5f) / 0.25f),
            >= 0.2f  => Vector4.Lerp(Orange, Yellow, (condition.Value - 0.2f) / 0.3f),
            _        => Vector4.Lerp(Red, Orange, condition.Value / 0.2f),
        };
}
