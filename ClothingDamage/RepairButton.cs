using System.Numerics;
using Dalamud.Bindings.ImGui;
using static ClothingDamage.Style;

namespace ClothingDamage;

/// <summary>
/// The game doesn't repair items at 100% durability or more, and repairing them yourself takes them up to 199%.
/// So that torn gear doesn't have to wait until all of that is used up, its rips can be repaired in the game's repair window.
/// </summary>
/// <param name="window"> Where the game's repair window is, or null while it's closed. </param>
/// <param name="full"> Whether the item in a slot is at 100% or more. </param>
public sealed class RepairButton(Config config, Destroyer destroyer, Func<(Vector2 At, Vector2 Size)?> window, Func<int, bool> full)
{
    private bool _open;
    private int _frame;
    private List<(int Slot, uint Equipped, ushort Race)> _stored = [];

    /// <summary> Torn pieces that only repairing the item would fix, while the game says there is nothing to repair. </summary>
    private List<int> Waiting()
        => config.RepairWithItem || destroyer.FollowsItems ? Enumerable.Range(0, 5).Where(i => (destroyer.Slots[i].Rips.Count > 0 || destroyer.Ruin(i) != null) && full(i)).ToList() : [];

    /// <summary> Call while drawing windows. </summary>
    public void Draw()
    {
        var opened = !_open;
        _open = false;
        if (config.FullItems is FullItems.Wait || window() is not { } game)
            return;
        _open = true;
        if (config.FullItems is FullItems.Open && !opened)
            return;
        var waiting = Waiting();
        // Looking through everything the player has isn't needed in every frame.
        if (opened || ++_frame % 30 == 0)
            _stored = config.RepairWithItem ? destroyer.StoredFull() : [];
        if (waiting.Count + _stored.Count == 0)
            return;
        if (config.FullItems is FullItems.Open)
            Repair(waiting);
        else
            Show(game.At, game.Size, waiting);
    }

    private void Repair(List<int> waiting)
    {
        waiting.ForEach(destroyer.RepairSlot);
        _stored.ForEach(destroyer.RepairStored);
        _stored = [];
    }

    private void Show(Vector2 at, Vector2 size, List<int> waiting)
    {
        Push();
        try
        {
            var view = ImGui.GetMainViewport();
            // Below the game's window, or above it if there is no room.
            var tall = ImGui.GetFrameHeight() + 20 * U;
            var y = at.Y + size.Y + tall + 4 * U > view.Pos.Y + view.Size.Y ? at.Y - tall - 2 * U : at.Y + size.Y + 2 * U;
            ImGui.SetNextWindowPos(new Vector2(at.X + 4 * U, MathF.Max(view.Pos.Y, y)));
            ImGui.PushStyleColor(ImGuiCol.WindowBg, Card with { W = 0.97f });
            ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 10 * U);
            if (ImGui.Begin("###ClothingDamageRepair", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoNav
              | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoDocking))
            {
                ImGui.PushStyleColor(ImGuiCol.Button, Accent);
                ImGui.PushStyleColor(ImGuiCol.ButtonHovered, Accent with { W = 0.85f });
                ImGui.PushStyleColor(ImGuiCol.Text, Ink);
                var clicked = ImGui.Button("Repair rips");
                ImGui.PopStyleColor(3);
                Tip("These items are at 100% durability or more, so the game can't repair them yet.\nThis only repairs their rips, and costs nothing");
                ImGui.SameLine();
                ImGui.AlignTextToFramePadding();
                ImGui.TextColored(Dim, string.Join(", ", waiting.Select(i => Game.SlotNames[i]).Concat(_stored.Count > 0 ? [$"{_stored.Count} not worn"] : [])));
                if (clicked)
                    Repair(waiting);
            }
            ImGui.End();
            ImGui.PopStyleVar();
            ImGui.PopStyleColor();
        }
        finally
        {
            Pop();
        }
    }
}
