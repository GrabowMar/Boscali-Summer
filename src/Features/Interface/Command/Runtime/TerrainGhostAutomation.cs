#if !PUBLIC_RELEASE
using System;
using System.Collections.Generic;
using UnityEngine;
using static BoscaliSummer.Core.Diagnostics.AutomationArgs;
using BoscaliSummer.Core.Game;

namespace BoscaliSummer.Features.Command.Runtime
{
    public static class TerrainGhostAutomation
    {
        public static Dictionary<string, object> Configure(Dictionary<string, object> args)
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NOMODKIT_SIM_SCENARIO")) ||
                GameManager.gameState != GameState.SinglePlayer || !GameAccess.IsServer())
                return Failure("TerrainGhostAutomation", "guard", "requires a hosted single-player nomodkit scenario");
            TerrainGhostOverlay overlay = TerrainGhostOverlay.Live;
            if (overlay == null) return Failure("TerrainGhostAutomation", "Configure", "no terrain ghost overlay");
            if (Bool(args, "restore")) overlay.StrengthOverride = null;
            else if (Has(args, "strength")) overlay.StrengthOverride = Mathf.Clamp01(Number(args, "strength", 0f));
            Dictionary<string, object> state = overlay.State();
            Debug.Log("[TerrainGhostAutomation] Configure: " + Describe(state));
            return state;
        }
    }
}
#endif
