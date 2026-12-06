using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace BoscaliSummer.Core.Game
{
    // This physical airframe was provided for free. Its native return must not fill a
    // player's waiting reservation or create a new unit in faction inventory.
    internal sealed class SandboxAirframe : MonoBehaviour
    {
        internal static void Mark(Aircraft aircraft)
        {
            if (aircraft != null && aircraft.GetComponent<SandboxAirframe>() == null)
                aircraft.gameObject.AddComponent<SandboxAirframe>();
        }

        internal static void MarkNext(Hangar hangar, GameObject previous, FactionHQ owner, AircraftDefinition type)
        {
            var pending = hangar.gameObject.AddComponent<PendingDelivery>();
            pending.Source = hangar;
            pending.Previous = previous;
            pending.Owner = owner;
            pending.Type = type;
        }

        private sealed class PendingDelivery : MonoBehaviour
        {
            internal Hangar Source;
            internal GameObject Previous;
            internal FactionHQ Owner;
            internal AircraftDefinition Type;

            internal bool Matches(Aircraft aircraft) =>
                aircraft != null && aircraft.NetworkHQ == Owner && aircraft.definition == Type &&
                aircraft.NetworkspawningHangar == Source && Source.spawnedObject == aircraft.gameObject &&
                !ReferenceEquals(Previous, aircraft.gameObject);

            private void Update()
            {
                if (Source != null)
                {
                    var current = Source.spawnedObject;
                    if (current != null && !ReferenceEquals(Previous, current))
                    {
                        var aircraft = current.GetComponent<Aircraft>();
                        if (Matches(aircraft)) Mark(aircraft);
                    }
                    else if (!Source.Networkavailable && Source.IsFunctional()) return;
                }
                Destroy(this);
            }
        }

        [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.ReturnToInventory))]
        internal static class InventoryReturn
        {
            private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
            {
                MethodInfo original = GameRefs.NativeCore.FactionHqAddSupplyUnit;
                MethodInfo credit = ((System.Action<FactionHQ, UnitDefinition, int, Aircraft>)Credit).Method;
                var codes = new List<CodeInstruction>(instructions);
                int at = original == null ? -1 : codes.FindIndex(op => op.Calls(original));
                if (at < 0 || codes.FindIndex(at + 1, op => op.Calls(original)) >= 0)
                {
                    Plugin.Logger?.LogWarning("Free-airframe stock guard skipped: the native inventory credit changed.");
                    return codes;
                }
                var call = codes[at];
                // Existing branches target the same first instruction.
                call.opcode = OpCodes.Ldarg_0;
                call.operand = null;
                codes.Insert(at + 1, new CodeInstruction(OpCodes.Call, credit));
                return codes;
            }

            private static void Credit(FactionHQ hq, UnitDefinition definition, int count, Aircraft aircraft)
            {
                if (aircraft.GetComponent<SandboxAirframe>() != null) return;
                Hangar hangar = aircraft.NetworkspawningHangar;
                if (hangar != null)
                {
                    var pending = hangar.GetComponent<PendingDelivery>();
                    if (pending != null && pending.Matches(aircraft)) return;
                }
                hq.AddSupplyUnit(definition, count);
            }
        }
    }
}
