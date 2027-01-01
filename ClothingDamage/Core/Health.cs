namespace ClothingDamage.Core;

public enum TriggerMode
{
    /// <summary> Every X% of maximum health lost in total. </summary>
    TotalLost,

    /// <summary> Each time health falls past another X% mark. </summary>
    HealthLevel,

    /// <summary> Each piece follows its own durability. </summary>
    Durability,
}

public sealed class Profile
{
    public bool Enabled = true;
    public TriggerMode Mode = TriggerMode.TotalLost;
    public int StepPercent = 25;
    /// <summary> How far each step can randomly be above or below that. </summary>
    public int Jitter;
    public int RipsPerStep = 1;
    /// <summary> Rips are saved up and shown together once there are this many. </summary>
    public int ShowAfter = 1;
    public int RipsToDestroy = 12;
    /// <summary> That number is for the largest gear, and smaller pieces need fewer. </summary>
    public bool FitToSize;
    public float SizeFactor = 1;
    /// <summary> Health marks count again as soon as health is back above them, instead of only at full health. </summary>
    public bool RearmAbove;
    public int DeathRips;
    public bool HealRepairs;
    public int HealStepPercent = 50;
    public int HealedPerStep = 1;

    public Profile Clone() => (Profile)MemberwiseClone();

    public bool Same(Profile o) => typeof(Profile).GetFields().All(f => f.IsStatic || Equals(f.GetValue(this), f.GetValue(o)));

    public const int MostLost = 300;

    /// <summary> The least and most health that can be needed for one step, in percent. Marks are fixed, so only lost health varies. </summary>
    public (int Low, int High) Range
        => Mode is TriggerMode.TotalLost
            ? (Math.Max(1, Math.Clamp(StepPercent, 1, MostLost) - Math.Max(0, Jitter)), Math.Clamp(StepPercent, 1, MostLost) + Math.Max(0, Jitter))
            : (Math.Clamp(StepPercent, 1, 100), Math.Clamp(StepPercent, 1, 100));

    /// <summary> How many rips a piece should have at this durability, from 0 to 1. </summary>
    /// <param name="strength"> Compared to gear that was never sewn. </param>
    /// <param name="covered"> See <see cref="Rips"/>. </param>
    public int RipsAt(float durability, float strength = 1, float? covered = null) => Math.Clamp((int)((1 - durability) / strength * Rips(covered) + 1e-3f), 0, Rips(covered));

    /// <summary>
    /// How far a piece is from being destroyed, from 1 to 0. Cuts and claw marks take away next to no cloth, so the number of
    /// rips counts as well, whichever is further along. It only reaches 0 once the piece is really gone.
    /// </summary>
    /// <param name="rips"> Without those drawn by hand, for which only the cloth they take away counts. </param>
    /// <param name="cloth"> The share of cloth that is left. </param>
    public float Left(int rips, float? covered, float cloth, float destroyedAt)
        => Math.Clamp(1 - MathF.Max((1 - cloth) / MathF.Max(0.01f, 1 - destroyedAt), rips / (float)Math.Max(1, Rips(covered))), 0.01f, 1);

    /// <summary> How many rips destroy a piece. </summary>
    /// <param name="covered"> The area it covers, if that is known. </param>
    public int Rips(float? covered) => FitToSize && covered is { } c ? Size.Rips(RipsToDestroy, c) : RipsToDestroy;

    public string Describe()
    {
        if (!Enabled)
            return "Off.";
        var n = RipsPerStep == 1 ? "1 rip" : $"{RipsPerStep} rips";
        if (Mode is TriggerMode.Durability)
            return $"Each piece follows its own durability: {(FitToSize ? $"up to {RipsToDestroy} rips by the time it reaches 0%, fewer for small pieces" : $"1 rip for every {100f / RipsToDestroy:0.#}% lost")}, and repairing the item removes them.";
        if (Mode is TriggerMode.TotalLost)
            return Range is var (low, high) && low < high
                ? $"{n} for every {low}% to {high}% of your max health lost, added up over all hits. The amount is random each time."
                : $"{n} for every {low}% of your max health lost, added up over all hits.";
        var step = Range.Low;
        var marks = Enumerable.Range(1, 100 / step).Select(i => 100 - i * step).ToList();
        var list = marks.Count <= 6 ? string.Join(", ", marks.Select(m => $"{m}%")) : $"{marks[0]}%, {marks[1]}%, {marks[2]}% ... {marks[^1]}%";
        return $"{n} each time you drop to {list}. {(RearmAbove ? "A mark counts again once you heal above it." : "Each mark counts once, then again after you heal to full.")}";
    }
}

/// <summary> Saves rips up so the gear changes in fewer, bigger steps. </summary>
public sealed class RipBatch
{
    public int Waiting { get; private set; }

    /// <summary> Add new rips and get how many should be shown now. </summary>
    public int Add(int rips, int showAfter)
    {
        Waiting += rips;
        return Waiting >= Math.Max(1, showAfter) ? Flush() : 0;
    }

    public int Flush()
    {
        var n = Waiting;
        Waiting = 0;
        return n;
    }
}

public sealed class HealthTracker(Random? random = null)
{
    private readonly Random _rng = random ?? new Random();
    private (int, int) _range;
    private double _next;
    private uint _hp, _max;
    private double _lost, _healed, _marks;
    private int _mark;

    /// <summary> Progress towards the next rip, from 0 to 1. </summary>
    public float Progress { get; private set; }

    /// <summary> Progress towards the next rip healing takes away, from 0 to 1. </summary>
    public float HealProgress { get; private set; }

    public void Reset() => (_hp, _max, _lost, _healed, _marks, _mark, _next, Progress, HealProgress) = (0, 0, 0, 0, 0, 0, 0, 0, 0);

    /// <summary> Decide how much health the next step takes. </summary>
    private void Draw((int Low, int High) range)
    {
        _range = range;
        _next = (range.Low + _rng.NextDouble() * (range.High - range.Low)) / 100;
    }

    /// <summary> Feed the current health and get how many damage and healing steps were crossed. </summary>
    /// <param name="share"> How much of the damage counts. Less than 1 when the gear was sewn well. </param>
    public (int Hurt, int Healed) Update(uint hp, uint max, Profile p, float share = 1)
    {
        if (max == 0)
            return (0, 0);
        // Changed maximum health means a level sync, food or a new job, not damage.
        var fresh = _max != max;
        var before = _hp;
        (_hp, _max) = (hp, max);
        var step = p.Range.Low / 100.0;
        var level = (1 - hp / (double)max) / step;
        var at = (int)(level + 1e-6);
        if (fresh)
        {
            _mark = at;
            return (0, 0);
        }

        var healed = 0;
        // Being raised isn't healing.
        if (p.HealRepairs && hp > before && before > 0)
        {
            var healStep = Math.Clamp(p.HealStepPercent, 1, 1000) / 100.0;
            _healed += (hp - before) / (double)max;
            healed = (int)(_healed / healStep + 1e-6);
            _healed = Math.Max(0, _healed - healed * healStep);
            HealProgress = (float)(_healed / healStep);
        }

        if (p.Mode is TriggerMode.Durability)
            return (0, 0);
        if (p.Mode is TriggerMode.HealthLevel)
        {
            if (hp >= max)
                _mark = 0;
            else if (p.RearmAbove)
                _mark = Math.Min(_mark, at);
            Progress = (float)Math.Clamp(level - _mark, 0, 1);
            var n = Math.Max(0, at - _mark);
            _mark += n;
            // Marks are fixed, so sewn gear skips some instead.
            _marks += n * share;
            var count = (int)(_marks + 1e-4);
            _marks = Math.Max(0, _marks - count);
            return (count, healed);
        }

        if (hp < before)
            _lost += (before - hp) / (double)max * share;
        if (_next <= 0 || _range != p.Range)
            Draw(p.Range);
        var steps = 0;
        while (_lost >= _next * (1 - 1e-6))
        {
            _lost = Math.Max(0, _lost - _next);
            ++steps;
            Draw(p.Range);
        }
        Progress = (float)Math.Min(1, _lost / _next);
        return (steps, healed);
    }
}
