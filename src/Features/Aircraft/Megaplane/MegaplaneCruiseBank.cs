using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Megaplane
{
    internal static class MegaplaneCruiseBank
    {
        internal const string Donor = "CruiseMissile1_internal", Key = MegaplaneOutfits.KeyPrefix + "Bay_cruise";
        internal const int PerPallet = 12, Capacity = PerPallet * 2;

        internal static WeaponMount Build(WeaponMount donor, Transform holder, Transform anchor, Dictionary<string, Transform> nodes)
        {
            string[] slots = MegaplaneBayTemplate.Slots;
            if (donor == null || donor.prefab == null || donor.info == null ||
                donor.prefab.GetComponentsInChildren<MountedMissile>(true).Length != 1) return null;
            foreach (string slot in slots)
                if (!nodes.ContainsKey("CruiseRack_" + slot) || !nodes.ContainsKey("FighterDoor_" + slot + "_L") ||
                    !nodes.ContainsKey("FighterDoor_" + slot + "_R") ||
                    Enumerable.Range(0, PerPallet).Any(i => !nodes.ContainsKey($"CruiseSocket_{slot}_{i:00}"))) return null;

            WeaponMount mount = Object.Instantiate(donor);
            mount.name = mount.jsonKey = Key;
            mount.mountName = $"{donor.info.weaponName} x{Capacity} (both bay pallets)";
            mount.prefab = MegaplaneOutfits.MarkerPrefab(holder, Key, MegaplaneOutfit.Bay, MegaplaneOutfit.Cruise);
            mount.sortWeapons = false;
            mount.ammo = Capacity;
            mount.emptyMass *= Capacity;
            mount.emptyCost *= Capacity;
            mount.mass = mount.emptyMass + Capacity * donor.info.massPerRound;
            mount.drag *= Capacity;
            mount.emptyDrag *= Capacity;
            mount.RCS *= Capacity;
            mount.emptyRCS *= Capacity;

            foreach (string slot in slots)
            {
                Transform rack = nodes["CruiseRack_" + slot];
                Transform drive = new GameObject("CruiseDoor_" + slot).transform;
                drive.SetParent(rack, false);
                drive.gameObject.AddComponent<MegaplaneCruiseDoor>()
                    .Install(nodes["FighterDoor_" + slot + "_L"], nodes["FighterDoor_" + slot + "_R"]);

                Transform pallet = new GameObject("CruisePallet_" + slot).transform;
                pallet.SetParent(mount.prefab.transform, false);
                pallet.localPosition = anchor.InverseTransformPoint(rack.position);
                pallet.localRotation = Quaternion.Inverse(anchor.rotation) * rack.rotation;
                pallet.gameObject.AddComponent<MegaplaneCruisePallet>();
                for (int i = 0; i < PerPallet; i++)
                {
                    Transform socket = nodes[$"CruiseSocket_{slot}_{i:00}"];
                    Transform store = Object.Instantiate(donor.prefab, pallet, false).transform;
                    // The stock body LOD omits the fins. The fitted pallet joins all three meshes to its rack's LOD.
                    foreach (LODGroup native in store.GetComponentsInChildren<LODGroup>(true)) Object.DestroyImmediate(native);
                    Quaternion bodyInRack = Quaternion.Inverse(rack.rotation) * anchor.rotation;
                    store.localPosition = Quaternion.Inverse(rack.rotation) * (socket.position - rack.position)
                        + bodyInRack * donor.prefab.transform.localPosition;
                    store.localRotation = bodyInRack * donor.prefab.transform.localRotation;
                    MountedMissile round = store.GetComponentInChildren<MountedMissile>(true);
                    round.priority = i * 2 + (slot == "F" ? 0 : 1);
                    round.railDirection = MountedMissile.RailDirection.Down;
                    round.railDelay = 1.55f;
                    round.railLength = 8f;
                    round.railSpeed = 10f;
                    round.doorOpenDuration = 4.5f;
                    round.bayDoors = Array.Empty<BayDoor>();
                }
            }
            return mount;
        }
    }

    // The rack stays with its fuselage section. Each newly spawned magazine binds to the two
    // door leaves on this aircraft instance, so the native launch RPC animates the right bay on every peer.
    internal sealed class MegaplaneCruiseDoor : BayDoor
    {
        [SerializeField] private Transform port, starboard;
        [SerializeField] private Quaternion portRest, starboardRest;
        [SerializeField] internal LODGroup Interior;
        internal float Open => openAmount;

        internal void Install(Transform left, Transform right)
        {
            port = left;
            starboard = right;
            portRest = left.localRotation;
            starboardRest = right.localRotation;
            Interior = GetComponentInParent<AeroPart>(true).transform.Find("GrozaInteriorLOD").GetComponent<LODGroup>();
            openSpeed = 1f;
            closeSpeed = .8f;
        }

        internal void ResetClosed()
        {
            openTimer = openAmount = openAmountPrev = 0f;
            enabled = false;
            if (port != null) port.localRotation = portRest;
            if (starboard != null) starboard.localRotation = starboardRest;
        }

        public override void OpenDoor(float duration) => base.OpenDoor(Mathf.Max(duration, openTimer));

        public override void Update()
        {
            base.Update();
            float angle = Mathf.SmoothStep(0f, 100f, openAmount);
            if (port != null) port.localRotation = portRest * Quaternion.AngleAxis(-angle, Vector3.forward);
            if (starboard != null) starboard.localRotation = starboardRest * Quaternion.AngleAxis(angle, Vector3.forward);
        }
    }

    internal sealed class MegaplaneCruisePallet : MonoBehaviour
    {
        private MegaplaneCruiseDoor door;
        private MeshFilter liner;
        private MeshRenderer[] models;
        private AeroPart anchorPart, rackPart;
        private LODGroup interior;
        private bool exposed, subscribed;
        private bool? shown;
        private readonly Stack<bool> cameraStates = new Stack<bool>();

        internal void Bind(MegaplaneCruiseDoor owner, MeshFilter bayLiner)
        {
            if (door == owner) return;
            door = owner;
            liner = bayLiner;
            interior = owner.Interior;
            anchorPart = GetComponentInParent<AeroPart>(true);
            rackPart = owner.GetComponentInParent<AeroPart>(true);
            anchorPart.onPartDetached += Separate;
            BayDoor[] ownDoors = { owner };
            foreach (MountedMissile round in GetComponentsInChildren<MountedMissile>(true)) round.bayDoors = ownDoors;
            models = GetComponentsInChildren<MeshRenderer>(true);
            UpdateInterior(models, true);
            OnEnable();
        }

        private void LateUpdate()
        {
            if (door == null) return;
            Transform rack = door.transform.parent;
            transform.SetPositionAndRotation(rack.position, rack.rotation);
            if (cameraStates.Count == 0) SetShown(!GameManager.IsHeadless && (exposed || door.Open > .02f));
        }

        // Every camera gets exactly the rack's native distance, FOV, quality and orthographic LOD decision.
        // Keep the artist's size and reference point when changing the renderers in this instance's near LOD.
        private void UpdateInterior(MeshRenderer[] renderers, bool add)
        {
            if (interior == null || renderers == null || renderers.Length == 0) return;
            LOD[] levels = interior.GetLODs();
            Vector3 reference = interior.localReferencePoint;
            float size = interior.size;
            levels[0].renderers = (add ? levels[0].renderers.Concat(renderers) : levels[0].renderers.Except(renderers))
                .Where(r => r != null).ToArray();
            interior.SetLODs(levels);
            interior.localReferencePoint = reference;
            interior.size = size;
        }

        internal bool CanSeeBay(Camera camera) => camera != null && (exposed || door != null && door.Open > .02f ||
            liner != null && liner.sharedMesh != null && liner.sharedMesh.bounds.Contains(liner.transform.InverseTransformPoint(camera.transform.position)));

        private void OnEnable()
        {
            if (models == null || subscribed) return;
            SetShown(false);
            if (GameManager.IsHeadless) return;
            RenderPipelineManager.beginCameraRendering += BeginCamera;
            RenderPipelineManager.endCameraRendering += EndCamera;
            subscribed = true;
        }

        private void BeginCamera(ScriptableRenderContext context, Camera camera)
        {
            cameraStates.Push(shown == true);
            SetShown(CanSeeBay(camera));
        }

        private void EndCamera(ScriptableRenderContext context, Camera camera)
        {
            if (cameraStates.Count != 0) SetShown(cameraStates.Pop());
        }

        private void SetShown(bool visible)
        {
            if (visible == shown) return;
            shown = visible;
            foreach (MeshRenderer model in models) if (model != null) model.forceRenderingOff = !visible;
        }

        private void OnDisable()
        {
            if (subscribed)
            {
                RenderPipelineManager.beginCameraRendering -= BeginCamera;
                RenderPipelineManager.endCameraRendering -= EndCamera;
                subscribed = false;
            }
            cameraStates.Clear();
            if (models != null) SetShown(true);
        }

        private void OnDestroy()
        {
            if (anchorPart != null) anchorPart.onPartDetached -= Separate;
            UpdateInterior(models, false);
        }

        // The native mount and its accounting belong to the forward hardpoint. On a fatal split, the
        // aft rack keeps only the graphics of rounds still in its shoes; the game owns all live weapons.
        private void Separate(UnitPart part)
        {
            if (exposed) return;
            exposed = true;
            if (rackPart == anchorPart || door == null || GameManager.IsHeadless) return;
            Transform wreck = new GameObject("CruisePalletWreck").transform;
            wreck.SetParent(door.transform.parent, false);
            var remaining = new List<MeshRenderer>();
            foreach (MeshRenderer source in models)
            {
                if (source == null || !source.enabled || !source.gameObject.activeInHierarchy ||
                    source.GetComponentInParent<MountedMissile>().GetAmmoLoaded() == 0) continue;
                var art = new GameObject(source.name);
                art.layer = source.gameObject.layer;
                art.transform.SetParent(source.transform, false);
                art.transform.SetParent(wreck, true);
                art.AddComponent<MeshFilter>().sharedMesh = source.GetComponent<MeshFilter>().sharedMesh;
                MeshRenderer copy = art.AddComponent<MeshRenderer>();
                copy.sharedMaterials = source.sharedMaterials;
                copy.shadowCastingMode = source.shadowCastingMode;
                copy.receiveShadows = source.receiveShadows;
                remaining.Add(copy);
                source.enabled = false;
            }
            UpdateInterior(remaining.ToArray(), true);
        }
    }
}
