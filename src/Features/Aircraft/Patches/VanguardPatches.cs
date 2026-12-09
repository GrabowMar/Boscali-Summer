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
        if (!MissionProfile.AllowsModule("vanguard") || __instance == null || __instance.definition == null) return;
        if (SentinelDrone.Attach(__instance) == null) GlaiveDrone.Attach(__instance);
        WeaponArticulation.Attach(__instance);
        MaldxChaff.Attach(__instance);
        OrcaVisuals.Attach(__instance);
        RemoraVisuals.Attach(__instance);
        MaldjEmitter.Attach(__instance);
        HawcxVisuals.Attach(__instance);
        ApogeeVisuals.Attach(__instance);
        KestrelDrone.Attach(__instance);
        HamilcarVisuals.Attach(__instance);
        AlexScreen.Attach(__instance);
        DroneRoster.Track(__instance);
    }
}

[HarmonyPatch(typeof(OpticalSeekerCruiseMissile), nameof(OpticalSeekerCruiseMissile.Initialize))]
internal static class VanguardInitializePatch
{
    private static void Postfix(Missile ___missile, Unit target, GlobalPosition aimpoint)
    {
        if (!MissionProfile.AllowsModule("vanguard") || ___missile == null || !___missile.LocalSim || ___missile.definition == null) return;
        VanguardRole role = VanguardKeys.RoleOf(___missile.definition.jsonKey);
        if (role == VanguardRole.None) return;
        int slot = role == VanguardRole.Drone ? VanguardRegistry.NextDroneSlot(___missile.owner) : 0;
        VanguardRegistry.Add(___missile, new VanguardFlight(___missile, role, target, aimpoint, slot));
    }
}

[HarmonyPatch(typeof(OpticalSeekerCruiseMissile), nameof(OpticalSeekerCruiseMissile.Seek))]
internal static class VanguardSeekPatch
{
    private static bool Prefix(Missile ___missile)
    {
        if (___missile == null || !VanguardRegistry.TryGet(___missile, out VanguardFlight flight)) return true;
        flight.Tick();
        return false;
    }
}

[HarmonyPatch(typeof(OpticalSeekerCruiseMissile), "SlowChecks")]
internal static class VanguardSlowChecksPatch
{
    private static bool Prefix(Missile ___missile)
    {
        if (___missile == null || !VanguardRegistry.TryGet(___missile, out VanguardFlight flight)) return true;
        flight.SlowCheck();
        return false;
    }
}

[HarmonyPatch(typeof(WeaponStation), nameof(WeaponStation.LaunchMount))]
internal static class SkywellLaunchPatch
{
    private static bool Prefix(WeaponStation __instance, Unit owner) =>
        !SkywellFire.Intercept(__instance, owner);
}

[HarmonyPatch(typeof(MountedCargo), nameof(MountedCargo.Fire))]
internal static class SkywellFirePatch
{
    private static bool Prefix(Unit owner, WeaponStation weaponStation) =>
        !SkywellFire.Intercept(weaponStation, owner);
}

internal static class SkywellFire
{
    public static bool Intercept(WeaponStation station, Unit owner)
    {
        if (!SkywellBoard.IsKit(station?.WeaponInfo)) return false;

        if (owner is Aircraft aircraft && aircraft.LocalSim && aircraft.Player != null && !HeldExteriorTrigger(station))
            SkywellNet.RequestToggle(aircraft);
        return true;
    }

    private static bool HeldExteriorTrigger(WeaponStation station)
    {
        if (!Rewired.ReInput.isReady || station.Weapons.Count == 0 || station.Weapons[0] == null ||
            SkywellBoard.ExteriorAnchor(station.Weapons[0].transform) == null) return false;

        Rewired.Player input = Rewired.ReInput.players.GetPlayer(0);
        return input != null && input.GetButton("Fire") && !input.GetButtonDown("Fire");
    }
}

[HarmonyPatch(typeof(Pilot), nameof(Pilot.Pilot_OnAeroInputsApplied))]
internal static class SkywellHoldPatch
{
    private static void Postfix(Pilot __instance) => SkywellVisuals.SteerAfterPilot(__instance);
}

[HarmonyPatch(typeof(Aircraft), nameof(Aircraft.FilterInputs))]
internal static class SkywellFilterPatch
{
    private static bool Prefix(Aircraft __instance) => SkywellVisuals.MayFilter(__instance);
}

[HarmonyPatch(typeof(Gun), nameof(Gun.Fire))]
internal static class LanceFirePatch
{
    private static bool Prefix(Gun __instance, WeaponStation weaponStation)
    {
        if (__instance == null || weaponStation == null || !LanceService.IsLance(__instance)) return true;
        LanceService.Hold(__instance, weaponStation);
        return false;
    }
}

[HarmonyPatch(typeof(Missile), "DetectCollisions")]
internal static class TorpedoCollisionsPatch
{
    private static bool Prefix(Missile __instance)
    {
        if (__instance == null || !VanguardRegistry.TryGet(__instance, out VanguardFlight flight)) return true;
        return flight.Role == VanguardRole.Torpedo ? !flight.SwimTick() : !flight.OwnsGroundContact;
    }
}

[HarmonyPatch(typeof(Gun), nameof(Gun.AttachToHardpoint))]
internal static class LanceAttachPatch
{
    private static void Postfix(Gun __instance, Aircraft aircraft)
    {
        if (__instance == null || aircraft == null || __instance.info == null || !__instance.info.name.Contains(VanguardKeys.LanceInfo)) return;
        LanceService.Register(__instance, aircraft);
    }
}

[HarmonyPatch(typeof(Gun), nameof(Gun.RemoteSingleFire))]
internal static class LanceRemoteShotPatch
{
    private const float FreshSeconds = 1.5f, DefaultPower = 0.6f, ReplayGuard = 0.15f;

    private static bool Prefix(Gun __instance, out LancePod __state)
    {
        __state = null;
        if (!LanceService.Pods.TryGetValue(__instance, out LancePod pod) || pod.Owner) return true;

        if (Time.time - pod.ShotAt < ReplayGuard) return false;
        __state = pod;
        __instance.tracerSize = LanceCapacitor.Tracer(PowerOf(pod));
        return true;
    }

    private static void Postfix(LancePod __state)
    {
        if (__state == null) return;
        float power = PowerOf(__state);
        __state.ShotAt = Time.time;
        __state.LastPower = power;
        __state.RemoteCharge = 0f;
        if (__state.View != null) __state.View.PlayShot(power);
    }

    private static float PowerOf(LancePod pod) => Time.time - pod.FxAt <= FreshSeconds ? pod.FxPower : DefaultPower;
}

[HarmonyPatch(typeof(DamageEffects), nameof(DamageEffects.ArmorPenetrate))]
internal static class LanceArmorPenetratePatch
{
    private static bool Prefix(Vector3 position, Vector3 velocity, float muzzleVelocity, float pierceDamage, float blastDamage, PersistentID dealerID)
    {
        if (!LanceCapacitor.IsSignature(pierceDamage, muzzleVelocity, blastDamage) || !GameAccess.IsServer()) return true;
        LanceServer.Resolve(position, velocity, dealerID);
        return false;
    }
}

[HarmonyPatch(typeof(TurbineEngine), nameof(TurbineEngine.Throttle))]
internal static class LanceTurbineThrottlePatch
{
    private static void Postfix(TurbineEngine __instance)
    {
        float factor = LanceEngineDraw.ThrottleFactor(__instance);
        if (factor < 1f) __instance.throttle *= factor;
    }
}

[HarmonyPatch(typeof(TargetDetector), nameof(TargetDetector.DetectTarget))]
internal static class HawcxGlowPatch
{
    private static bool Prefix(Unit target) =>
        VanguardFlight.HawcxGlowing.Count == 0 || !(target is Missile m) || !VanguardFlight.HawcxGlowing.Contains(m);
}
