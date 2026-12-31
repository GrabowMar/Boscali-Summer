using System;
using System.Reflection;
using UnityEngine;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using BoscaliSummer.Features.Airframes.Runtime;
using HarmonyLib;

namespace BoscaliSummer.Features.Airframes.Patches;

[HarmonyPatch(typeof(Missile), "StartMissile")]
internal static class VanguardArticulationPatch
{
    private static void Postfix(Missile __instance)
    {
        try
        {
            if (!MissionProfile.AllowsModule("vanguard") || __instance == null || __instance.definition == null) return;
            string key = __instance.definition.jsonKey;
            if (string.IsNullOrEmpty(key) || !key.StartsWith("VG_", StringComparison.Ordinal)) return;
            Vanguard2EwWiring.SwapStoreArt(__instance);
            WeaponArticulation.Attach(__instance);
            MaldxChaff.Attach(__instance);
            OrcaVisuals.Attach(__instance);
            RemoraVisuals.Attach(__instance);
            HawcxVisuals.Attach(__instance);
            ApogeeVisuals.Attach(__instance);
            KestrelDrone.Attach(__instance);
            HamilcarVisuals.Attach(__instance);
            AlexScreen.Attach(__instance);
            VanguardSound.Attach(__instance, __instance.definition.jsonKey);
            Vanguard2EwWiring.AttachMissile(__instance);
            Vanguard2OrdnanceWiring.AttachMissile(__instance);
            Vanguard2GroundWiring.AttachMissile(__instance);
            DroneRoster.Track(__instance);
        }
        catch (Exception ex) { PatchGuard.Report(nameof(VanguardArticulationPatch), ex); }
    }
}

[HarmonyPatch(typeof(OpticalSeekerCruiseMissile), nameof(OpticalSeekerCruiseMissile.Initialize))]
internal static class VanguardInitializePatch
{
    private static void Postfix(Missile ___missile, Unit target, GlobalPosition aimpoint)
    {
        try
        {
            if (!MissionProfile.AllowsModule("vanguard") || ___missile == null || !___missile.LocalSim || ___missile.definition == null) return;
            VanguardRole role = VanguardKeys.RoleOf(___missile.definition.jsonKey);
            if (role == VanguardRole.None) return;
            int slot = role == VanguardRole.Drone ? VanguardRegistry.NextDroneSlot(___missile.owner) : 0;
            VanguardRegistry.Add(___missile, new VanguardFlight(___missile, role, target, aimpoint, slot));
        }
        catch (Exception ex) { PatchGuard.Report(nameof(VanguardInitializePatch), ex); }
    }
}

[HarmonyPatch(typeof(OpticalSeekerCruiseMissile), nameof(OpticalSeekerCruiseMissile.Seek))]
internal static class VanguardSeekPatch
{
    private static bool Prefix(Missile ___missile)
    {
        try
        {
            if (___missile == null || !VanguardRegistry.TryGet(___missile, out VanguardFlight flight)) return true;
            flight.Tick();
            return false;
        }
        catch (Exception ex) { PatchGuard.Report(nameof(VanguardSeekPatch), ex); return true; }
    }
}

[HarmonyPatch(typeof(OpticalSeekerCruiseMissile), "SlowChecks")]
internal static class VanguardSlowChecksPatch
{
    private static bool Prefix(Missile ___missile)
    {
        try
        {
            if (___missile == null || !VanguardRegistry.TryGet(___missile, out VanguardFlight flight)) return true;
            flight.SlowCheck();
            return false;
        }
        catch (Exception ex) { PatchGuard.Report(nameof(VanguardSlowChecksPatch), ex); return true; }
    }
}

// An unarmed RpcDetonate skips Missile.Disappear, so a shot-down or spent drone flew on intact and blinked out at DelayedDestroy (2 s).
// Runs on every observer; BlastFrag damage already happened in the RPC, everything here only draws.
[HarmonyPatch]
internal static class DroneWreckPatch
{
    private const float ReplayYield = 10f, LowPass = 10f, FallProbe = 400f, DebrisSeconds = 6f;

    private static MethodBase TargetMethod() => GameRefs.NativeCore.MissileRpcDetonate;
    private static bool Prepare() => TargetMethod() != null;

    private static void Postfix(Missile __instance, bool armed, bool hitArmor, bool hitTerrain, Vector3 normal)
    {
        try
        {
            if (armed || __instance == null || __instance.definition == null || __instance.rb == null ||
                !VanguardKeys.IsSteerable(VanguardKeys.RoleOf(__instance.definition.jsonKey))) return;
            Vector3 at = __instance.transform.position, velocity = __instance.rb.linearVelocity;
            // Wreck first: it detaches the art that falls as debris, which Disappear would otherwise hide.
            try { if (!GameManager.IsHeadless) Wreck(__instance, at, velocity, hitArmor, hitTerrain, normal); }
            finally
            {
                __instance.Disappear();
                __instance.rb.isKinematic = true;
            }
        }
        catch (Exception ex) { PatchGuard.Report(nameof(DroneWreckPatch), ex); }
    }

    private static void Wreck(Missile drone, Vector3 at, Vector3 velocity, bool hitArmor, bool hitTerrain, Vector3 normal)
    {
        float yield = drone.GetYield();
        Missile.Warhead warhead = drone.warhead;
        // Past 200 the stock effect carries a damaging Shockwave, which a dud must not get.
        if (yield >= ReplayYield && yield <= 200f && warhead != null && warhead.airEffect != null)
        {
            // Replays the stock armed effect pick (underwater, terrain, armor, water surface, air) for the Remora/Manta/HAWC-X.
            warhead.detonated = false;
            warhead.Detonate(drone.rb, drone.ownerID, at, normal, true, yield, hitArmor, hitTerrain);
            return;
        }
        // MALD, KESTREL and HAMILCAR carry no real blast: low down they kick up dirt or spray, higher up the airframe falls away.
        bool ground = Physics.Raycast(at, Vector3.down, out RaycastHit hit, FallProbe, PhysicsLayers.StaticsMask) && hit.point.y > Datum.LocalSeaY;
        float drop = at.y - (ground ? hit.point.y : Datum.LocalSeaY);
        if (drop >= LowPass)
        {
            Transform visual = drone.transform.Find("VanguardVisual");
            if (visual == null) return;
            // The debris has no collider, so it goes when it reaches the surface instead of sinking through it.
            // No linear drag: the drag-free fall time below is then exact over flat ground (0.15 drag ended it up to ~20 m short).
            float g = Mathf.Max(0.1f, -Physics.gravity.y);
            float fall = (velocity.y + Mathf.Sqrt(velocity.y * velocity.y + 2f * g * drop)) / g;
            VfxBuild.DetachDebris(visual, 50f, 0f, 0.2f, velocity, UnityEngine.Random.insideUnitSphere * 2f, Mathf.Min(DebrisSeconds, fall));
            return;
        }
        GameObject prefab = ground ? GameAssets.i.rotorStrike_dirt : GameAssets.i.rotorStrike_water;
        if (prefab == null) return;
        GameObject puff = UnityEngine.Object.Instantiate(prefab, Datum.origin);
        puff.transform.SetPositionAndRotation(ground ? hit.point : new Vector3(at.x, Datum.LocalSeaY, at.z),
            Quaternion.LookRotation(Vector3.up + new Vector3(velocity.x, 0f, velocity.z) * 0.1f));
        UnityEngine.Object.Destroy(puff, 20f);
    }
}

[HarmonyPatch(typeof(WeaponStation), nameof(WeaponStation.LaunchMount))]
internal static class SkywellLaunchPatch
{
    private static bool Prefix(WeaponStation __instance, Unit owner)
    {
        try { return !SkywellFire.Intercept(__instance, owner); }
        catch (Exception ex) { PatchGuard.Report(nameof(SkywellLaunchPatch), ex); return true; }
    }
}

internal static class SkywellFire
{
    public static bool Intercept(WeaponStation station, Unit owner)
    {
        if (station == null) return false;
        if (!SkywellBoard.IsKit(station.WeaponInfo))
            return owner is Aircraft carrier && SkywellCargo.HoldsFire(station, carrier, HeldTrigger());

        if (owner is Aircraft aircraft && aircraft.LocalSim && aircraft.Player != null && !HeldExteriorTrigger(station))
            SkywellNet.RequestToggle(aircraft);
        return true;
    }

    private static bool HeldExteriorTrigger(WeaponStation station) =>
        station.Weapons.Count > 0 && station.Weapons[0] != null && SkywellBoard.ExteriorAnchor(station.Weapons[0].transform) != null && HeldTrigger();

    // Fire held since an earlier frame: one press is one toggle.
    private static bool HeldTrigger()
    {
        if (!Rewired.ReInput.isReady) return false;
        Rewired.Player input = Rewired.ReInput.players.GetPlayer(0);
        return input != null && input.GetButton("Fire") && !input.GetButtonDown("Fire");
    }
}

[HarmonyPatch(typeof(Pilot), nameof(Pilot.Pilot_OnAeroInputsApplied))]
internal static class SkywellHoldPatch
{
    private static void Postfix(Pilot __instance)
    {
        try { SkywellVisuals.SteerAfterPilot(__instance); }
        catch (Exception ex) { PatchGuard.Report(nameof(SkywellHoldPatch), ex); }
    }
}

[HarmonyPatch(typeof(Aircraft), nameof(Aircraft.FilterInputs))]
internal static class SkywellFilterPatch
{
    private static bool Prefix(Aircraft __instance)
    {
        try { return SkywellVisuals.MayFilter(__instance); }
        catch (Exception ex) { PatchGuard.Report(nameof(SkywellFilterPatch), ex); return true; }
    }
}

[HarmonyPatch(typeof(Gun), nameof(Gun.Fire))]
internal static class LanceFirePatch
{
    private static bool Prefix(Gun __instance, WeaponStation weaponStation)
    {
        try
        {
            if (__instance == null || weaponStation == null || !LanceService.IsLance(__instance)) return true;
            LanceService.Hold(__instance, weaponStation);
            return false;
        }
        catch (Exception ex) { PatchGuard.Report(nameof(LanceFirePatch), ex); return true; }
    }
}

[HarmonyPatch(typeof(Missile), "DetectCollisions")]
internal static class TorpedoCollisionsPatch
{
    private static bool Prefix(Missile __instance)
    {
        try
        {
            if (__instance == null) return true;
            if (Vanguard2OrdnanceWiring.OwnsCollision(__instance) || Vanguard2GroundWiring.OwnsGroundContact(__instance)) return false;
            if (!VanguardRegistry.TryGet(__instance, out VanguardFlight flight)) return true;
            return flight.Role == VanguardRole.Torpedo ? !flight.SwimTick() : !flight.OwnsGroundContact;
        }
        catch (Exception ex) { PatchGuard.Report(nameof(TorpedoCollisionsPatch), ex); return true; }
    }
}

[HarmonyPatch(typeof(Gun), nameof(Gun.AttachToHardpoint))]
internal static class LanceAttachPatch
{
    private static void Postfix(Gun __instance, Aircraft aircraft)
    {
        try
        {
            if (__instance == null || aircraft == null || __instance.info == null || !__instance.info.name.Contains(VanguardKeys.LanceInfo)) return;
            LanceService.Register(__instance, aircraft);
        }
        catch (Exception ex) { PatchGuard.Report(nameof(LanceAttachPatch), ex); }
    }
}

[HarmonyPatch(typeof(Gun), nameof(Gun.RemoteSingleFire))]
internal static class LanceRemoteShotPatch
{
    private const float FreshSeconds = 1.5f, DefaultPower = 0.6f, ReplayGuard = 0.15f;

    private static bool Prefix(Gun __instance, out LancePod __state)
    {
        __state = null;
        try
        {
            if (__instance == null || !LanceService.Pods.TryGetValue(__instance, out LancePod pod) || pod.Owner) return true;

            if (Time.time - pod.ShotAt < ReplayGuard) return false;
            __state = pod;
            __instance.tracerSize = LanceCapacitor.Tracer(PowerOf(pod));
            return true;
        }
        catch (Exception ex) { __state = null; PatchGuard.Report(nameof(LanceRemoteShotPatch), ex); return true; }
    }

    private static void Postfix(LancePod __state)
    {
        try
        {
            if (__state == null) return;
            float power = PowerOf(__state);
            __state.ShotAt = Time.time;
            __state.LastPower = power;
            __state.RemoteCharge = 0f;
            if (__state.View != null) __state.View.PlayShot(power);
        }
        catch (Exception ex) { PatchGuard.Report(nameof(LanceRemoteShotPatch), ex); }
    }

    private static float PowerOf(LancePod pod) => Time.time - pod.FxAt <= FreshSeconds ? pod.FxPower : DefaultPower;
}

[HarmonyPatch(typeof(DamageEffects), nameof(DamageEffects.ArmorPenetrate))]
internal static class LanceArmorPenetratePatch
{
    private static bool Prefix(Vector3 position, Vector3 velocity, float muzzleVelocity, float pierceDamage, float blastDamage, PersistentID dealerID)
    {
        try
        {
            if (!LanceCapacitor.IsSignature(pierceDamage, muzzleVelocity, blastDamage) || !GameAccess.IsServer()) return true;
            LanceServer.Resolve(position, velocity, dealerID);
            return false;
        }
        catch (Exception ex) { PatchGuard.Report(nameof(LanceArmorPenetratePatch), ex); return true; }
    }
}

[HarmonyPatch(typeof(TurbineEngine), nameof(TurbineEngine.Throttle))]
internal static class LanceTurbineThrottlePatch
{
    private static void Postfix(TurbineEngine __instance)
    {
        try
        {
            if (!LanceEngineDraw.HasActive || __instance == null) return;
            float factor = LanceEngineDraw.ThrottleFactor(__instance);
            if (factor < 1f) __instance.throttle *= factor;
        }
        catch (Exception ex) { PatchGuard.Report(nameof(LanceTurbineThrottlePatch), ex); }
    }
}

[HarmonyPatch(typeof(TargetDetector), nameof(TargetDetector.DetectTarget))]
internal static class HawcxGlowPatch
{
    private static bool Prefix(Unit target)
    {
        try
        {
            return VanguardFlight.HawcxGlowing.Count == 0 || !(target is Missile m) || !VanguardFlight.HawcxGlowing.Contains(m);
        }
        catch (Exception ex) { PatchGuard.Report(nameof(HawcxGlowPatch), ex); return true; }
    }
}
