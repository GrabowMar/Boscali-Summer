using System.Collections.Generic;
using System;
using UnityEngine;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using Mirage;
using NuclearOption.PhysicalHUD;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Runtime;

internal static class NightjarTemplate
{
    internal const string Key = "BS_Nightjar";
    internal const string DonorKey = "Multirole1";
    internal const float UnboostedTopSpeed = 1450f;
    private const int PrefabHash = 0x42534E4A;
    internal static AircraftDefinition Definition { get; private set; }
    private static Encyclopedia catalogue;
    private static GameObject holder;
    private static ClientObjectManager registeredManager;
    private static Sprite mapIcon;
    private static bool building;

    internal static void Register(Encyclopedia encyclopedia)
    {
        if (building || encyclopedia == null || encyclopedia.IndexLookup == null || Encyclopedia.Lookup == null ||
            Encyclopedia.WeaponLookup == null || Encyclopedia.Lookup.ContainsKey(Key)) return;
        if (!Encyclopedia.Lookup.TryGetValue(DonorKey, out UnitDefinition donor) || donor is not AircraftDefinition ifrit) return;
        building = true;
        try
        {
            catalogue = encyclopedia;
            if (Definition == null) Build(ifrit);
            var manager = GameAccess.NetworkManagerOrNull;
            if (manager != null && manager.ClientObjectManager != null)
            {
                manager.ClientObjectManager.RegisterPrefab(Definition.unitPrefab.GetComponent<NetworkIdentity>());
                registeredManager = manager.ClientObjectManager;
            }
            encyclopedia.aircraft.Add(Definition);
            ((INetworkDefinition)Definition).LookupIndex = encyclopedia.IndexLookup.Count;
            encyclopedia.IndexLookup.Add(Definition);
            Encyclopedia.Lookup.Add(Key, Definition);
            encyclopedia.aircraftAndVehiclesCache = null;
            NightjarBooster.Register(encyclopedia);
            Debug.Log("[Nightjar] Registered " + Definition.unitName + " as " + Key + " with " +
                Definition.unitPrefab.GetComponent<Aircraft>().weaponManager.hardpointSets.Length + " stations.");
        }
        catch (Exception e)
        {
            Reset();
            PatchGuard.Report("Nightjar.Registration", e);
        }
        finally { building = false; }
    }

    private static void Build(AircraftDefinition donor)
    {
        holder = new GameObject("NightjarTemplates");
        holder.SetActive(false);
        Object.DontDestroyOnLoad(holder);
        GameObject prefab = Object.Instantiate(donor.unitPrefab, holder.transform);
        prefab.name = Key;
        prefab.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        prefab.GetComponent<NetworkIdentity>().PrefabHash = PrefabHash;
        Definition = Object.Instantiate(donor);
        Definition.aircraftParameters = Object.Instantiate(donor.aircraftParameters);
        Definition.name = Key;
        Definition.jsonKey = Key;
        Definition.WorkshopTag = Key;
        Definition.code = "XF-72";
        Definition.unitName = "XF-72 Nightjar";
        Definition.bogeyName = "High-altitude fighter";
        Definition.description = "A 2080 experimental stratospheric interceptor. Twin air-breathing engines carry a ceramic-skinned chine delta to the edge of the atmosphere. Fit the optional rocket pack for a short exoatmospheric sortie, then return to a conventional runway.";
        Definition.value = 158f;
        Definition.maxEditorHeight = 120000f;
        Definition.unitPrefab = prefab;
        mapIcon = AssetStore.Sprite("BoscaliSummer.Nightjar.MapIcon", 100f, 256 * 1024);
        if (mapIcon != null) Definition.mapIcon = mapIcon;
        Aircraft aircraft = prefab.GetComponent<Aircraft>();
        ((Unit)aircraft).definition = Definition;
        ConfigureFlight(aircraft, donor);
        Bounds exterior = NightjarVisuals.Install(aircraft);
        NightjarCockpit.Install(aircraft);
        Definition.length = exterior.size.z;
        Definition.width = exterior.size.x;
        Definition.height = exterior.max.y - Mathf.Min(exterior.min.y, -Definition.spawnOffset.y);
        AlignWingPylons(aircraft);
        NightjarBays.Install(aircraft);
        NightjarBooster.Install(aircraft, Definition);
        NightjarCloak.Install(aircraft);
        AirframeHitboxes.Balance(aircraft);         // on the donor's shapes: the art's come in after the bodies are weighed
        NightjarHitShapes.Install(aircraft);
        AirframeDamage.Engines(aircraft, "engine_L", "engine_R");
        AirframeSound.Give(aircraft, "nightjar");
    }

    internal static void IncludeInHangar(Hangar hangar)
    {
        if (!MissionProfile.AllowsModule("nightjar")) return;
        AircraftDefinition aircraft = Definition;
        AircraftDefinition[] available = hangar != null ? hangar.availableAircraft : null;
        if (aircraft == null || available == null || Array.IndexOf(available, aircraft) >= 0 ||
            !Array.Exists(available, d => d != null && d.jsonKey == DonorKey)) return;
        // The art hit hulls (NightjarHitShapes) are longer than the Ifrit: in a fighter shelter they hit the walls and shed parts.
        // Only the game's own aircraft tell how long a hangar is: the mod's stand in shelters that they just fit.
        if (!Array.Exists(available, d => d != null && !d.jsonKey.StartsWith("BS_", StringComparison.Ordinal) && d.length >= aircraft.length)) return;
        Array.Resize(ref available, available.Length + 1);
        available[available.Length - 1] = aircraft;
        hangar.availableAircraft = available;
    }

    internal static void MatchSupply(FactionHQ hq)
    {
        if (!MissionProfile.AllowsModule("nightjar")) return;
        AirframeSupply.Match(hq, Definition, DonorKey, limit: 1);
    }

    private static void AlignWingPylons(Aircraft aircraft)
    {
        // Move each stock pylon and its blanking plug to the underside of the swept wing.
        // The hardpoint is a child of the pylon and follows it, including mounted live stores.
        foreach (HardpointSet station in aircraft.weaponManager.hardpointSets)
        foreach (Hardpoint point in station.hardpoints)
        {
            Transform anchor = point.transform;
            if (anchor == null || !anchor.name.StartsWith("hardpoint_pylon_", StringComparison.Ordinal)) continue;
            bool outer = anchor.name.EndsWith("2", StringComparison.Ordinal);
            Transform root = aircraft.transform;
            float side = Mathf.Sign(root.InverseTransformPoint(anchor.position).x);
            Vector3 seat = outer ? new Vector3(side * 4.89f, .069f, -6.66f) : new Vector3(side * 3.76f, .045f, -5.44f);
            Vector3 offset = root.TransformPoint(seat - .30f * Vector3.up) - anchor.position;
            Transform pylon = anchor.parent;
            Transform plug = pylon.parent.Find(pylon.name + "_plug");
            pylon.position += offset;
            if (plug != null) plug.position += offset;
        }
    }

    private static void ConfigureFlight(Aircraft aircraft, AircraftDefinition donor)
    {
        AircraftParameters parameters = Definition.aircraftParameters;
        parameters.name = Key + "_Parameters";
        parameters.aircraftName = Definition.unitName;
        // Airfoil IDs are allocated by the native jobs system on the original airfoil instances.
        parameters.airfoils = donor.aircraftParameters.airfoils;
        parameters.maxSpeed = UnboostedTopSpeed;
        parameters.liveries = new List<AircraftParameters.Livery> { new AircraftParameters.Livery {
            name = "Midnight ceramic", assetReference = donor.aircraftParameters.liveries[0].assetReference } };
        Definition.aircraftInfo.maxSpeed = UnboostedTopSpeed * 3.6f;

        // Ifrit has two native Turbojets. Their altitude curves multiply available thrust while maxSpeed
        // rolls thrust off at high true airspeed. Both still use the stock fuel, spool and engine damage paths.
        Turbojet[] engines = aircraft.GetComponentsInChildren<Turbojet>(true);
        if (engines.Length != 2) throw new InvalidOperationException("The KR-67 donor no longer has a pair of turbojets.");
        foreach (Turbojet engine in engines)
        {
            engine.maxThrust *= 1.12f;
            // Fixed slot nozzles, as on the SR-72 studies: no thrust vectoring in physics or on the hidden petals.
            engine.thrustVectoring = Vector3.zero;
            engine.maxSpeed = UnboostedTopSpeed;
            engine.minDensity = 0.001f;
            engine.altitudeThrust = new AnimationCurve(new Keyframe(0, 1f), new Keyframe(9000, 1f),
                new Keyframe(20000, 1.85f), new Keyframe(26000, 1.3f), new Keyframe(NightjarIntakes.CutoffHeight, 0f));
        }
        aircraft.gameObject.AddComponent<NightjarIntakes>().Engines = engines;

        // The donor's HUD extras call OVERSPEED at 580 m/s; the Nightjar flies far past that.
        Transform templates = aircraft.transform.parent;
        if (parameters.HUDExtras != null)
        {
            parameters.HUDExtras = Object.Instantiate(parameters.HUDExtras, templates);
            foreach (SpeedGauge gauge in parameters.HUDExtras.GetComponentsInChildren<SpeedGauge>(true))
                gauge.overspeedThreshold = NightjarBooster.TopSpeed;
        }
        if (parameters.physicalHUDExtras != null)
        {
            parameters.physicalHUDExtras = Object.Instantiate(parameters.physicalHUDExtras, templates);
            foreach (PhysicalSpeedGauge gauge in parameters.physicalHUDExtras.GetComponentsInChildren<PhysicalSpeedGauge>(true))
                gauge.OverspeedThreshold = NightjarBooster.TopSpeed;
        }
    }

    internal static void Reset()
    {
        NightjarBooster.Reset();
        if (Definition != null)
        {
            if (catalogue != null)
            {
                catalogue.aircraft.Remove(Definition);
                catalogue.aircraftAndVehiclesCache = null;
                if (Encyclopedia.Lookup != null && Encyclopedia.Lookup.TryGetValue(Key, out UnitDefinition unit) && unit == Definition)
                    Encyclopedia.Lookup.Remove(Key);
                int index = catalogue.IndexLookup.IndexOf(Definition);
                if (index >= 0)
                {
                    if (index == catalogue.IndexLookup.Count - 1) catalogue.IndexLookup.RemoveAt(index);
                    else catalogue.IndexLookup[index] = null;
                }
                ((INetworkDefinition)Definition).LookupIndex = null;
            }
            if (registeredManager != null && Definition.unitPrefab != null)
                registeredManager.UnregisterPrefab(Definition.unitPrefab.GetComponent<NetworkIdentity>());
            if (Definition.unitPrefab != null)
            {
                NightjarVisuals.Release(Definition.unitPrefab);
                if (Definition.unitPrefab.TryGetComponent(out NightjarCockpit deck)) deck.Release();
                if (Definition.unitPrefab.TryGetComponent(out NightjarHitShapes shapes)) shapes.Release();
            }
            Object.Destroy(Definition.aircraftParameters);
            Object.Destroy(Definition);
            Definition = null;
        }
        if (holder != null) Object.Destroy(holder);
        holder = null;
        mapIcon = null;
        registeredManager = null;
        catalogue = null;
    }
}

internal sealed class NightjarIntakes : MonoBehaviour
{
    internal const float CutoffHeight = 34000f;
    [SerializeField] internal Turbojet[] Engines;
    private bool closed;

    private void OnEnable() => InvokeRepeating(nameof(CheckAltitude), 0f, .5f);
    private void OnDisable() => CancelInvoke();

    private void CheckAltitude()
    {
        // The game's density chart ends at 30 km. Shutting the intake in the upper envelope also
        // spools down the native afterburners, which calculate their thrust separately from the curve.
        bool shut = transform.position.GlobalY() >= CutoffHeight;
        if (shut == closed) return;
        closed = shut;
        foreach (Turbojet engine in Engines)
            if (engine != null) engine.minDensity = shut ? float.MaxValue : .001f;
    }
}

internal sealed class NightjarBays : MonoBehaviour
{
    [SerializeField] private Transform[] hinges;
    [SerializeField] private Quaternion[] closed;
    [SerializeField] private Renderer[] panels;
    private MeshRenderer[] stores;
    private bool? concealed;

    internal static void Install(Aircraft aircraft)
    {
        Transform root = aircraft.transform;
        Transform[] nodes = root.GetComponentsInChildren<Transform>(true);
        foreach (HardpointSet station in aircraft.weaponManager.hardpointSets)
        foreach (Hardpoint point in station.hardpoints)
        {
            Transform anchor = point.transform;
            if (anchor == null) continue;
            // The authored wing already has a flush hardpoint cover. The native
            // pylon and its load still appear together when the pilot equips it.
            if (anchor.name.StartsWith("hardpoint_pylon_", StringComparison.Ordinal) && point.Plug != null)
                point.Plug.forceRenderingOff = true;

            string[] leaves;
            Vector3 doorsOffset, storeOffset;
            switch (anchor.name)
            {
                case "weaponBay_F":
                    leaves = new[] { "weaponDoor_FL", "weaponDoor_FR" };
                    doorsOffset = .68f * Vector3.up;
                    storeOffset = .63f * Vector3.up;
                    break;
                case "weaponBay_R":
                    leaves = new[] { "weaponDoor_RL", "weaponDoor_RR" };
                    doorsOffset = .56f * Vector3.up;
                    storeOffset = .42f * Vector3.up;
                    break;
                case "sideWeaponBay_L":
                case "sideWeaponBay_R":
                    string side = anchor.name.EndsWith("L", StringComparison.Ordinal) ? "L" : "R";
                    float inward = side == "L" ? .12f : -.12f;
                    leaves = new[] { "sideBayDoor_" + side, "sideBayDoor_" + side + side };
                    doorsOffset = new Vector3(inward, .99f, -.44f);
                    storeOffset = new Vector3(inward, 1.02f, -.44f);
                    break;
                default:
                    continue;
            }

            // Move the entire native hinge assembly and its independent hardpoint.
            // The damage part still owns them, and all associated rail, launch
            // and door rotations retain their original unscaled basis.
            for (int i = 0; i < leaves.Length; i++)
                FindNode(leaves[i] + "_hinge1").position += root.TransformVector(doorsOffset);
            anchor.position += root.TransformVector(storeOffset);
            var panels = new Renderer[leaves.Length];
            for (int i = 0; i < leaves.Length; i++)
                panels[i] = FindNode(leaves[i]).GetComponent<Renderer>();
            var hingeList = new List<Transform>(point.bayDoors.Length);
            for (int i = 0; i < point.bayDoors.Length; i++)
            {
                Transform ht = point.bayDoors[i].transform;
                if (!hingeList.Contains(ht)) hingeList.Add(ht);
            }
            AddVisibility(anchor, hingeList.ToArray(), panels);
        }

        Transform FindNode(string name)
        {
            for (int i = 0; i < nodes.Length; i++)
                if (nodes[i].name == name) return nodes[i];
            throw new InvalidOperationException("Nightjar node missing: " + name);
        }

        foreach (string side in new[] { "L", "R" })
        {
            Transform mount = FindNode("flareDoorMount_" + side);
            Transform hinge = FindNode("flareDoorHinge_" + side);
            Transform ejector = FindNode("flareEjector_" + side);
            // The dorsal shoulder at this span is lower than the donor's deck.
            Vector3 shift = root.TransformVector(Vector3.down * .49f);
            mount.position += shift;
            if (!ejector.IsChildOf(mount)) ejector.position += shift;
            Renderer flap = FindNode("flareDoor_" + side).GetComponent<Renderer>();
            AddVisibility(ejector, new[] { hinge }, new[] { flap });
        }
    }

    private static void AddVisibility(Transform anchor, Transform[] hinges, Renderer[] panels)
    {
        var bay = anchor.gameObject.AddComponent<NightjarBays>();
        bay.hinges = hinges;
        bay.closed = new Quaternion[hinges.Length];
        for (int i = 0; i < hinges.Length; i++) bay.closed[i] = hinges[i].localRotation;
        bay.panels = panels;
        bay.RefreshStores();
    }

    // Use the native hinge angle for store concealment, including in remote
    // views, hangar previews and during the native door-closing delay.
    private void OnEnable() => RefreshStores();
    private void OnTransformChildrenChanged() => RefreshStores();

    private void RefreshStores()
    {
        if (hinges == null || panels == null) return;
        stores = GetComponentsInChildren<MeshRenderer>(true);
        concealed = null;
        LateUpdate();
    }

    private void LateUpdate()
    {
        if (hinges == null || stores == null) return;
        bool shut = true;
        for (int i = 0; i < hinges.Length; i++)
            if (hinges[i] != null && Quaternion.Angle(hinges[i].localRotation, closed[i]) > 1f)
            {
                shut = false;
                break;
            }
        if (concealed == shut) return;
        concealed = shut;
        foreach (Renderer item in panels) if (item != null) item.forceRenderingOff = shut;
        foreach (Renderer item in stores) if (item != null) item.forceRenderingOff = shut;
    }
}

internal sealed class NightjarDamage : MonoBehaviour
{
    private const string Prefix = "@damage:";

    [Serializable]
    internal sealed class Panel
    {
        public Renderer Render;
        public UnitPart Part;
        public UnitPart Neighbor;
        public int Stage;
        public Vector3 PartAnchor;
        public Vector3 NeighborAnchor;

        internal bool Exposed()
        {
            if (Part == null) return false;
            if (Stage == 1) return Part.hitPoints < 99.99f;
            if (Stage == 2) return Part.hitPoints <= 55f;
            if (Neighbor == null) return true;
            // A separated assembly can carry two adjacent panels away
            // together even though complex physics gives them individual rigidbodies.
            if (!Part.IsDetached() && !Neighbor.IsDetached()) return false;
            Vector3 a = Part.transform.TransformPoint(PartAnchor);
            Vector3 b = Neighbor.transform.TransformPoint(NeighborAnchor);
            return (a - b).sqrMagnitude > .025f * .025f;
        }
    }

    [SerializeField] private Renderer[] renders;
    [SerializeField] private UnitPart[] parts;
    [SerializeField] private UnitPart[] neighbors;
    [SerializeField] private int[] stages;
    [SerializeField] private Vector3[] partAnchors;
    [SerializeField] private Vector3[] neighborAnchors;
    [SerializeField] private Renderer[] soot;
    [SerializeField] private UnitPart[] sootParts;
    [SerializeField] private Color[] sootColors;
    private Panel[] panels;
    private float[] sootLevels;
    private MaterialPropertyBlock block;

    internal static bool Decode(string encoded, out string part, out string condition)
    {
        part = encoded;
        condition = null;
        if (string.IsNullOrEmpty(encoded)) return false;
        if (encoded.StartsWith(Prefix, StringComparison.Ordinal))
        {
            int cut = encoded.IndexOf(':', Prefix.Length);
            if (cut <= Prefix.Length || cut >= encoded.Length - 1) return false;
            part = encoded.Substring(Prefix.Length, cut - Prefix.Length);
            condition = encoded.Substring(cut + 1);
            return true;
        }
        int at = encoded.IndexOf('@');
        if (at > 0 && at < encoded.Length - 1)
        {
            part = encoded.Substring(0, at);
            condition = encoded.Substring(at + 1);
            return true;
        }
        return false;
    }

    internal static Panel Prepare(Renderer render, Transform part, string condition, Dictionary<string, Transform> nodes)
    {
        int stage = int.TryParse(condition, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int number) ? number : 0;
        UnitPart owner = part.GetComponentInParent<UnitPart>(true);
        UnitPart neighbor = null;
        if (stage == 0)
        {
            // Fracture edges name the neighbouring part they tear away from.
            if (!nodes.TryGetValue(condition, out Transform side))
                throw new System.IO.InvalidDataException("Nightjar fracture panel names unknown neighbour '" + condition + "'.");
            neighbor = side.GetComponentInParent<UnitPart>(true);
        }
        Vector3 center = render.transform.TransformPoint(render.GetComponent<MeshFilter>().sharedMesh.bounds.center);
        return new Panel
        {
            Render = render,
            Part = owner,
            Neighbor = neighbor,
            Stage = stage,
            PartAnchor = owner == null ? Vector3.zero : owner.transform.InverseTransformPoint(center),
            NeighborAnchor = neighbor == null ? Vector3.zero : neighbor.transform.InverseTransformPoint(center)
        };
    }

    internal static void Install(Aircraft aircraft, List<Panel> list, List<Renderer> skin)
    {
        if (list.Count == 0 && skin.Count == 0) return;
        NightjarDamage damage = aircraft.gameObject.AddComponent<NightjarDamage>();
        Panel[] arr = list.ToArray();
        damage.panels = arr;
        damage.renders = new Renderer[arr.Length];
        damage.parts = new UnitPart[arr.Length];
        damage.neighbors = new UnitPart[arr.Length];
        damage.stages = new int[arr.Length];
        damage.partAnchors = new Vector3[arr.Length];
        damage.neighborAnchors = new Vector3[arr.Length];
        for (int i = 0; i < arr.Length; i++)
        {
            damage.renders[i] = arr[i].Render;
            damage.parts[i] = arr[i].Part;
            damage.neighbors[i] = arr[i].Neighbor;
            damage.stages[i] = arr[i].Stage;
            damage.partAnchors[i] = arr[i].PartAnchor;
            damage.neighborAnchors[i] = arr[i].NeighborAnchor;
        }

        // Stock scorch drives _HitPoints on the hidden donor skin. Darken each part's own Nightjar skin instead.
        var renderers = new List<Renderer>(skin.Count);
        var owners = new List<UnitPart>(skin.Count);
        var colors = new List<Color>(skin.Count);
        foreach (Renderer renderer in skin)
        {
            UnitPart owner = renderer.GetComponentInParent<UnitPart>(true);
            Material material = renderer.sharedMaterial;
            if (owner == null || material == null || !material.HasProperty(ShaderIds.BaseColor)) continue;
            renderers.Add(renderer);
            owners.Add(owner);
            colors.Add(material.GetColor(ShaderIds.BaseColor));
        }
        damage.soot = renderers.ToArray();
        damage.sootParts = owners.ToArray();
        damage.sootColors = colors.ToArray();
    }

    private void Awake() => EnsurePanels();

    // Stock repair resets health without dispatching a damage event. Read
    // the replicated part state so repairs work on both owning and viewing clients.
    private void OnEnable()
    {
        EnsurePanels();
        InvokeRepeating(nameof(Refresh), 0f, .15f);
    }

    private void OnDisable() => CancelInvoke();

    private void EnsurePanels()
    {
        if (panels != null || renders == null) return;
        var built = new Panel[renders.Length];
        for (int i = 0; i < renders.Length; i++)
        {
            built[i] = new Panel
            {
                Render = renders[i],
                Part = parts[i],
                Neighbor = neighbors[i],
                Stage = stages[i],
                PartAnchor = partAnchors[i],
                NeighborAnchor = neighborAnchors[i]
            };
        }
        panels = built;
    }

    private void Refresh()
    {
        EnsurePanels();
        if (panels == null) return;
        foreach (Panel panel in panels)
        {
            if (panel.Render == null) continue;
            bool visible = panel.Exposed();
            if (panel.Render.gameObject.activeSelf != visible) panel.Render.gameObject.SetActive(visible);
        }
        if (soot == null) return;
        if (sootLevels == null)
        {
            sootLevels = new float[soot.Length];
            for (int i = 0; i < sootLevels.Length; i++) sootLevels[i] = 1f; // clean skin gets no block, so it stays SRP-batched
        }
        for (int i = 0; i < soot.Length; i++)
        {
            if (soot[i] == null || sootParts[i] == null) continue;
            // Full colour at 100 hp down to 35 % at 10 hp, in 5 % steps so a burning part re-tints a few times, not every refresh.
            float level = Mathf.Round(Mathf.Lerp(.35f, 1f, Mathf.InverseLerp(10f, 100f, sootParts[i].hitPoints)) * 20f) / 20f;
            if (level == sootLevels[i]) continue;
            sootLevels[i] = level;
            block ??= new MaterialPropertyBlock();
            soot[i].GetPropertyBlock(block); // keeps NightjarHeat's emission
            Color color = sootColors[i];
            block.SetColor(ShaderIds.BaseColor, new Color(color.r * level, color.g * level, color.b * level, color.a));
            soot[i].SetPropertyBlock(block);
        }
    }
}
