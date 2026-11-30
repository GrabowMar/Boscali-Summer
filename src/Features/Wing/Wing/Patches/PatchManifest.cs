using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using BoscaliSummer.Core;
using BoscaliSummer.Features.Wing.Runtime;

namespace BoscaliSummer.Features.Wing.Patches
{
    internal static class PatchManifest
    {
        internal static readonly string[] Expected =
        {
            "Runway.IsAvailableForTakeoff",
            "Aircraft.StartEjectionSequence",
            "Pilot.SwitchState",
            "AIPilotLandingState.TouchedDown",
            "Pilot.ApplyDamage",
            "Missile.SetAimpoint",
            "FlareEjector.Fire",
            "RadarJammer.Fire",
            "PilotDismounted.OnStartServer",
            "PilotDismounted.UnitDisabled",
            "PilotDismounted.SetPilotState",
            "PilotDismounted.Capture",
            "Aircraft.UserCode_RpcJettisonCanopy_1196305304",
            "GameManager.FinishGame",
            "CombatAI.ChooseHQTarget",
            "AIPilotCombatModes.UseMissiles",
            "AIPilotCombatModes.FlyToTarget",
            "AIPilotCombatModes.RunEvadeMode",
            "DynamicMap.MapControls",
            "UnitMapIcon.ClickIcon",
            "MapIcon.UpdateColor",
            "UnitMapIcon.UpdateColor",
            "UnitMapIcon.SetIcon",
            "UnitMapIcon.UpdateIcon",
            "DynamicMap.ShouldShowAirbase",
            "HUDUnitMarker.UpdateColor",
        };

        internal static void Verify()
        {
            try
            {
                var harmony = new Harmony(Plugin.PluginGuid + ".module.wing");
                var names = new List<string>();
                foreach (MethodBase m in harmony.GetPatchedMethods())
                {
                    if (m != null) names.Add(m.DeclaringType?.Name + "." + m.Name);
                }
                names.Sort(StringComparer.Ordinal);
                WingLog.Logger.LogInfo(new WingDiagnostic(WingDiagnosticEvent.PatchesInstalled, names.Count));
                WingLog.Verbose($"Harmony patched {names.Count} method(s) for Wing: {string.Join(", ", names)}");
                foreach (string want in Expected)
                {
                    if (!names.Contains(want)) WingLog.Logger.LogWarning($"Expected Harmony patch missing: {want}");
                }
            }
            catch (Exception e)
            {
                WingLog.Logger.LogWarning("[Patches] Wing patch inventory check failed: " + e.Message);
            }
        }
    }
}
