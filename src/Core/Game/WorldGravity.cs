using BoscaliSummer.Core.Math;
using UnityEngine;

namespace BoscaliSummer.Core.Game;

/// <summary>The one place that changes Physics.gravity: the map's pull (in the game's g) times the sandbox cheat's scale.
/// Either may go first and the other stays; with both gone the game's own value is back.</summary>
internal static class WorldGravity
{
    private static Vector3 own;
    private static bool held;
    private static float map = 1f, cheat = 1f;

    public static void SetMap(float g) { map = g; Apply(); }
    public static void SetCheat(float scale) { cheat = scale; Apply(); }

    private static void Apply()
    {
        bool changed = map != 1f || cheat != 1f;
        if (changed && !held) own = Physics.gravity;
        if (changed || held) Physics.gravity = changed ? own * (map * cheat) : own;
        held = changed;
        Scalar.Pull = Scalar.G * map * cheat;
    }
}
