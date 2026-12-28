using System;
using UnityEngine;

namespace BoscaliSummer.Core.Game;

internal sealed class MissionClock
{
    public const float MaxStep = 600f, RebaseDrop = 5f;
    private float last, frameBase;
    private int frame = -1;

    public float Read(float raw, bool valid, int frameIndex)
    {
        if (frame != frameIndex) { frame = frameIndex; frameBase = last; }
        if (!valid || float.IsNaN(raw) || float.IsInfinity(raw) || raw < 0f) return last;
        if (raw > last) last = System.Math.Min(raw, frameBase + MaxStep);
        else if (raw < last - RebaseDrop) { last = raw; frameBase = raw; }
        return last;
    }

    public void Reset() { last = 0f; frameBase = 0f; frame = -1; }
}

internal static class MissionClockGate
{
    public static bool IsValid(bool haveSource, bool multiplayer, double multiplayerStartTime, float raw) =>
        haveSource && !float.IsNaN(raw) && !float.IsInfinity(raw) && raw >= 0f &&
        (!multiplayer || multiplayerStartTime > 0d);

    public static bool Converged(float held, float raw) => held + 0.001f >= raw;
}

/// <summary>
/// Mission time in seconds, read once per frame, that keeps the last good value while a multiplayer client's clock is not
/// yet synchronised or cannot be read.
/// </summary>
internal static class MissionTimeSource
{
    private static readonly MissionClock Clock = new MissionClock();
    private static float nextWarning;

    private static int heldFrame = -1, requiredFrame = -1;
    private static float heldTime, requiredTime;
    private static bool requiredOk;

    public static float Now()
    {
        int frame = Time.frameCount;
        if (heldFrame != frame || !Application.isPlaying) { heldTime = Read(false, out _); heldFrame = frame; }
        return heldTime;
    }

    public static bool TryNow(out float time)
    {
        int frame = Time.frameCount;
        if (requiredFrame != frame || !Application.isPlaying) { requiredTime = Read(true, out requiredOk); requiredFrame = frame; }
        time = requiredTime;
        return requiredOk;
    }

    public static void Reset()
    {
        Clock.Reset();
        heldFrame = requiredFrame = -1;
    }

    private static float Read(bool requireManager, out bool ok)
    {
        float raw = 0f;
        bool valid;
        try
        {
            MissionManager mission = NetworkSceneSingleton<MissionManager>.i;
            bool multiplayer = GameManager.gameState == GameState.Multiplayer;
            bool source = mission != null || (!requireManager && !multiplayer);

            if (multiplayer)
                source = mission != null && mission.multiplayerStartTime > 0d && mission.World?.Time != null;
            if (source) raw = mission != null ? mission.MissionTime : Time.timeSinceLevelLoad;
            valid = MissionClockGate.IsValid(source, multiplayer,
                mission != null ? mission.multiplayerStartTime : 0d, raw);
        }
        catch (Exception e)
        {
            valid = false;
            if (Time.unscaledTime >= nextWarning)
            {
                nextWarning = Time.unscaledTime + 30f;
                Plugin.Logger?.LogWarning("[Mission clock] read failed; holding the last good time: " + e.Message);
            }
        }
        float held = Clock.Read(raw, valid, Time.frameCount);
        ok = valid && MissionClockGate.Converged(held, raw);
        return held;
    }
}
