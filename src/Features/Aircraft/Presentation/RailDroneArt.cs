using System.Collections.Generic;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Presentation;

// The look of a drone on the launch rails: renderers only, wings folded until Open. Origin = the flying drone's origin.
internal sealed class RailDroneArt
{
    private readonly RigJoint[] pleats, canards = new RigJoint[2];
    private readonly RigJoint left, right, wing;
    private readonly float foldLeft, foldRight;
    private readonly bool saker;
    private readonly Transform tail;
    private readonly Vector3 tailRest, tailRun;
    private ParticleSystem[] smoke;
    private Light[] glow;

    internal GameObject Root { get; }
    internal Renderer[] Skin { get; }

    private static string StoreName(RailLoad load) =>
        load == RailLoad.Remora ? StoreArt.Remora : load == RailLoad.Manta ? StoreArt.Manta : StoreArt.Saker;

    // The Remora, Manta and Saker come with the Vanguard pack; the Hammerhead is the game's own.
    internal static AircraftDefinition Definition(RailLoad load)
    {
        if (load != RailLoad.Hammerhead)
            return StoreArt.Prefab(StoreName(load)) != null ? DroneAirframeTemplate.Definition((int)load - 1) : null;
        return Encyclopedia.Lookup != null && Encyclopedia.Lookup.TryGetValue(DroneAirframeTemplate.DonorKey, out UnitDefinition unit)
            ? unit as AircraftDefinition : null;
    }

    internal static RailDroneArt Spawn(RailLoad load, Transform parent)
    {
        GameObject root = null;
        if (load != RailLoad.Hammerhead) root = StoreArt.Spawn(StoreName(load), parent);
        else
        {
            AircraftDefinition hammerhead = Definition(load);
            if (hammerhead != null && hammerhead.unitPrefab != null) root = CopySkin(hammerhead.unitPrefab.transform, parent);
        }
        return root != null ? new RailDroneArt(load, root) : null;
    }

    private RailDroneArt(RailLoad load, GameObject root)
    {
        Root = root;
        root.name = "RailDrone_" + load;
        if (load == RailLoad.Saker) Vanguard2EwWiring.StripSakerLaunchSled(root);
        Skin = root.GetComponentsInChildren<Renderer>(true);
        foreach (Collider shell in root.GetComponentsInChildren<Collider>(true)) Object.Destroy(shell);
        if (load == RailLoad.Hammerhead) return;

        Transform art = root.transform;
        Vector3 forward = art.forward, up = art.up;
        if (load == RailLoad.Saker)
        {
            // Rests stowed: the wing turns out from along the body, both outer panels swing forward, the tail slides back.
            saker = true;
            wing = RigJoint.Of(StoreArt.Joint(art, "Wing"), up);
            left = RigJoint.Of(StoreArt.Joint(art, "WingOuterL"), up);
            right = RigJoint.Of(StoreArt.Joint(art, "WingOuterR"), up);
            canards[0] = RigJoint.Of(StoreArt.Joint(art, "CanardL"), up);
            canards[1] = RigJoint.Of(StoreArt.Joint(art, "CanardR"), up);
            tail = StoreArt.Joint(art, "Tail");
            if (tail != null && tail.parent != null)
            {
                tailRest = tail.localPosition;
                tailRun = tail.parent.InverseTransformVector(-forward * RemoraCarrierRules.SakerTailSlideM);
            }
            return;
        }
        // Rest deployed: the Manta folds under its body, the Remora over its back.
        if (load == RailLoad.Manta) pleats = WeaponArticulation.CompactPanels(art.GetComponentsInChildren<Transform>(true), forward);
        left = RigJoint.Of(StoreArt.Joint(art, "WingL"), forward);
        right = RigJoint.Of(StoreArt.Joint(art, "WingR"), forward);
        foldLeft = load == RailLoad.Manta ? 180f : -180f;
        foldRight = -foldLeft;
        Open(0f);
    }

    // 0 = folded for the box, 1 = ready to fly. The Hammerhead leaves folded; the real one unfolds itself.
    internal void Open(float open)
    {
        if (saker)
        {
            wing.Turn(90f * open);
            left.Turn(-180f * open);
            right.Turn(180f * open);
            canards[0].Turn(RemoraCarrierRules.SakerCanardFoldDeg * open);
            canards[1].Turn(-RemoraCarrierRules.SakerCanardFoldDeg * open);
            if (tail != null) tail.localPosition = tailRest + tailRun * open;
            return;
        }
        float fold = 1f - open;
        left.Turn(foldLeft * fold);
        right.Turn(foldRight * fold);
        WeaponArticulation.TurnPanels(pleats, 180f * fold);
    }

    // Where the pilot of the flying drone will look from, in the drone's own frame.
    internal static Vector3 Seat(RailLoad load, RailDroneArt art)
    {
        AircraftDefinition hammerhead = Definition(RailLoad.Hammerhead);
        Aircraft donor = hammerhead != null && hammerhead.unitPrefab != null ? hammerhead.unitPrefab.GetComponent<Aircraft>() : null;
        Vector3 seat = donor != null && donor.cockpitViewPoint != null
            ? donor.transform.InverseTransformPoint(donor.cockpitViewPoint.position) : new Vector3(0f, .5f, 2f);
        if (load != RailLoad.Hammerhead && StoreArt.Bounds(art.Root.transform, art.Root.transform, out Bounds box))
            seat.z = Mathf.Max(seat.z, box.max.z + .2f);
        return seat;
    }

    // The game's own booster flame and smoke behind the tail.
    internal void Burn(bool on)
    {
        if (smoke == null && on)
        {
            GameObject plume = ApogeeStore.PlumeCopy(Root.transform);
            if (plume == null) return;
            foreach (TrailEmitter trail in plume.GetComponentsInChildren<TrailEmitter>(true)) Object.Destroy(trail); // needs a rigidbody
            foreach (AudioSource roar in plume.GetComponentsInChildren<AudioSource>(true)) Object.Destroy(roar);
            smoke = plume.GetComponentsInChildren<ParticleSystem>(true);
            glow = plume.GetComponentsInChildren<Light>(true);
        }
        if (smoke == null) return;
        foreach (ParticleSystem system in smoke)
        {
            if (system == null) continue;
            if (on)
            {
                ParticleSystem.MainModule main = system.main;
                main.loop = true;
                system.Play(false);
            }
            else system.Stop(false, ParticleSystemStopBehavior.StopEmitting);
        }
        foreach (Light light in glow) if (light != null) light.enabled = on;
    }

    // The visible skin of an aircraft prefab, copied as plain renderers in its rest pose: nothing that runs.
    private static GameObject CopySkin(Transform prefab, Transform parent)
    {
        var lower = new HashSet<Renderer>();
        foreach (LODGroup group in prefab.GetComponentsInChildren<LODGroup>(true))
        {
            LOD[] lods = group.GetLODs();
            for (int i = 1; i < lods.Length; i++)
                foreach (Renderer r in lods[i].renderers) if (r != null) lower.Add(r);
            if (lods.Length > 0) foreach (Renderer r in lods[0].renderers) lower.Remove(r);
        }
        var root = new GameObject("Hammerhead");
        root.transform.SetParent(parent, false);
        int layer = parent.gameObject.layer;
        root.layer = layer;
        foreach (MeshRenderer source in prefab.GetComponentsInChildren<MeshRenderer>(true))
        {
            if (!source.enabled || lower.Contains(source) || !source.TryGetComponent(out MeshFilter filter) || filter.sharedMesh == null ||
                Hidden(source.transform, prefab)) continue;
            Matrix4x4 at = prefab.worldToLocalMatrix * source.transform.localToWorldMatrix;
            var piece = new GameObject(source.name) { layer = layer };
            piece.transform.SetParent(root.transform, false);
            piece.transform.SetLocalPositionAndRotation(at.GetPosition(), at.rotation);
            piece.transform.localScale = at.lossyScale;
            piece.AddComponent<MeshFilter>().sharedMesh = filter.sharedMesh;
            piece.AddComponent<MeshRenderer>().sharedMaterials = source.sharedMaterials;
        }
        return root;
    }

    private static bool Hidden(Transform part, Transform prefab)
    {
        for (Transform t = part; t != null && t != prefab; t = t.parent)
            if (!t.gameObject.activeSelf || t.name.StartsWith("groundSupportEquipment", System.StringComparison.Ordinal)) return true;
        return false;
    }
}
