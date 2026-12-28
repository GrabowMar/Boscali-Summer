using System.Collections.Generic;
using System;
using UnityEngine.Rendering;
using UnityEngine;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using NuclearOption.Networking;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>
/// Dresses a railgun's muzzle flash, smoke, sabot petals, sound and glowing tracer from the game's own ship gun effects;
/// used by the Groza's rail guns and the VX-77's.
/// </summary>
internal static class MegaplaneRailShot
{
    private static readonly Color HotSlug = new Color(46f, 26f, 11f);

    // A rail shot as it looks on a test range: burning metal, a bank of grey smoke and falling sabot petals. Every part is
    // the game's own: the destroyer railgun's sparks and wake, the frigate gun's blast and the fireball of a railgun hit.
    internal static void Fit(Gun gun, Gun stock, Gun naval, Transform muzzle, bool heavy)
    {
        if (muzzle == null) return;
        ParticleSystem[] previous = gun.muzzleParticles ?? Array.Empty<ParticleSystem>();
        if (GameManager.IsHeadless)
        {
            gun.muzzleParticles = Array.Empty<ParticleSystem>();
            return;
        }
        if (stock == null || stock.muzzleParticles == null || stock.muzzleParticles.Length == 0)
        {
            if (heavy)
                foreach (ParticleSystem effect in previous)
                    if (effect != null)
                    {
                        effect.transform.SetParent(muzzle, true);
                        effect.transform.SetPositionAndRotation(muzzle.position, muzzle.rotation);
                    }
            return;
        }

        gun.fireSounds = stock.fireSounds;
        gun.tracerColor = HotSlug;
        gun.tracerSize = heavy ? 14f : 8f;
        gun.impactEffectGround = stock.impactEffectGround;
        gun.impactEffectArmor = stock.impactEffectArmor;
        gun.impactEffectWater = stock.impactEffectWater;
        gun.selfDestructEffect = stock.selfDestructEffect;

        // A naval muzzle can itself be the ballistic transform, so only the renderers of the old flash go.
        foreach (ParticleSystem unused in previous)
            if (unused != null)
                foreach (ParticleSystemRenderer renderer in unused.GetComponentsInChildren<ParticleSystemRenderer>(true)) renderer.enabled = false;

        var holder = new GameObject("GrozaRailDischarge");
        holder.transform.SetParent(muzzle, false);
        Vector3 scale = muzzle.lossyScale;
        holder.transform.localScale = new Vector3(1f / scale.x, 1f / scale.y, 1f / scale.z);
        var effects = new List<ParticleSystem>();
        var global = new List<ParticleSystem>();

        // Whole trees are copied, so their subemitter links survive the cloning of the template. What hangs in the air is
        // left behind in the world; the flash stays on the muzzle.
        void Take(ParticleSystem source, float size, float speed, bool world)
        {
            ParticleSystem effect = Object.Instantiate(source, holder.transform, false);
            effect.name = source.name;
            effect.transform.localPosition = Vector3.zero;
            effect.transform.localRotation = Quaternion.identity;
            effect.transform.localScale = source.transform.lossyScale;
            foreach (ParticleSystem system in effect.GetComponentsInChildren<ParticleSystem>(true))
            {
                ParticleSystem.MainModule main = system.main;
                main.playOnAwake = false;
                main.startSize = Scaled(main.startSize, size);
                main.startSpeed = Scaled(main.startSpeed, speed);
                if (system.name == "smokeLine") main.startLifetimeMultiplier *= .65f; // the aircraft flies through it
                if (world) global.Add(system);
            }
            effects.Add(effect);
        }

        foreach (ParticleSystem source in stock.muzzleParticles) Take(source, heavy ? 1.12f : 1.04f, 1f, true);
        float blast = heavy ? 2.6f : 1.1f;
        if (naval != null)
            foreach (ParticleSystem source in naval.muzzleParticles)
                switch (source.name)
                {
                    // The flank guns stand a metre off the hull: a full fireball hangs over it in clumps.
                    case "muzzleFlash": Take(source, heavy ? blast : .7f, heavy ? blast : .7f, false); break;
                    case "muzzleSmoke": Take(source, heavy ? 1.6f : .9f, heavy ? 1.4f : 1f, true); break;
                    case "sabots": Take(source, blast, 1f, true); break;
                }
        Transform fireball = stock.impactEffectArmor != null ? stock.impactEffectArmor.transform.Find("flash") : null;
        if (heavy && fireball != null) Take(fireball.GetComponent<ParticleSystem>(), 1.6f, 1.6f, false);

        holder.AddComponent<SetGlobalParticles>().systems = global;
        gun.muzzleParticles = effects.ToArray();
    }

    // The module's own multipliers move only the upper of two constants.
    internal static ParticleSystem.MinMaxCurve Scaled(ParticleSystem.MinMaxCurve value, float factor)
    {
        value.constantMin *= factor;
        value.constantMax *= factor;
        value.curveMultiplier *= factor;
        return value;
    }
}

/// <summary>
/// The Groza's reactor: the host heats it up when core and coolant loops are shot up, until it bursts and kills the
/// aircraft; its health also limits the available engine power.
/// </summary>
internal sealed class MegaplaneReactor : MonoBehaviour
{
    internal const byte Flash = 11, Spent = 12;
    private AeroPart core, left, right;
    private AeroPart[] surrounding;
    private Aircraft carrier;
    private MegaplaneFx effects;
    private Vector3 plantPosition;
    private float flashUntil;
    internal float Heat { get; private set; }
    internal byte State { get; private set; }
    internal int Flashes { get; private set; }
    internal uint UnitId => carrier.persistentID.Id;
    internal bool Installed { get; private set; }
    internal float AvailablePower => !Installed ? 1f : State >= Flash ? 0f :
        Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.04f, .70f, MegaplaneFlight.PodHealth(core)));

    private void Awake()
    {
        carrier = GetComponent<Aircraft>();
        effects = GetComponent<MegaplaneFx>();
        var surroundingList = new List<AeroPart>(3);
        foreach (AeroPart p in GetComponentsInChildren<AeroPart>(true))
        {
            if (p.name == "reactor") core = p;
            else if (p.name == "coolant_L") left = p;
            else if (p.name == "coolant_R") right = p;
            else if (p.name == "hump" || p.name == "body_F" || p.name == "fuselage_R") surroundingList.Add(p);
        }
        Installed = core != null && left != null && right != null;
        surrounding = surroundingList.ToArray();
        Transform vent = null;
        foreach (Transform p in GetComponentsInChildren<Transform>(true))
            if (p.name == "ReactorVent") { vent = p; break; }
        if (core != null) plantPosition = transform.InverseTransformPoint(vent != null ? vent.position : core.transform.position);
    }

    private void OnEnable() => MegaplaneNet.Register(this);
    private void OnDisable() => MegaplaneNet.Unregister(this);

    private void Update()
    {
        if (!carrier.IsServer || State == Spent) return;
        if (State == Flash)
        {
            if (Time.time >= flashUntil) Publish(Spent);
            return;
        }
        if (!Installed || core == null) return;
        float cooling = Mathf.Max(MegaplaneFlight.PodHealth(left), MegaplaneFlight.PodHealth(right));
        bool critical = core.hitPoints <= 35f;
        int hurt = 0;
        if (critical) foreach (AeroPart p in surrounding) if (p != null && !p.IsDetached() && p.hitPoints < 50f) hurt++;
        bool spreading = hurt >= 2;

        float rate = critical && cooling < .5f ? Mathf.Lerp(1f / 20f, 1f / 34f, cooling * 2f)
                   : spreading ? 1f / 48f : carrier.disabled ? 0f : -1f / 12f; // a falling wreck never reports the core cooling
        Heat = Mathf.Clamp01(Heat + rate * Time.deltaTime);
        if (Heat < 1f)
        {
            Publish((byte)Mathf.CeilToInt(Heat * 10f));
            return;
        }
        flashUntil = Time.time + 2.5f;
        Publish(Flash);
        if (!carrier.disabled) carrier.DisableUnit();
    }

    private void Publish(byte state)
    {
        if (State == state) return;
        Apply(state);
        MegaplaneNet.Broadcast(UnitId, MegaplaneWire.ReactorIndex, state);
    }

    internal void RemoteState(byte state)
    {
        if (carrier.IsServer || state > Spent || State == Spent || State == Flash && state != Spent) return;
        Heat = Mathf.Clamp01(state / 10f);
        Apply(state);
    }

    private void Apply(byte state)
    {
        if (State == state) return;
        MegaplaneReactorWarnings.Report(carrier, State, state);
        State = state;
        if (state != Flash) return;
        Flashes++;
        effects.PlantBreach(core, transform.TransformPoint(plantPosition));
    }
}

internal static class MegaplaneReactorWarnings
{
    internal static void Report(Aircraft carrier, byte previous, byte current)
    {
        if (!GameManager.GetLocalPlayer(out Player pilot) || pilot == null || pilot.Aircraft != carrier ||
            !HudBus.Bound) return;

        if (current == MegaplaneReactor.Flash)
            HudBus.Notice("sys", HudTone.Warning, "REACTOR CONTAINMENT LOST");
        else if (current < MegaplaneReactor.Flash && current >= 7 && previous < 7)
            HudBus.Notice("sys", HudTone.Warning, "REACTOR TEMPERATURE CRITICAL");
        else if (current >= 2 && current < 7 && previous < 2)
            HudBus.Notice("sys", HudTone.Caution, "REACTOR TEMPERATURE RISING", "CHECK COOLING");
        else if (current == 0 && previous > 0)
            HudBus.Notice("sys", HudTone.Info, "REACTOR TEMPERATURE STABLE");
    }
}

/// <summary>
/// Builds the loadout option that fills the Groza's belly fighter bay with two pallets of cruise missiles, set to drop
/// alternately from the front and rear pallet.
/// </summary>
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
        {
            if (!nodes.ContainsKey("CruiseRack_" + slot) || !nodes.ContainsKey("FighterDoor_" + slot + "_L") ||
                !nodes.ContainsKey("FighterDoor_" + slot + "_R")) return null;
            for (int i = 0; i < PerPallet; i++)
                if (!nodes.ContainsKey($"CruiseSocket_{slot}_{i:00}")) return null;
        }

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

    public override void FixedUpdate()  // game 0.35+: BayDoor animates in FixedUpdate
    {
        base.FixedUpdate();
        float angle = Mathf.SmoothStep(0f, 100f, openAmount);
        if (port != null) port.localRotation = portRest * Quaternion.AngleAxis(-angle, Vector3.forward);
        if (starboard != null) starboard.localRotation = starboardRest * Quaternion.AngleAxis(angle, Vector3.forward);
    }
}

/// <summary>
/// One loaded cruise missile pallet in the Groza's belly bay: follows its rack, ties its rounds to that bay's doors, and
/// draws them only for cameras that can see inside.
/// </summary>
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
        anchorPart.OnDetach += Separate;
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
        Renderer[] current = levels[0].renderers;
        var updated = new List<Renderer>((current != null ? current.Length : 0) + (add ? renderers.Length : 0));
        if (current != null)
        {
            for (int i = 0; i < current.Length; i++)
            {
                Renderer r = current[i];
                if (r == null) continue;
                if (!add && Array.IndexOf(renderers, r) >= 0) continue;
                updated.Add(r);
            }
        }
        if (add)
        {
            for (int i = 0; i < renderers.Length; i++)
                if (renderers[i] != null) updated.Add(renderers[i]);
        }
        levels[0].renderers = updated.ToArray();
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
        if (anchorPart != null) anchorPart.OnDetach -= Separate;
        UpdateInterior(models, false);
    }

    // The native mount and its accounting belong to the forward hardpoint. On a fatal split, the
    // aft rack keeps only the graphics of rounds still in its shoes; the game owns all live weapons.
    private void Separate(UnitPart part)
    {
        // OnDetach also fires when a part further up breaks; only the anchor section's own break splits the pallet.
        if (exposed || !part.attachInfo.Broken) return;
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
