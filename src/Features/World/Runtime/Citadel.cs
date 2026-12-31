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

// The Citadel class arsenal ship: 288 cells in a low hull. The stock destroyer is cloned for everything that works (hull parts, weapons,
// fire control, radar, engine, flight deck) and lends its live materials; the bundle (nomodkit BundleKit/CitadelAuthor.cs) brings the shape.
internal static class Citadel
{
    private const string DonorKey = "Destroyer1";
    private const int Hash = 0x42534354; // "BSCT"

    private static bool tried;
    private static GameObject template;

    internal static void EnsureDefinitions(Encyclopedia encyclopedia)
    {
        if (encyclopedia == null || Encyclopedia.Lookup == null || encyclopedia.IndexLookup == null) return;
        if (!AssetStore.Has("BoscaliSummer.Ship.citadel.bundle")) return;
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

    private static GameObject Build(Encyclopedia encyclopedia)
    {
        ShipDefinition donor = encyclopedia.ships.Find(d => d != null && d.jsonKey == DonorKey);
        AssetBundle bundle = AssetStore.Bundle("BoscaliSummer.Ship.citadel.bundle");
        GameObject model = bundle != null ? bundle.LoadAsset<GameObject>("citadel") : null;
        if (donor == null || model == null) throw new InvalidDataException(donor == null ? "no " + DonorKey + " to rebuild" : "her bundle is missing");

        var holder = new GameObject("CitadelTemplate");
        holder.SetActive(false);
        Object.DontDestroyOnLoad(holder);
        GameObject go = Object.Instantiate(donor.unitPrefab, holder.transform);
        go.name = CitadelLayout.Key;
        Transform root = go.transform, art = Object.Instantiate(model, root).transform;
        root.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        art.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        foreach (Transform t in art.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = go.layer;
        Paint(art, go);

        Ship ship = go.GetComponent<Ship>();
        float was = ship.GetComponentsInChildren<ShipPart>(true).Sum(p => p.mass);
        Dictionary<string, ShipPart> hull = Strip(go, art);
        Shape(ship, art, hull);
        Arm(root, hull);
        FlightDeck(go, hull);

        ShipPropulsion screws = hull["stern"].GetComponent<ShipPropulsion>();
        screws.criticalParts = new[] { hull["stern"], hull["machinery"] };
        screws.thrust *= CitadelLayout.Mass / was;
        screws.steeringThrust *= CitadelLayout.Mass / was;
        screws.rotators = new[] { "screw_r", "screw_l" }.Select((name, i) => new ShipPropulsion.Rotator
        {
            transform = ClauseNine.Named(root, name), minSpeed = 0f, maxSpeed = i == 0 ? 500f : -500f,
        }).ToArray();
        go.AddComponent<CitadelTrim>();

        ShipDefinition definition = Object.Instantiate(donor);
        definition.name = definition.jsonKey = CitadelLayout.Key;
        definition.unitName = "Citadel Class Arsenal Ship";
        definition.description = "A floating magazine: 288 vertical launch cells in a low armoured hull, 96 for air defence and 192 for cruise missiles. " +
            "A railgun, four close-in guns and two short range launchers cover her, and helicopters can land aft. She turns slowly, so she sails with escorts.";
        definition.code = "BBG";
        definition.shipInfo = new ShipInfo { mass = CitadelLayout.Mass, topSpeed = donor.shipInfo.topSpeed };
        definition.mass = CitadelLayout.Mass;
        definition.length = 191.5f;
        definition.width = 26.9f;
        definition.height = 40f;
        definition.spawnOffset = Vector3.up * CitadelLayout.Freeboard;
        definition.value = donor.value * 2.2f;
        definition.unitPrefab = go;
        ship.definition = definition;
        go.GetComponent<NetworkIdentity>().PrefabHash = Hash;
        Debug.Log("[Citadel] built from " + donor.jsonKey + " (" + was / 1000f + " t, origin " + donor.spawnOffset.y + " m up, worth " + donor.value + "): " + hull.Count +
                  " hull parts, " + string.Join(", ", go.GetComponentsInChildren<MissileLauncher>(true).Select(l => l.ammo + " " + l.missile.unitName)));
        return go;
    }

    // Her materials only carry names: the destroyer's own go on instead, those of the hull with her shadow map. She then looks, burns and
    // buckles like the rest of the fleet.
    private static void Paint(Transform art, GameObject donor)
    {
        Material[] stock = donor.GetComponentsInChildren<MeshRenderer>(true).SelectMany(r => r.sharedMaterials).Where(m => m != null).Distinct().ToArray();
        var painted = new Dictionary<string, Material>();
        Texture shadow = null;
        foreach (MeshRenderer r in art.GetComponentsInChildren<MeshRenderer>(true))
            foreach (Material m in r.sharedMaterials)
                if (m.name == "ship_plating") shadow = m.GetTexture(ShaderIds.BaseMap);
        if (shadow == null) throw new InvalidDataException("her shadow map is missing");
        foreach (MeshRenderer r in art.GetComponentsInChildren<MeshRenderer>(true))
            r.sharedMaterials = r.sharedMaterials.Select(from =>
            {
                if (painted.TryGetValue(from.name, out Material to)) return to;
                bool hull = from.name == "ship_plating" || from.name == "ship_deck";
                string name = hull ? from.name.Replace("ship_", "destroyer1_") : from.name;
                to = stock.FirstOrDefault(m => m.name == name) ?? throw new InvalidDataException("the destroyer has no material " + name);
                if (hull)
                {
                    to = new Material(to) { name = "citadel_" + from.name };
                    to.SetTexture(ShaderIds.AO, shadow);
                }
                return painted[from.name] = to;
            }).ToArray();
    }

    // Moves the parts, weapons and points of the destroyer to their new places and removes the rest of it.
    private static Dictionary<string, ShipPart> Strip(GameObject go, Transform art)
    {
        Transform root = go.transform;
        LOD[] stock = go.GetComponent<LODGroup>().GetLODs();
        var hull = new Dictionary<string, ShipPart>();
        foreach (var plan in CitadelLayout.Parts)
            hull[plan.Name] = (plan.Donor.Length == 0 ? root : ClauseNine.Named(root, plan.Donor)).GetComponent<ShipPart>();
        var nodes = new HashSet<Transform>(hull.Values.Select(p => p.transform));

        // What the hull parts carry stays with the root while they move.
        void Move(string name, string on, Vector3 to)
        {
            Transform t = ClauseNine.Named(root, name);
            t.SetParent(hull[on].transform, true);
            t.position = to;
        }
        foreach (var plan in CitadelLayout.Parts)
        {
            Transform t = hull[plan.Name].transform;
            if (t == root) continue;
            var carried = t.Cast<Transform>().ToArray();
            foreach (Transform child in carried) child.SetParent(root, true);
            t.SetParent(hull[plan.On].transform, false);
            t.SetPositionAndRotation(ClauseNine.Named(art, "parts/" + plan.Name).position, Quaternion.identity);
            foreach (Transform child in carried.Where(c => !nodes.Contains(c))) child.SetParent(t, true);
        }
        foreach (var mount in CitadelLayout.Mounts)
        {
            Move(mount.Name, mount.On, new Vector3(mount.X, mount.Y, mount.Z));
            if (mount.Name.StartsWith("CIWS", StringComparison.Ordinal)) Move("firingCone_" + mount.Name, mount.On, new Vector3(mount.X, mount.Y + 0.7f, mount.Z));
            if (mount.Name.StartsWith("CIWS_F", StringComparison.Ordinal))     // her bridge stands closer behind these guns: a wider cone they may not fire into
                foreach (Turret gun in ClauseNine.Named(root, mount.Name).GetComponentsInChildren<Turret>(true))
                    foreach (FiringCone cone in gun.firingCones) cone.coneAngle = 56f;
            if (mount.Name != "turret_F") continue;
            Move("turretFiringCone1", mount.On, new Vector3(mount.X, mount.Y - 0.5f, mount.Z - 1f));
            Move("turretFiringCone2", mount.On, new Vector3(mount.X, mount.Y - 0.5f, mount.Z - 1f));
        }
        Move("R9missileStation1", "vls_f", new Vector3(0f, CitadelLayout.CellTop, 27f));
        Move("CMmissileStation", "vls_a", new Vector3(0f, CitadelLayout.CellTop, -13f));
        Move("weaponStores2", "vls_f", new Vector3(0f, -4f, 27f));
        Move("weaponStores1", "vls_a", new Vector3(0f, -4f, -19f));
        Move("Lookout", "bridge", new Vector3(0f, 9.4f, 58.6f));
        Move("Vision", "bridge", new Vector3(0f, 9.4f, 58.6f));
        Move("RadarScanner", "mast", new Vector3(0f, 17.9f, 47.4f));
        Move("bowSpray", "bow", new Vector3(0f, -7.1f, 85f));
        Move("bowSound", "bow", new Vector3(0f, -7f, 82f));
        ClauseNine.Named(root, "bowFoam").position = new Vector3(0f, -7.7f, 84f);
        Move("hangarDoor", "machinery", new Vector3(0f, 0f, -58f));
        Move("Deck_spotlight", "machinery", new Vector3(0f, 5.4f, -61.8f));

        foreach (string gone in new[] { "Hull_L", "Hull_R", "Hull_FL", "Hull_FR", "Hull_ExhaustStack", "Hull_hangarL", "Hull_hangarR", "Hull_hangarRoof", "Hull_RearL", "Hull_RearR" })
            Object.DestroyImmediate(ClauseNine.Named(root, gone).gameObject);

        // Of the hull only what works is left, not what is seen.
        foreach (MeshRenderer r in go.GetComponentsInChildren<MeshRenderer>(true))
        {
            if (r.transform.IsChildOf(art) || CitadelLayout.Mounts.Any(m => r.transform.IsChildOf(ClauseNine.Named(root, m.Name)))) continue;
            Object.DestroyImmediate(r.GetComponent<MeshFilter>());
            Object.DestroyImmediate(r);
        }
        var near = new List<Renderer>();
        var far = new List<Renderer>();
        foreach (var plan in CitadelLayout.Parts)
        {
            Renderer Hang(string name)
            {
                Transform t = ClauseNine.Named(art, name);
                t.SetParent(hull[plan.Name].transform, true);
                return t.GetComponent<Renderer>();
            }
            near.Add(Hang(plan.Name));
            far.Add(Hang(plan.Name + "_far"));
            if (plan.Name != "stern") continue;
            foreach (string screw in new[] { "screw_r", "screw_l" })
            {
                near.Add(Hang(screw));
                far.Add(Hang(screw + "_far"));
            }
        }
        for (int i = 0; i < stock.Length; i++)
            stock[i].renderers = stock[i].renderers.Where(r => r != null).Concat(i == 0 ? near : far).ToArray();
        go.GetComponent<LODGroup>().SetLODs(stock);
        go.GetComponent<LODGroup>().RecalculateBounds();

        Renderer lamps = ClauseNine.Named(art, "lights").GetComponent<Renderer>();
        lamps.transform.SetParent(root, true);
        lamps.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        lamps.enabled = false;                                   // until dusk
        foreach (BuildingLights lights in go.GetComponentsInChildren<BuildingLights>(true))
        {
            if (lights.renderers.Length > 0) lights.renderers = new[] { lamps };
            lights.dependentParts = hull.Values.ToArray<UnitPart>();   // one mesh over the whole ship: dark before any part of her breaks off
        }
        go.GetComponent<SetGlobalParticles>().systems.RemoveAll(s => s == null);
        Ship ship = go.GetComponent<Ship>();
        ship.wakeParticles = ship.wakeParticles.Where(w => w.system != null).ToArray();
        foreach (var wake in ship.wakeParticles)       // she is slower than the donor, so her spray starts and peaks earlier
        {
            wake.minSpeed *= 0.7f;
            wake.maxSpeed *= 0.7f;
        }
        ship.waterSounds = ship.waterSounds.Where(s => s != null).ToArray();
        ship.hullSounds = ship.hullSounds.Where(s => s != null).ToArray();
        return hull;
    }

    // Collision shapes, weight, buoyancy and scorching of each hull part.
    private static void Shape(Ship ship, Transform art, Dictionary<string, ShipPart> hull)
    {
        PhysicsMaterial metal = ship.GetComponentsInChildren<Collider>(true).Select(c => c.sharedMaterial).First(m => m != null);
        ship.criticalParts.Clear();
        ship.damageControlAvailable = 0f;
        foreach (var plan in CitadelLayout.Parts)
        {
            ShipPart part = hull[plan.Name];
            foreach (Collider old in part.GetComponents<Collider>()) Object.DestroyImmediate(old);
            MeshCollider[] shapes = ClauseNine.Named(art, "parts/" + plan.Name).GetComponents<MeshCollider>();
            foreach (MeshCollider shape in shapes)
            {
                shape.sharedMaterial = metal;
                ClauseNine.Copy(shape, part.gameObject);
            }

            bool floats = plan.Share > 0f;
            part.mass = floats ? plan.Share * CitadelLayout.Mass : 1000f;
            // The game lifts a part with 1.2 to 1000 kg per unit of displacement, by how far it is under water.
            part.displacement = floats ? part.mass / Mathf.Lerp(1.2f, 1000f, CitadelLayout.Under) : 10f;
            part.leakRateMin = part.displacement * 0.003f;
            part.leakRateMax = part.displacement * 0.03f;
            part.connectedCompartments = plan.Beside.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Select(name => hull[name]).ToArray();
            part.disintegrateObjects = Array.Empty<GameObject>();
            Renderer near = ClauseNine.Named(part.transform, plan.Name).GetComponent<Renderer>(), far = ClauseNine.Named(part.transform, plan.Name + "_far").GetComponent<Renderer>();
            int burns = near.sharedMaterials.TakeWhile(m => m.name.StartsWith("citadel_", StringComparison.Ordinal)).Count();
            part.damageMaterial = new DamageMaterial { indices = Enumerable.Range(0, burns).Select(i => (byte)i).ToArray(), renderers = new List<Renderer> { near, far } };

            part.forceTransform = new GameObject("forceTransform").transform;
            part.forceTransform.SetParent(part.transform, false);
            if (!floats) continue;
            part.forceTransform.position = new Vector3(0f, LiftHeight(shapes[0].sharedMesh.bounds.extents.y), plan.Z);
            part.sinkThreshold = 0.95f;
            ship.criticalParts.Add(part);
            ship.damageControlAvailable += part.displacement * 0.217f; // like a stock ship she can lose one hold, not two
        }
        Object.DestroyImmediate(art.gameObject); // everything seen now hangs on the hull parts
    }

    internal static float LiftHeight(float reach) => reach * (0.5f - CitadelLayout.Under) - CitadelLayout.Freeboard;

    private static void Arm(Transform root, Dictionary<string, ShipPart> hull)
    {
        void Load(string station, string launcher, string part, int first, int last)
        {
            Transform at = ClauseNine.Named(root, station);
            MissileLauncher cells = ClauseNine.Named(at, launcher).GetComponent<MissileLauncher>();
            Quaternion up = cells.launchTransforms.Length > 0 ? cells.launchTransforms[0].rotation : cells.transform.rotation;
            foreach (Transform old in cells.launchTransforms)
                if (old != null) Object.DestroyImmediate(old.gameObject); // some are listed twice or lie under another
            cells.launchTransforms = CitadelLayout.Cells(first, last).Select((cell, i) =>
            {
                Transform t = new GameObject("cell " + (i + 1)).transform;
                t.SetParent(at, false);
                t.SetPositionAndRotation(new Vector3(cell.X, CitadelLayout.CellTop, cell.Z), up);
                return t;
            }).ToArray();
            cells.ammo = cells.launchTransforms.Length;
            Turret turret = at.GetComponent<Turret>();
            turret.weaponStations = new[] { turret.weaponStations[0] };
            turret.weaponStations[0].Weapons = new List<Weapon> { cells };
            turret.elevationTransform = cells.transform;
            turret.criticalParts = new UnitPart[] { hull[part] };
        }
        Load("R9missileStation1", "launchOrientation", "vls_f", 0, CitadelLayout.AirDefencePairs);
        Load("CMmissileStation", "CMLaunchOrientation", "vls_a", CitadelLayout.AirDefencePairs, CitadelLayout.Pairs);

        foreach (var mount in CitadelLayout.Mounts)
        {
            Turret turret = ClauseNine.Named(root, mount.Name).GetComponent<Turret>();
            turret.criticalParts = turret.criticalParts.Where(p => p != null).Append(hull[mount.On]).Distinct().ToArray();
            if (turret.TryGetComponent(out ShipPart gun)) gun.connectedCompartments = Array.Empty<ShipPart>(); // the railgun's house floods nothing
        }
        FireControl control = root.GetComponent<FireControl>();
        control.turrets.RemoveAll(t => t == null);
    }

    // The destroyer's pad lies as high over the water as hers, 4.5 m further forward. Her hangar is shut: helicopters start from the pad.
    private static void FlightDeck(GameObject go, Dictionary<string, ShipPart> hull)
    {
        Transform stern = hull["stern"].transform, pad = ClauseNine.Named(stern, "LandingPad");
        foreach (string point in new[] { "LandingPad", "TakeoffPad", "LandingPadExtent1", "LandingPadExtent2", "Resupply", "thrustTransform", "thrusterMistR", "thrusterSprayR", "thrustSound", "wakeSound", "deckSound" })
            ClauseNine.Named(stern, point).position += Vector3.back * 4.5f;
        ClauseNine.Named(stern, "HangarPreview").position = pad.position;
        Transform camera = ClauseNine.Named(stern, "HangarCamera");
        camera.position = pad.position + new Vector3(9f, 4.5f, 13f);
        camera.rotation = Quaternion.LookRotation(pad.position + Vector3.up * 1.5f - camera.position);
        Hangar hangar = hull["stern"].GetComponent<Hangar>();
        hangar.criticalPart = hull["machinery"];
        hangar.lights = Array.Empty<HangarLighting>();
        foreach (Airbase.VerticalLandingPoint spot in go.GetComponent<Airbase>().verticalLandingPoints) spot.unitPart = hull["stern"];
    }
}

// On every machine: puts her weight where it belongs. The game has just taken the middle of the collision shapes for it.
[DisallowMultipleComponent]
internal sealed class CitadelTrim : MonoBehaviour
{
    private void Start()
    {
        Ship ship = GetComponent<Ship>();
        if (ship != null && ship.rb != null)
            ship.rb.centerOfMass = new Vector3(0f, Citadel.LiftHeight(9f) - CitadelLayout.Metacentre, CitadelLayout.CentreOfMassZ);
    }
}
