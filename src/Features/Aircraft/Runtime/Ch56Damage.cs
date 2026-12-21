using System;
using System.Collections.Generic;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>
/// Event-driven structural damage, paired 3-D fracture-insert (_Stump / _Piece),
/// progressive scorched skin swap (CH56_Skin_Dmg), cracked canopy overlay (Canopy_Dmg),
/// and tandem rotorcraft subsystem cascade controller for BS_CH56Condor.
/// Zero per-frame polling: subscribes exclusively to UnitPart.onApplyDamage and UnitPart.OnDetach
/// with full unsubscription in OnDestroy.
/// Uses parallel Unity-native serialized arrays so Object.Instantiate(prefab) faithfully remaps
/// every cloned AeroPart, _Stump, _Piece, and Canopy_Dmg GameObject on spawned instances.
/// </summary>
internal sealed class Ch56Damage : MonoBehaviour
{
    internal readonly struct FractureBinding
    {
        public readonly string SeamKey;
        public readonly string PartName;
        public readonly AeroPart ChildPart;
        public readonly AeroPart ParentPart;
        public readonly GameObject Stump;
        public readonly GameObject Piece;

        public FractureBinding(string seamKey, string partName, AeroPart childPart, AeroPart parentPart, GameObject stump, GameObject piece)
        {
            SeamKey = seamKey;
            PartName = partName;
            ChildPart = childPart;
            ParentPart = parentPart;
            Stump = stump;
            Piece = piece;
        }
    }

    private const int MaxDetachSmokeEffects = 6;

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private AeroPart[] trackedParts;
    [SerializeField] private Ch56PartMaterials[] trackedPartMaterials;
    [SerializeField] private string[] fractureSeamKeys;
    [SerializeField] private string[] fracturePartNames;
    [SerializeField] private AeroPart[] fractureChildParts;
    [SerializeField] private AeroPart[] fractureParentParts;
    [SerializeField] private GameObject[] fractureStumps;
    [SerializeField] private GameObject[] fracturePieces;
    [SerializeField] private GameObject[] extraInactiveInserts;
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
    [SerializeField] private AudioClip breakSound;
    [SerializeField] private GameObject detachSmokePrefab;

    private Action<UnitPart.OnApplyDamage>[] damageHandlers;
    private Action<UnitPart>[] detachHandlers;
    private bool[] skinSwapped;
    private bool canopyCracked;
    private bool spineCascadeFired;
    private int spawnedSmokeCount;
    private Ch56LiverySwapper liverySwapper;

    internal int FractureBindingCount => fractureChildParts != null ? fractureChildParts.Length : 0;

    internal int FractureInsertCount
    {
        get
        {
            int count = 0;
            if (fractureStumps != null)
            {
                for (int i = 0; i < fractureStumps.Length; i++)
                    if (fractureStumps[i] != null) count++;
            }
            if (fracturePieces != null)
            {
                for (int i = 0; i < fracturePieces.Length; i++)
                    if (fracturePieces[i] != null) count++;
            }
            if (extraInactiveInserts != null)
            {
                for (int i = 0; i < extraInactiveInserts.Length; i++)
                    if (extraInactiveInserts[i] != null) count++;
            }
            return count;
        }
    }

    internal int ActiveInsertCount
    {
        get
        {
            int count = 0;
            if (fractureStumps != null)
            {
                for (int i = 0; i < fractureStumps.Length; i++)
                    if (fractureStumps[i] != null && fractureStumps[i].activeSelf) count++;
            }
            if (fracturePieces != null)
            {
                for (int i = 0; i < fracturePieces.Length; i++)
                    if (fracturePieces[i] != null && fracturePieces[i].activeSelf) count++;
            }
            if (extraInactiveInserts != null)
            {
                for (int i = 0; i < extraInactiveInserts.Length; i++)
                    if (extraInactiveInserts[i] != null && extraInactiveInserts[i].activeSelf) count++;
            }
            return count;
        }
    }

    internal int ActiveStumpCount
    {
        get
        {
            int count = 0;
            if (fractureStumps != null)
            {
                for (int i = 0; i < fractureStumps.Length; i++)
                    if (fractureStumps[i] != null && fractureStumps[i].activeSelf) count++;
            }
            return count;
        }
    }

    internal int ActivePieceCount
    {
        get
        {
            int count = 0;
            if (fracturePieces != null)
            {
                for (int i = 0; i < fracturePieces.Length; i++)
                    if (fracturePieces[i] != null && fracturePieces[i].activeSelf) count++;
            }
            return count;
        }
    }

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

    internal int DamageMaterialSwapCount
    {
        get
        {
            int count = 0;
            if (skinSwapped != null)
            {
                for (int i = 0; i < skinSwapped.Length; i++)
                    if (skinSwapped[i]) count++;
            }
            return count;
        }
    }

    internal bool SpinePodCascadeTriggered => spineCascadeFired;
    internal float DrivetrainIntegrityFactor => mixer != null ? mixer.DrivetrainIntegrityFactor : 1f;
    internal bool OeiActive => mixer != null && mixer.IsOeiActive;

    internal FractureBinding[] GetFractureBindings()
    {
        int n = FractureBindingCount;
        if (n <= 0) return Array.Empty<FractureBinding>();
        var result = new FractureBinding[n];
        for (int i = 0; i < n; i++)
        {
            string seam = fractureSeamKeys != null && i < fractureSeamKeys.Length ? fractureSeamKeys[i] : "";
            string pName = fracturePartNames != null && i < fracturePartNames.Length ? fracturePartNames[i] : "";
            AeroPart child = fractureChildParts[i];
            AeroPart parent = fractureParentParts != null && i < fractureParentParts.Length ? fractureParentParts[i] : null;
            GameObject stump = fractureStumps != null && i < fractureStumps.Length ? fractureStumps[i] : null;
            GameObject piece = fracturePieces != null && i < fracturePieces.Length ? fracturePieces[i] : null;
            result[i] = new FractureBinding(seam, pName, child, parent, stump, piece);
        }
        return result;
    }

    internal void Bind(
        Aircraft owner,
        Dictionary<string, AeroPart> parts,
        Dictionary<string, Transform> nodes,
        TurbineEngine[] engines,
        TandemRotorMixer tandemMixer,
        Ch56PodController pods,
        AudioClip tearSound,
        GameObject smokePrefab)
    {
        aircraft = owner;
        mixer = tandemMixer;
        podController = pods;
        breakSound = tearSound;
        detachSmokePrefab = smokePrefab;

        if (engines != null && engines.Length > 0) engineL = engines[0];
        if (engines != null && engines.Length > 1) engineR = engines[1];

        var partList = new List<AeroPart>(Ch56Domain.ExteriorParts.Length);
        var matList = new List<Ch56PartMaterials>(Ch56Domain.ExteriorParts.Length);
        if (parts != null)
        {
            for (int i = 0; i < Ch56Domain.ExteriorParts.Length; i++)
            {
                string name = Ch56Domain.ExteriorParts[i].Name;
                if (!parts.TryGetValue(name, out AeroPart p) || p == null) continue;
                partList.Add(p);
                matList.Add(p.GetComponent<Ch56PartMaterials>());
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
        trackedPartMaterials = matList.ToArray();

        // Discover and pair every <PartName>_Stump / <PartName>_Piece (or Break_<PartName>_Stump / _Piece) insert
        // before AeroPart splits into separate rigidbodies at runtime, keeping ALL inserts inactive while intact.
        var grouped = new Dictionary<string, (string partName, Transform stump, Transform piece)>(StringComparer.OrdinalIgnoreCase);
        var unmatched = new List<GameObject>();
        var canopyOverlays = new List<GameObject>(2);

        if (nodes != null)
        {
            foreach (KeyValuePair<string, Transform> kv in nodes)
            {
                Transform tf = kv.Value;
                if (tf == null) continue;
                string nodeName = kv.Key;

                if (Ch56DamageRules.IsCanopyDamageNodeName(nodeName))
                {
                    AeroPart canopyHost = canopyFwdPart != null ? canopyFwdPart : cockpitPart;
                    if (canopyHost != null && tf.parent != canopyHost.transform)
                        tf.SetParent(canopyHost.transform, true);
                    EnableRenderers(tf.gameObject);
                    tf.gameObject.SetActive(false);
                    canopyOverlays.Add(tf.gameObject);
                    continue;
                }

                if (nodeName.EndsWith("_Stump", StringComparison.OrdinalIgnoreCase) ||
                    nodeName.EndsWith("_Piece", StringComparison.OrdinalIgnoreCase))
                {
                    if (Ch56DamageRules.TryParseFractureInsertName(nodeName, out string seamKey, out string resolvedPart, out bool isStump) &&
                        parts != null && parts.TryGetValue(resolvedPart, out AeroPart childPart) && childPart != null &&
                        childPart != spinePart)
                    {
                        grouped.TryGetValue(seamKey, out var entry);
                        entry.partName = resolvedPart;
                        if (isStump) entry.stump = tf;
                        else entry.piece = tf;
                        grouped[seamKey] = entry;
                    }
                    else
                    {
                        tf.gameObject.SetActive(false);
                        unmatched.Add(tf.gameObject);
                    }
                }
            }
        }

        var seamKeyList = new List<string>(grouped.Count);
        var partNameList = new List<string>(grouped.Count);
        var childPartList = new List<AeroPart>(grouped.Count);
        var parentPartList = new List<AeroPart>(grouped.Count);
        var stumpList = new List<GameObject>(grouped.Count);
        var pieceList = new List<GameObject>(grouped.Count);

        foreach (KeyValuePair<string, (string partName, Transform stump, Transform piece)> kv in grouped)
        {
            string seamKey = kv.Key;
            string partName = kv.Value.partName;
            Transform stumpTf = kv.Value.stump;
            Transform pieceTf = kv.Value.piece;

            if (parts == null || !parts.TryGetValue(partName, out AeroPart childPart) || childPart == null)
                continue;

            string parentName = Ch56DamageRules.ResolveParentPartName(partName);
            AeroPart parentPart = null;
            if (!string.IsNullOrEmpty(parentName))
                parts.TryGetValue(parentName, out parentPart);
            if (parentPart == null) parentPart = spinePart;
            if (parentPart == null) continue;

            if (stumpTf != null)
            {
                stumpTf.SetParent(parentPart.transform, true);
                EnableRenderers(stumpTf.gameObject);
                stumpTf.gameObject.SetActive(false);
            }
            if (pieceTf != null)
            {
                Transform childVisual = nodes != null && nodes.TryGetValue(partName, out Transform v) && v != null
                    ? v
                    : childPart.transform;
                pieceTf.SetParent(childVisual, true);
                EnableRenderers(pieceTf.gameObject);
                pieceTf.gameObject.SetActive(false);
            }

            seamKeyList.Add(seamKey);
            partNameList.Add(partName);
            childPartList.Add(childPart);
            parentPartList.Add(parentPart);
            stumpList.Add(stumpTf != null ? stumpTf.gameObject : null);
            pieceList.Add(pieceTf != null ? pieceTf.gameObject : null);
        }

        fractureSeamKeys = seamKeyList.ToArray();
        fracturePartNames = partNameList.ToArray();
        fractureChildParts = childPartList.ToArray();
        fractureParentParts = parentPartList.ToArray();
        fractureStumps = stumpList.ToArray();
        fracturePieces = pieceList.ToArray();
        extraInactiveInserts = unmatched.ToArray();
        canopyDamageOverlays = canopyOverlays.ToArray();

        Debug.Log("[CH56] Damage controller bound: bindings=" + FractureBindingCount +
                  ", inserts=" + FractureInsertCount +
                  ", canopyDmg=" + CanopyDmgPresent +
                  ", smokeFx=" + (detachSmokePrefab != null));
    }

    private void Awake()
    {
        if (aircraft == null) aircraft = GetComponent<Aircraft>();
        if (mixer == null) mixer = GetComponent<TandemRotorMixer>();
        if (podController == null) podController = GetComponent<Ch56PodController>();
        liverySwapper = GetComponent<Ch56LiverySwapper>();

        ForceAllInsertsInactive();

        if (trackedParts == null || trackedParts.Length == 0) return;

        int n = trackedParts.Length;
        damageHandlers = new Action<UnitPart.OnApplyDamage>[n];
        detachHandlers = new Action<UnitPart>[n];
        skinSwapped = new bool[n];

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

    private void ForceAllInsertsInactive()
    {
        if (fractureStumps != null)
        {
            for (int i = 0; i < fractureStumps.Length; i++)
                if (fractureStumps[i] != null) fractureStumps[i].SetActive(false);
        }
        if (fracturePieces != null)
        {
            for (int i = 0; i < fracturePieces.Length; i++)
                if (fracturePieces[i] != null) fracturePieces[i].SetActive(false);
        }
        if (extraInactiveInserts != null)
        {
            for (int i = 0; i < extraInactiveInserts.Length; i++)
                if (extraInactiveInserts[i] != null) extraInactiveInserts[i].SetActive(false);
        }
        if (canopyDamageOverlays != null)
        {
            for (int i = 0; i < canopyDamageOverlays.Length; i++)
                if (canopyDamageOverlays[i] != null) canopyDamageOverlays[i].SetActive(false);
        }
        canopyCracked = false;
        spineCascadeFired = false;
        spawnedSmokeCount = 0;
    }

    private void HandlePartDamage(int partIndex, UnitPart.OnApplyDamage e)
    {
        if (trackedParts == null || partIndex < 0 || partIndex >= trackedParts.Length) return;
        AeroPart part = trackedParts[partIndex];
        if (part == null) return;

        // 1. Progressive scorched/shrapnel-perforated damage skin swap below 65% HP.
        if (Ch56DamageRules.ShouldSwapDamageSkin(e.hitPoints))
            TrySwapPartToDamageSkin(partIndex);

        // 2. Cracked armored canopy overlay below 75% HP on Canopy_Fwd or Fuselage_Cockpit.
        if (!canopyCracked && (part == canopyFwdPart || part == cockpitPart))
        {
            float fwdHp = canopyFwdPart != null ? canopyFwdPart.hitPoints : Ch56DamageRules.MaxPartHp;
            float ckHp = cockpitPart != null ? cockpitPart.hitPoints : Ch56DamageRules.MaxPartHp;
            if (Ch56DamageRules.ShouldActivateCrackedCanopy(fwdHp, ckHp))
                ActivateCrackedCanopy();
        }

        // 3. Engine nacelle kill -> clean OEI 5,100 kW emergency handoff on surviving turboshaft.
        if (part == enginePodL && Ch56DamageRules.ShouldKillEngineForNacelle(e.hitPoints, e.detached))
            KillEngineAndSyncOei(engineL);
        else if (part == enginePodR && Ch56DamageRules.ShouldKillEngineForNacelle(e.hitPoints, e.detached))
            KillEngineAndSyncOei(engineR);

        // 4. Drivetrain (SyncShaft_Dorsal / Pylon_Fwd / Pylon_Aft) transmission torque degradation.
        if (part == syncShaftPart || part == fwdPylonPart || part == aftPylonPart)
            SyncDrivetrainIntegrity();

        // 5. Catastrophic spine damage -> graceful belly pod detachment/shutdown with zero NREs.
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

        // Always swap detached exterior part onto scorched skin so tumbling wreckage looks battle-scarred.
        TrySwapPartToDamageSkin(partIndex);

        // Only a direct joint break opens this seam's paired _Stump / _Piece fracture inserts & plays tear audio
        // (matching Hx42Fracture / Kr37Fracture so child cascades don't expose un-broken internal seams).
        if (part.attachInfo.Broken)
        {
            Transform fxAnchor = null;
            int count = fractureChildParts != null ? fractureChildParts.Length : 0;
            for (int i = 0; i < count; i++)
            {
                if (fractureChildParts[i] != part) continue;
                GameObject stump = fractureStumps != null && i < fractureStumps.Length ? fractureStumps[i] : null;
                GameObject piece = fracturePieces != null && i < fracturePieces.Length ? fracturePieces[i] : null;
                if (stump != null)
                {
                    stump.SetActive(true);
                    EnableRenderers(stump);
                    if (fxAnchor == null) fxAnchor = stump.transform;
                }
                if (piece != null)
                {
                    piece.SetActive(true);
                    EnableRenderers(piece);
                }
            }

            AirframeEffects.PlayBreakSound(part, breakSound);
            SpawnBreakVisualFeedback(part, fxAnchor);
        }

        // Rotorcraft subsystem damage cascades on part separation.
        if (part == enginePodL)
            KillEngineAndSyncOei(engineL);
        else if (part == enginePodR)
            KillEngineAndSyncOei(engineR);

        if (part == syncShaftPart || part == fwdPylonPart || part == aftPylonPart)
            SyncDrivetrainIntegrity();

        if (part == spinePart && !spineCascadeFired)
        {
            spineCascadeFired = true;
            if (podController != null)
                podController.HandleSpineCatastrophicDamage();
        }
    }

    private void TrySwapPartToDamageSkin(int partIndex)
    {
        if (skinSwapped == null || partIndex < 0 || partIndex >= skinSwapped.Length || skinSwapped[partIndex])
            return;
        Ch56PartMaterials pm = trackedPartMaterials != null && partIndex < trackedPartMaterials.Length
            ? trackedPartMaterials[partIndex]
            : null;
        if (pm == null && trackedParts != null && partIndex < trackedParts.Length && trackedParts[partIndex] != null)
            pm = trackedParts[partIndex].GetComponent<Ch56PartMaterials>();
        if (pm == null) return;

        Ch56LiveryKind livery = liverySwapper != null ? liverySwapper.Current : Ch56LiveryKind.BdfCoastalGrey;
        Material dmgMat = Ch56BundleAssets.GetDamageSkinMaterial(livery);
        if (dmgMat == null) return;

        if (pm.ApplyDamageSkin(dmgMat))
            skinSwapped[partIndex] = true;
    }

    private void ActivateCrackedCanopy()
    {
        canopyCracked = true;
        if (canopyDamageOverlays == null) return;
        for (int i = 0; i < canopyDamageOverlays.Length; i++)
        {
            GameObject overlay = canopyDamageOverlays[i];
            if (overlay == null) continue;
            overlay.SetActive(true);
            EnableRenderers(overlay);
        }
    }

    private void KillEngineAndSyncOei(TurbineEngine eng)
    {
        if (eng != null && eng.operable)
            eng.KillEngine();
        if (mixer != null)
            mixer.RefreshPowerRatingsNow();
    }

    private void SyncDrivetrainIntegrity()
    {
        if (mixer == null) return;
        float syncHp = syncShaftPart != null ? syncShaftPart.hitPoints : Ch56DamageRules.MaxPartHp;
        bool syncDet = syncShaftPart != null && syncShaftPart.IsDetached();
        float fwdHp = fwdPylonPart != null ? fwdPylonPart.hitPoints : Ch56DamageRules.MaxPartHp;
        bool fwdDet = fwdPylonPart != null && fwdPylonPart.IsDetached();
        float aftHp = aftPylonPart != null ? aftPylonPart.hitPoints : Ch56DamageRules.MaxPartHp;
        bool aftDet = aftPylonPart != null && aftPylonPart.IsDetached();

        float factor = Ch56DamageRules.ComputeTransmissionIntegrityFactor(
            syncHp, syncDet, fwdHp, fwdDet, aftHp, aftDet);
        mixer.SetDrivetrainIntegrityFactor(factor);
    }

    private void SpawnBreakVisualFeedback(AeroPart part, Transform stumpAnchor)
    {
        if (GameManager.IsHeadless || aircraft == null || part == null) return;

        Vector3 seamPos = stumpAnchor != null ? stumpAnchor.position : part.transform.position;
        if (WaterManager.IsUnderWater(seamPos)) return;

        Vector3 vel = aircraft.rb != null ? aircraft.rb.linearVelocity : Vector3.zero;
        if (aircraft.sparksEmitter != null)
            aircraft.ThrowSparks(seamPos, vel);

        if (detachSmokePrefab != null && spawnedSmokeCount < MaxDetachSmokeEffects)
        {
            Transform parentTf = stumpAnchor != null
                ? stumpAnchor
                : (part.attachInfo.ParentPart != null ? part.attachInfo.ParentPart.transform : aircraft.transform);
            GameObject fx = Object.Instantiate(detachSmokePrefab, seamPos, Quaternion.identity, parentTf);
            if (fx != null)
            {
                spawnedSmokeCount++;
                if (fx.TryGetComponent(out DamageParticles dp) && dp != null)
                {
                    if (aircraft.spawnedEffects != null)
                        aircraft.spawnedEffects.Add(dp);
                }
            }
        }
    }

    private static void EnableRenderers(GameObject go)
    {
        if (go == null) return;
        Renderer[] rens = go.GetComponentsInChildren<Renderer>(true);
        for (int i = 0; i < rens.Length; i++)
        {
            Renderer r = rens[i];
            if (r == null) continue;
            r.enabled = true;
            r.forceRenderingOff = false;
        }
    }
}
