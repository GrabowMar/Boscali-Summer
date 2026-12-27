using BoscaliSummer.Features.Airframes.Runtime;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Patches;

// Retained as a plain static gate so SimHooks (SkylarkAutomation) can inspect SkylarkCoilsDryPatch.Refused,
// while Gun.Fire dispatch runs through SharedAirframeGunFirePatch.
internal static class SkylarkCoilsDryPatch
{
    private static float nextSay;

    internal static int Refused { get; private set; }

    internal static bool CheckFire(Gun gun, Aircraft aircraft)
    {
        if (gun == null || gun.info != SkylarkWeapons.Halberd || aircraft == null || !aircraft.LocalSim) return true;
        if (aircraft.TryGetComponent(out SkylarkDamage damage) && damage != null && damage.NoseLost)
        {
            Refused++;
            return false;
        }
        SkylarkDrive drive = aircraft.GetComponent<SkylarkDrive>();
        if (drive == null || drive.Charge >= SkylarkDrive.Floor) return true;
        Refused++;
        if (Time.time >= nextSay && GameManager.IsLocalAircraft(aircraft))
        {
            nextSay = Time.time + 2f;
            SkylarkControl.Say("COILS DRY. BATTERY " + Mathf.RoundToInt(drive.Charge * 100f) + "%");
        }
        return false;
    }
}
