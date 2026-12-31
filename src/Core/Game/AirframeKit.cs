using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Mirage;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Core.Game;

/// <summary>
/// Single-pass cached lookup of loaded Faction assets so airframe templates never run repeated
/// Resources.FindObjectsOfTypeAll&lt;Faction&gt;() scans during Encyclopedia registration.
/// </summary>
internal static class FactionCatalog
{
    private static readonly List<Faction> all = new List<Faction>(4);
    private static Faction bdf;
    private static Faction pala;
    private static bool scanned;

    public static Faction Bdf
    {
        get
        {
            EnsureScanned();
            return bdf;
        }
    }

    public static Faction Pala
    {
        get
        {
            EnsureScanned();
            return pala;
        }
    }

    public static IReadOnlyList<Faction> All
    {
        get
        {
            EnsureScanned();
            return all;
        }
    }

    public static Faction Find(string nameContains)
    {
        if (string.IsNullOrEmpty(nameContains)) return null;
        EnsureScanned();
        for (int i = 0; i < all.Count; i++)
        {
            Faction faction = all[i];
            if (faction != null && !string.IsNullOrEmpty(faction.factionName) &&
                faction.factionName.IndexOf(nameContains, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return faction;
            }
        }
        return null;
    }

    public static List<AircraftParameters.Livery> BuildLiveries(
        AircraftParameters donor,
        params (string Name, Faction Faction)[] specs)
    {
        AssetReferenceLiveryData baseRef = donor != null && donor.liveries != null && donor.liveries.Count > 0
            ? donor.liveries[0].assetReference
            : default;

        int count = specs != null ? specs.Length : 0;
        var list = new List<AircraftParameters.Livery>(count);
        for (int i = 0; i < count; i++)
        {
            list.Add(new AircraftParameters.Livery
            {
                name = specs[i].Name,
                faction = specs[i].Faction,
                assetReference = baseRef,
            });
        }
        return list;
    }

    public static void Reset()
    {
        all.Clear();
        bdf = null;
        pala = null;
        scanned = false;
    }

    private static void EnsureScanned()
    {
        if (scanned && (bdf != null || pala != null)) return;
        all.Clear();
        bdf = null;
        pala = null;

        Faction[] found = Resources.FindObjectsOfTypeAll<Faction>();
        if (found != null)
        {
            for (int i = 0; i < found.Length; i++)
            {
                Faction faction = found[i];
                if (faction == null) continue;
                all.Add(faction);
                string name = faction.factionName;
                if (string.IsNullOrEmpty(name)) continue;

                if (pala == null &&
                    (name.IndexOf("PALA", StringComparison.OrdinalIgnoreCase) >= 0 ||
                     name.IndexOf("Primeva", StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    pala = faction;
                }
                else if (bdf == null &&
                         (name.IndexOf("BDF", StringComparison.OrdinalIgnoreCase) >= 0 ||
                          name.IndexOf("Boscali", StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    bdf = faction;
                }
            }
        }
        scanned = all.Count > 0;
    }
}

/// <summary>
/// Shared DontDestroyOnLoad prefab bank, donor cloner, Mirage ClientObjectManager registrar, and Encyclopedia
/// Lookup / IndexLookup lifecycle helper for custom airframes.
/// </summary>
internal static class AirframePrefabBank
{
    private static GameObject bankRoot;

    public static Transform Root
    {
        get
        {
            if (bankRoot == null)
            {
                bankRoot = new GameObject("BoscaliAirframePrefabs");
                bankRoot.SetActive(false);
                Object.DontDestroyOnLoad(bankRoot);
            }
            return bankRoot.transform;
        }
    }

    public static bool TryResolveDonor(string donorKey, out AircraftDefinition donor)
    {
        donor = null;
        if (string.IsNullOrEmpty(donorKey) || Encyclopedia.Lookup == null) return false;
        if (!Encyclopedia.Lookup.TryGetValue(donorKey, out UnitDefinition unitDef) || unitDef == null)
            return false;
        donor = unitDef as AircraftDefinition;
        return donor != null && donor.unitPrefab != null;
    }

    public static bool TryCloneDonor(
        AircraftDefinition donor,
        string jsonKey,
        int prefabHash,
        out GameObject prefab,
        out AircraftDefinition definition,
        out AircraftParameters parameters,
        out Aircraft aircraft)
    {
        prefab = null;
        definition = null;
        parameters = null;
        aircraft = null;
        if (donor == null || donor.unitPrefab == null || string.IsNullOrEmpty(jsonKey)) return false;

        prefab = Object.Instantiate(donor.unitPrefab, Root, false);
        prefab.name = jsonKey;
        NetworkIdentity identity = prefab.GetComponent<NetworkIdentity>();
        if (identity != null && prefabHash != 0) identity.PrefabHash = prefabHash;

        definition = Object.Instantiate(donor);
        definition.name = jsonKey;
        definition.jsonKey = jsonKey;
        definition.WorkshopTag = jsonKey;
        definition.unitPrefab = prefab;

        if (donor.aircraftParameters != null)
        {
            parameters = Object.Instantiate(donor.aircraftParameters);
            parameters.name = jsonKey + "_Parameters";
            parameters.airfoils = donor.aircraftParameters.airfoils;
            definition.aircraftParameters = parameters;
        }

        aircraft = prefab.GetComponent<Aircraft>();
        if (aircraft != null) ((Unit)aircraft).definition = definition;
        return true;
    }

    public static void RegisterInCatalogue(
        Encyclopedia encyclopedia,
        AircraftDefinition definition,
        ref NetworkManagerNuclearOption registeredManager)
    {
        if (encyclopedia == null || definition == null || string.IsNullOrEmpty(definition.jsonKey)) return;

        NetworkManagerNuclearOption manager = GameAccess.NetworkManagerOrNull;
        if (manager != null && manager.ClientObjectManager != null && registeredManager != manager && definition.unitPrefab != null)
        {
            NetworkIdentity netId = definition.unitPrefab.GetComponent<NetworkIdentity>();
            if (netId != null) manager.ClientObjectManager.RegisterPrefab(netId);
            registeredManager = manager;
        }

        if (encyclopedia.aircraft != null && !encyclopedia.aircraft.Contains(definition))
            encyclopedia.aircraft.Add(definition);

        if (encyclopedia.IndexLookup != null && !encyclopedia.IndexLookup.Contains(definition))
        {
            ((INetworkDefinition)definition).LookupIndex = encyclopedia.IndexLookup.Count;
            encyclopedia.IndexLookup.Add(definition);
        }

        if (Encyclopedia.Lookup != null)
            Encyclopedia.Lookup[definition.jsonKey] = definition;
    }

    public static void UnlistFromCatalogue(Encyclopedia encyclopedia, string jsonKey, AircraftDefinition definition)
    {
        if (encyclopedia == null || encyclopedia.aircraft == null) return;
        if (definition != null) encyclopedia.aircraft.Remove(definition);
        if (!string.IsNullOrEmpty(jsonKey))
            encyclopedia.aircraft.RemoveAll(d => d != null && d.jsonKey == jsonKey);
    }

    public static void DropNetworkIndex(Encyclopedia encyclopedia, object definition)
    {
        if (definition is INetworkDefinition net)
            DropNetworkIndex(encyclopedia, net);
    }

    public static void DropNetworkIndex(Encyclopedia encyclopedia, INetworkDefinition net)
    {
        if (encyclopedia == null || encyclopedia.IndexLookup == null || net == null)
            return;
        int index = encyclopedia.IndexLookup.IndexOf(net);
        if (index >= 0)
        {
            if (index == encyclopedia.IndexLookup.Count - 1) encyclopedia.IndexLookup.RemoveAt(index);
            else encyclopedia.IndexLookup[index] = null;
        }
        net.LookupIndex = null;
    }

    public static void DropNetworkIndex(GameObject prefab)
    {
        if (prefab == null) return;
        NetworkIdentity identity = prefab.GetComponent<NetworkIdentity>();
        if (identity != null) DropNetworkIndex(identity);
        Unit unit = prefab.GetComponent<Unit>();
        if (unit != null && unit.definition != null)
            DropNetworkIndex(GameAccess.EncyclopediaOrNull, (INetworkDefinition)unit.definition);
    }

    public static void DropNetworkIndex(NetworkIdentity identity)
    {
        if (identity == null) return;
        NetworkManagerNuclearOption manager = GameAccess.NetworkManagerOrNull;
        if (manager != null && manager.ClientObjectManager != null)
            manager.ClientObjectManager.UnregisterPrefab(identity);
        Unit unit = identity.GetComponent<Unit>();
        if (unit != null && unit.definition != null)
            DropNetworkIndex(GameAccess.EncyclopediaOrNull, (INetworkDefinition)unit.definition);
    }

    public static void UnregisterPrefab(ClientObjectManager manager, GameObject prefab)
    {
        if (manager == null || prefab == null) return;
        NetworkIdentity netId = prefab.GetComponent<NetworkIdentity>();
        if (netId != null) manager.UnregisterPrefab(netId);
    }

    public static void UnregisterPrefab(NetworkManagerNuclearOption manager, GameObject prefab)
    {
        if (manager != null && manager.ClientObjectManager != null)
            UnregisterPrefab(manager.ClientObjectManager, prefab);
    }

    /// <summary>
    /// Prunes destroyed or material-less renderer references from <see cref="ColorableMount"/> components on cloned
    /// weapon-mount prefabs after donor meshes are stripped or replaced, removing empty components cleanly.
    /// </summary>
    public static void SanitizeColorableMounts(GameObject root)
    {
        if (root == null) return;
        ColorableMount[] mounts = root.GetComponentsInChildren<ColorableMount>(true);
        if (mounts == null || mounts.Length == 0) return;
        for (int i = 0; i < mounts.Length; i++)
        {
            ColorableMount mount = mounts[i];
            if (mount == null) continue;
            bool hasColors = CompactMountRenderers(mount, GameRefs.AircraftRefs.ColorableMountColorableRenderersRef);
            bool hasSkins = CompactMountRenderers(mount, GameRefs.AircraftRefs.ColorableMountSkinnableRenderersRef);
            if (!hasColors && !hasSkins)
                Object.DestroyImmediate(mount);
        }
    }

    private static bool CompactMountRenderers(
        ColorableMount mount,
        HarmonyLib.AccessTools.FieldRef<ColorableMount, Renderer[]> fieldRef)
    {
        if (fieldRef == null) return true;
        Renderer[] source = fieldRef(mount);
        if (source == null || source.Length == 0)
        {
            if (source == null) fieldRef(mount) = Array.Empty<Renderer>();
            return false;
        }
        int live = 0;
        for (int i = 0; i < source.Length; i++)
        {
            Renderer r = source[i];
            if (r != null && r.sharedMaterial != null) live++;
        }
        if (live == source.Length) return true;
        if (live == 0)
        {
            fieldRef(mount) = Array.Empty<Renderer>();
            return false;
        }
        var kept = new Renderer[live];
        int dst = 0;
        for (int i = 0; i < source.Length; i++)
        {
            Renderer r = source[i];
            if (r != null && r.sharedMaterial != null) kept[dst++] = r;
        }
        fieldRef(mount) = kept;
        return true;
    }

    public static void Teardown(
        ref Encyclopedia catalogue,
        ref AircraftDefinition definition,
        string jsonKey,
        ref NetworkManagerNuclearOption registeredManager)
    {
        if (catalogue != null)
        {
            UnlistFromCatalogue(catalogue, jsonKey, definition);
            catalogue.aircraftAndVehiclesCache = null;
            DropNetworkIndex(catalogue, definition);
        }

        if (definition != null)
        {
            if (!string.IsNullOrEmpty(jsonKey) && Encyclopedia.Lookup != null)
                Encyclopedia.Lookup.Remove(jsonKey);

            if (registeredManager != null && registeredManager.ClientObjectManager != null && definition.unitPrefab != null)
            {
                NetworkIdentity netId = definition.unitPrefab.GetComponent<NetworkIdentity>();
                if (netId != null) registeredManager.ClientObjectManager.UnregisterPrefab(netId);
            }

            if (definition.unitPrefab != null) Object.Destroy(definition.unitPrefab);
            if (definition.aircraftParameters != null) Object.Destroy(definition.aircraftParameters);
            Object.Destroy(definition);
            definition = null;
        }

        registeredManager = null;
        catalogue = null;
    }

    public static void DestroyBank()
    {
        if (bankRoot != null)
        {
            Object.Destroy(bankRoot);
            bankRoot = null;
        }
    }
}

/// <summary>
/// Shared internal-contact collision filter replacing per-aircraft *CollisionFilter MonoBehaviours.
/// Unsealed so SimHooks-pinned subclasses (e.g. Ch56CollisionFilter) can inherit cleanly.
/// </summary>
internal class AirframeInternalCollisionFilter : MonoBehaviour
{
    protected readonly List<Collider> scratch = new List<Collider>(32);
    private readonly List<Collider> queryScratch = new List<Collider>(32);
    [SerializeField] protected Aircraft aircraft;

    public void Configure(Aircraft owner)
    {
        if (aircraft != null) aircraft.onInitialize -= IgnoreInternalContacts;
        aircraft = owner;
        if (aircraft != null)
        {
            aircraft.onInitialize -= IgnoreInternalContacts;
            aircraft.onInitialize += IgnoreInternalContacts;
        }
        IgnoreInternalContacts();
    }

    protected virtual void Awake()
    {
        if (aircraft == null) aircraft = GetComponent<Aircraft>();
        if (aircraft != null)
        {
            aircraft.onInitialize -= IgnoreInternalContacts;
            aircraft.onInitialize += IgnoreInternalContacts;
        }
        IgnoreInternalContacts();
    }

    protected virtual void OnDestroy()
    {
        if (aircraft != null) aircraft.onInitialize -= IgnoreInternalContacts;
    }

    // Also after the weapons or the physics change: new stores bring their own colliders.
    public virtual void IgnoreInternalContacts()
    {
        CollectColliders();
        int count = scratch.Count;
        for (int i = 0; i < count; i++)
        {
            Collider a = scratch[i];
            for (int j = i + 1; j < count; j++)
                Physics.IgnoreCollision(a, scratch[j], true);
        }
    }

    protected void CollectColliders()
    {
        scratch.Clear();
        if (aircraft == null) aircraft = GetComponent<Aircraft>();
        if (aircraft == null) return;

        aircraft.GetComponentsInChildren(true, queryScratch);
        CollectUniqueColliders(queryScratch);
        if (aircraft.partLookup != null)
        {
            for (int p = 0; p < aircraft.partLookup.Count; p++)
            {
                UnitPart part = aircraft.partLookup[p];
                if (part != null)
                {
                    part.GetComponentsInChildren(true, queryScratch);
                    CollectUniqueColliders(queryScratch);
                }
            }
        }
        queryScratch.Clear();
    }

    private void CollectUniqueColliders(List<Collider> colliders)
    {
        if (colliders == null) return;
        for (int i = 0; i < colliders.Count; i++)
        {
            Collider col = colliders[i];
            if (col != null && !scratch.Contains(col))
                scratch.Add(col);
        }
    }
}

/// <summary>
/// Shared hangar availability and FactionHQ supply-matching helpers for custom airframes.
/// </summary>
internal static class HangarSupplyHelper
{
    public static T[] SetListed<T>(T[] available, T item, bool allowed)
    {
        if (available == null) return null;
        int first = Array.IndexOf(available, item);
        if (first < 0)
        {
            if (!allowed) return available;
            Array.Resize(ref available, available.Length + 1);
            available[available.Length - 1] = item;
            return available;
        }
        if (allowed && Array.LastIndexOf(available, item) == first) return available;

        var trimmed = new List<T>(available.Length);
        for (int i = 0; i < available.Length; i++)
        {
            if ((allowed && i == first) || !EqualityComparer<T>.Default.Equals(available[i], item))
                trimmed.Add(available[i]);
        }
        return trimmed.ToArray();
    }

    public static int InitialStock(bool declared, bool restricted, int primary, int fallback = 0, int limit = int.MaxValue)
    {
        if (declared || restricted) return 0;
        return System.Math.Clamp(primary > 0 ? primary : fallback, 0, limit);
    }

    public static void IncludeInHangar(
        Hangar hangar,
        AircraftDefinition definition,
        string subsystem,
        Func<AircraftDefinition[], bool> hostPredicate = null)
    {
        if (hangar == null || definition == null || hangar.availableAircraft == null) return;
        bool allowed = (string.IsNullOrEmpty(subsystem) || MissionProfile.AllowsModule(subsystem)) &&
                       (hostPredicate == null || hostPredicate(hangar.availableAircraft));
        hangar.availableAircraft = SetListed(hangar.availableAircraft, definition, allowed);
    }

    public static void MatchSupply(
        FactionHQ hq,
        AircraftDefinition aircraft,
        string subsystem,
        string referenceKey,
        string fallbackKey = null,
        int limit = int.MaxValue)
    {
        if (!string.IsNullOrEmpty(subsystem) && !MissionProfile.AllowsModule(subsystem)) return;
        if (hq == null || aircraft == null || hq.AircraftSupply == null || Encyclopedia.Lookup == null) return;

        bool Restricted(string key) => hq.restrictedAircraft != null && hq.restrictedAircraft.Contains(key);
        int Stock(string key) =>
            !string.IsNullOrEmpty(key) && !Restricted(key) &&
            Encyclopedia.Lookup.TryGetValue(key, out UnitDefinition donor) && donor != null
                ? hq.GetUnitSupply(donor)
                : 0;

        int count = InitialStock(
            hq.AircraftSupply.ContainsKey(aircraft),
            Restricted(aircraft.jsonKey),
            Stock(referenceKey),
            Stock(fallbackKey),
            limit);
        if (count > 0) hq.ModifyUnitSupply(aircraft, count);
    }
}

/// <summary>
/// Per-airframe declarative hook descriptor for O(1) jsonKey dispatch from shared vanilla Harmony patches.
/// </summary>
internal sealed class AirframeHookSpec
{
    public delegate void SelectAiLoadoutHandler(WeaponManager manager, Aircraft aircraft, Airbase airbase, ref Loadout loadout);

    public string JsonKey { get; set; }
    public string Subsystem { get; set; }
    public Func<AircraftDefinition> DefinitionProvider { get; set; }
    public Action<AeroPart> OnAeroPartInitialize { get; set; }
    public Action<Aircraft> OnComplexPhysics { get; set; }
    public Action<Aircraft> OnWeaponsSpawned { get; set; }
    public Func<UnitPart, Aircraft, bool> OnApplyLivery { get; set; }
    public bool RefreshDamageOnReport { get; set; }
    public Action<Hangar, AircraftDefinition> OnHangarInclude { get; set; }
    public Action<FactionHQ, AircraftDefinition> OnMatchSupply { get; set; }

    // Consolidated v2 shared vanilla patch hooks
    public Action<Aircraft, Vector3> OnControlsFilter { get; set; }
    public Action<Aircraft> OnPostControlsFilter { get; set; }
    public Func<ControlsFilter, Aircraft, bool> OnToggleAutoHover { get; set; }
    public bool PreventSelfGearBreak { get; set; }
    public Func<LandingGear, Aircraft, bool> OnSelfGearContact { get; set; }
    public Func<Aircraft, bool> IsSilentElectricDrive { get; set; }
    public Func<Aircraft, bool> IsSilentRunning { get; set; }
    public Func<Aircraft, float, bool> ConsumeElectricFuel { get; set; }
    public Action<StatusDisplay, Aircraft> OnStatusInitializePrefix { get; set; }
    public Action<StatusDisplay, Aircraft> OnStatusInitialize { get; set; }
    public bool SubscribeChildDamageReporters { get; set; }
    public SelectAiLoadoutHandler OnSelectAiLoadout { get; set; }
    public Func<Gun, Aircraft, bool> OnGunFireCheck { get; set; }
    public bool BypassVanillaFilterInputs { get; set; }
    public Action<LoadoutSelector, Aircraft, Transform, List<WeaponSelector>> OnAssignLoadoutMenu { get; set; }
    public Action<WeaponSelector, Aircraft> OnWeaponDropdownChanged { get; set; }
    public Action<Turbojet> OnTurbojetFixedUpdate { get; set; }
}

/// <summary>
/// O(1) jsonKey dispatch table and livery-key resolver so airframes share single-dispatch vanilla hooks
/// instead of duplicating per-aircraft [HarmonyPatch] classes.
/// </summary>
internal static class AirframeHookRegistry
{
    private sealed class DefRefComparer : IEqualityComparer<AircraftDefinition>
    {
        public static readonly DefRefComparer Instance = new DefRefComparer();
        public bool Equals(AircraftDefinition x, AircraftDefinition y) => ReferenceEquals(x, y);
        public int GetHashCode(AircraftDefinition obj) => obj != null ? RuntimeHelpers.GetHashCode(obj) : 0;
    }

    private const int MaxCachedDefs = 256;
    private static readonly Dictionary<string, AirframeHookSpec> byKey = new Dictionary<string, AirframeHookSpec>(StringComparer.Ordinal);
    private static readonly Dictionary<AircraftDefinition, AirframeHookSpec> byDef = new Dictionary<AircraftDefinition, AirframeHookSpec>(32, DefRefComparer.Instance);
    private static readonly Dictionary<string, bool> allowedBySubsystem = new Dictionary<string, bool>(16, StringComparer.Ordinal);
    private static readonly List<AirframeHookSpec> ordered = new List<AirframeHookSpec>(16);
    private static readonly HashSet<string> everRegistered = new HashSet<string>(StringComparer.Ordinal);

    static AirframeHookRegistry()
    {
        MissionProfile.Changed += () => allowedBySubsystem.Clear();
    }

    public static IReadOnlyList<AirframeHookSpec> Specs => ordered;

    public static void Register(AirframeHookSpec spec)
    {
        if (spec == null || string.IsNullOrEmpty(spec.JsonKey)) return;
        if (byKey.TryGetValue(spec.JsonKey, out AirframeHookSpec existing))
            ordered.Remove(existing);
        byKey[spec.JsonKey] = spec;
        everRegistered.Add(spec.JsonKey);
        byDef.Clear();
        ordered.Add(spec);
    }

    /// <summary>One of the mod's aircraft while its code is switched off for this mission: still in the encyclopedia, but not to be offered.</summary>
    public static bool IsSwitchedOff(string jsonKey) =>
        jsonKey != null && everRegistered.Contains(jsonKey) && !byKey.ContainsKey(jsonKey);

    public static void Unregister(string jsonKey)
    {
        if (string.IsNullOrEmpty(jsonKey)) return;
        if (byKey.TryGetValue(jsonKey, out AirframeHookSpec existing))
        {
            byKey.Remove(jsonKey);
            byDef.Clear();
            ordered.Remove(existing);
        }
    }

    public static void Clear()
    {
        byKey.Clear();
        byDef.Clear();
        allowedBySubsystem.Clear();
        ordered.Clear();
    }

    public static bool TryGet(Aircraft aircraft, out AirframeHookSpec spec, bool checkSubsystem = true)
    {
        spec = null;
        if (ordered.Count == 0 || aircraft == null) return false;
        AircraftDefinition def = aircraft.definition;
        if (def == null) return false;
        if (!byDef.TryGetValue(def, out AirframeHookSpec found))
        {
            string key = def.jsonKey;
            found = !string.IsNullOrEmpty(key) && byKey.TryGetValue(key, out AirframeHookSpec byName) ? byName : null;
            if (byDef.Count < MaxCachedDefs) byDef[def] = found;
        }
        if (found == null) return false;
        if (checkSubsystem && !string.IsNullOrEmpty(found.Subsystem))
        {
            if (!allowedBySubsystem.TryGetValue(found.Subsystem, out bool allowed))
            {
                allowed = MissionProfile.AllowsModule(found.Subsystem);
                allowedBySubsystem[found.Subsystem] = allowed;
            }
            if (!allowed) return false;
        }
        spec = found;
        return true;
    }

    public static bool TryGet(Unit unit, out Aircraft aircraft, out AirframeHookSpec spec, bool checkSubsystem = true)
    {
        aircraft = unit as Aircraft;
        if (aircraft != null) return TryGet(aircraft, out spec, checkSubsystem);
        spec = null;
        return false;
    }

    public static bool CheckSilentRunning(Aircraft aircraft, AirframeHookSpec spec)
    {
        if (aircraft == null || spec == null) return false;
        Func<Aircraft, bool> fn = spec.IsSilentRunning ?? spec.IsSilentElectricDrive;
        return fn != null && fn(aircraft);
    }

    public static bool CheckConsumeElectricFuel(Aircraft aircraft, float fuelDrawn, AirframeHookSpec spec)
    {
        if (aircraft == null || spec == null) return false;
        if (spec.ConsumeElectricFuel != null)
            return spec.ConsumeElectricFuel(aircraft, fuelDrawn);
        return fuelDrawn <= 0f && spec.IsSilentElectricDrive != null && spec.IsSilentElectricDrive(aircraft);
    }

    public static bool IsSelfGearContact(LandingGear gear, Aircraft aircraft)
    {
        if (gear == null || aircraft == null) return false;
        Collider contact = gear.contactCollider;
        if (contact == null) return false;
        Rigidbody body = contact.attachedRigidbody;
        if (body == null) return false;
        UnitPart part = body.GetComponentInParent<UnitPart>();
        return part != null && part.parentUnit == aircraft && !part.IsDetached();
    }

    public static void SubscribeChildDamageReporters(StatusDisplay display, Aircraft aircraft)
    {
        if (display == null || aircraft == null || aircraft.partLookup == null || display.damageReporters == null)
            return;
        for (int i = 0; i < aircraft.partLookup.Count; i++)
        {
            UnitPart part = aircraft.partLookup[i];
            if (part == null) continue;
            IReportDamage[] reporters = part.GetComponentsInChildren<IReportDamage>(true);
            for (int r = 0; r < reporters.Length; r++)
            {
                IReportDamage reporter = reporters[r];
                if (!(reporter is Component component) || component == null) continue;
                if (component.GetComponentInParent<UnitPart>(true) != part || display.damageReporters.Contains(reporter))
                    continue;
                reporter.onReportDamage += display.StatusDisplay_OnReportDamage;
                display.damageReporters.Add(reporter);
            }
        }
    }

    public static void IncludeAllInHangar(Hangar hangar)
    {
        if (hangar == null) return;
        for (int i = 0; i < ordered.Count; i++)
        {
            AirframeHookSpec spec = ordered[i];
            if (spec.OnHangarInclude == null) continue;
            AircraftDefinition def = spec.DefinitionProvider != null ? spec.DefinitionProvider() : null;
            if (def == null) continue;
            if (!string.IsNullOrEmpty(spec.Subsystem) && !MissionProfile.AllowsModule(spec.Subsystem))
            {
                if (hangar.availableAircraft != null)
                    hangar.availableAircraft = HangarSupplyHelper.SetListed(hangar.availableAircraft, def, false);
                continue;
            }
            spec.OnHangarInclude(hangar, def);
        }
    }

    public static void MatchAllSupply(FactionHQ hq)
    {
        if (hq == null) return;
        for (int i = 0; i < ordered.Count; i++)
        {
            AirframeHookSpec spec = ordered[i];
            if (spec.OnMatchSupply == null) continue;
            if (!string.IsNullOrEmpty(spec.Subsystem) && !MissionProfile.AllowsModule(spec.Subsystem)) continue;
            AircraftDefinition def = spec.DefinitionProvider != null ? spec.DefinitionProvider() : null;
            if (def != null) spec.OnMatchSupply(hq, def);
        }
    }

    public static string ResolveLiveryName(Aircraft aircraft, LiveryKey key, string[] fallbackNames = null)
    {
        if (key.Type == LiveryKey.KeyType.Builtin)
        {
            if (aircraft != null && aircraft.definition != null && aircraft.definition.aircraftParameters != null)
            {
                List<AircraftParameters.Livery> list = aircraft.definition.aircraftParameters.liveries;
                if (list != null && key.Index >= 0 && key.Index < list.Count && !string.IsNullOrEmpty(list[key.Index].name))
                    return list[key.Index].name;
            }
            if (fallbackNames != null && key.Index >= 0 && key.Index < fallbackNames.Length)
                return fallbackNames[key.Index];
        }
        else if (key.Type == LiveryKey.KeyType.AppData && !string.IsNullOrEmpty(key.AppDataName))
        {
            return key.AppDataName;
        }
        return null;
    }
}
