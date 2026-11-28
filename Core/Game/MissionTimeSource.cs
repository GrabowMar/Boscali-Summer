using System;
using UnityEngine;

namespace BoscaliSummer.Core.Game
{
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
            bool valid = false;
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
}
