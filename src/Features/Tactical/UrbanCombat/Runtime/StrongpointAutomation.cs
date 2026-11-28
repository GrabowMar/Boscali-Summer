#if !PUBLIC_RELEASE
using System;
using System.Collections.Generic;
using UnityEngine;
using static BoscaliSummer.Core.Diagnostics.AutomationArgs;
using BoscaliSummer.Core.Game;

namespace BoscaliSummer.Features.UrbanCombat.Runtime
{
    public static class StrongpointAutomation
    {
        private static MapBuilding shell;
        private static Building nest;
        private static bool picked;
        private static int blasts;

        public static Dictionary<string, object> Step(Dictionary<string, object> args)
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NOMODKIT_SIM_SCENARIO")) ||
                GameManager.gameState != GameState.SinglePlayer || !GameAccess.IsServer())
                return Failure("StrongpointAutomation", "Step", "requires a hosted single-player nomodkit scenario");
            string action = Text(args, "action");
            if (action == "pick")
            {
                shell = ZoneGarrisonManager.AnyStrongpointShell(out nest);
                picked = shell != null;
                blasts = 0;
            }
            if (!picked) return Failure("StrongpointAutomation", action, "no occupied shell with a live nest");

            if (shell == null) return new Dictionary<string, object> { { "ok", true }, { "destroyed", 1 }, { "hp_drop", 0f } };

            float before = GameAccess.GetMapBuildingHitPoints(shell);

            UnitPart part = null;
            string partName = null;
            float partBefore = 0f;
            if (action == "bomb") Blast(shell, Number(args, "power", StrongpointHitPolicy.BombPower));
            else if (action == "bullet") shell.TakeDamage(50f, 0f, 1f, 0f, 0f, PersistentID.None);
            else if (action == "nest" || action == "unit")
            {
                part = action == "nest" ? NestPart() : OrdinaryPart(Bool(args, "building"));
                if (part == null) return Failure("StrongpointAutomation", action, "no such unit part in the scene");
                partName = part.GetUnit().name + "/" + part.name;
                partBefore = part.hitPoints;
                Blast(part, StrongpointHitPolicy.BombPower);
            }
            else if (action != "pick" && action != "status")
                return Failure("StrongpointAutomation", "Step", "unknown action");

            float after = GameAccess.GetMapBuildingHitPoints(shell);
            var result = new Dictionary<string, object>
            {
                { "ok", true },
                { "shell", shell.name },
                { "hp", after },
                { "hp_drop", before - after },
                { "destroyed", after < 0f ? 1 : 0 },
            };
            if (part != null)
            {
                result["part"] = partName;
                result["part_drop"] = partBefore - part.hitPoints;
            }
            Debug.Log("[StrongpointAutomation] " + action + ": " + Describe(result));
            return result;
        }

        private static void Blast(IDamageable target, float power)
        {
            Vector3 origin = shell.transform.position + Vector3.up * 20f + Vector3.right * (2f * blasts++);
            target.TakeShockwave(origin, 1f, power);
            target.TakeDamage(0f, 1000f, 1f, 0f, 0f, PersistentID.None);
        }

        private static UnitPart NestPart()
        {
            if (nest == null) return null;
            UnitPart dugout = null;
            foreach (UnitPart part in nest.GetComponentsInChildren<UnitPart>(true))
            {
                if (part.name.IndexOf("dugout", StringComparison.OrdinalIgnoreCase) < 0) return part;
                dugout = part;
            }
            return dugout;
        }

        private static UnitPart OrdinaryPart(bool building)
        {
            foreach (UnitPart part in UnityEngine.Object.FindObjectsOfType<UnitPart>())
            {
                Unit unit = part.GetUnit();
                if (unit == null || unit.disabled || unit is Scenery || part.hitPoints <= 0f) continue;
                if (unit is Building candidate ? building && !NestRegistry.TryGetShell(candidate, out _) : !building)
                    return part;
            }
            return null;
        }
    }
}
#endif
