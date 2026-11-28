using HarmonyLib;
using BoscaliSummer.Features.Vanguard.Domain;
using BoscaliSummer.Features.Vanguard.Presentation;
using BoscaliSummer.Features.Vanguard.Runtime;

namespace BoscaliSummer.Features.Vanguard.Patches
{
    [HarmonyPatch(typeof(Missile), "StartMissile")]
    internal static class VanguardArticulationPatch
    {
        private static void Postfix(Missile __instance)
        {
            if (__instance == null || __instance.definition == null) return;
            if (SentinelDrone.Attach(__instance) == null) GlaiveDrone.Attach(__instance);
            WeaponArticulation.Attach(__instance);
            MaldxChaff.Attach(__instance);
            OrcaVisuals.Attach(__instance);
            RemoraVisuals.Attach(__instance);
            MaldjEmitter.Attach(__instance);
            HawcxVisuals.Attach(__instance);
            KestrelDrone.Attach(__instance);
            HamilcarVisuals.Attach(__instance);
            if (VanguardKeys.RoleOf(__instance.definition.jsonKey) == VanguardRole.Towed) TowAnchor.Capture(__instance);
            DroneRoster.Track(__instance);
        }
    }

    [HarmonyPatch(typeof(OpticalSeekerCruiseMissile), nameof(OpticalSeekerCruiseMissile.Initialize))]
    internal static class VanguardInitializePatch
    {
        private static void Postfix(Missile ___missile, Unit target, GlobalPosition aimpoint)
        {
            if (___missile == null || !___missile.LocalSim || ___missile.definition == null) return;
            VanguardRole role = VanguardKeys.RoleOf(___missile.definition.jsonKey);
            if (role == VanguardRole.None) return;
            if (role == VanguardRole.Towed) VanguardRegistry.CutTowed(___missile.owner);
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
                Networking.SkywellNet.RequestToggle(aircraft);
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
        private static void Postfix(Pilot __instance) => Presentation.SkywellVisuals.SteerAfterPilot(__instance);
    }

    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.FilterInputs))]
    internal static class SkywellFilterPatch
    {
        private static bool Prefix(Aircraft __instance) => Presentation.SkywellVisuals.MayFilter(__instance);
    }

    [HarmonyPatch(typeof(Gun), nameof(Gun.Fire))]
    internal static class LanceFirePatch
    {
        private static bool Prefix(Gun __instance, WeaponStation weaponStation)
        {
            if (__instance == null || weaponStation == null || !LanceService.IsLance(__instance)) return true;
            if (!LanceAccess.Ensure()) return true;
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
}
