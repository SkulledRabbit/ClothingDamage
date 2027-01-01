using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Keys;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI;

namespace ClothingDamage;

/// <summary> The keys for sewing. While they're used for that, the game doesn't get them, so the character doesn't jump or walk off. </summary>
public sealed class Pedal : IDisposable
{
    private static readonly VirtualKey[] Used = [VirtualKey.SPACE, VirtualKey.A, VirtualKey.D, VirtualKey.LEFT, VirtualKey.RIGHT];
    private readonly IKeyState _keys;
    private readonly IFramework _framework;
    private int _frames;

    public Pedal(IKeyState keys, IFramework framework)
    {
        (_keys, _framework) = (keys, framework);
        framework.Update += Keep;
    }

    /// <summary> Call in every frame in which the keys are for sewing. </summary>
    public (float Turn, bool Sew) Read()
    {
        if (ImGui.GetIO().WantTextInput || Typing())
            return default;
        _frames = 3;
        return Pressed();
    }

    public static (float Turn, bool Sew) Pressed()
        => ((ImGui.IsKeyDown(ImGuiKey.D) || ImGui.IsKeyDown(ImGuiKey.RightArrow) ? 1 : 0) - (ImGui.IsKeyDown(ImGuiKey.A) || ImGui.IsKeyDown(ImGuiKey.LeftArrow) ? 1 : 0), ImGui.IsKeyDown(ImGuiKey.Space));

    /// <summary> In the game's chat, for example. </summary>
    private static unsafe bool Typing()
    {
        var m = RaptureAtkModule.Instance();
        return m != null && m->AtkModule.IsTextInputActive();
    }

    // This runs before the game looks at its keys.
    private void Keep(IFramework _)
    {
        if (_frames <= 0)
            return;
        --_frames;
        foreach (var k in Used)
            if (_keys.IsVirtualKeyValid(k) && _keys[k])
                _keys[k] = false;
    }

    public void Dispose() => _framework.Update -= Keep;
}
