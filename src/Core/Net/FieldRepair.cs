using BoscaliSummer.Core.Effects;
using Mirage;
using UnityEngine;

namespace BoscaliSummer.Core.Net;

/// <summary>
/// Repairs in the field, for every peer. The game sends damage to the clients but no repair, so the host repairs a unit's parts
/// with <see cref="Set"/> and then gives the clients the result with <see cref="Send"/>.
/// </summary>
internal static class FieldRepair
{
    /// <summary>Restores an aircraft's systems on its owner's machine; set by the feature that offers full repairs.</summary>
    internal static System.Action<Aircraft> SystemsRepair;

    internal static void Register(ModuleContext ctx) =>
        ctx.AddNetMessage<FieldRepairMessage>(FieldRepairMessage.Write, FieldRepairMessage.Read, onClient: Receive);

    /// <summary>Gives a part its new hit points on this peer, with the paint, lift and joint strength damage derives from them.</summary>
    internal static void Set(UnitPart part, float hitPoints)
    {
        part.hitPoints = Mathf.Min(hitPoints, 100f);
        if (hitPoints >= 100f)
        {
            // What UnitPart.Repair does. Not part.Repair(): AeroPart's puts a hinged part, such as a cargo ramp, metres from its seat.
            part.parentUnit.RemoveSpawnedEffects();
            foreach (DamageEffect effect in part.damageEffects) effect.triggered = false;
        }

        // As in ApplyDamage, but without its onApplyDamage: engines, turrets and AI pilots take any event for a fresh hit.
        if (part.damageMaterial != null && part.damageMaterial.renderers != null)
            foreach (Renderer renderer in part.damageMaterial.renderers)
                if (renderer != null) renderer.material.SetFloat(ShaderIds.HitPoints, part.hitPoints);
        if (!(part is AeroPart aero)) return;
        aero.wingEffectiveness = Mathf.Lerp(0.5f, 1f, part.hitPoints * 0.01f);
        if (!part.parentUnit.LocalSim || aero.joints == null) return;
        float strength = 10f * Mathf.Clamp01((part.hitPoints - part.structuralThreshold) / (100f - part.structuralThreshold));
        foreach (PartJoint joint in aero.joints)
            if (joint != null && joint.joint != null)
            {
                joint.joint.breakForce = joint.breakForce * strength;
                joint.joint.breakTorque = joint.breakTorque * strength;
            }
    }

    /// <summary>Host only: sends the hit points of all the unit's parts. Call it once per unit, and only when a repair changed some.</summary>
    internal static void Send(Unit unit, bool systems = false)
    {
        if (!GameAccess.IsServer() || NetHub.Live == null) return;
        var hitPoints = new float[unit.damageables.Count];
        for (int i = 0; i < hitPoints.Length; i++)
            hitPoints[i] = TryPart(unit, i, out UnitPart part) ? part.hitPoints : float.NaN;
        NetHub.Live.Broadcast(new FieldRepairMessage
        {
            Protocol = FieldRepairMessage.ProtocolVersion, Unit = unit.persistentID.Id, HitPoints = hitPoints, Systems = systems,
        });
    }

    private static void Receive(INetworkPlayer player, FieldRepairMessage message)
    {
        if (GameAccess.IsServer() || !NetHub.IsCurrentServerPeer(player) ||
            message.Protocol != FieldRepairMessage.ProtocolVersion || message.HitPoints == null)
            return;
        try
        {
            if (!UnitRegistry.TryGetUnit(new PersistentID { Id = message.Unit }, out Unit unit) || unit == null) return;
            for (int i = 0; i < message.HitPoints.Length && i < unit.damageables.Count; i++)
            {
                float hitPoints = message.HitPoints[i];
                if (float.IsFinite(hitPoints) && hitPoints <= 100f && TryPart(unit, i, out UnitPart part) && part.hitPoints != hitPoints)
                    Set(part, hitPoints);
            }
            if (message.Systems && unit is Aircraft aircraft && GameManager.IsLocalAircraft(aircraft)) SystemsRepair?.Invoke(aircraft);
        }
        catch (System.Exception ex)
        {
            PatchGuard.Report("FieldRepair.Receive", ex);
        }
    }

    private static bool TryPart(Unit unit, int index, out UnitPart part)
    {
        DamageablePart entry = unit.damageables[index];
        part = entry.Removed ? null : entry.Damageable as UnitPart;
        return part != null && !part.IsDetached();
    }
}
