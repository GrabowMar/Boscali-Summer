using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Cockpit.Domain;

namespace BoscaliSummer.Features.Cockpit.Presentation;

/// <summary>A small outline for each kind of store, nose to the right: beside the station cells, and in place of a picture the game does not have.</summary>
internal static class StoreShapes
{
    // By StoreClass; unit points, closed by repeating the first one.
    private static readonly float[][][] Shapes =
    {
        new[]
        {
            new[] { -1f, -0.7f, -0.55f, -0.7f, -0.55f, 0.7f, -1f, 0.7f, -1f, -0.7f }, new[] { -0.55f, -0.42f, 0.62f, -0.42f, 0.62f, 0.42f, -0.55f, 0.42f },
            new[] { 0.62f, -0.24f, 1f, -0.24f, 1f, 0.24f, 0.62f, 0.24f },
        },
        new[]
        {
            new[] { -1f, -0.24f, 0.45f, -0.24f, 1f, 0f, 0.45f, 0.24f, -1f, 0.24f, -1f, -0.24f }, new[] { -1f, 0.24f, -1f, 1f, -0.74f, 0.24f }, new[] { -1f, -0.24f, -1f, -1f, -0.74f, -0.24f },
        },
        new[]
        {
            new[] { -1f, -0.28f, 0.5f, -0.28f, 1f, 0f, 0.5f, 0.28f, -1f, 0.28f, -1f, -0.28f }, new[] { -0.3f, 0.28f, -0.02f, 1f, 0.26f, 0.28f }, new[] { -0.3f, -0.28f, -0.02f, -1f, 0.26f, -0.28f },
        },
        new[]
        {
            new[] { -0.8f, -0.4f, 0.3f, -0.5f, 0.78f, -0.3f, 1f, 0f, 0.78f, 0.3f, 0.3f, 0.5f, -0.8f, 0.4f, -0.8f, -0.4f }, new[] { -1f, -1f, -0.8f, -0.4f }, new[] { -1f, 1f, -0.8f, 0.4f }, new[] { -1f, -1f, -1f, 1f },
        },
        new[]
        {
            new[] { -1f, -0.8f, 0.45f, -0.8f, 1f, -0.28f, 1f, 0.28f, 0.45f, 0.8f, -1f, 0.8f, -1f, -0.8f }, new[] { -1f, 0f, 0.45f, 0f },
        },
        new[]
        {
            new[] { -1f, -0.85f, -0.68f, -0.85f, -0.68f, 0.85f, -1f, 0.85f, -1f, -0.85f }, new[] { -0.68f, -0.55f, 1f, -0.55f }, new[] { -0.68f, 0.55f, 1f, 0.55f },
        },
        new[]
        {
            new[] { -0.8f, -0.8f, 0.8f, -0.8f, 0.8f, 0.8f, -0.8f, 0.8f, -0.8f, -0.8f }, new[] { -0.8f, 0f, 0.8f, 0f }, new[] { 0f, -0.8f, 0f, 0.8f },
        },
    };

    public static void Draw(GlassPen g, StoreClass cls, float x, float y, float halfLength, float halfHeight, ScopeTone tone, float alpha = 1f)
    {
        foreach (float[] part in Shapes[(int)cls]) g.Shape(part, x, y, halfLength, halfHeight, 0f, tone, alpha, GlassType.Thin, closed: false);
    }
}
