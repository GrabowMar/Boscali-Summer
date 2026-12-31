using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using Mirage;
using NuclearOption.Networking;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Runtime;

// The runtime ground vehicles (nomodkit mods/boscalisummer/vehicles/DESIGN.md) in network index order, the order of
// GroundSpecs.All. Each is built once from its stock donor, unlisted before every Encyclopedia.AfterLoad and appended
// again after it, behind the KR-37.
internal static class GroundTemplates
{
    internal static readonly GroundTemplate[] All =
    {
        new GroundCommandPost(GroundSpecs.HltCommandPost),
        new GroundCommandPost(GroundSpecs.MsvCommandPost),
        new GroundRk6(),
        new GroundMw9(),
        new GroundQp4(),
        new GroundLdc8(),
        new GroundKolos(),
        new GroundDlv2(),
        new GroundTk79(),
        new GroundBv72(),
        new GroundKr375(),
        new GroundAt86(),
        new GroundOd14(),
        new GroundEx3(),
    };

    private static GameObject holder;
    private static Encyclopedia listedIn;

    internal static void Unlist(Encyclopedia encyclopedia)
    {
        if (encyclopedia == null) return;
        foreach (GroundTemplate template in All) template.Unlist(encyclopedia);
    }

    internal static void Register(Encyclopedia encyclopedia)
    {
        if (encyclopedia == null || !MissionProfile.AllowsModule(GroundSpecs.Subsystem)) return;
        if (holder == null)
        {
            holder = new GameObject("GroundVehiclePrefabHolder");
            holder.transform.SetParent(AirframePrefabBank.Root, false);
        }
        listedIn = encyclopedia;
        foreach (GroundTemplate template in All)
        {
            try { template.Register(encyclopedia, holder.transform); }
            catch (Exception e) { PatchGuard.Report("GroundTemplate." + template.Spec.JsonKey, e); }
        }
    }

    internal static void Reset()
    {
        foreach (GroundTemplate template in All) template.Reset(listedIn);
        listedIn = null;
        if (holder != null)
        {
            Object.Destroy(holder);
            holder = null;
        }
        GroundArt.Release();
        GroundBinding.Release();
        GroundArms.Release();
        Od14Fx.ReleaseShared();
    }
}

// One runtime ground vehicle: a stock donor's prefab and definition cloned under a new key, same pattern as
// Kr37Template. One subclass per vehicle (Ground<Vehicle>.cs) fills in the hooks; every hook must leave a working
// vehicle when the vehicle's model is not shipped.
internal abstract class GroundTemplate
{
    private NetworkManagerNuclearOption registeredManager;

    protected GroundTemplate(GroundSpec spec) => Spec = spec;

    internal GroundSpec Spec { get; }
    internal VehicleDefinition Definition { get; private set; }

    // Weapon, sensor and drive stats, grafts from other donors: runs with or without our art.
    protected virtual void Configure(GroundBuild build) { }

    // Runs only when the model loaded: hide donor renderers, take over pivots, wheels, tracks, colliders, deployables.
    protected virtual void BindArt(GroundBuild build) { }

    // Runtime components (procedural animation, special behaviour), added last, with or without art.
    protected virtual void AddBehaviour(GroundBuild build) { }

    // Subclass cleanup of static/template-owned ScriptableObjects or build handles on teardown/reset.
    protected virtual void OnReset() { }

    // True when our art sits on the donor's visible body (the command posts' stock trucks): its burnt wreck stays too.
    protected virtual bool KeepsDonorBody => false;

    internal void Unlist(Encyclopedia encyclopedia)
    {
        if (Definition != null) encyclopedia.vehicles.Remove(Definition);
        encyclopedia.vehicles.RemoveAll(d => d != null && d.jsonKey == Spec.JsonKey);
    }

    internal void Register(Encyclopedia encyclopedia, Transform holder)
    {
        if (!string.IsNullOrEmpty(Spec.Model) && !AssetStore.Has(Spec.Model)) return;
        if (Definition == null || Definition.unitPrefab == null)
        {
            if (!Encyclopedia.Lookup.TryGetValue(Spec.DonorKey, out UnitDefinition found) ||
                !(found is VehicleDefinition donor) || donor.unitPrefab == null)
            {
                ModLog.WarnOnce("ground.donor." + Spec.JsonKey, "stock donor " + Spec.DonorKey + " not found; " + Spec.UnitName + " is unavailable");
                return;
            }
            Definition = Build(encyclopedia, donor, holder);
        }

        NetworkManagerNuclearOption manager = GameAccess.NetworkManagerOrNull;
        if (manager != null && manager.ClientObjectManager != null && registeredManager != manager)
        {
            manager.ClientObjectManager.RegisterPrefab(Definition.unitPrefab.GetComponent<NetworkIdentity>());
            registeredManager = manager;
        }

        if (!encyclopedia.vehicles.Contains(Definition)) encyclopedia.vehicles.Add(Definition);
        if (!encyclopedia.IndexLookup.Contains(Definition))
        {
            ((INetworkDefinition)Definition).LookupIndex = encyclopedia.IndexLookup.Count;
            encyclopedia.IndexLookup.Add(Definition);
        }
        Encyclopedia.Lookup[Spec.JsonKey] = Definition;
    }

    internal void Reset(Encyclopedia listedIn)
    {
        if (Definition != null)
        {
            Encyclopedia.Lookup.Remove(Spec.JsonKey);
            // IndexLookup keeps its slot: removing it would shift every later network index.
            if (listedIn != null) listedIn.vehicles.Remove(Definition);
            if (registeredManager != null && registeredManager.ClientObjectManager != null && Definition.unitPrefab != null)
            {
                NetworkIdentity identity = Definition.unitPrefab.GetComponent<NetworkIdentity>();
                if (identity != null) registeredManager.ClientObjectManager.UnregisterPrefab(identity);
            }
            if (Definition.unitPrefab != null) Object.Destroy(Definition.unitPrefab);
            Object.Destroy(Definition);
            Definition = null;
        }
        registeredManager = null;
        OnReset();
    }

    // Whose type, role, icons and capture strength it has: the donor's, unless the spec names a closer relative.
    private VehicleDefinition Kind(VehicleDefinition donor)
    {
        if (Spec.KindKey == null) return donor;
        if (Encyclopedia.Lookup.TryGetValue(Spec.KindKey, out UnitDefinition found) && found is VehicleDefinition kind) return kind;
        ModLog.WarnOnce("ground.kind." + Spec.JsonKey, "stock vehicle " + Spec.KindKey + " not found; " + Spec.UnitName + " counts as its donor");
        return donor;
    }

    private VehicleDefinition Build(Encyclopedia encyclopedia, VehicleDefinition donor, Transform holder)
    {
        GameObject prefab = Object.Instantiate(donor.unitPrefab, holder, false);
        VehicleDefinition def = null;
        try
        {
            prefab.name = Spec.JsonKey;
            GroundVehicle vehicle = prefab.GetComponent<GroundVehicle>();
            NetworkIdentity identity = prefab.GetComponent<NetworkIdentity>();
            if (vehicle == null || identity == null)
                throw new InvalidOperationException(Spec.DonorKey + " is not a networked GroundVehicle");
            identity.PrefabHash = Spec.PrefabHash;

            def = Object.Instantiate(Kind(donor));
            def.name = Spec.JsonKey;
            def.jsonKey = Spec.JsonKey;
            def.WorkshopTag = Spec.JsonKey;
            def.unitName = Spec.UnitName;
            def.code = Spec.Code;
            def.description = Spec.Description;
            if (Spec.LengthM > 0f) def.length = Spec.LengthM;
            if (Spec.WidthM > 0f) def.width = Spec.WidthM;
            if (Spec.HeightM > 0f) def.height = Spec.HeightM;
            if (Spec.ArmorTier > 0f) def.armorTier = Spec.ArmorTier;
            def.mass = Spec.MassKg;
            def.value = Spec.Value;
            def.unitPrefab = prefab;
            ((Unit)vehicle).definition = def;

            var build = new GroundBuild(Spec, def, vehicle);
            build.LoadArt();
            // Without our art the donor's visuals stay, and so does the height they were modelled for.
            float ride = build.HasArt ? Spec.RideHeightM : donor.spawnOffset.y;
            def.spawnOffset = new Vector3(donor.spawnOffset.x, ride, donor.spawnOffset.z);
            if (build.HasArt)
            {
                build.Art.transform.localPosition = new Vector3(0f, -ride, 0f);
                float computedRadius = Spec.ComputeMaxRadius();
                if (computedRadius > 0f)
                {
                    vehicle.maxRadius = computedRadius;
                    // Unit.maxRadius is [NonSerialized] and overwritten by Unit.OnEnable(); re-apply post-enable.
                    prefab.AddComponent<GroundMaxRadiusApplier>().Configure(vehicle, computedRadius);
                }
            }
            GroundBinding.SetDrive(vehicle, Spec.RoadKph, Spec.OffroadKph, Spec.Acceleration);
            GroundBinding.SetSuspension(vehicle, GroundSuspension.Size(ride, def.mass));
            GroundArms.SetArmor(build, Spec.ArmorKey);

            Configure(build);
            if (build.HasArt)
            {
                BindArt(build);
                GroundBinding.SetWreck(build, KeepsDonorBody); // the donor's burnt hull would outlive our model
            }
            AddBehaviour(build);
            GroundBinding.SetMass(prefab, def.mass);

            Debug.Log("[Ground] Registered " + Spec.UnitName + " (" + Spec.JsonKey + ") from " + Spec.DonorKey +
                      (build.HasArt ? "" : " with the donor's visuals") + ".");
            return def;
        }
        catch
        {
            if (def != null) Object.Destroy(def);
            Object.Destroy(prefab);
            throw;
        }
    }
}

// What the hooks of one template build get. The prefab sits under an inactive holder: look components up with
// includeInactive, and never rely on Awake having run.
internal sealed class GroundBuild
{
    private readonly Dictionary<string, Transform> nodes = new Dictionary<string, Transform>(StringComparer.Ordinal);

    internal GroundBuild(GroundSpec spec, VehicleDefinition definition, GroundVehicle vehicle)
    {
        Spec = spec;
        Definition = definition;
        Vehicle = vehicle;
    }

    internal GroundSpec Spec { get; }
    internal VehicleDefinition Definition { get; }
    internal GroundVehicle Vehicle { get; }
    internal GameObject Prefab => Vehicle.gameObject;

    // Our model's anchor at y = -ride height under the unit root (BSMP roots sit on it), or null: donor visuals.
    internal GameObject Art { get; private set; }
    internal bool HasArt => Art != null;

    // Every renderer our model brought, wherever binding moves it; HideDonor leaves these alone.
    internal HashSet<Renderer> ArtRenderers { get; } = new HashSet<Renderer>();

    internal void LoadArt()
    {
        Art = GroundArt.Build(Spec, Vehicle);
        if (Art == null) return;
        foreach (Transform t in Art.GetComponentsInChildren<Transform>(true))
            if (!nodes.ContainsKey(t.name)) nodes.Add(t.name, t);
        foreach (Renderer r in Art.GetComponentsInChildren<Renderer>(true)) ArtRenderers.Add(r);
    }

    // Our node by its BSMP name, or null.
    internal Transform Node(string name) => name != null && nodes.TryGetValue(name, out Transform t) ? t : null;

    // prefix + first, prefix + (first + 1), ... up to the first missing one: muzzle_0.., cell_0.., wheel_L1..
    internal List<Transform> Numbered(string prefix, int first = 0)
    {
        var found = new List<Transform>();
        for (int i = first; nodes.TryGetValue(prefix + i, out Transform t); i++) found.Add(t);
        return found;
    }

    // Every node whose name starts with prefix (col_*, deploy_*), in no particular order.
    internal List<Transform> Prefixed(string prefix)
    {
        var found = new List<Transform>();
        foreach (KeyValuePair<string, Transform> node in nodes)
            if (node.Key.StartsWith(prefix, StringComparison.Ordinal)) found.Add(node.Value);
        return found;
    }

    // A component on the donor prefab at a path under its root ("" = the root), or null.
    internal T Find<T>(string path) where T : Component
    {
        Transform t = string.IsNullOrEmpty(path) ? Prefab.transform : Prefab.transform.Find(path);
        return t != null ? t.GetComponent<T>() : null;
    }
}

// Re-applies GroundSpec.ComputeMaxRadius() after Unit.OnEnable() resets [NonSerialized] maxRadius and obstacle.
[DefaultExecutionOrder(50)]
internal sealed class GroundMaxRadiusApplier : MonoBehaviour
{
    [SerializeField] private Unit unit;
    [SerializeField] private float radius;

    internal void Configure(Unit owner, float computedRadius)
    {
        unit = owner;
        radius = computedRadius;
    }

    private void OnEnable()
    {
        if (unit == null) unit = GetComponent<Unit>();
        if (unit == null || radius <= 0f) return;
        unit.maxRadius = radius;
        if (unit.definition != null)
        {
            float top = unit.obstacle.Transform != null ? unit.obstacle.Top : float.MaxValue;
            unit.obstacle = new Obstacle(unit.transform, radius, top, unit.definition.leadershipPriority + 1, unit);
        }
    }
}
