using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using Mirage;
using NuclearOption.Networking;
using NuclearOption.PhysicalHUD;
using NuclearOption.SavedMission;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Runtime;

// The Remora, Manta and Saker stay missiles. While a pilot holds one's link, the host swaps in an airframe copied
// from the game's own UCAV, the Q-4D Hammerhead, so the pilot flies it with that aircraft's controls, HUD, status
// display and weapon bays. The missile rides hidden inside and flies on as a missile when the link ends.
internal static class DroneAirframeTemplate
{
    internal const string DonorKey = "UCAV1";
    private const string Suffix = "_AF";
    private const int FirstHash = 0x42534431; // 'BSD1', then 'BSD2' and 'BSD3'
    private static readonly string[] Drones = { VanguardKeys.Remora, VanguardKeys.Manta, VanguardKeys.Kestrel };
    private static readonly string[] Names = { "XQ-58V Remora", "XQ-90 Manta", KestrelProfile.Name };
    private static readonly string[] Codes = { "XQ-58V", "XQ-90", KestrelProfile.ShortName };
    // The Hammerhead's own bay options, inner bay then outer: AAMs for the Remora's ARCHER rounds, AGMs for the
    // Manta's bombs and missiles and for the Saker's Wasps.
    private static readonly string[][] Bays =
    {
        new[] { "AAM2_single_internal", "AAM3_single_internal" },
        new[] { "AGM1_double_internal_inline", "AGM1_single_internal" },
        new[] { "AGM1_double_internal_inline", null },
    };
    private static readonly AircraftDefinition[] Definitions = new AircraftDefinition[3];
    private static Encyclopedia catalogue;
    private static GameObject holder;
    private static ClientObjectManager registeredManager;

    internal static int IndexOf(Missile missile) =>
        missile != null && missile.definition != null ? Array.IndexOf(Drones, missile.definition.jsonKey) : -1;

    internal static AircraftDefinition Definition(int index) => index >= 0 && index < Definitions.Length ? Definitions[index] : null;

    internal static void Register(Encyclopedia encyclopedia)
    {
        if (!ContentPack.Present || encyclopedia == null || encyclopedia.IndexLookup == null || Encyclopedia.Lookup == null ||
            !Encyclopedia.Lookup.TryGetValue(DonorKey, out UnitDefinition unit) || unit is not AircraftDefinition donor) return;
        try
        {
            catalogue = encyclopedia;
            // Network index order: Remora, Manta, Saker, the same on host and clients.
            for (int i = 0; i < Drones.Length; i++)
            {
                string key = Drones[i] + Suffix;
                if (Encyclopedia.Lookup.ContainsKey(key)) continue;
                if (Definitions[i] == null) Definitions[i] = Build(donor, i, key);
                ((INetworkDefinition)Definitions[i]).LookupIndex = encyclopedia.IndexLookup.Count;
                encyclopedia.IndexLookup.Add(Definitions[i]);
                Encyclopedia.Lookup.Add(key, Definitions[i]);
            }
            Debug.Log("[Vanguard] Drone airframes registered from " + DonorKey + ".");
        }
        catch (Exception e)
        {
            Reset();
            PatchGuard.Report("DroneAirframe.Registration", e);
        }
    }

    private static AircraftDefinition Build(AircraftDefinition donor, int index, string key)
    {
        if (holder == null)
        {
            holder = new GameObject("DroneAirframeTemplates");
            holder.transform.SetParent(AirframePrefabBank.Root, false);
        }
        GameObject prefab = Object.Instantiate(donor.unitPrefab, holder.transform);
        // Unit copies this name to the spawned root, and the donor's engine display finds its engine by it.
        prefab.name = donor.unitPrefab.name;
        prefab.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        prefab.GetComponent<NetworkIdentity>().PrefabHash = FirstHash + index;
        AircraftDefinition definition = Object.Instantiate(donor);
        definition.aircraftParameters = Object.Instantiate(donor.aircraftParameters);
        definition.name = key;
        definition.jsonKey = key;
        definition.WorkshopTag = key;
        definition.code = Codes[index];
        definition.unitName = Names[index];
        definition.unitPrefab = prefab;
        AircraftParameters parameters = definition.aircraftParameters;
        parameters.name = key + "_Parameters";
        parameters.aircraftName = Names[index];
        // Airfoil IDs are allocated by the native jobs system on the original airfoil instances.
        parameters.airfoils = donor.aircraftParameters.airfoils;
        ((Unit)prefab.GetComponent<Aircraft>()).definition = definition;
        // The drone's own art goes on at spawn; the Hammerhead skin underneath stays hidden.
        foreach (MeshRenderer skin in prefab.GetComponentsInChildren<MeshRenderer>(true)) skin.enabled = false;
        AirframeSound.Give(prefab.GetComponent<Aircraft>(), "drone");
        prefab.AddComponent<DroneAirframe>();
        return definition;
    }

    internal static Loadout LoadoutFor(int index)
    {
        var mounts = new List<Loadout.Mount>();
        foreach (string key in Bays[index])
            mounts.Add(key != null && Encyclopedia.WeaponLookup != null && Encyclopedia.WeaponLookup.TryGetValue(key, out WeaponMount mount)
                ? Loadout.Mount.FromWeaponMountSafe(mount) : Loadout.Mount.Empty);
        return new Loadout(mounts);
    }

    // Clients meet the airframe prefabs on their first spawn, as the drones' own prefabs are met.
    internal static bool TryRegisterPrefab(ClientObjectManager objects, int prefabHash, out SpawnHandler handler)
    {
        handler = null;
        foreach (AircraftDefinition definition in Definitions)
        {
            if (definition == null || definition.unitPrefab == null ||
                !definition.unitPrefab.TryGetComponent(out NetworkIdentity identity) || identity.PrefabHash != prefabHash) continue;
            objects.RegisterPrefab(identity);
            registeredManager = objects;
            handler = new SpawnHandler(identity);
            return true;
        }
        return false;
    }

    internal static void Reset()
    {
        // Appended last, so they leave the index from the end.
        for (int i = Definitions.Length - 1; i >= 0; i--)
        {
            AircraftDefinition definition = Definitions[i];
            if (definition == null) continue;
            if (catalogue != null)
            {
                string key = Drones[i] + Suffix;
                if (Encyclopedia.Lookup != null && Encyclopedia.Lookup.TryGetValue(key, out UnitDefinition unit) && unit == definition)
                    Encyclopedia.Lookup.Remove(key);
                AirframePrefabBank.DropNetworkIndex(catalogue, (INetworkDefinition)definition);
            }
            if (registeredManager != null && definition.unitPrefab != null)
                registeredManager.UnregisterPrefab(definition.unitPrefab.GetComponent<NetworkIdentity>());
            if (definition.unitPrefab != null) Object.Destroy(definition.unitPrefab);
            Object.Destroy(definition.aircraftParameters);
            Object.Destroy(definition);
            Definitions[i] = null;
        }
        if (holder != null) Object.Destroy(holder);
        holder = null;
        registeredManager = null;
        catalogue = null;
    }
}

// On the airframe, on every peer. Finds its drone through the unique name the host spawned it with, wears the
// drone's art over the hidden Hammerhead skin and parks the missile while it flies.
internal sealed class DroneAirframe : MonoBehaviour
{
    internal const string NameTag = "BSVG:";
    private static readonly Dictionary<uint, DroneAirframe> ByMissile = new Dictionary<uint, DroneAirframe>();
    private static readonly HashSet<Missile> ParkedMissiles = new HashSet<Missile>();
    internal static readonly List<DroneAirframe> All = new List<DroneAirframe>();
    private static float spawnBlockedUntil;

    internal Aircraft Aircraft { get; private set; }
    internal Missile Missile { get; private set; }
    private uint missileId, lease;
    private bool bound, parked, wasTangible, hadGravity, loaded;
    private int droneRounds, roundsAtSwap, bayRounds;
    private DroneLinkPilotState linkState;
    private Transform prop;
    private readonly List<Behaviour> paused = new List<Behaviour>();
    private readonly List<Renderer> hidden = new List<Renderer>();
    private readonly List<Collider> disabledColliders = new List<Collider>();
    private readonly List<GameObject> stowed = new List<GameObject>();

    // Off a launch rail (GroundDlv2): no missile inside and no link to go back to, a plain aircraft in the drone's skin.
    internal const string RailTag = "BSRL:";
    private bool railborne;

    internal static bool Is(Aircraft aircraft) => aircraft != null && aircraft.TryGetComponent(out DroneAirframe frame) && !frame.railborne;

    internal static bool Parked(Missile missile) => ParkedMissiles.Count != 0 && ParkedMissiles.Contains(missile);

    // The live airframe a drone flies as on this peer, if any.
    internal static Aircraft FrameOf(Missile missile) =>
        missile != null && ByMissile.TryGetValue(missile.persistentID.Id, out DroneAirframe frame) && frame != null &&
        frame.Aircraft != null && !frame.Aircraft.disabled ? frame.Aircraft : null;

    private void Awake() => Aircraft = GetComponent<Aircraft>();

    private void Start() => TryBind();

    private void Update()
    {
        if (prop != null) prop.Rotate(0f, 0f, KestrelVisuals.PropRate * Time.deltaTime);
        if (!bound) TryBind();
        else if (parked && Aircraft != null && Aircraft.disabled) Lost();
    }

    private void OnDestroy()
    {
        if (DroneAirframeView.Frame == Aircraft) DroneAirframeView.Detach();
        Unpark(false);
        Forget();
    }

    private void TryBind()
    {
        if (Aircraft == null) return;
        if (missileId == 0)
        {
            string name = Aircraft.UniqueName;
            if (name != null && name.StartsWith(RailTag, StringComparison.Ordinal))
            {
                WearRailArt(name);
                enabled = false;
                return;
            }
            if (name == null || !name.StartsWith(NameTag, StringComparison.Ordinal) ||
                !uint.TryParse(name.Substring(NameTag.Length), out missileId) || missileId == 0)
            {
                enabled = false;
                return;
            }
        }
        // A late joiner can meet the airframe before its missile.
        if (UnitRegistry.TryGetUnit(new PersistentID { Id = missileId }, out Unit unit) && unit is Missile missile && !missile.disabled)
            Bind(missile);
    }

    private void Bind(Missile missile)
    {
        if (bound) return;
        bound = true;
        Missile = missile;
        missileId = missile.persistentID.Id;
        WearArt(missile);
        Park();
        ByMissile[missileId] = this;
        All.Add(this);
    }

    private void Forget()
    {
        All.Remove(this);
        if (missileId != 0 && ByMissile.TryGetValue(missileId, out DroneAirframe frame) && frame == this) ByMissile.Remove(missileId);
    }

    // "BSRL:<load>:<serial>": the drone's own art, wings out.
    private void WearRailArt(string name)
    {
        if (railborne) return;
        railborne = true;
        if (name.Length <= RailTag.Length) return;
        var load = (RailLoad)(name[RailTag.Length] - '0');
        if (load <= RailLoad.Hammerhead || load > RailLoad.Saker) return;
        RailDroneArt art = RailDroneArt.Spawn(load, transform);
        if (art == null) return;
        art.Open(1f);
        if (Aircraft.cockpitViewPoint != null) Aircraft.cockpitViewPoint.position = transform.TransformPoint(RailDroneArt.Seat(load, art));
    }

    // The visible meshes of the drone in flight, copied over as plain renderers, nothing that runs.
    private void WearArt(Missile missile)
    {
        Transform visual = missile.transform.Find("VanguardVisual");
        if (visual == null) return;
        var art = new GameObject("DroneArt").transform;
        art.SetParent(transform, false);
        Matrix4x4 toDrone = missile.transform.worldToLocalMatrix;
        int layer = gameObject.layer;
        float nose = 0f;
        // The Saker's prop gets a pivot of its own, so it can turn.
        Transform hub = StoreArt.Joint(visual, "Prop");
        if (hub != null)
        {
            prop = new GameObject("Prop").transform;
            prop.SetParent(art, false);
            prop.localPosition = toDrone.MultiplyPoint3x4(hub.position);
        }
        foreach (MeshFilter filter in visual.GetComponentsInChildren<MeshFilter>(true))
        {
            // The copies have no LODGroup, so only the detail meshes come over.
            if (filter.sharedMesh == null || !filter.TryGetComponent(out MeshRenderer source) || !source.enabled ||
                !Shown(filter.transform, visual) || filter.name.EndsWith("_LOD1", StringComparison.Ordinal) ||
                filter.name.EndsWith("_LOD2", StringComparison.Ordinal)) continue;
            var piece = new GameObject(filter.name) { layer = layer };
            Matrix4x4 local = toDrone * filter.transform.localToWorldMatrix;
            piece.transform.SetParent(art, false);
            piece.transform.SetLocalPositionAndRotation(local.GetPosition(), local.rotation);
            piece.transform.localScale = local.lossyScale;
            if (hub != null && filter.transform.IsChildOf(hub)) piece.transform.SetParent(prop, true);
            piece.AddComponent<MeshFilter>().sharedMesh = filter.sharedMesh;
            MeshRenderer look = piece.AddComponent<MeshRenderer>();
            look.sharedMaterials = source.sharedMaterials;
            look.shadowCastingMode = source.shadowCastingMode;
            Bounds box = filter.sharedMesh.bounds;
            nose = Mathf.Max(nose, local.MultiplyPoint3x4(box.center).z +
                Mathf.Abs(local.m20) * box.extents.x + Mathf.Abs(local.m21) * box.extents.y + Mathf.Abs(local.m22) * box.extents.z);
        }
        // The pilot looks out from ahead of the nose: from the donor's seat the Manta's own bay covered half of the view.
        Transform eye = Aircraft.cockpitViewPoint;
        if (eye == null) return;
        Vector3 seat = transform.InverseTransformPoint(eye.position);
        if (seat.z < nose) eye.position = transform.TransformPoint(new Vector3(seat.x, seat.y, nose + .2f));
    }

    // Shown within the drone's art, whether or not the art itself is parked away right now.
    private static bool Shown(Transform part, Transform art)
    {
        for (Transform t = part; t != null && t != art; t = t.parent)
            if (!t.gameObject.activeSelf) return false;
        return true;
    }

    // Hides the missile and stops it flying itself; the host then carries it along with the airframe.
    private void Park()
    {
        Missile missile = Missile;
        if (parked || missile == null) return;
        parked = true;
        ParkedMissiles.Add(missile);
        // Missile and its network transform stay enabled, since re-enabling Missile resets its fins and hitpoints;
        // DroneParkedMissilePatch stops it flying instead.
        foreach (Behaviour part in missile.GetComponents<Behaviour>())
            if (part.enabled && part is not NetworkBehaviour && part is not NetworkIdentity && part is not MissileSeeker &&
                part is not KestrelDrone) // its Update only feeds the HUD line
            {
                part.enabled = false;
                paused.Add(part);
            }
        foreach (Renderer look in missile.GetComponents<Renderer>())
            if (look.enabled)
            {
                look.enabled = false;
                hidden.Add(look);
            }
        foreach (Transform child in missile.transform)
            if (child.gameObject.activeSelf)
            {
                child.gameObject.SetActive(false);
                stowed.Add(child.gameObject);
            }
        // Inside the airframe it must not collide with it, take unmasked BlastFrag hits, nor sag between host updates.
        foreach (Collider col in missile.GetComponentsInChildren<Collider>(true))
            if (col != null && col.enabled)
            {
                col.enabled = false;
                disabledColliders.Add(col);
            }
        wasTangible = missile.IsTangible();
        missile.SetTangible(false);
        if (missile.rb == null) return;
        hadGravity = missile.rb.useGravity;
        missile.rb.useGravity = false;
    }

    private void Unpark(bool atAirframe)
    {
        if (!parked) return;
        parked = false;
        Missile missile = Missile;
        if (missile != null) ParkedMissiles.Remove(missile);
        foreach (GameObject child in stowed) if (child != null) child.SetActive(true);
        foreach (Collider col in disabledColliders) if (col != null) col.enabled = true;
        foreach (Renderer look in hidden) if (look != null) look.enabled = true;
        foreach (Behaviour part in paused) if (part != null) part.enabled = true;
        stowed.Clear();
        disabledColliders.Clear();
        hidden.Clear();
        paused.Clear();
        if (missile == null || missile.disabled) return;
        missile.SetTangible(wasTangible);
        if (missile.rb == null) return;
        missile.rb.useGravity = hadGravity;
        if (atAirframe && missile.IsServer && Aircraft != null && Aircraft.rb != null) Follow(missile, Aircraft.rb);
    }

    private static void Follow(Missile missile, Rigidbody body)
    {
        missile.transform.SetPositionAndRotation(body.position, body.rotation);
        missile.rb.position = body.position;
        missile.rb.rotation = body.rotation;
        missile.rb.linearVelocity = body.linearVelocity;
        missile.rb.angularVelocity = Vector3.zero;
    }

    // Host, each physics step: the parked missile goes where its airframe goes, so its track and link range follow,
    // and its passive systems keep running.
    internal static void FollowAll()
    {
        foreach (DroneAirframe frame in All)
        {
            if (frame == null || !frame.parked || frame.Missile == null || frame.Aircraft == null || frame.Aircraft.rb == null) continue;
            Follow(frame.Missile, frame.Aircraft.rb);
            if (VanguardRegistry.TryGet(frame.Missile, out VanguardFlight flight)) flight.TickParked();
        }
    }

    // The airframe went down with the drone in it: the drone goes off armed where it fell, as a piloted drone flown
    // into the ground always has.
    private void Lost()
    {
        Missile missile = Missile;
        Forget();
        enabled = false;
        // A client keeps it hidden until the host's detonation arrives.
        if (missile == null || missile.disabled || !missile.IsServer) return;
        bool terrain = Aircraft.radarAlt < 5f;
        Unpark(true);
        missile.Arm();
        missile.Detonate(Vector3.up, false, terrain);
    }

    // Host reconcile: one airframe per piloted Remora, Manta or Saker, for as long as that pilot's lease lasts.
    internal static void Reconcile()
    {
        for (int i = All.Count - 1; i >= 0; i--)
        {
            DroneAirframe frame = All[i];
            if (frame == null || frame.Aircraft == null) { All.RemoveAt(i); continue; }
            if (frame.Aircraft.disabled) continue;
            if (!DroneRoster.TryGet(frame.Missile, out DroneRoster.Entry entry) || !entry.Occupied || !entry.ValidPilot || entry.Lease != frame.lease)
                frame.Return();
            else frame.Steer(entry);
        }
        if (Time.unscaledTime < spawnBlockedUntil) return;
        IReadOnlyList<DroneRoster.Entry> entries = DroneRoster.LiveEntries;
        for (int i = 0; i < entries.Count; i++)
        {
            DroneRoster.Entry entry = entries[i];
            if (entry.Occupied && entry.ValidPilot && !ByMissile.ContainsKey(entry.Missile.persistentID.Id) &&
                DroneAirframeTemplate.IndexOf(entry.Missile) >= 0)
                Spawn(entry);
        }
    }

    private static void Spawn(DroneRoster.Entry entry)
    {
        Missile missile = entry.Missile;
        int index = DroneAirframeTemplate.IndexOf(missile);
        AircraftDefinition definition = DroneAirframeTemplate.Definition(index);
        Spawner spawner = NetworkSceneSingleton<Spawner>.i;
        if (definition == null || spawner == null || !spawner.IsServer || missile.rb == null || missile.NetworkHQ == null) return;
        // A failed spawn waits before the next try instead of repeating every frame.
        spawnBlockedUntil = Time.unscaledTime + 2f;
        Aircraft aircraft = spawner.SpawnAircraft(null, definition.unitPrefab, DroneAirframeTemplate.LoadoutFor(index), 1f, default,
            missile.GlobalPosition(), missile.transform.rotation, missile.rb.linearVelocity, null, missile.NetworkHQ,
            NameTag + missile.persistentID.Id, 1f, 1f);
        if (aircraft == null || !aircraft.TryGetComponent(out DroneAirframe frame)) return;
        spawnBlockedUntil = 0f;
        frame.lease = entry.Lease;
        frame.roundsAtSwap = DroneArmory.GuidedLeft(missile, out frame.droneRounds);
        frame.Bind(missile);
        try
        {
            aircraft.SetGear(LandingGear.GearState.LockedRetracted);
            if (!aircraft.Ignition) aircraft.CmdToggleIgnition();
        }
        catch (Exception e) { ModLog.WarnOnce("DroneAirframe.Launch", e); }
    }

    private void Steer(DroneRoster.Entry entry)
    {
        if (!loaded && Aircraft.weaponStations.Count > 0) Load();
        Pilot pilot = Aircraft.pilots.Length > 0 ? Aircraft.pilots[0] : null;
        if (pilot == null || pilot.dead) return;
        // The host's own pilot flies on the game's controls; a client's stick arrives over the drone link.
        PilotBaseState wanted = pilot.playerState;
        if (entry.Pilot == null || !entry.Pilot.IsHostPlayer) wanted = linkState ??= new DroneLinkPilotState(Missile);
        if (pilot.currentState != wanted) pilot.SwitchState(wanted);
    }

    // Fills the bays with what the drone has left, inner bay first.
    private void Load()
    {
        loaded = true;
        int capacity = 0;
        foreach (WeaponStation station in Aircraft.weaponStations) capacity += Capacity(station);
        bayRounds = capacity;
        int rounds = DroneRounds.ToAirframe(roundsAtSwap, droneRounds, capacity);
        for (int i = 0; i < Aircraft.weaponStations.Count; i++)
        {
            WeaponStation station = Aircraft.weaponStations[i];
            int full = Capacity(station);
            int take = Mathf.Clamp(rounds, 0, full);
            rounds -= take;
            float ratio = full > 0 ? take / (float)full : 0f;
            station.SetAmmoLevel(ratio);
            Aircraft.RpcSetStationAmmoLevel((byte)i, ratio);
        }
        WeaponManager weapons = Aircraft.weaponManager;
        for (int i = 0; i < Aircraft.weaponStations.Count && weapons != null; i++)
            if (Aircraft.weaponStations[i].Ammo > 0)
            {
                weapons.SetActiveStation((byte)i);
                break;
            }
    }

    private static int Capacity(WeaponStation station)
    {
        int full = 0;
        foreach (Weapon weapon in station.Weapons) if (weapon != null) full += weapon.GetFullAmmo();
        return full;
    }

    // Host: the link ended, so the drone flies on as a missile from here with what is left in the bays.
    private void Return()
    {
        Missile missile = Missile;
        int left = 0;
        foreach (WeaponStation station in Aircraft.weaponStations) left += Mathf.Max(0, station.Ammo);
        Unpark(true);
        Forget();
        // The next airframe for this drone waits until this one has left every peer.
        spawnBlockedUntil = Time.unscaledTime + 0.5f;
        if (loaded && missile != null && !missile.disabled)
            DroneArmory.SetGuidedLeft(missile, DroneRounds.FromAirframe(left, droneRounds, bayRounds, roundsAtSwap));
        Spawner spawner = NetworkSceneSingleton<Spawner>.i;
        if (spawner != null && spawner.IsServer && spawner.ServerObjectManager != null) spawner.ServerObjectManager.Destroy(gameObject);
        else Destroy(gameObject);
    }

    internal static void Clear()
    {
        ByMissile.Clear();
        ParkedMissiles.Clear();
        All.Clear();
        spawnBlockedUntil = 0f;
    }
}

// The drone's guided rounds, read and spent the same way for the Remora and Manta bays and the Saker's Wasps.
internal static class DroneArmory
{
    internal static int GuidedLeft(Missile missile, out int rounds)
    {
        if (missile.TryGetComponent(out KestrelDrone saker))
        {
            rounds = KestrelProfile.Rounds;
            return saker.AmmoLeft;
        }
        if (VanguardRegistry.TryGet(missile, out VanguardFlight flight))
        {
            rounds = flight.GuidedRounds;
            return flight.GuidedLeft;
        }
        rounds = 0;
        return 0;
    }

    internal static void SetGuidedLeft(Missile missile, int left)
    {
        if (missile.TryGetComponent(out KestrelDrone saker)) saker.SpendTo(left);
        else if (VanguardRegistry.TryGet(missile, out VanguardFlight flight)) flight.SpendGuidedTo(left);
    }
}

internal sealed partial class VanguardFlight
{
    internal int GuidedRounds => manta ? MantaRules.Rounds : RemoraArcher.Rounds;
    internal int GuidedLeft => DroneRounds.Left(archerFired, GuidedRounds);

    internal void SpendGuidedTo(int left)
    {
        int rounds = GuidedRounds;
        while (DroneRounds.Left(archerFired, rounds) > left)
        {
            int next = DroneRounds.Next(archerFired, rounds);
            if (next < 0) break;
            archerFired |= 1 << next;
        }
        PublishArcher();
    }
}

// A client's drone link flying the airframe on the host: the stick and trigger it sends, the game's weapons firing.
internal sealed class DroneLinkPilotState : PilotBaseState
{
    private readonly Missile link;
    private float nextShot;

    internal DroneLinkPilotState(Missile missile)
    {
        link = missile;
        stateDisplayName = "drone link";
    }

    public override void EnterState(Pilot owner)
    {
        pilot = owner;
        Initialize(owner);
    }

    public override void LeaveState() { }

    public override void UpdateState(Pilot owner)
    {
        if (DronePilot.Trigger(link, out Unit chosen) != DroneWeapon.Guided || Time.time < nextShot) return;
        nextShot = Time.time + 0.5f;
        WeaponManager weapons = aircraft.weaponManager;
        if (weapons == null) return;
        if (chosen != null && !chosen.disabled)
        {
            weapons.ClearTargetList();
            weapons.AddTargetList(chosen);
        }
        if (weapons.currentWeaponStation == null || weapons.currentWeaponStation.Ammo <= 0)
            for (int i = 0; i < aircraft.weaponStations.Count; i++)
                if (aircraft.weaponStations[i].Ammo > 0)
                {
                    weapons.SetActiveStation((byte)i);
                    break;
                }
        weapons.Fire();
    }

    public override void FixedUpdateState(Pilot owner)
    {
        // A stale link levels the wings and holds the throttle until the stick comes back or the host releases it.
        bool live = DronePilot.LinkInput(link, out Vector3 axes, out float throttle);
        controlInputs.pitch = live ? axes.x : 0f;
        controlInputs.yaw = live ? axes.y : 0f;
        controlInputs.roll = live ? axes.z : 0f;
        if (live) controlInputs.throttle = throttle;
        controlInputs.brake = 0f;
        aircraft.FilterInputs();
    }
}

// The piloting peer's view: the game's own HUD, status display and cockpit camera for the airframe, and the
// home aircraft's put away until the link ends.
internal static class DroneAirframeView
{
    private static Aircraft home;
    private static GameObject status, hudExtras, physicalExtras, homeStatus, homeHud, homePhysical;
    private static bool homeStatusShown, homeHudShown;

    internal static Aircraft Frame { get; private set; }

    internal static void Attach(Aircraft frame, Aircraft mothership)
    {
        if (frame == null || frame == Frame) return;
        Detach();
        Frame = frame;
        home = mothership;
        Stow(mothership);
        CombatHUD combat = SceneSingleton<CombatHUD>.i;
        if (combat != null)
        {
            combat.RemoveAircraft();
            combat.SetAircraft(frame);
            combat.ShowWeaponStation(frame.weaponManager != null ? frame.weaponManager.currentWeaponStation : null);
        }
        // As Aircraft.SetupLocalPlayerAndUI dresses a player's own aircraft, without making it the player's.
        AircraftParameters parameters = frame.GetAircraftParameters();
        FlightHud hud = SceneSingleton<FlightHud>.i;
        if (parameters.HUDExtras != null && hud != null) hudExtras = Object.Instantiate(parameters.HUDExtras, hud.GetHUDCenter());
        PhysicalHUDRoot root = SceneSingleton<PhysicalHUDRoot>.i;
        if (parameters.physicalHUDExtras != null && root != null)
        {
            physicalExtras = Object.Instantiate(parameters.physicalHUDExtras, root.HUDCenter);
            physicalExtras.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            if (physicalExtras.TryGetComponent(out PhysicalHUDAppManager apps)) apps.Initialize(frame);
        }
        if (parameters.StatusDisplay != null)
        {
            status = Object.Instantiate(parameters.StatusDisplay, Vector3.zero, Quaternion.identity);
            if (status.TryGetComponent(out StatusDisplay display)) display.Initialize(frame);
        }
        CameraStateManager cameras = SceneSingleton<CameraStateManager>.i;
        if (cameras != null)
        {
            cameras.SetFollowingUnit(frame);
            cameras.SwitchState(cameras.cockpitState);
        }
        // The cockpit camera turns the HUD canvas back on only for the player's own aircraft.
        FlightHud.EnableCanvas(true);
    }

    internal static void Detach()
    {
        if (ReferenceEquals(Frame, null)) return;
        Aircraft frame = Frame;
        Aircraft mothership = home;
        Frame = null;
        home = null;
        // StatusDisplay never unsubscribes itself, and its handler throws once destroyed, cutting the airframe's own
        // OnDestroy short when it despawns.
        if (status != null && status.TryGetComponent(out StatusDisplay display) && !ReferenceEquals(frame, null))
            frame.onDisableUnit -= display.StatusDisplay_OnDisable;
        if (status != null) Object.Destroy(status);
        if (hudExtras != null) Object.Destroy(hudExtras);
        if (physicalExtras != null) Object.Destroy(physicalExtras);
        status = hudExtras = physicalExtras = null;
        bool homeLive = mothership != null && !mothership.disabled;
        CombatHUD combat = SceneSingleton<CombatHUD>.i;
        if (combat != null && (combat.aircraft == frame || combat.aircraft == null))
        {
            combat.RemoveAircraft();
            if (homeLive)
            {
                combat.SetAircraft(mothership);
                combat.ShowWeaponStation(mothership.weaponManager != null ? mothership.weaponManager.currentWeaponStation : null);
            }
        }
        Unstow(homeLive);
    }

    private static void Stow(Aircraft mothership)
    {
        homeStatus = mothership != null && mothership.statusDisplay != null ? mothership.statusDisplay.gameObject : null;
        homeStatusShown = homeStatus != null && homeStatus.activeSelf;
        if (homeStatusShown) homeStatus.SetActive(false);
        AircraftParameters parameters = mothership != null ? mothership.GetAircraftParameters() : null;
        FlightHud hud = SceneSingleton<FlightHud>.i;
        PhysicalHUDRoot root = SceneSingleton<PhysicalHUDRoot>.i;
        homeHud = parameters != null && hud != null ? Clone(hud.GetHUDCenter(), parameters.HUDExtras) : null;
        homeHudShown = homeHud != null && homeHud.activeSelf;
        if (homeHudShown) homeHud.SetActive(false);
        homePhysical = parameters != null && root != null ? Clone(root.HUDCenter, parameters.physicalHUDExtras) : null;
        if (homePhysical != null) homePhysical.SetActive(false);
    }

    private static void Unstow(bool homeLive)
    {
        if (homeLive)
        {
            if (homeStatus != null && homeStatusShown) homeStatus.SetActive(true);
            if (homeHud != null && homeHudShown) homeHud.SetActive(true);
            // The physical HUD follows the HUD mode, which may have changed while the drone flew.
            HUDModeManager modes = SceneSingleton<HUDModeManager>.i;
            if (homePhysical != null) homePhysical.SetActive(modes != null && modes.IsPhysical3D);
            // The airframe's copies took over the scene singletons when they woke.
            HUDAppManager hudApps = homeHud != null ? homeHud.GetComponentInChildren<HUDAppManager>(true) : null;
            if (hudApps != null) hudApps.SetupSingleton();
            if (homePhysical != null && homePhysical.TryGetComponent(out PhysicalHUDAppManager physicalApps)) physicalApps.SetupSingleton();
        }
        homeStatus = homeHud = homePhysical = null;
        homeStatusShown = homeHudShown = false;
    }

    private static GameObject Clone(Transform parent, GameObject prefab)
    {
        if (parent == null || prefab == null) return null;
        string name = prefab.name + "(Clone)";
        foreach (Transform child in parent)
            if (child.name == name) return child.gameObject;
        return null;
    }

    // A scene change took the HUD with it.
    internal static void Forget()
    {
        Frame = home = null;
        status = hudExtras = physicalExtras = homeStatus = homeHud = homePhysical = null;
        homeStatusShown = homeHudShown = false;
    }
}

internal sealed class DroneAirframeService : MonoBehaviour, ISceneService
{
    private void Update()
    {
        if (!GameAccess.IsServer()) return;
        try { DroneAirframe.Reconcile(); }
        catch (Exception e) { PatchGuard.Report("DroneAirframe.Reconcile", e); }
    }

    private void FixedUpdate()
    {
        if (!GameAccess.IsServer()) return;
        try { DroneAirframe.FollowAll(); }
        catch (Exception e) { PatchGuard.Report("DroneAirframe.FollowAll", e); }
    }

    public void ResetForScene()
    {
        DroneAirframe.Clear();
        DroneAirframeView.Forget();
    }

    private void OnDestroy() => ResetForScene();
}
