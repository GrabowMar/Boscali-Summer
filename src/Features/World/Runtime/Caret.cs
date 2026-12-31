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

// The Caret class, a small ship on four pods that carries drones and Orca torpedoes. The stock Shard corvette is cloned for everything that
// works (hull parts, gun, missiles, radar, engine, sounds), the stock destroyer lends its live materials, and the bundle (nomodkit
// BundleKit/CaretAuthor.cs) brings the shape and the moving parts. CaretRig moves them.
internal static class Caret
{
    private const string DonorKey = "Corvette1", PaintKey = "Destroyer1";
    private const string OrcaKey = "VG_Orca", SwarmKey = "VG_Glaive2D";
    private const int Hash = 0x42534352; // "BSCR"

    // Under the lift, in the bays or too small: not drawn from afar.
    private static readonly string[] Unseen = { "carousel", "cradle_", "drum_", "ram_", "scissor_", "swarmlift", "fin_", "shuttle", "vls_", "feeder" };

    private static bool tried;
    private static GameObject template;

    internal static void EnsureDefinitions(Encyclopedia encyclopedia)
    {
        if (encyclopedia == null || Encyclopedia.Lookup == null || encyclopedia.IndexLookup == null) return;
        if (!AssetStore.Has("BoscaliSummer.Ship.caret.bundle")) return;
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
        if (template == null) return;
        Load();
        NetworkManagerNuclearOption manager = GameAccess.NetworkManagerOrNull;
        if (manager != null && manager.ClientObjectManager != null)
            manager.ClientObjectManager.RegisterPrefab(template.GetComponent<NetworkIdentity>());
    }

    private static GameObject Build(Encyclopedia encyclopedia)
    {
        ShipDefinition donor = encyclopedia.ships.Find(d => d != null && d.jsonKey == DonorKey), painter = encyclopedia.ships.Find(d => d != null && d.jsonKey == PaintKey);
        AssetBundle bundle = AssetStore.Bundle("BoscaliSummer.Ship.caret.bundle");
        GameObject model = bundle != null ? bundle.LoadAsset<GameObject>("caret") : null;
        if (donor == null || painter == null || model == null)
            throw new InvalidDataException(donor == null ? "no " + DonorKey + " to rebuild" : painter == null ? "no " + PaintKey + " to take the paint from" : "her bundle is missing");

        var holder = new GameObject("CaretTemplate");
        holder.SetActive(false);
        Object.DontDestroyOnLoad(holder);
        GameObject go = Object.Instantiate(donor.unitPrefab, holder.transform);
        go.name = CaretLayout.Key;
        Transform root = go.transform, art = Object.Instantiate(model, root).transform;
        root.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        art.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        Paint(art, painter.unitPrefab);

        Ship ship = go.GetComponent<Ship>();
        float was = ship.GetComponentsInChildren<ShipPart>(true).Sum(p => p.mass);
        Dictionary<string, ShipPart> hull = Strip(go, art);
        Shape(ship, art, hull);
        Hang(go, art, hull);
        Arm(root, hull);
        foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            if (t.name.StartsWith("caret_", StringComparison.Ordinal) || t.name.StartsWith("drone_", StringComparison.Ordinal))
                foreach (Transform under in t.GetComponentsInChildren<Transform>(true)) under.gameObject.layer = go.layer;

        ShipPropulsion screws = hull["leg_ap"].GetComponent<ShipPropulsion>();
        screws.criticalParts = new[] { hull["leg_ap"] }; // shortcut: the starboard screw may go without a loss of speed; the game knows one engine
        screws.thrust = 6.6e5f;
        screws.steeringThrust = 1.1e5f;
        screws.particles = Array.Empty<ParticleSystem>();
        screws.rotators = Array.Empty<ShipPropulsion.Rotator>();
        go.GetComponent<ShipAI>().standoffDistance = 14000f;
        go.AddComponent<CaretRig>().motor = Motor(root, painter.unitPrefab);

        ShipDefinition definition = Object.Instantiate(donor);
        definition.name = definition.jsonKey = CaretLayout.Key;
        definition.unitName = "Caret Class Drone Carrier";
        definition.description = "A small ship with the deck of a large one, carried over the waves by four slender pods. Six Hammerhead drones live in the bay " +
            "under her flight deck, four of them on a turntable. The first stretch of her catapult is a lift: it goes down, a feeder car sets the next drone on it, and it comes up ready to fire. An arm at the stern picks them out of the air again. " +
            "Twelve Orca torpedoes wait behind her flank doors. Three Comma drone boats carry six more to ships farther off: she stops and lets one down with her stern hoist, or kneels and rolls all three down her ramps, and lifts them back aboard when they come home. " +
            "A 57 mm gun, eight cells of short range missiles and a pop-up box of Glaive swarms cover her. Helicopters can land and rearm aft.";
        definition.code = "LCD";
        definition.shipInfo = new ShipInfo { mass = CaretLayout.Mass, topSpeed = 59f };
        definition.mass = CaretLayout.Mass;
        definition.length = 64f;
        definition.width = 25.2f;
        definition.height = 23.2f;
        definition.manpower = 24f;
        definition.spawnOffset = Vector3.up * CaretLayout.Freeboard;
        definition.value = 260f;
        definition.unitPrefab = go;
        ship.definition = definition;
        CommaBay.Fit(go);
        go.GetComponent<NetworkIdentity>().PrefabHash = Hash;
        Debug.Log("[Caret] built from " + donor.jsonKey + " (" + was / 1000f + " t): " + hull.Count + " hull parts, " + go.GetComponentsInChildren<MeshRenderer>(true).Length + " renderers");
        return go;
    }

    // The hum of her machinery: the motor that turns the destroyer's gun.
    private static AudioSource Motor(Transform root, GameObject painter)
    {
        AudioSource from = painter.GetComponentsInChildren<Transform>(true).First(t => t.name == "turret_F").GetComponent<AudioSource>();
        AudioSource motor = new GameObject("machinery").AddComponent<AudioSource>();
        motor.transform.SetParent(root, false);
        motor.clip = from.clip;
        motor.outputAudioMixerGroup = from.outputAudioMixerGroup;
        motor.spatialBlend = 1f;
        motor.dopplerLevel = from.dopplerLevel;
        motor.rolloffMode = AudioRolloffMode.Logarithmic;
        motor.minDistance = 20f;
        motor.maxDistance = 1500f;
        motor.loop = true;
        motor.playOnAwake = false;
        return motor;
    }

    // Her materials only carry names: the destroyer's own go on instead, those of the hull with her shadow map.
    private static void Paint(Transform art, GameObject painter)
    {
        Material[] stock = painter.GetComponentsInChildren<MeshRenderer>(true).SelectMany(r => r.sharedMaterials).Where(m => m != null).Distinct().ToArray();
        MeshRenderer[] renderers = art.GetComponentsInChildren<MeshRenderer>(true);
        Texture shadow = renderers.SelectMany(r => r.sharedMaterials).First(m => m.name == "ship_plating").GetTexture(ShaderIds.BaseMap);
        if (shadow == null) throw new InvalidDataException("her shadow map is missing");
        var painted = new Dictionary<string, Material>();
        foreach (MeshRenderer r in renderers)
            r.sharedMaterials = r.sharedMaterials.Select(from =>
            {
                if (painted.TryGetValue(from.name, out Material to)) return to;
                if (from.name == "lamp")
                {
                    to = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "caret_lamp" };
                    to.SetColor(ShaderIds.BaseColor, Color.black);
                    to.SetColor(ShaderIds.EmissionColor, new Color(1f, 0.78f, 0.45f) * 6f);
                    to.EnableKeyword("_EMISSION");
                    return painted[from.name] = to;
                }
                bool hull = from.name == "ship_plating" || from.name == "ship_deck";
                string name = hull ? from.name.Replace("ship_", "destroyer1_") : from.name;
                to = stock.FirstOrDefault(m => m.name == name);
                if (to == null) throw new InvalidDataException("the destroyer has no material " + name);
                if (hull)
                {
                    to = new Material(to) { name = "caret_" + from.name };
                    to.SetTexture(ShaderIds.AO, shadow);
                }
                return painted[from.name] = to;
            }).ToArray();
    }

    // Moves what the corvette lends her to its new place and removes the rest of the corvette.
    private static Dictionary<string, ShipPart> Strip(GameObject go, Transform art)
    {
        Transform root = go.transform;
        var keep = new HashSet<Transform> { art };
        void Keep(string name, float x, float y, float z)
        {
            Transform t = ClauseNine.Named(root, name);
            t.SetParent(root, true);
            t.position = new Vector3(x, y, z);
            keep.Add(t);
        }
        const float sea = -CaretLayout.Freeboard;
        Keep("keel", 0f, sea - 5.4f, 22f);
        Keep("Radar", 7.2f, 11.6f, 5f);
        Keep("bridge", 7.2f, 7.9f, 15f);
        Keep("lights_external", 0f, 0f, 0f);
        Keep("Deck_spotlight", 7.2f, 8.4f, 0f);
        Keep("engineSound", 0f, -2f, -19f);
        Keep("thrustSound", 0f, sea, -30f);
        Keep("wakeSound", 0f, sea, -28f);
        Keep("deckSound", 0f, CaretLayout.Deck, -20f);
        Keep("bowSound", 0f, sea, 27f);
        Keep("collisionSound", 0f, 0f, 0f);
        Keep("wakefoam", 0f, sea, 0f);
        ClauseNine.Named(root, "bowFoam").position = new Vector3(0f, sea, 24f);
        Keep("thrustTransform", 0f, sea - 1.5f, -28f);
        Keep("magazine", 8.5f, 1f, 20f);
        Keep("missileStation1", 8.5f, 3.05f, 20f);
        Keep("missileStation2", 0f, 0f, 0f);
        Keep("turret_F", 9f, CaretLayout.Deck, 26f);

        var hull = new Dictionary<string, ShipPart>();
        foreach (var plan in CaretLayout.Parts)
        {
            Transform t = plan.Donor.Length == 0 ? root : ClauseNine.Named(root, plan.Donor);
            if (t != root)
            {
                Vector3 at = ClauseNine.Named(art, "parts/" + plan.Name).position;
                Keep(plan.Donor, at.x, at.y, at.z);
                t.rotation = Quaternion.identity;
            }
            hull[plan.Name] = t.GetComponent<ShipPart>();
        }
        foreach (Transform t in root.Cast<Transform>().Where(t => !keep.Contains(t)).ToArray()) Object.DestroyImmediate(t.gameObject);
        foreach (ShipPart part in hull.Values)
            if (part.transform != root)
                foreach (Transform t in part.transform.Cast<Transform>().ToArray()) Object.DestroyImmediate(t.gameObject);

        foreach (MeshRenderer r in go.GetComponentsInChildren<MeshRenderer>(true))
        {
            if (r.transform.IsChildOf(art)) continue;
            Object.DestroyImmediate(r.GetComponent<MeshFilter>());
            Object.DestroyImmediate(r);
        }

        ClauseNine.Named(root, "magazine").rotation = Quaternion.identity;
        Transform lamp = ClauseNine.Named(root, "Deck_spotlight");
        lamp.rotation = Quaternion.LookRotation(new Vector3(-0.25f, -0.35f, -1f));
        Renderer lamps = ClauseNine.Named(art, "caret_lights").GetComponent<Renderer>();
        lamps.transform.SetParent(root, true);
        lamps.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        lamps.enabled = false; // until dusk
        foreach (BuildingLights lights in go.GetComponentsInChildren<BuildingLights>(true))
        {
            if (lights.renderers.Length > 0) lights.renderers = new[] { lamps };
            lights.dependentParts = hull.Values.ToArray<UnitPart>(); // one mesh over the whole ship: dark before any part of her breaks off
        }
        Transform mast = ClauseNine.Named(root, "Radar");
        Radar radar = mast.GetComponent<Radar>();
        TargetDetector lookout = ClauseNine.Named(root, "bridge").GetComponent<TargetDetector>();
        radar.scanner = mast;
        lookout.scanner = lookout.transform;
        radar.rotators = lookout.rotators = Array.Empty<TargetDetector.Rotator>();
        mast.GetComponent<BoxCollider>().center = Vector3.zero;
        mast.GetComponent<BoxCollider>().size = new Vector3(1f, 2f, 1f);

        // Helicopters rearm and refuel on the ring aft.
        Transform pad = new GameObject("pad").transform;
        pad.SetParent(root, false);
        pad.position = new Vector3(0.4f, CaretLayout.Deck, -21.5f);
        go.GetComponent<Rearmer>().accessTransform = pad;
        hull["leg_ap"].GetComponent<Refueler>().range = 22f; // it measures from the port pod

        go.GetComponent<SetGlobalParticles>().systems.RemoveAll(s => s == null);
        Ship ship = go.GetComponent<Ship>();
        ship.wakeParticles = ship.wakeParticles.Where(w => w.system != null).ToArray();
        ship.waterSounds = ship.waterSounds.Where(s => s != null).ToArray();
        ship.hullSounds = ship.hullSounds.Where(s => s != null).ToArray();
        return hull;
    }

    // Collision shapes, weight and buoyancy of each hull part. Under way the four legs alone carry her; the box floats once it is in the water.
    private static void Shape(Ship ship, Transform art, Dictionary<string, ShipPart> hull)
    {
        PhysicsMaterial metal = ship.GetComponentsInChildren<Collider>(true).Select(c => c.sharedMaterial).First(m => m != null);
        float middle = CaretLayout.Parts.Where(p => p.Lift > 0f).Average(p => hull[p.Name].transform.position.z);
        ship.criticalParts.Clear();
        ship.damageControlAvailable = 0f;
        foreach (var plan in CaretLayout.Parts)
        {
            ShipPart part = hull[plan.Name];
            foreach (Collider old in part.GetComponents<Collider>()) Object.DestroyImmediate(old);
            MeshCollider[] shapes = ClauseNine.Named(art, "parts/" + plan.Name).GetComponents<MeshCollider>();
            foreach (MeshCollider shape in shapes)
            {
                shape.sharedMaterial = metal;
                ClauseNine.Copy(shape, part.gameObject);
            }

            bool leg = plan.Lift > 0f;
            Bounds bounds = shapes[0].sharedMesh.bounds;
            float reach = bounds.extents.y;
            part.mass = plan.Weight * CaretLayout.Mass;
            // The game lifts a part with 1.2 to 1000 kg per unit of displacement, by how far it is under water.
            part.displacement = leg ? plan.Lift * CaretLayout.Mass / Mathf.Lerp(1.2f, 1000f, CaretLayout.Under) : plan.Reserve * CaretLayout.Mass / 1000f;
            part.leakRateMin = part.displacement * 0.003f;
            part.leakRateMax = part.displacement * 0.03f;
            part.sinkThreshold = 0.95f;
            part.connectedCompartments = plan.Beside.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Select(name => hull[name]).ToArray();
            part.disintegrateObjects = Array.Empty<GameObject>();
            part.forceTransform = new GameObject("forceTransform").transform;
            part.forceTransform.SetParent(part.transform, false);
            Vector3 at = part.transform.position;
            part.forceTransform.position = leg
                ? new Vector3(at.x * CaretLayout.LeverAcross, reach * (0.5f - CaretLayout.Under) - CaretLayout.Freeboard, middle + (at.z - middle) * CaretLayout.LeverAlong)
                : new Vector3(0f, at.y + bounds.min.y + reach / 2f, at.z + bounds.center.z);
            if (!leg) continue;
            ship.criticalParts.Add(part);
            ship.damageControlAvailable += part.displacement * 0.217f; // like a stock ship she can lose one leg, not two
        }
    }

    // Hangs everything seen on the hull part or joint it goes with, so that a part that breaks off takes its own along.
    private static void Hang(GameObject go, Transform art, Dictionary<string, ShipPart> hull)
    {
        var near = new List<Renderer>();
        var far = new List<Renderer>();
        Transform Art(string name) => ClauseNine.Named(go.transform, "caret_" + name);
        Transform On(string name) => hull.TryGetValue(name, out ShipPart part) ? part.transform : Art(name);
        void Put(string name, Transform on)
        {
            Transform t = Art(name);
            t.SetParent(on, true);
            Renderer r = t.GetComponent<Renderer>();
            near.Add(r);
            if (!Unseen.Any(small => name.StartsWith(small, StringComparison.Ordinal))) far.Add(r);
        }
        foreach (var plan in CaretLayout.Parts)
        {
            ShipPart part = hull[plan.Name];
            Renderer whole = Art(plan.Name).GetComponent<Renderer>(), rough = Art(plan.Name + "_far").GetComponent<Renderer>();
            whole.transform.SetParent(part.transform, true);
            rough.transform.SetParent(part.transform, true);
            near.Add(whole);
            far.Add(rough);
            int burns = whole.sharedMaterials.TakeWhile(m => m.name.StartsWith("caret_", StringComparison.Ordinal)).Count();
            part.damageMaterial = new DamageMaterial { indices = Enumerable.Range(0, burns).Select(i => (byte)i).ToArray(), renderers = new List<Renderer> { whole, rough } };
        }
        foreach (var joint in CaretLayout.Joints) Put(joint.Name, On(joint.On));
        foreach (var ram in CaretLayout.Rams)
        {
            Put(ram.Name + "_barrel", On(ram.Foot));
            Put(ram.Name + "_rod", On(ram.Head));
        }
        for (int i = 1; i <= CaretLayout.Boats; i++) Put("boat_" + i, hull["stern"].transform);
        Put("scissor_a", hull["mid"].transform);
        Put("scissor_b", hull["mid"].transform);
        Put("gun", ClauseNine.Named(go.transform, "turret_F"));
        Put("barrel", ClauseNine.Named(go.transform, "cannon_F"));

        // The Hammerheads, wings folded; the last three move about the ship.
        AircraftDefinition hammerhead = CaretDrones.Definition;
        GameObject skin = hammerhead != null ? CaretDrones.Skin(hammerhead, go.transform.parent) : null;
        if (skin == null) Debug.LogWarning("[Caret] no " + CaretDrones.Key + " in the game: her deck stays empty");
        Transform table = Art("carousel");
        void Park(string name, Transform on, float x, float y, float z, float heading, bool deck)
        {
            Transform t = new GameObject("drone_" + name).transform;
            t.SetParent(on, false);
            t.SetPositionAndRotation(new Vector3(x, y + CaretLayout.Stance, z), Quaternion.Euler(0f, heading, 0f));
            if (skin == null) return;
            Renderer[] seen = Object.Instantiate(skin, t, false).GetComponentsInChildren<Renderer>(true);
            near.AddRange(seen);
            if (deck) far.AddRange(seen);
        }
        for (int i = 0; i < CaretLayout.Stations; i++)
        {
            bool opposite = i >= CaretLayout.Lanes;
            float lane = i % CaretLayout.Lanes == 0 ? CaretLayout.Lane : CaretLayout.OuterLane;
            Park(i.ToString(), table, opposite ? -lane : lane, CaretLayout.Table, CaretLayout.HubZ, opposite ? 180f : 0f, false);
        }
        Park("feeder", Art("feeder"), CaretLayout.Lane, CaretLayout.Table, CaretLayout.CatZ, 0f, false);
        Park("cat", Art("shuttle"), CaretLayout.CatX, CaretLayout.Deck, CaretLayout.CatZ, 0f, true);
        Park("home", hull["mid"].transform, CaretLayout.CatX, CaretLayout.Deck, CaretLayout.CatZ, 0f, true);
        if (skin != null) Object.DestroyImmediate(skin);

        Object.DestroyImmediate(art.gameObject); // everything seen now hangs on the hull
        LODGroup group = go.GetComponent<LODGroup>();
        LOD[] lods = group.GetLODs();
        for (int i = 0; i < lods.Length; i++) lods[i].renderers = lods[i].renderers.Where(r => r != null).Concat(i == 0 ? near : far).ToArray();
        group.SetLODs(lods);
        group.RecalculateBounds();
    }

    private static void Arm(Transform root, Dictionary<string, ShipPart> hull)
    {
        // Gun: the corvette's own, its muzzle at the end of the barrel run out.
        Transform mount = ClauseNine.Named(root, "turret_F"), cannon = ClauseNine.Named(mount, "cannon_F"), barrel = ClauseNine.Named(root, "caret_barrel");
        Transform house = ClauseNine.Named(root, "caret_gun");
        house.SetParent(root, true);
        barrel.SetParent(root, true);
        cannon.position = barrel.position;
        ClauseNine.Named(mount, "muzzle").position = barrel.position + new Vector3(0f, 0f, 3.35f);
        ClauseNine.Named(mount, "muzzleFlash").position = barrel.position + new Vector3(0f, 0f, 3.85f);
        ClauseNine.Named(mount, "ejection").position = mount.position + new Vector3(-0.9f, 0.6f, -0.5f);
        house.SetParent(mount, true);
        barrel.SetParent(cannon, true);
        mount.SetParent(hull["prow"].transform, true);

        Transform Mouth(Transform on, float x, float y, float z, Quaternion heading)
        {
            Transform t = new GameObject("mouth").transform;
            t.SetParent(on, false);
            t.SetPositionAndRotation(new Vector3(x, y, z), heading);
            return t;
        }
        Transform Art(string name) => ClauseNine.Named(root, "caret_" + name);

        // Four short range missiles in each of eight cells.
        Transform cells = ClauseNine.Named(root, "missileStation1"), stock = ClauseNine.Named(root, "missileStation2");
        MissileLauncher upright = cells.GetComponentInChildren<MissileLauncher>(true);
        upright.launchTransforms = Enumerable.Range(0, 8).Select(i =>
            Mouth(upright.transform, 8f + i % 2, 3.05f, 18.65f + 0.9f * (i / 2), upright.transform.rotation)).ToArray();
        upright.ammo = 32;
        cells.GetComponent<Turret>().criticalParts = new UnitPart[] { hull["prow"], ClauseNine.Named(root, "magazine").GetComponent<UnitPart>() };
        cells.SetParent(hull["prow"].transform, true);
        ClauseNine.Named(root, "magazine").SetParent(hull["prow"].transform, true);

        void Station<T>(Transform at, string name, string part, int ammo, float interval, float speed, Transform[] mouths) where T : FathomLauncher
        {
            at.name = name;
            at.SetParent(hull[part].transform, true);
            MissileLauncher old = at.GetComponentInChildren<MissileLauncher>(true);
            T launcher = old.gameObject.AddComponent<T>();
            JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(old), launcher);
            Object.DestroyImmediate(old);
            launcher.aimedByTurret = true;
            launcher.launchTransforms = mouths;
            launcher.ammo = ammo;
            launcher.fireInterval = interval;
            launcher.ejectionVelocity = Vector3.forward * speed;
            Turret turret = at.GetComponent<Turret>();
            turret.targetAcquisitionMode = Turret.TargetAcquisitionMode.datalink;
            turret.targetDetectors = new List<TargetDetector>();
            turret.targetAssessmentInterval = 3f;
            turret.newTargetSearchAfterFire = true;
            turret.weaponStations = new[] { turret.weaponStations[0] };
            turret.weaponStations[0].Weapons = new List<Weapon> { launcher };
            turret.elevationTransform = null;
            turret.criticalParts = new UnitPart[] { hull[part] };
        }
        Transform drones = Object.Instantiate(stock.gameObject, root).transform, swarm = Object.Instantiate(stock.gameObject, root).transform;
        var tubes = new List<Transform>
        {
            Mouth(Art("cradle_p"), -CaretLayout.DrumX, CaretLayout.TubeY, CaretLayout.TubeMouth, Quaternion.identity),
            Mouth(Art("cradle_s"), CaretLayout.DrumX, CaretLayout.TubeY, CaretLayout.TubeMouth, Quaternion.identity),
        };
        Station<FathomLauncher>(stock, "orcaStation", "mid", 2 * CaretLayout.DrumTubes + CaretLayout.Boats * CaretLayout.BoatTubes, 1f, CaretLayout.TubeSpeed, tubes.ToArray());
        Station<HammerheadLauncher>(drones, "droneStation", "mid", CaretWorks.Complement, 1f, CaretLayout.CatSpeed, new[]
        {
            Mouth(Art("shuttle"), CaretLayout.CatX, CaretLayout.Deck + CaretLayout.Stance + 0.3f, CaretLayout.CatZ, Quaternion.Euler(-12f, 0f, 0f)),
        });
        Station<FathomLauncher>(swarm, "swarmStation", "stern", 4, 1.5f, 30f, Enumerable.Range(0, 4).Select(i =>
            Mouth(Art("swarm"), 7.6f + 1.6f * (i % 2), 1.3f + 1f * (i / 2), -27.3f, Quaternion.LookRotation(Vector3.back))).ToArray());
    }

    // A round of the catapult is an aircraft, so its station describes that one in place of the corvette's missile.
    private static void Catapult()
    {
        AircraftDefinition drone = CaretDrones.Definition;
        WeaponStation station = ClauseNine.Named(template.transform, "droneStation").GetComponent<Turret>().weaponStations[0];
        string name = "WI_" + CaretLayout.Key + "_droneStation";
        if (drone == null || station.Weapons[0].info.name == name) return;
        WeaponInfo info = Object.Instantiate(station.Weapons[0].info);
        info.name = name;
        info.weaponName = info.shortName = drone.unitName;
        info.description = drone.description;
        info.costPerRound = drone.value;
        info.massPerRound = drone.mass;
        info.overHorizon = true;
        info.effectiveness = new RoleIdentity { antiAir = 1f, antiSurface = 0.6f };
        info.targetRequirements = new TargetRequirements { minRange = 3000f, maxRange = 30000f, maxAltitude = 15000f, maxSpeed = 900f };
        station.Weapons[0].info = station.WeaponInfo = info;
    }

    // Puts the mod's own torpedo and swarm into her launchers. They may be made after her, so this runs again before every game;
    // without them she fires the corvette's missiles.
    private static void Load()
    {
        Catapult();
        void Fill(string station, string key, RoleIdentity against, TargetRequirements needs)
        {
            Turret turret = ClauseNine.Named(template.transform, station).GetComponent<Turret>();
            var launcher = (FathomLauncher)turret.weaponStations[0].Weapons[0];
            if (launcher.missile != null && launcher.missile.jsonKey == key) return;
            if (!Encyclopedia.Lookup.TryGetValue(key, out UnitDefinition found) || !(found is MissileDefinition missile) || missile.unitPrefab == null)
            {
                if (launcher.missile != null) Debug.Log("[Caret] " + key + " is not there yet; " + station + " keeps " + launcher.missile.unitName);
                return;
            }
            WeaponInfo info = Object.Instantiate(missile.unitPrefab.GetComponent<Missile>().GetWeaponInfo());
            info.name = "WI_" + CaretLayout.Key + "_" + station;
            info.effectiveness = against;
            info.targetRequirements = needs;
            launcher.missile = missile;
            launcher.info = turret.weaponStations[0].WeaponInfo = info;
        }
        if (Encyclopedia.Lookup == null) return;
        Fill("orcaStation", OrcaKey, new RoleIdentity { antiSurface = 1f }, new TargetRequirements { minRange = 1200f, maxRange = 18000f, maxAltitude = 40f, maxSpeed = 60f });
        CommaBay.Load(template);
        Fill("swarmStation", SwarmKey, new RoleIdentity { antiSurface = 1f }, new TargetRequirements { minRange = 2000f, maxRange = 10000f, maxAltitude = 40f, maxSpeed = 60f });
    }
}
