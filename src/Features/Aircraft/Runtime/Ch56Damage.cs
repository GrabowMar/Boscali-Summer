using System;
using System.Collections.Generic;
using BoscaliSummer.Features.Airframes.Domain;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>
/// Cracked canopy overlay (Canopy_Dmg) and tandem rotorcraft subsystem cascade controller for BS_CH56Condor.
/// AirframeSkin shows the scorched skin, AirframeFracture the torn joints.
/// Subscribes to UnitPart.onApplyDamage and UnitPart.OnDetach with full unsubscription in OnDestroy;
/// polls only while the canopy or the drivetrain is damaged.
/// </summary>
internal sealed class Ch56Damage : MonoBehaviour
{
    [SerializeField] private AeroPart[] trackedParts;
    [SerializeField] private GameObject[] canopyDamageOverlays;
    [SerializeField] private AeroPart cockpitPart;
    [SerializeField] private AeroPart canopyFwdPart;
    [SerializeField] private AeroPart spinePart;
    [SerializeField] private AeroPart syncShaftPart;
    [SerializeField] private AeroPart fwdPylonPart;
    [SerializeField] private AeroPart aftPylonPart;
    [SerializeField] private AeroPart enginePodL;
    [SerializeField] private AeroPart enginePodR;
    [SerializeField] private TurbineEngine engineL;
    [SerializeField] private TurbineEngine engineR;
    [SerializeField] private TandemRotorMixer mixer;
    [SerializeField] private Ch56PodController podController;

    private Action<UnitPart.OnApplyDamage>[] damageHandlers;
    private Action<UnitPart>[] detachHandlers;
    private bool spineCascadeFired;

    internal bool CanopyDmgPresent
    {
        get
        {
            if (canopyDamageOverlays == null) return false;
            for (int i = 0; i < canopyDamageOverlays.Length; i++)
                if (canopyDamageOverlays[i] != null) return true;
            return false;
        }
    }

    internal bool CanopyDmgActive
    {
        get
        {
            if (canopyDamageOverlays == null) return false;
            for (int i = 0; i < canopyDamageOverlays.Length; i++)
                if (canopyDamageOverlays[i] != null && canopyDamageOverlays[i].activeInHierarchy) return true;
            return false;
        }
    }

    internal bool SpinePodCascadeTriggered => spineCascadeFired;
    internal float DrivetrainIntegrityFactor => mixer != null ? mixer.DrivetrainIntegrityFactor : 1f;
    internal bool OeiActive => mixer != null && mixer.IsOeiActive;

    internal void Bind(
        Dictionary<string, AeroPart> parts,
        Dictionary<string, Transform> nodes,
        TurbineEngine[] engines,
        TandemRotorMixer tandemMixer,
        Ch56PodController pods)
    {
        mixer = tandemMixer;
        podController = pods;

        if (engines != null && engines.Length > 0) engineL = engines[0];
        if (engines != null && engines.Length > 1) engineR = engines[1];

        var partList = new List<AeroPart>(Ch56Domain.ExteriorParts.Length);
        if (parts != null)
        {
            for (int i = 0; i < Ch56Domain.ExteriorParts.Length; i++)
            {
                string name = Ch56Domain.ExteriorParts[i].Name;
                if (parts.TryGetValue(name, out AeroPart p) && p != null) partList.Add(p);
            }

            parts.TryGetValue("Fuselage_Cockpit", out cockpitPart);
            parts.TryGetValue("Canopy_Fwd", out canopyFwdPart);
            parts.TryGetValue("Fuselage_Spine", out spinePart);
            parts.TryGetValue("SyncShaft_Dorsal", out syncShaftPart);
            parts.TryGetValue("Pylon_Fwd", out fwdPylonPart);
            parts.TryGetValue("Pylon_Aft", out aftPylonPart);
            parts.TryGetValue("EnginePod_L", out enginePodL);
            parts.TryGetValue("EnginePod_R", out enginePodR);
        }
        trackedParts = partList.ToArray();

        var canopyOverlays = new List<GameObject>(2);
        if (nodes != null)
        {
            foreach (KeyValuePair<string, Transform> kv in nodes)
            {
                Transform tf = kv.Value;
                if (tf == null || !Ch56DamageRules.IsCanopyDamageNodeName(kv.Key)) continue;
                AeroPart canopyHost = canopyFwdPart != null ? canopyFwdPart : cockpitPart;
                if (canopyHost != null && tf.parent != canopyHost.transform)
                    tf.SetParent(canopyHost.transform, true);
                tf.gameObject.SetActive(false);
                canopyOverlays.Add(tf.gameObject);
            }
        }
        canopyDamageOverlays = canopyOverlays.ToArray();
    }

    private void Awake()
    {
        enabled = false;
        if (mixer == null) mixer = GetComponent<TandemRotorMixer>();
        if (podController == null) podController = GetComponent<Ch56PodController>();

        if (trackedParts == null || trackedParts.Length == 0) return;

        int n = trackedParts.Length;
        damageHandlers = new Action<UnitPart.OnApplyDamage>[n];
        detachHandlers = new Action<UnitPart>[n];

        for (int i = 0; i < n; i++)
        {
            AeroPart part = trackedParts[i];
            if (part == null) continue;

            int index = i;
            Action<UnitPart.OnApplyDamage> onDmg = e => HandlePartDamage(index, e);
            Action<UnitPart> onDet = detached => HandlePartDetached(index, detached);
            damageHandlers[i] = onDmg;
            detachHandlers[i] = onDet;
            part.onApplyDamage += onDmg;
            part.OnDetach += onDet;
        }
    }

    private void OnDestroy()
    {
        if (trackedParts == null) return;
        for (int i = 0; i < trackedParts.Length; i++)
        {
            AeroPart part = trackedParts[i];
            if (part == null) continue;
            if (damageHandlers != null && i < damageHandlers.Length && damageHandlers[i] != null)
                part.onApplyDamage -= damageHandlers[i];
            if (detachHandlers != null && i < detachHandlers.Length && detachHandlers[i] != null)
                part.OnDetach -= detachHandlers[i];
        }
        damageHandlers = null;
        detachHandlers = null;
    }

    private void HandlePartDamage(int partIndex, UnitPart.OnApplyDamage e)
    {
        if (trackedParts == null || partIndex < 0 || partIndex >= trackedParts.Length) return;
        AeroPart part = trackedParts[partIndex];
        if (part == null) return;

        // 1. The canopy's cracks and the power the drivetrain passes on follow the hit points in Update.
        enabled = true;

        // 2. Engine nacelle kill -> clean OEI 5,100 kW emergency handoff on surviving turboshaft.
        if (part == enginePodL && Ch56DamageRules.ShouldKillEngineForNacelle(e.hitPoints, e.detached))
            KillEngineAndSyncOei(engineL);
        else if (part == enginePodR && Ch56DamageRules.ShouldKillEngineForNacelle(e.hitPoints, e.detached))
            KillEngineAndSyncOei(engineR);

        // 3. Catastrophic spine damage -> graceful belly pod detachment/shutdown with zero NREs.
        if (part == spinePart && !spineCascadeFired &&
            Ch56DamageRules.ShouldCascadeSpinePodDamage(e.hitPoints, e.detached))
        {
            spineCascadeFired = true;
            if (podController != null)
                podController.HandleSpineCatastrophicDamage();
        }
    }

    private void HandlePartDetached(int partIndex, UnitPart detached)
    {
        if (trackedParts == null || partIndex < 0 || partIndex >= trackedParts.Length) return;
        AeroPart part = trackedParts[partIndex];
        if (part == null) return;

        enabled = true;
        // Rotorcraft subsystem damage cascades on part separation.
        if (part == enginePodL)
            KillEngineAndSyncOei(engineL);
        else if (part == enginePodR)
            KillEngineAndSyncOei(engineR);

        if (part == spinePart && !spineCascadeFired)
        {
            spineCascadeFired = true;
            if (podController != null)
                podController.HandleSpineCatastrophicDamage();
        }
    }

    // A repair raises no event, so this runs until there is nothing left to mend.
    private void Update()
    {
        bool cracked = Ch56DamageRules.ShouldActivateCrackedCanopy(
            canopyFwdPart != null ? canopyFwdPart.hitPoints : Ch56DamageRules.MaxPartHp,
            cockpitPart != null ? cockpitPart.hitPoints : Ch56DamageRules.MaxPartHp);
        foreach (GameObject cracks in canopyDamageOverlays)
            if (cracks != null) cracks.SetActive(cracked);
        float passed = DrivetrainIntegrity();
        if (mixer != null) mixer.SetDrivetrainIntegrityFactor(passed);
        enabled = cracked || passed < 1f;
    }

    private void KillEngineAndSyncOei(TurbineEngine eng)
    {
        if (eng != null && eng.operable)
            eng.KillEngine();
        if (mixer != null)
            mixer.RefreshPowerRatingsNow();
    }

    private float DrivetrainIntegrity()
    {
        float syncHp = syncShaftPart != null ? syncShaftPart.hitPoints : Ch56DamageRules.MaxPartHp;
        bool syncDet = syncShaftPart != null && syncShaftPart.IsDetached();
        float fwdHp = fwdPylonPart != null ? fwdPylonPart.hitPoints : Ch56DamageRules.MaxPartHp;
        bool fwdDet = fwdPylonPart != null && fwdPylonPart.IsDetached();
        float aftHp = aftPylonPart != null ? aftPylonPart.hitPoints : Ch56DamageRules.MaxPartHp;
        bool aftDet = aftPylonPart != null && aftPylonPart.IsDetached();

        return Ch56DamageRules.ComputeTransmissionIntegrityFactor(
            syncHp, syncDet, fwdHp, fwdDet, aftHp, aftDet);
    }
}
