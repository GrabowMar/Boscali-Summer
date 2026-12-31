using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mirage;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Features.World.Domain;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.World.Runtime;

// Clause Nine, Meridian's own ship: a freighter rebuilt as a makeshift carrier. The stock Cursor is cloned for everything that works
// (hull parts, engine, radar, hangar, airbase); her bundle (nomodkit BundleKit/ShipAuthor.cs) brings the look, the collision shapes
// of each hull part and the marks that say where everything stands.
internal static class ClauseNine
{
    private const string DonorKey = "SmallCarrier1", DonorPrefix = "smallCarrier1_", Vehicle = "LCV45 Recon Truck";
    private const int Hash = 0x42534339; // "BSC9"

    private static bool tried;
    private static GameObject template;

    internal static void EnsureDefinitions(Encyclopedia encyclopedia)
    {
        if (encyclopedia == null || Encyclopedia.Lookup == null || encyclopedia.IndexLookup == null) return;
        if (!AssetStore.Has("BoscaliSummer.Ship.clause-nine.bundle")) return;
        if (!tried)
        {
            tried = true;
            template = Build(encyclopedia);
            RegisterPrefab();
        }
        if (template != null) SeaFacility.List(encyclopedia, (ShipDefinition)template.GetComponent<Ship>().definition);
    }

    internal static void RegisterPrefab()
    {
        NetworkManagerNuclearOption manager = GameAccess.NetworkManagerOrNull;
        if (template != null && manager != null && manager.ClientObjectManager != null)
            manager.ClientObjectManager.RegisterPrefab(template.GetComponent<NetworkIdentity>());
    }

    internal static bool IsHers(Airbase airbase) =>
        airbase != null && airbase.attachedUnit is Ship ship && ship.definition != null && ship.definition.jsonKey == ClauseNineLayout.Key;

    // Planes start, land and get their helicopter spots on one strip. Does anybody stand on it, or on the ski-jump ahead of it?
    internal static bool StripTaken(Airbase deck, Aircraft asking = null)
    {
        Airbase.Runway strip = deck.runways[0];
        foreach (Aircraft other in UnitRegistry.allAircraft)
            if (other != null && other != asking && other.radarAlt < 1f && strip.AircraftOnRunway(other) &&
                strip.Start.InverseTransformPoint(other.transform.position).y > 0f) return true; // the game's test also finds what stands under the deck
        return false;
    }

    // Is a plane about to come down on the strip? The game's list alone will not do: it keeps a player who has flown on or stands parked there.
    internal static bool PlaneLanding(Airbase deck)
    {
        foreach (Aircraft plane in deck.runways[1].GetLandingList())
            if (plane != null && !plane.disabled && plane.radarAlt >= 1f &&
                deck.runways[1].AircraftOnApproach(plane, 2500f, excludeBetweenEndpoints: false)) return true;
        return false;
    }

    private static GameObject Build(Encyclopedia encyclopedia)
    {
        ShipDefinition donor = encyclopedia.ships.Find(d => d != null && d.jsonKey == DonorKey);
        AssetBundle bundle = AssetStore.Bundle("BoscaliSummer.Ship.clause-nine.bundle");
        GameObject model = bundle != null ? bundle.LoadAsset<GameObject>("clause-nine") : null;
        if (donor == null || model == null) throw new InvalidDataException(donor == null ? "no " + DonorKey + " to rebuild" : "her bundle is missing");

        var holder = new GameObject("ClauseNineTemplate");
        holder.SetActive(false);
        Object.DontDestroyOnLoad(holder);
        GameObject go = Object.Instantiate(donor.unitPrefab, holder.transform);
        go.name = ClauseNineLayout.Key;
        Transform root = go.transform, art = Object.Instantiate(model, root).transform;
        root.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        art.name = "clause-nine";
        art.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        AssetStore.UseGameShaders(art.gameObject);
        foreach (Transform t in art.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = go.layer;

        Ship ship = go.GetComponent<Ship>();
        Airbase airbase = go.GetComponent<Airbase>();
        Hangar lift = go.GetComponentInChildren<Hangar>(true);
        Dictionary<string, ShipPart> hull = Strip(go, art, airbase, lift);
        Shape(ship, art, hull);

        Transform hub = Named(art, "propeller");
        ShipPropulsion screw = hull["screw"].GetComponent<ShipPropulsion>();
        screw.criticalParts = new[] { hull["screw"], hull["aft_port"] };
        screw.thrust = 7e6f;            // 15 knots
        screw.steeringThrust = 3.5e6f;
        screw.particles = Array.Empty<ParticleSystem>(); // the Cursor's water jets throw up spray, a screw does not
        screw.rotators = new[] { new ShipPropulsion.Rotator { transform = hub, maxSpeed = 660f } };

        Radar radar = hull["mast"].GetComponent<Radar>();
        TargetDetector lookout = hull["house"].GetComponent<TargetDetector>();
        radar.scanner = lookout.scanner = hull["mast"].transform;
        radar.rotators = new[] { "scanner", "scanner_top", "radar_aerial" }
            .Select((name, i) => new TargetDetector.Rotator { transform = Named(art, name), axis = Vector3.up * (150f - 30f * i) }).ToArray();

        airbase.airbaseSettings.UniqueName = airbase.airbaseSettings.DisplayName = "Clause Nine";
        airbase.aircraftSelectionTransform = Named(art, "preview");
        airbase.fixedCameraTransform = Named(art, "preview_camera");
        airbase.servicePoints = Array.Empty<Transform>(); // a landed plane would turn to one and roll overboard; without any it brakes where it is and is stowed
        // A runway to land on must be level, so the ski-jump and the strip are two runways on one deck.
        airbase.runways = new[]
        {
            new Airbase.Runway { name = "Ski-jump", Takeoff = true, SkiJump = true, width = 10.8f },
            new Airbase.Runway { name = "Flight deck", Landing = true, width = 14f },
        };
        foreach (Airbase.Runway runway in airbase.runways)
        {
            string mark = runway.Takeoff ? "takeoff_" : "landing_";
            runway.Start = Named(art, mark + "start");
            runway.End = Named(art, mark + "end");
            runway.entryPoints = new[] { runway.Start };
            runway.exitPoints = new[] { runway.End };
            runway.AllowSimultaneousTakeoff = false;
            runway.rb = go.GetComponent<Rigidbody>();
        }
        airbase.verticalLandingPoints = Enumerable.Range(1, 4).Select(i => new Airbase.VerticalLandingPoint
        {
            point = Named(art, "spot_" + i), approachAngleRange = 45f, size = 12f, unitPart = hull[i == 1 ? "aft_starboard" : i == 4 ? "fore_port" : "mid"],
        }).ToArray();
        // The game's helicopters come in from where a spot faces, without looking ahead: from port, clear of the house and the sail.
        foreach (Airbase.VerticalLandingPoint spot in airbase.verticalLandingPoints) spot.point.localRotation = Quaternion.Euler(0f, 270f, 0f);

        // Planes start on the strip, because from the lift they would have to taxi 135 m aft and turn round. Helicopters use the lift.
        Hangar strip = Object.Instantiate(lift, root);
        strip.name = "strip";
        strip.criticalPart = hull["mid"];
        strip.availableAircraft = Aircraft(encyclopedia, "COIN");
        strip.spawnTransform = Named(art, "strip");
        strip.waitForOpenBeforeSpawn = strip.elevator = false;
        strip.clearDistance = 30f;
        strip.doors = Array.Empty<HangarDoor>();
        Transform platform = Named(art, "lift");
        lift.criticalPart = hull["fore_starboard"];
        lift.availableAircraft = Aircraft(encyclopedia, "UtilityHelo1", "AttackHelo1");
        lift.spawnTransform = platform;
        lift.doors = new[]
        {
            new HangarDoor { transform = platform, animatedPhysicsSurface = platform.gameObject.AddComponent<AnimatedPhysicsSurface>(), openPos = Vector3.down * 8.9f },
        };
        lift.lights = strip.lights = Array.Empty<HangarLighting>();

        go.GetComponentInChildren<Refueler>(true).range = go.GetComponent<Rearmer>().Range = 110f;

        VehicleDefinition vehicle = encyclopedia.vehicles.Find(v => v != null && (v.jsonKey == Vehicle || v.unitName == Vehicle));
        Transform berth = Named(art, "garage");
        UnitStorage garage = go.AddComponent<UnitStorage>();
        garage.UnitPart = hull["mid"];
        garage.MassLimit = 80000f;
        garage.dimensions = new Vector3(12f, 6f, 40f);
        garage.deployTransform = berth;
        garage.doors = new[]
        {
            new UnitStorage.Door { transform = Named(art, "ramp_1"), rotate = true, openSpeed = 0.125f, rotationOpen = new Vector3(-93f, 0f, 0f) },
            new UnitStorage.Door { transform = Named(art, "ramp_2"), rotate = true, openSpeed = 0.125f, rotationOpen = new Vector3(180f, 0f, 0f) },
        };
        if (vehicle != null)
        {
            berth.position += Vector3.up * vehicle.spawnOffset.y;
            garage.inventory.AddOrRemove(vehicle, 1);
        }
        go.AddComponent<ClauseNineRig>();

        ShipDefinition definition = Object.Instantiate(donor);
        definition.name = definition.jsonKey = ClauseNineLayout.Key;
        definition.unitName = "Clause Nine";
        definition.description = "Meridian's own ship. The freighter Calder Prudence was handed over as payment for a job and rebuilt in 61 days " +
            "on a breakers' beach in Varunda, with a flight deck of second-hand plate, a ski-jump off a scrapped carrier and one lift. She flies " +
            "CI-22 Crickets off the strip and helicopters off the lift, and her stern ramp puts a light vehicle ashore at any low quay. She carries no weapons.";
        definition.shipType = ShipType.CV;
        definition.shipInfo = new ShipInfo { mass = ClauseNineLayout.Mass, topSpeed = 28f };
        definition.roleIdentity = default;
        definition.mass = ClauseNineLayout.Mass;
        definition.length = 212.4f;
        definition.width = 40f;
        definition.height = 51.8f;
        definition.spawnOffset = Vector3.up * ClauseNineLayout.Freeboard;
        definition.value = 300f;
        definition.unitPrefab = go;
        ship.definition = definition;
        go.GetComponent<NetworkIdentity>().PrefabHash = Hash;
        Debug.Log("[ClauseNine] built from " + donor.jsonKey + ": " + hull.Count + " hull parts, " + go.GetComponentsInChildren<Collider>(true).Length +
                  " shapes, garage holds " + (vehicle != null ? vehicle.unitName : "nothing"));
        return go;
    }

    // Moves what the Cursor lends her to its new place, directly under the root, and removes the rest of the Cursor.
    private static Dictionary<string, ShipPart> Strip(GameObject go, Transform art, Airbase airbase, Hangar lift)
    {
        Transform root = go.transform;
        var keep = new HashSet<Transform> { art };
        Transform Keep(string name, string mark)
        {
            Transform t = Named(root, name);
            Vector3 at = Named(art, mark).position;
            t.SetParent(root, false);
            t.position = at;
            keep.Add(t);
            return t;
        }

        foreach (GameObject lamp in airbase.selectionObjects)
        {
            Vector3 over = lamp.transform.position - airbase.aircraftSelectionTransform.position;
            lamp.transform.SetParent(Named(art, "preview"), true);
            lamp.transform.position = Named(art, "preview").position + over;
        }
        Keep(lift.name, "lift");
        Keep("keel", "keel");
        Keep("Resupply", "service");
        Keep("interiorSound", "lift");
        Keep("deckSound", "service");
        Keep("collisionSound", "service");
        Keep("bowSound", "bow_port");
        Keep("wakeSound", "stern");
        Keep("wakefoam", "stern");
        Named(root, "bowFoamL").position = Named(art, "bow_port").position;
        Named(root, "bowFoamR").position = Named(art, "bow_starboard").position;
        Keep("bowSprayL", "bow_port");
        Keep("bowSprayR", "bow_starboard");
        Keep("engineSoundL", "stack");
        Keep("thrustTransformL", "hub");
        Keep("thrustSoundL", "stern");
        Transform lights = Keep("deckLight", "deck_light");
        lights.rotation = Named(art, "deck_light").rotation;

        var hull = new Dictionary<string, ShipPart>();
        foreach (var part in ClauseNineLayout.Parts)
        {
            Transform t = part.Donor.Length == 0 ? root : Keep(DonorPrefix + part.Donor, "parts/" + part.Name);
            t.localRotation = Quaternion.identity;
            hull[part.Name] = t.GetComponent<ShipPart>();
        }
        foreach (Transform t in root.Cast<Transform>().Where(t => !keep.Contains(t)).ToArray()) Object.DestroyImmediate(t.gameObject);
        foreach (ShipPart part in hull.Values)
        {
            if (part.transform != root)
                foreach (Transform t in part.transform.Cast<Transform>().ToArray()) Object.DestroyImmediate(t.gameObject);
            Object.DestroyImmediate(part.GetComponent<MeshRenderer>());
            Object.DestroyImmediate(part.GetComponent<MeshFilter>());
        }
        Object.DestroyImmediate(go.GetComponent<LODGroup>()); // the model brings its own

        BuildingLights[] switches = go.GetComponents<BuildingLights>();
        switches[0].renderers = Array.Empty<Renderer>();
        switches[0].dependentParts = new UnitPart[] { hull["house"] };
        for (int i = 1; i < switches.Length; i++) Object.DestroyImmediate(switches[i]);
        go.GetComponent<SetGlobalParticles>().systems.RemoveAll(s => s == null);
        return hull;
    }

    // Collision shapes, weight and buoyancy of each hull part.
    private static void Shape(Ship ship, Transform art, Dictionary<string, ShipPart> hull)
    {
        PhysicsMaterial metal = ship.GetComponentsInChildren<Collider>(true).Select(c => c.sharedMaterial).First(m => m != null);
        foreach (Collider c in art.GetComponentsInChildren<Collider>(true)) c.sharedMaterial = metal;
        ship.criticalParts.Clear();
        ship.damageControlAvailable = 0f;
        foreach (var plan in ClauseNineLayout.Parts)
        {
            ShipPart part = hull[plan.Name];
            foreach (Collider old in part.GetComponents<Collider>()) Object.DestroyImmediate(old);
            float reach = 0f;
            foreach (Collider shape in Named(art, "parts/" + plan.Name).GetComponents<Collider>())
            {
                if (reach == 0f) reach = shape is BoxCollider first ? first.size.y / 2f : ((MeshCollider)shape).sharedMesh.bounds.extents.y;
                Copy(shape, part.gameObject);
            }

            bool floats = plan.Share > 0f;
            part.parentUnit = ship;
            part.mass = floats ? plan.Share * ClauseNineLayout.Mass : 1000f;
            // The game lifts a part with 1.2 to 1000 kg per unit of displacement, by how far it is under water.
            part.displacement = floats ? part.mass / Mathf.Lerp(1.2f, 1000f, ClauseNineLayout.Under) : 10f;
            part.leakRateMin = part.displacement * 0.003f;
            part.leakRateMax = part.displacement * 0.03f;
            part.connectedCompartments = plan.Beside.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Select(name => hull[name]).ToArray();
            part.disintegrateObjects = Array.Empty<GameObject>();
            part.damageMaterial = new DamageMaterial { indices = Array.Empty<byte>() };
            part.structuralThreshold = -1e9f; // shortcut: she floods and burns but does not break up, the model is one mesh; split it for that

            part.forceTransform = new GameObject("forceTransform").transform;
            part.forceTransform.SetParent(part.transform, false);
            if (!floats) continue;
            part.forceTransform.position = new Vector3(part.transform.position.x,
                reach * (0.5f - ClauseNineLayout.Under) - ClauseNineLayout.Freeboard, plan.Z);
            part.sinkThreshold = 0.95f; // deck awash; a sunk hold floods the part it hangs on, here the whole stern
            ship.criticalParts.Add(part);
            ship.damageControlAvailable += part.displacement * 0.217f; // the Cursor's share: she can lose one hold, not two, nor the stern
        }
        Object.DestroyImmediate(Named(art, "parts").gameObject);
    }

    internal static void Copy(Collider shape, GameObject to)
    {
        if (shape is BoxCollider box)
        {
            BoxCollider copy = to.AddComponent<BoxCollider>();
            copy.center = box.center;
            copy.size = box.size;
            copy.sharedMaterial = box.sharedMaterial;
            return;
        }
        MeshCollider mesh = to.AddComponent<MeshCollider>();
        mesh.convex = true;
        mesh.sharedMesh = ((MeshCollider)shape).sharedMesh;
        mesh.sharedMaterial = shape.sharedMaterial;
    }

    private static AircraftDefinition[] Aircraft(Encyclopedia encyclopedia, params string[] keys) =>
        encyclopedia.aircraft.Where(a => a != null && Array.IndexOf(keys, a.jsonKey) >= 0).ToArray();

    // The first object of that name, or at that path.
    internal static Transform Named(Transform under, string name)
    {
        Transform t = under.Find(name);
        if (t == null) t = under.GetComponentsInChildren<Transform>(true).FirstOrDefault(c => c.name == name);
        return t != null ? t : throw new InvalidDataException("nothing called " + name + " under " + under.name);
    }
}

// On every machine: sets her centre of mass, and lowers the stern ramp while she lies stopped with her stern to a low quay. On the
// host the vehicle in the garage then drives ashore.
[DisallowMultipleComponent]
internal sealed class ClauseNineRig : MonoBehaviour
{
    // The lifting wires, from the hull to the end of the inner ramp section.
    private static readonly Vector3[] WireTop = { new Vector3(-9.68f, 5.03f, -103.55f), new Vector3(-9.82f, 5.23f, -103.3f), new Vector3(4.82f, 5.03f, -103.55f), new Vector3(4.68f, 5.23f, -103.3f) };
    private static readonly Vector3 WireEnd = new Vector3(-9.02f, 6.9f, 0.4f);
    private const float RampMiddle = -2.5f, LookFrom = 8f;

    private Ship ship;
    private ShipPropulsion screw;
    private UnitStorage garage;
    private Transform ramp;
    private Collider[] plates;
    private Collider ground;
    private GameObject wiresAtRest;
    private LineRenderer[] wires;
    private bool moored;
    private float sailsAt;

    private void Start()
    {
        ship = GetComponent<Ship>();
        screw = GetComponentInChildren<ShipPropulsion>(true);
        garage = GetComponent<UnitStorage>();
        ramp = transform.Find("clause-nine/ramp_1");
        plates = ramp.GetComponentsInChildren<Collider>(true);
        wiresAtRest = transform.Find("clause-nine/ramp_wires").gameObject;
        enabled = false;
        if (ship == null || ship.rb == null) return;
        // The game has just put it in the middle of the collision shapes.
        ship.rb.centerOfMass = new Vector3(0f, ClauseNineLayout.CentreOfMassY, ClauseNineLayout.CentreOfMassZ);
        // No part of her breaks off, so the game would take every hole for a small one. She leaks like the stock carriers, whose parts go at -1000.
        foreach (ShipPart part in ship.parts)
            part.onApplyDamage += hit => part.leakRate = Mathf.Lerp(part.leakRateMax, part.leakRateMin, (hit.hitPoints + 1000f) / (part.leakThreshold + 1000f));
        // Like the game's landing craft she does not unload in the mission editor or the encyclopedia.
        if (GameManager.gameState != GameState.Editor && GameManager.gameState != GameState.Encyclopedia) InvokeRepeating(nameof(Moor), 2f, 2f);
    }

    private void Moor()
    {
        if (ship.disabled) return;
        float dip = ship.speed < 0.5f ? Dip() : float.NaN;
        bool quay = !float.IsNaN(dip);
        if (quay && !moored)
        {
            garage.doors[0].rotationOpen = new Vector3(-90f - dip, 0f, 0f);
            if (GameAccess.IsServer() && garage.HasUnits())
            {
                garage.DeployUnits();
                sailsAt = Time.timeSinceLevelLoad + 90f;
            }
        }
        moored = quay;
        // Whatever her orders, the screw waits until the garage is empty: she would sail off from under the truck. Not for ever, it can get stuck ashore.
        screw.enabled = garage.HasFinishedDeploying() || Time.timeSinceLevelLoad > sailsAt;
        if (moored && garage.HasFinishedDeploying()) garage.OpenDoors();
        if (moored || garage.DoorsNotClosed()) enabled = true;
    }

    private readonly float[] below = new float[ClauseNineLayout.RampReach.Length];

    private float Dip()
    {
        for (int i = 0; i < below.Length; i++)
        {
            Vector3 from = transform.TransformPoint(ramp.localPosition + new Vector3(RampMiddle, LookFrom, -ClauseNineLayout.RampReach[i]));
            below[i] = float.NaN;
            if (!Physics.Raycast(from, Vector3.down, out RaycastHit hit, LookFrom * 2f, PhysicsLayers.StaticsMask)) continue;
            below[i] = hit.distance - LookFrom;
            if (hit.collider == ground) continue;
            ground = hit.collider;
            foreach (Collider plate in plates) Physics.IgnoreCollision(plate, ground); // else the ramp pushes the ship off the quay
        }
        return ClauseNineLayout.RampDip(below);
    }

    // Runs only while the ramp is not shut: the wires follow it.
    private void LateUpdate()
    {
        bool shut = !moored && !garage.DoorsNotClosed();
        if (wires == null)
        {
            wires = new LineRenderer[WireTop.Length];
            for (int i = 0; i < wires.Length; i++) wires[i] = Wire();
        }
        wiresAtRest.SetActive(shut);
        for (int i = 0; i < wires.Length; i++)
        {
            Vector3 end = WireEnd;
            if (WireTop[i].x > 0f) end.x = 4.02f;
            wires[i].gameObject.SetActive(!shut);
            wires[i].SetPosition(0, WireTop[i]);
            wires[i].SetPosition(1, transform.InverseTransformPoint(ramp.TransformPoint(end)));
        }
        if (shut) enabled = false;
    }

    private LineRenderer Wire()
    {
        var go = new GameObject("ramp wire") { layer = gameObject.layer };
        go.transform.SetParent(transform, false);
        LineRenderer line = go.AddComponent<LineRenderer>();
        line.useWorldSpace = false;
        line.widthMultiplier = 0.06f;
        line.sharedMaterial = wiresAtRest.GetComponent<MeshRenderer>().sharedMaterial;
        return line;
    }
}
