using System;
using System.Collections.Generic;
using System.Reflection;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using BoscaliSummer.Features.Airframes.Runtime;
using HarmonyLib;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Patches;

[HarmonyPatch]
internal static class Hx42AeroInitializePatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.AeroPartOnInitialize;

    [HarmonyPrepare]
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static void Prefix(AeroPart __instance)
    {
        try
        {
            if (__instance == null || !(__instance.parentUnit is Aircraft ac) || !Hx42Template.Is(ac)) return;
            Hx42Template.PrepareAeroPart(__instance);
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(Hx42AeroInitializePatch), e);
        }
    }
}

[HarmonyPatch]
internal static class Hx42SetComplexPhysicsPatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.AircraftSetComplexPhysics;

    [HarmonyPrepare]
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPostfix]
    private static void Postfix(Aircraft __instance)
    {
        try
        {
            if (__instance == null || !Hx42Template.Is(__instance)) return;
            if (__instance.TryGetComponent(out Hx42CollisionFilter filter) && filter != null)
                filter.IgnoreInternalContacts();
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(Hx42SetComplexPhysicsPatch), e);
        }
    }
}

[HarmonyPatch]
internal static class Hx42SpawnWeaponsPatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.WeaponManagerSpawnWeapons;

    [HarmonyPrepare]
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPostfix]
    private static void Postfix(Aircraft ___aircraft)
    {
        try
        {
            if (___aircraft == null || !Hx42Template.Is(___aircraft)) return;
            if (___aircraft.TryGetComponent(out Hx42CollisionFilter filter) && filter != null)
                filter.IgnoreInternalContacts();
            if (___aircraft.TryGetComponent(out Hx42WeaponState weapons) && weapons != null)
                weapons.OnWeaponsSpawned();
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(Hx42SpawnWeaponsPatch), e);
        }
    }
}

[HarmonyPatch]
internal static class Hx42LiveryPatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.UnitPartSetLivery;

    [HarmonyPrepare]
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static bool Prefix(UnitPart __instance)
    {
        if (!MissionProfile.AllowsModule(Hx42Template.Subsystem)) return true;
        try
        {
            if (__instance == null || !(__instance.parentUnit is Aircraft ac) || !Hx42Template.Is(ac))
                return true;
            if (ac.TryGetComponent(out Hx42LiverySwapper swapper) && swapper != null)
                swapper.SyncFromNetworkKey();
            return false;
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(Hx42LiveryPatch), e);
            return true;
        }
    }
}

[HarmonyPatch]
internal static class Hx42TurbojetFixedUpdatePatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.TurbojetFixedUpdate;

    [HarmonyPrepare]
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static void Prefix(Turbojet __instance)
    {
        try
        {
            if (__instance != null && Hx42Propulsion.Jets.TryGetValue(__instance, out Hx42Propulsion prop) && prop != null)
                prop.OnTurbojetFixedUpdate(__instance);
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(Hx42TurbojetFixedUpdatePatch) + ".Prefix", e);
        }
    }
}

[HarmonyPatch]
internal static class Hx42FlyByWirePatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.ControlsFilterFlyByWireFilter;

    [HarmonyPrepare]
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static void Prefix(
        ControlsFilter.FlyByWire __instance,
        Aircraft aircraft,
        ControlInputs inputs,
        ref bool stabilityAssist,
        out Hx42Propulsion.FbwRestoreState __state)
    {
        __state = default;
        try
        {
            if (Hx42Propulsion.Active.Count == 0 || aircraft == null || !Hx42Template.Is(aircraft)) return;
            if (aircraft.TryGetComponent(out Hx42Propulsion prop) && prop != null)
                prop.OnFlyByWirePrefix(__instance, inputs, ref stabilityAssist, out __state);
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(Hx42FlyByWirePatch) + ".Prefix", e);
        }
    }

    [HarmonyPostfix]
    private static void Postfix(ControlsFilter.FlyByWire __instance, ControlInputs inputs, Hx42Propulsion.FbwRestoreState __state)
    {
        if (!__state.Active || __instance == null) return;
        try
        {
            Hx42Propulsion.OnFlyByWirePostfix(__instance, inputs, __state);
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(Hx42FlyByWirePatch) + ".Postfix", e);
        }
    }
}

// 48-degree reclined COFFIN seat + liquid-filled anti-G suit raises sustained G tolerance before AircraftTuning scales CGS.
[HarmonyPatch]
internal static class Hx42GlocPatch
{
    private static MethodBase TargetMethod() => GameRefs.TheaterAndAiRefs.PilotPlayerStateEnterState;

    [HarmonyPrepare]
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPostfix]
    private static void Postfix(PilotPlayerState __instance, Pilot pilot)
    {
        try
        {
            if (__instance == null || pilot == null || pilot.aircraft == null || !Hx42Template.Is(pilot.aircraft)) return;
            GLOC gloc = __instance.gloc != null ? __instance.gloc : pilot.GetComponent<GLOC>();
            if (gloc != null && gloc.bloodPumpRate < Hx42Domain.ReclinedSeatBloodPumpRate)
                gloc.bloodPumpRate = Hx42Domain.ReclinedSeatBloodPumpRate;
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(Hx42GlocPatch), e);
        }
    }
}

[HarmonyPatch]
internal static class Hx42StatusInitializePatch
{
    private static MethodBase TargetMethod() => GameRefs.UiRefs.StatusDisplayInitialize;

    [HarmonyPrepare]
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static void Prefix(StatusDisplay __instance, Aircraft aircraft)
    {
        try
        {
            if (__instance == null || !Hx42Template.Is(aircraft) || __instance.statusDisplays == null) return;
            AeroPart rootPart = aircraft.GetComponent<AeroPart>();
            if (rootPart == null) return;
            string liveRootName = rootPart.gameObject.name;
            for (int i = 0; i < __instance.statusDisplays.Count; i++)
            {
                PartStatusDisplay disp = __instance.statusDisplays[i];
                if (disp == null || disp.partImage == null) continue;
                string tileName = disp.partImage.gameObject.name;
                if (tileName == Hx42Domain.JsonKey || tileName == Hx42Domain.JsonKey + "(Clone)")
                {
                    disp.partImage.gameObject.name = liveRootName;
                    break;
                }
            }
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(Hx42StatusInitializePatch) + ".Prefix", e);
        }
    }

    [HarmonyPostfix]
    private static void Postfix(StatusDisplay __instance, Aircraft aircraft)
    {
        try
        {
            if (__instance == null || !Hx42Template.Is(aircraft) || aircraft.partLookup == null) return;
            foreach (UnitPart part in aircraft.partLookup)
            {
                if (part == null) continue;
                foreach (IReportDamage reporter in part.GetComponentsInChildren<IReportDamage>(true))
                {
                    if (reporter is not Component component ||
                        component.GetComponentInParent<UnitPart>(true) != part ||
                        __instance.damageReporters.Contains(reporter))
                        continue;
                    reporter.onReportDamage += __instance.StatusDisplay_OnReportDamage;
                    __instance.damageReporters.Add(reporter);
                }
            }
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(Hx42StatusInitializePatch), e);
        }
    }
}

[HarmonyPatch]
internal static class Hx42StatusReportPatch
{
    private static MethodBase TargetMethod() => GameRefs.UiRefs.StatusDisplayOnReportDamage;

    [HarmonyPrepare]
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPostfix]
    private static void Postfix(StatusDisplay __instance)
    {
        try
        {
            if (__instance != null && __instance.statusDisplays.Count == 0 && Hx42Template.Is(__instance.aircraft))
                __instance.DisplayDamage();
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(Hx42StatusReportPatch), e);
        }
    }
}

[HarmonyPatch]
internal static class Hx42CoilgunBulletAddPatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.BulletSimAddBullet;

    [HarmonyPrepare]
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static void Prefix(
        Transform muzzle,
        ref Vector3 inheritedVelocity,
        ref Unit target,
        WeaponInfo ___weaponInfo,
        Unit ___owner)
    {
        try
        {
            if (___weaponInfo == null || !ReferenceEquals(___weaponInfo, Hx42GunStore.GunInfo)) return;
            if (!Hx42CoilgunGuidance.TryGetController(___owner, out Hx42CoilgunController ctrl) || ctrl == null) return;

            target = ctrl.ResolveTargetForShot(muzzle, target);
            ctrl.NotifyShotFired(muzzle);

            // Asymmetric exit-stator electromagnetic flux vectoring (up to 6.5 deg, 68% of intercept lead angle)
            // leaving ~32% residual lead angle for visible in-flight 28 G ProNav tracer curvature onto off-boresight bandits.
            if (target != null && !target.disabled && muzzle != null)
            {
                Vector3 acVel = ctrl.OwnerVelocity;
                Vector3 shotVel = inheritedVelocity - acVel;
                float muzSpd = shotVel.magnitude;
                if (muzSpd > 200f)
                {
                    Vector3 boreDir = muzzle.forward;
                    Vector3 tgtPos = Hx42CoilgunGuidance.GetTargetAimPoint(target);
                    Vector3 tgtVel = target.rb != null ? target.rb.linearVelocity : Vector3.zero;
                    Vector3 rel = tgtPos - muzzle.position;
                    float range = rel.magnitude;
                    if (range > 20f)
                    {
                        float closing = Mathf.Max(400f, muzSpd + Vector3.Dot(acVel - tgtVel, rel / range));
                        float tGo = Mathf.Clamp(range / closing, 0f, 2.0f);
                        Vector3 leadVec = rel + (tgtVel - acVel) * tGo;
                        if (leadVec.sqrMagnitude > 1f)
                        {
                            Vector3 leadDir = leadVec.normalized;
                            float leadAngleDeg = Vector3.Angle(boreDir, leadDir);
                            if (leadAngleDeg > 0.25f && leadAngleDeg <= 24f)
                            {
                                float fluxDeg = Mathf.Min(6.5f, leadAngleDeg * 0.68f);
                                Vector3 fluxDir = Vector3.RotateTowards(boreDir, leadDir, fluxDeg * Mathf.Deg2Rad, 0f).normalized;
                                inheritedVelocity = acVel + fluxDir * muzSpd;
                            }
                        }
                    }
                }
            }
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(Hx42CoilgunBulletAddPatch) + ".Prefix", e);
        }
    }

    [HarmonyPostfix]
    private static void Postfix(
        Transform muzzle,
        Unit target,
        WeaponInfo ___weaponInfo,
        Unit ___owner,
        List<BulletSim.Bullet> ___bullets)
    {
        try
        {
            if (___weaponInfo == null || !ReferenceEquals(___weaponInfo, Hx42GunStore.GunInfo) ||
                ___bullets == null || ___bullets.Count == 0)
                return;

            BulletSim.Bullet bullet = ___bullets[___bullets.Count - 1];
            if (bullet == null) return;
            // Disable vanilla 100 m / 10%-dud proximity fuze so EM-42's precision 22 m segment-CPA fuze governs airbursts.
            bullet.proximityFuse = false;
            if (!bullet.active) return;

            Hx42CoilgunGuidance.TryGetController(___owner, out Hx42CoilgunController ctrl);
            Vector3 boreDir = ___owner != null ? ___owner.transform.forward
                : (muzzle != null ? muzzle.forward : bullet.velocity.normalized);
            Hx42CoilgunGuidance.RegisterBullet(bullet, ___owner, ctrl, boreDir, target);
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(Hx42CoilgunBulletAddPatch) + ".Postfix", e);
        }
    }
}

[HarmonyPatch]
internal static class Hx42CoilgunTrajectoryPatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.BulletTrajectoryTrace;

    [HarmonyPrepare]
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static bool Prefix(
        BulletSim.Bullet __instance,
        Transform muzzle,
        WeaponInfo info,
        Unit owner,
        ParticleEffectManager.PrefabEffect[] impactEffects,
        float tracerSize,
        bool visualOnly,
        float deltaTime,
        bool hasCamera,
        GlobalPosition cameraPos,
        Vector3 cameraVelocity,
        float cameraFov)
    {
        try
        {
            if (__instance == null || !__instance.active || info == null ||
                !ReferenceEquals(info, Hx42GunStore.GunInfo))
                return true;

            // Clear vanilla proximity fuse on frame 0 too (BulletSim.AddBullet invokes TrajectoryTrace with
            // muzzle != null before its Postfix runs), so <100 m shots never bypass EM-42's 65 m / 90 m safety gates.
            __instance.proximityFuse = false;

            if (muzzle != null)
                return true;

            if (!Hx42CoilgunGuidance.TryGetTrack(__instance, out Hx42CoilgunGuidance.BulletTrack track) || track == null)
                return true;

            Unit tgt = track.Target != null && !track.Target.disabled
                ? track.Target
                : (track.Controller != null ? track.Controller.CurrentGuidanceTarget : null);
            bool validTgt = tgt != null && !tgt.disabled;

            Vector3 curPos = __instance.position.ToLocalPosition();
            Vector3 tgtPos = validTgt ? Hx42CoilgunGuidance.GetTargetAimPoint(tgt) : Vector3.zero;
            Vector3 tgtVel = validTgt && tgt.rb != null ? tgt.rb.linearVelocity : Vector3.zero;
            float armorTier = validTgt && tgt.definition != null ? tgt.definition.armorTier : 0f;
            bool hasBoresight = owner != null && !owner.disabled;
            Vector3 boreDir = hasBoresight ? owner.transform.forward : track.LaunchDir;

            Hx42CoilgunSteerResult steer = Hx42Domain.EvaluateCoilgunSteering(
                curPos.x, curPos.y, curPos.z,
                __instance.velocity.x, __instance.velocity.y, __instance.velocity.z,
                track.LaunchDir.x, track.LaunchDir.y, track.LaunchDir.z,
                validTgt,
                tgtPos.x, tgtPos.y, tgtPos.z,
                tgtVel.x, tgtVel.y, tgtVel.z,
                armorTier,
                hasBoresight,
                boreDir.x, boreDir.y, boreDir.z,
                deltaTime);

            __instance.velocity = new Vector3(steer.Vx, steer.Vy, steer.Vz);
            if (steer.TurnDeltaDeg > 1e-4f && track.Controller != null)
                track.Controller.RecordSteeredTick(steer.Mode);

            float stepDist = __instance.velocity.magnitude * deltaTime;
            if (validTgt)
            {
                Hx42Domain.EvaluateCoilgunSegmentCpa(
                    curPos.x, curPos.y, curPos.z,
                    __instance.velocity.x, __instance.velocity.y, __instance.velocity.z,
                    tgtPos.x, tgtPos.y, tgtPos.z,
                    tgtVel.x, tgtVel.y, tgtVel.z,
                    deltaTime,
                    out float tCpa,
                    out float startDist,
                    out float cpaDist,
                    out float endDist,
                    out float bx,
                    out float by,
                    out float bz);

                Hx42CoilgunFuzeResult fuze = Hx42Domain.EvaluateCoilgunSegmentFuze(
                    track.DistTraveledM,
                    stepDist,
                    tCpa,
                    track.PrevDistToTargetM,
                    cpaDist,
                    endDist,
                    armorTier,
                    validTgt);

                if (fuze.DetonateFlak)
                {
                    Vector3 burstPos = new Vector3(bx, by, bz);
                    // Own-ship fratricide interlock: never airburst within 90 m of the firing aircraft (BlastFrag radius ~53 m).
                    if (owner != null && (burstPos - owner.transform.position).sqrMagnitude < 90f * 90f)
                    {
                        track.PrevDistToTargetM = Mathf.Min(cpaDist, endDist);
                        track.DistTraveledM += stepDist;
                        return true;
                    }
                    if (Physics.Linecast(curPos, burstPos, out RaycastHit blockHit, ~(int)PhysicsLayers.ExclusionZonesMask) &&
                        blockHit.collider != null)
                    {
                        IDamageable hitDmg = blockHit.collider.GetComponentInParent<IDamageable>();
                        if (hitDmg == null || hitDmg.GetUnit() != tgt)
                        {
                            track.DistTraveledM += stepDist;
                            return true;
                        }
                        burstPos = blockHit.point;
                    }

                    Quaternion burstRot = __instance.velocity.sqrMagnitude > 1f
                        ? Quaternion.LookRotation(__instance.velocity)
                        : Quaternion.identity;
                    if (impactEffects != null && impactEffects.Length > 4 && impactEffects[4] != null)
                        impactEffects[4].Play(burstPos, burstRot);

                    Hx42CoilgunGuidance.SpawnFlakBurst(burstPos, __instance.velocity, fuze.ProximityScale01);
                    if (track.Controller != null)
                        track.Controller.RecordFlakBurst();

                    GlobalPosition burstGlobal = burstPos.ToGlobalPosition();
                    if (__instance.tracer != null && hasCamera)
                    {
                        float camDist = Mathf.Sqrt(FastMath.Distance(burstGlobal, cameraPos));
                        float width = tracerSize * 0.45f + camDist * 0.002f * cameraFov;
                        __instance.tracer.transform.position = burstPos;
                        Vector3 relVel = __instance.velocity - cameraVelocity;
                        float relMag = relVel.magnitude;
                        __instance.tracer.transform.localScale = new Vector3(
                            width,
                            width,
                            Mathf.Max(1.5f, relMag * deltaTime * Mathf.Max(0.15f, tCpa)));
                        if (relMag > 0.1f)
                            __instance.tracer.transform.rotation = Quaternion.LookRotation(relVel);
                    }

                    // Server-authoritative flak detonation runs on both host/SP (!visualOnly) and remote client shots
                    // (visualOnly == true on server), matching vanilla BulletSim proximity-fuse authority.
                    bool dealtDamage = false;
                    if (GameAccess.IsServer())
                    {
                        PersistentID dealerId = owner != null ? owner.persistentID : PersistentID.None;
                        bool wasDisabled = tgt != null && tgt.disabled;
                        DamageEffects.BlastFrag(Hx42Domain.CoilgunFlakBlastDamage, burstPos, dealerId, PersistentID.None);
                        bool blastKilled = tgt != null && !wasDisabled && tgt.disabled;
                        dealtDamage = ApplyFocusedTungstenShrapnel(tgt, burstPos, fuze.ProximityScale01, dealerId) || blastKilled;
                    }
                    if (!visualOnly && GameAccess.IsServer() && dealtDamage && owner != null && GameManager.IsLocalAircraft(owner))
                        DisplayLocalHitmarker(burstGlobal, tgt);

                    __instance.position = burstGlobal;
                    __instance.impacted = true;
                    __instance.active = false;
                    Hx42CoilgunGuidance.ReleaseBullet(__instance);
                    return false;
                }

                track.PrevDistToTargetM = Mathf.Min(cpaDist, endDist);
            }

            track.DistTraveledM += stepDist;
            return true;
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(Hx42CoilgunTrajectoryPatch) + ".Prefix", e);
            return true;
        }
    }

    [HarmonyPostfix]
    private static void Postfix(BulletSim.Bullet __instance, WeaponInfo info)
    {
        try
        {
            if (__instance != null && info != null && ReferenceEquals(info, Hx42GunStore.GunInfo) && !__instance.active)
                Hx42CoilgunGuidance.ReleaseBullet(__instance);
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(Hx42CoilgunTrajectoryPatch) + ".Postfix", e);
        }
    }

    private static bool ApplyFocusedTungstenShrapnel(
        Unit tgt,
        Vector3 burstPos,
        float proxScale01,
        PersistentID dealerId)
    {
        if (tgt == null || tgt.disabled) return false;
        // BlastFrag already applied the omnidirectional blast & shockwave with dealerId; apply focused tungsten
        // shrapnel penetration once here without calling Unit.RegisterHit (which would run ArmorPenetrate + BlastFrag again).
        float pierce = Hx42Domain.CoilgunShrapnelPeakDamage * Mathf.Lerp(0.38f, 1.0f, proxScale01);

        UnitPart bestPart = null;
        if (tgt.partLookup != null && tgt.partLookup.Count > 0)
        {
            float bestSq = float.PositiveInfinity;
            for (int i = 0; i < tgt.partLookup.Count; i++)
            {
                UnitPart part = tgt.partLookup[i];
                if (part == null || part.IsDetached()) continue;
                float dSq = (part.transform.position - burstPos).sqrMagnitude;
                if (dSq < bestSq)
                {
                    bestSq = dSq;
                    bestPart = part;
                }
            }
        }

        if (bestPart != null)
        {
            bestPart.TakeDamage(pierce, 0f, 1f, 2.5f, 0f, dealerId);
            return true;
        }
        if (tgt is IDamageable dmg)
        {
            dmg.TakeDamage(pierce, 0f, 1f, 2.0f, 0f, dealerId);
            return true;
        }
        return false;
    }

    private static void DisplayLocalHitmarker(GlobalPosition burstGlobal, Unit tgt)
    {
        NuclearOption.PhysicalHUD.HUDModeManager modeMgr = SceneSingleton<NuclearOption.PhysicalHUD.HUDModeManager>.i;
        if (modeMgr != null && modeMgr.IsPhysical3D)
        {
            NuclearOption.PhysicalHUD.PhysicalHMDCenter hmd = SceneSingleton<NuclearOption.PhysicalHUD.PhysicalHMDCenter>.i;
            if (hmd != null) hmd.DisplayHit(burstGlobal, tgt);
        }
        else
        {
            CombatHUD hud = SceneSingleton<CombatHUD>.i;
            if (hud != null) hud.DisplayHit(burstGlobal, tgt);
        }
        IntensityTracker tracker = IntensityTracker.i;
        if (tracker != null) tracker.OnHitmarker();
    }
}
