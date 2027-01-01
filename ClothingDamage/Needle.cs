using System.Numerics;
using Dalamud.Bindings.ImGui;
using static ClothingDamage.Style;

namespace ClothingDamage;

/// <summary> A needle with a piece of thread, shown instead of the mouse pointer. Drawn from lines, so there is no picture to ship. </summary>
public static class Needle
{
    private static readonly Vector4 Steel = new(0.93f, 0.94f, 0.97f, 1), Shade = new(0.55f, 0.58f, 0.66f, 1), Dark = new(0.06f, 0.05f, 0.08f, 0.9f);

    /// <param name="tip"> Where the needle points, which is what gets clicked. </param>
    public static void Draw(ImDrawListPtr draw, Vector2 tip, float size, double time)
    {
        // Along the needle from its tip, and across it. Half of it lies on either side of the middle.
        var along = Vector2.Normalize(new Vector2(0.72f, 1));
        var across = new Vector2(along.Y, -along.X);
        Vector2 At(float a, float c) => tip + (along * a + across * c) * size;
        var sway = 0.03f * MathF.Sin((float)(time % 1000) * 2.4f);

        // The thread goes from the eye up to the right, winds around the needle once and ends in a loose curl.
        void Thread(bool front, Vector4 color, float thick)
        {
            var c = C(color);
            if (front)
            {
                draw.AddBezierCubic(At(0.92f, 0), At(1.16f, 0.14f), At(1.08f, 0.50f + sway), At(0.84f, 0.40f), c, thick, 24);
                draw.AddBezierCubic(At(0.84f, 0.40f), At(0.66f, 0.32f), At(0.66f, 0.02f), At(0.58f, -0.12f), c, thick, 24);
                return;
            }
            draw.AddBezierCubic(At(0.58f, -0.12f), At(0.50f, -0.26f), At(0.32f, -0.22f), At(0.34f, -0.06f), c, thick, 24);
            draw.AddBezierCubic(At(0.34f, -0.06f), At(0.37f, 0.14f), At(0.48f, 0.20f + sway), At(0.40f, 0.36f + sway), c, thick, 24);
        }

        void Body(float grow, Vector4 color)
        {
            draw.PathClear();
            draw.PathLineTo(At(-grow * 1.5f, 0));
            draw.PathLineTo(At(0.45f, 0.030f + grow));
            draw.PathLineTo(At(0.80f, 0.046f + grow));
            // A round end.
            for (var i = 0; i <= 8; ++i)
            {
                var (s, c) = MathF.SinCos(MathF.PI * i / 8);
                draw.PathLineTo(At(0.95f + s * (0.05f + grow), c * (0.046f + grow)));
            }
            draw.PathLineTo(At(0.80f, -0.046f - grow));
            draw.PathLineTo(At(0.45f, -0.030f - grow));
            draw.PathFillConvex(C(color));
        }

        var line = MathF.Max(1.2f, size * 0.035f);
        Thread(false, Dark, line * 2);
        Thread(false, Accent, line);
        Body(0.03f, Dark);
        Body(0, Steel);
        draw.AddLine(At(0.10f, -0.004f), At(0.78f, -0.024f), C(Shade), MathF.Max(1, size * 0.02f));
        draw.AddLine(At(0.84f, 0), At(0.95f, 0), C(Dark), MathF.Max(1.5f, size * 0.045f));
        Thread(true, Dark, line * 2);
        Thread(true, Accent, line);
    }
}
