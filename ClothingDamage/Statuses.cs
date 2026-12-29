namespace ClothingDamage;

/// <summary> What a status follows. Each of these can show one status of its own. The five pieces are in the order of the gear slots. </summary>
public enum Follows { Total, Head, Body, Hands, Legs, Feet, WorstPiece }

/// <summary> Picks which statuses fit the gear's condition. </summary>
public static class Statuses
{
    /// <param name="Torn"> From 0 for untouched to 1 for destroyed. </param>
    /// <param name="Counts"> Whether it counts towards the total. </param>
    public readonly record struct Piece(string Name, bool Counts, float Torn, bool Destroyed, int Rips);

    public readonly record struct Shown(uint Icon, string Title, string Text);

    // Only gear that is really gone counts as 100%.
    private static int Percent(double torn, bool gone) => gone ? 100 : Math.Clamp((int)Math.Ceiling(torn * 100 - 0.01), 0, 99);

    public static Dictionary<Follows, Shown> Pick(IEnumerable<Message> messages, IReadOnlyList<Piece?> pieces, uint defaultIcon)
    {
        Dictionary<Follows, Shown> result = [];
        var worn = pieces.Where(p => p is { Counts: true }).Select(p => p!.Value).ToList();
        var gone = pieces.Where(p => p is { Destroyed: true }).Select(p => p!.Value.Name.ToLowerInvariant()).ToList();
        foreach (var group in messages.GroupBy(m => m.Follows))
        {
            int torn, rips;
            var name = "gear";
            if (group.Key is Follows.Total)
            {
                if (worn.Count == 0)
                    continue;
                (torn, rips) = (Percent(worn.Average(p => p.Destroyed ? 1 : (double)p.Torn), worn.All(p => p.Destroyed)), worn.Sum(p => p.Rips));
            }
            else
            {
                var piece = group.Key is Follows.WorstPiece
                    ? pieces.Where(p => p != null).OrderByDescending(p => Percent(p!.Value.Torn, p.Value.Destroyed)).FirstOrDefault()
                    : pieces.ElementAtOrDefault((int)group.Key - 1);
                if (piece is not { } p)
                    continue;
                (torn, rips, name) = (Percent(p.Torn, p.Destroyed), p.Rips, p.Name.ToLowerInvariant());
            }
            if (torn == 0 || group.Where(m => m.AtPercent <= torn).MaxBy(m => m.AtPercent) is not { Title.Length: > 0 } best)
                continue;
            string Fill(string s) => s.Replace("{torn}", torn.ToString()).Replace("{rips}", rips.ToString()).Replace("{piece}", name)
                .Replace("{destroyed}", gone.Count == 0 ? "nothing" : string.Join(", ", gone));
            result[group.Key] = new Shown(best.Icon == 0 ? defaultIcon : best.Icon, Fill(best.Title), Fill(best.Text));
        }
        return result;
    }
}
