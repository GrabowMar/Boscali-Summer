using BoscaliSummer.Core.Effects;
using Mirage;
using UnityEngine;

namespace BoscaliSummer.Core.Net;

/// <summary>Implemented by per-part custom skin controllers (e.g. AirframeSkin) that manage their own _HitPoints materials.</summary>
internal interface ICustomDamageSkin
{
    void SyncDamageSkin();
}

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
            if (part.parentUnit != null) part.parentUnit.RemoveSpawnedEffects();
            if (part.damageEffects != null)
                foreach (DamageEffect effect in part.damageEffects)
                    if (effect != null) effect.triggered = false;
        }

        // As in ApplyDamage, but without its onApplyDamage: engines, turrets and AI pilots take any event for a fresh hit.
        if (part.TryGetComponent(out ICustomDamageSkin customSkin))
        {
            customSkin.SyncDamageSkin();
        }
        else if (part.damageMaterial != null && part.damageMaterial.renderers != null)
        {
            foreach (Renderer renderer in part.damageMaterial.renderers)
            {
                if (renderer == null) continue;
                Material shared = renderer.sharedMaterial;
                if (shared == null || !shared.HasProperty(ShaderIds.HitPoints) ||
                    Mathf.Abs(shared.GetFloat(ShaderIds.HitPoints) - part.hitPoints) <= 0.01f)
                    continue;
                renderer.material.SetFloat(ShaderIds.HitPoints, part.hitPoints);
            }
        }
        if (!(part is AeroPart aero)) return;
        aero.wingEffectiveness = Mathf.Lerp(0.5f, 1f, part.hitPoints * 0.01f);
        if (part.parentUnit == null || !part.parentUnit.LocalSim || aero.joints == null) return;
        float span = 100f - part.structuralThreshold;
        float strength = span > 1e-4f ? 10f * Mathf.Clamp01((part.hitPoints - part.structuralThreshold) / span) : 10f;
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
        if (!GameAccess.IsServer() || NetHub.Live == null || unit == null || unit.damageables == null) return;
        int count = System.Math.Min(unit.damageables.Count, byte.MaxValue);
        var hitPoints = new float[count];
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
                if (float.IsFinite(hitPoints) && hitPoints >= 0f && hitPoints <= 100f && TryPart(unit, i, out UnitPart part) && part.hitPoints != hitPoints)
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
