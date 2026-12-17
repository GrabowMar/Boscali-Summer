using UnityEngine;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;

namespace BoscaliSummer.Features.Airframes.Presentation;

/// <summary>ASAT-79 staging every peer sees (booster drop, clamshell shroud) and the launching pilot's ascent line.</summary>
[DefaultExecutionOrder(1000)]
internal sealed class ApogeeVisuals : MonoBehaviour
{
    private const string Owner = "vanguard.apogee";
    private const string Channel = "vg.apogee";
    private const float DebrisLife = 25f;

    private Missile missile;
    private Transform art, booster, shroudL, shroudR, plume;
    private string shortfall, altitudeText;
    private bool mine, staged, jettisoned;
    private int altitudeTenths = -1;
    private HudLineHandle line;

    public static void Attach(Missile missile)
    {
        if (VanguardKeys.RoleOf(missile.definition.jsonKey) != VanguardRole.Asat || missile.GetComponent<ApogeeVisuals>() != null) return;
        var view = missile.gameObject.AddComponent<ApogeeVisuals>();
        view.missile = missile;
        view.art = missile.transform.Find("VanguardVisual");
        if (view.art != null)
        {
            view.booster = StoreArt.Joint(view.art, "Booster");
            view.shroudL = StoreArt.Joint(view.art, "ShroudL");
            view.shroudR = StoreArt.Joint(view.art, "ShroudR");
            view.plume = view.art.Find("ApogeePlume");
        }
        if (!UnitRegistry.TryGetUnit(missile.ownerID, out Unit owner) || !GameManager.GetLocalAircraft(out Aircraft me) || me != owner) return;
        view.mine = true;
        GlobalPosition at = missile.GlobalPosition();
        Vector3 velocity = owner.rb != null ? owner.rb.linearVelocity : missile.transform.forward * missile.speed;
        view.shortfall = ApogeeRules.Verdict(at.y, velocity, LevelInfo.GetSpeedOfSound(at.y));
        if (view.shortfall == null || !HudBus.Bound) return;
        VanguardHudFeeds.DeclareChannel(Channel, "ASAT-79");
        HudBus.Notice(Channel, HudTone.Caution, "ASAT-79 ABORT", view.shortfall);
    }

    private void LateUpdate()
    {
        if (missile == null || missile.disabled)
        {
            line?.Release();
            line = null;
            enabled = false;
            return;
        }
        float age = missile.timeSinceSpawn;
        if (!staged && age >= ApogeeRules.BoosterSeparation) Stage();
        if (!jettisoned && age >= ApogeeRules.ShroudJettison) Jettison();
        if (mine) Hud(age, missile.GlobalPosition().y);
    }

    private Vector3 Velocity() => missile.rb != null ? missile.rb.linearVelocity : missile.transform.forward * missile.speed;

    private void Stage()
    {
        staged = true;
        if (booster != null)
            VfxBuild.DetachDebris(booster, 300f, 0.3f, 0.2f, Velocity() * 0.97f - missile.transform.forward * 4f,
                missile.transform.right * 0.6f, DebrisLife, checkLodGroup: true);
        booster = null;
        if (plume != null) plume.localPosition += Vector3.forward * ApogeeRules.StageGap;
    }

    // Each half swings its tip outward about the aft hinge while it drifts clear of the kill vehicle.
    private void Jettison()
    {
        jettisoned = true;
        Throw(shroudL);
        Throw(shroudR);
        shroudL = shroudR = null;
    }

    private void Throw(Transform half)
    {
        if (half == null || art == null) return;
        Vector3 forward = missile.transform.forward;
        Vector3 outward = Vector3.ProjectOnPlane(half.position - art.position, forward);
        outward = outward.sqrMagnitude > 1e-4f ? outward.normalized : missile.transform.right;
        VfxBuild.DetachDebris(half, 40f, 0.6f, 0.4f, Velocity() * 0.95f + outward * 9f,
            Vector3.Cross(forward, outward) * 2.5f, DebrisLife, checkLodGroup: true);
    }

    private void Hud(float age, float altitude)
    {
        if (!HudBus.Bound) return;
        VanguardHudFeeds.DeclareChannel(Channel, "ASAT-79");
        line ??= VanguardHudFeeds.Acquire(Owner, Channel, missile.persistentID.Id.ToString());
        if (shortfall != null)
            line?.Set(HudTone.Caution, "ABORT / DESTRUCT", shortfall, Mathf.Clamp01(1f - age / ApogeeRules.AbortAt));
        else if (age < ApogeeRules.BoosterSeparation)
            line?.Set(HudTone.Info, "ASAT-79 BOOST", "ZOOM TO ORBIT", age / ApogeeRules.BoosterSeparation);
        else if (age < ApogeeRules.ShroudJettison)
            line?.Set(HudTone.Info, "STAGE 2", "SHROUD SEP",
                (age - ApogeeRules.BoosterSeparation) / (ApogeeRules.ShroudJettison - ApogeeRules.BoosterSeparation));
        else
        {
            int tenths = Mathf.FloorToInt(altitude / 100f);
            if (tenths != altitudeTenths)
            {
                altitudeTenths = tenths;
                altitudeText = ApogeeRules.Altitude(altitude);
            }
            line?.Set(HudTone.Ready, "KILL VEHICLE ASCENT", altitudeText, Mathf.Clamp01(altitude / ApogeeRules.KillAltitude));
        }
    }

    private void OnDestroy() => line?.Release();
}
