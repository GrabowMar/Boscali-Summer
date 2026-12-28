using System;
using System.Collections.Generic;
using System.Reflection;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using UnityEngine;
using BoscaliSummer.Core.Ai.Flight.Control;
using BoscaliSummer.Core.Ai.Flight.Game;
using BoscaliSummer.Core.Ai.Flight.Ground;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Wing.Domain;

namespace BoscaliSummer.Features.Wing.Runtime;

/// <summary>
/// Money and airframe stock for called wingmen: quotes and charges the player, refunds failed launches, and pays the price
/// back when the aircraft comes home.
/// </summary>
internal static class WingLedger
{
    private static readonly Dictionary<PersistentID, Charge> paid = new Dictionary<PersistentID, Charge>();

    public static float Charged { get; private set; }
    public static float Refunded { get; private set; }

    internal sealed class Charge
    {
        public CallQuote Quote;
        public FactionHQ Hq;
        public AircraftDefinition Definition;
        public Player Payer;
        public readonly LaunchCancellation Cancellation = new LaunchCancellation();
        public bool ViaHangar;
        public bool Sandbox;
    }

    public static void Reset()
    {
        paid.Clear();
        Charged = Refunded = 0f;
    }

    public static CallQuote Quote(AircraftDefinition definition, FactionHQ hq, bool viaHangar, bool sandbox, float price = -1f)
    {
        GameManager.GetLocalPlayer(out Player player);
        return CallCost.Quote((price >= 0f ? price : definition != null ? definition.value : 0f), player != null ? player.Allocation : 0f,
            hq != null && definition != null ? hq.GetUnitSupply(definition) : 0, sandbox, viaHangar);
    }

    public static Charge Take(CallQuote quote, FactionHQ hq, AircraftDefinition definition, bool viaHangar, bool sandbox = false)
    {
        var charge = new Charge { Quote = quote, Hq = hq, Definition = definition, ViaHangar = viaHangar, Sandbox = sandbox };
        if (quote.Charge > 0f && GameManager.GetLocalPlayer(out Player player) && player != null)
        {
            player.AddAllocation(-quote.Charge);
            charge.Payer = player;
            Charged += quote.Charge;
        }
        if (quote.TakeStock && hq != null) hq.ModifyUnitSupply(definition, -1);
        return charge;
    }

    public static LaunchAirframe StateOf(Charge charge, Aircraft aircraft)
    {
        if (ReferenceEquals(aircraft, null)) return LaunchAirframe.Missing;
        if (aircraft == null) return LaunchAirframe.Lost;
        if (charge.Hq == null || aircraft.NetworkHQ != charge.Hq || aircraft.definition != charge.Definition ||
            !aircraft.IsServer || aircraft.Player != null) return LaunchAirframe.Transferred;
        if (aircraft.unitState == Unit.UnitState.Returned) return LaunchAirframe.Returned;
        if (aircraft.disabled || aircraft.HasEjected()) return LaunchAirframe.Lost;
        Pilot p = AircraftReadout.PrimaryPilot(aircraft);
        return !aircraft.LocalSim || WingService.Instance?.IsMember(aircraft) == true ||
            (p != null && (p.playerControlled || (p.playerState != null && ReferenceEquals(p.currentState, p.playerState))))
            ? LaunchAirframe.Transferred : LaunchAirframe.Owned;
    }

    public static void Refund(Charge charge, Aircraft aircraft, bool mayStillSpawn)
    {
        if (!GameAccess.IsServer()) return;
        LaunchAirframe state = StateOf(charge, aircraft);
        RefundPlan plan = charge.Cancellation.Cancel(state, mayStillSpawn, !charge.Sandbox && (charge.ViaHangar || charge.Quote.TakeStock));
        ApplyRefund(charge, aircraft, plan);
    }

    public static void LateDelivery(Charge charge, Aircraft aircraft)
    {
        if (!GameAccess.IsServer()) return;
        ApplyRefund(charge, aircraft, charge.Cancellation.ArrivedAfterCancellation(StateOf(charge, aircraft)));
    }

    internal static void HangarClosed(Charge charge)
    {
        if (charge != null && GameAccess.IsServer()) ApplyRefund(charge, null, charge.Cancellation.ClosedWithoutDelivery());
    }

    private static void ApplyRefund(Charge charge, Aircraft aircraft, RefundPlan plan)
    {
        if (plan.Allocation) RefundAllocation(charge);
        if (plan.StockByHand != 0 && charge.Hq != null) charge.Hq.ModifyUnitSupply(charge.Definition, plan.StockByHand);
        if (!plan.ReturnAircraft) return;
        MarkSandbox(aircraft, charge);
        aircraft.ReturnToInventory();
    }

    private static void RefundAllocation(Charge charge)
    {
        if (charge.Payer == null || !charge.Payer.IsServer) return;
        charge.Payer.AddAllocation(charge.Quote.Charge);
        charge.Payer = null;
        Refunded += charge.Quote.Charge;
    }

    public static void Joined(Aircraft aircraft, Charge charge)
    {
        if (aircraft != null && charge.Payer != null) paid[aircraft.persistentID] = charge;
        MarkSandbox(aircraft, charge);
    }

    public static void MarkSandbox(Aircraft aircraft, Charge charge)
    {
        if (charge.Sandbox && aircraft != null && aircraft.NetworkHQ == charge.Hq && aircraft.definition == charge.Definition)
            SandboxAirframe.Mark(aircraft);
    }

    public static void Returned(Aircraft aircraft)
    {
        if (aircraft == null) return;
        if (!paid.TryGetValue(aircraft.persistentID, out Charge charge)) return;
        paid.Remove(aircraft.persistentID);
        RefundAllocation(charge);
        WingLog.Logger?.LogInfo($"[Economy] {aircraft.definition.unitName} home: {CallCost.Money(charge.Quote.Charge)} back");
    }

    public static void Forget(PersistentID id) => paid.Remove(id);
}

/// <summary>
/// Reads which weapons fit each pylon of an aircraft type, builds loadouts from store keys, and strips stores the airbase,
/// rank, warhead stock or mission rules forbid.
/// </summary>
internal static class WingLoadoutCatalog
{
    private sealed class MountInfo
    {
        public WeaponMount Mount;
        public string Key, Label, AssetName;
        public float AntiAir, AntiSurface, AntiMissile, MaxRange, Mass;
        public int Ammo;
        public bool Cargo, Disabled, EventContent, Nuclear, Strategic, Jammer, Bomb, Gun;
        public bool Armed => AntiAir > 0f || AntiSurface > 0f || AntiMissile > 0f;
    }

    internal readonly struct StoreOption
    {
        public readonly string Key, Label, AssetName;
        public readonly int Ammo;
        public readonly float Mass, AntiAir, AntiSurface;
        public readonly bool Cargo, Known, Disabled, EventContent, Nuclear, Strategic;
        public readonly StoreKind Kind;

        public StoreOption(string key, string label, int ammo, float mass, float antiAir, float antiSurface, bool cargo,
            bool known = true, bool eventContent = false, bool nuclear = false, bool strategic = false,
            StoreKind kind = StoreKind.None, string assetName = null, bool disabled = false)
        {
            Key = key; Label = label; Ammo = ammo; Mass = mass; AntiAir = antiAir; AntiSurface = antiSurface;
            Cargo = cargo; Known = known; EventContent = eventContent; Nuclear = nuclear; Strategic = strategic;
            Kind = kind; AssetName = assetName; Disabled = disabled;
        }

        public bool IsEmpty => string.IsNullOrEmpty(Key);
        public StoreFacts Facts => new StoreFacts { Known = Known && !IsEmpty, Kind = Kind, Mass = Mass, Ammo = Ammo };
    }

    private sealed class Profile
    {
        public HardpointSet[] Sets;
        public StationLayout Layout;
        public List<MountInfo>[] Options;
        public bool HasRoleData, HasCargo;
    }

    private static readonly Dictionary<AircraftDefinition, Profile> profiles = new Dictionary<AircraftDefinition, Profile>();
    private static readonly Loadout scratchLoadout = new Loadout(new List<Loadout.Mount>());
    private static readonly bool StationIsComponent = typeof(Component).IsAssignableFrom(typeof(WeaponStation));
    private static readonly List<WeaponStation> stationScratch = new List<WeaponStation>();
    private static readonly Dictionary<Type, Func<object, object>[]> memberCache = new Dictionary<Type, Func<object, object>[]>();
    private static bool roleDataSeen, blindProfilesLogged, probeFailed;
    private const string AssetNameKeyPrefix = "@asset:";

    public static void Reset()
    {
        profiles.Clear();
        blindProfilesLogged = false;
    }

    public static int PylonCount(AircraftDefinition definition) => ProfileOf(definition)?.Sets?.Length ?? 0;

    public static void OptionsFor(AircraftDefinition definition, int index, List<StoreOption> into)
    {
        if (into == null) return;
        into.Clear();
        into.Add(new StoreOption(null, "EMPTY", 0, 0f, 0f, 0f, false));
        Profile profile = ProfileOf(definition);
        if (profile?.Options == null || index < 0 || index >= profile.Options.Length) return;
        List<MountInfo> options = profile.Options[index];
        if (options == null) return;
        for (int i = 0; i < options.Count; i++)
            if (!options[i].Disabled && !options[i].EventContent) into.Add(Project(options[i]));
    }

    public static void StoresFor(AircraftDefinition definition, int set, List<StoreOption> into)
    {
        into.Clear();
        Profile profile = ProfileOf(definition);
        if (profile?.Options == null || set < 0 || set >= profile.Options.Length || profile.Options[set] == null) return;
        foreach (MountInfo info in profile.Options[set]) into.Add(Project(info));
    }

    public static StationLayout Layout(AircraftDefinition definition) => ProfileOf(definition)?.Layout;

    public static MissionFacts Mission(int rank)
    {
        MissionManager m = NetworkSceneSingleton<MissionManager>.i;
        return new MissionFacts
        {
            EventContent = MissionManager.AllowEventContent, TacticalOpen = MissionManager.AllowTactical(),
            StrategicOpen = MissionManager.AllowStrategic(), TacticalMinRank = m != null ? m.tacticalMinRank : 0f,
            StrategicMinRank = m != null ? m.strategicMinRank : 0f, Rank = rank,
        };
    }

    public static MountFacts FactsOf(in StoreOption o, FactionHQ hq) => new MountFacts
    {
        Known = o.Known && !o.IsEmpty, OnStation = o.Known, Disabled = o.Disabled, EventContent = o.EventContent,
        Restricted = hq != null && hq.restrictedWeapons != null && o.AssetName != null && hq.restrictedWeapons.Contains(o.AssetName),
        Nuclear = o.Nuclear, Strategic = o.Strategic,
    };

    public static void StandardKeys(AircraftDefinition definition, List<string> into) => KeysOf(GameStartLoadout(definition), into);

    public static void KeysOf(Loadout loadout, List<string> into)
    {
        into.Clear();
        if (loadout == null) return;
        foreach (Loadout.Mount m in loadout.mounts) into.Add(StoreKey(m.WeaponMount));
    }

    public static StoreOption StoreOn(AircraftDefinition definition, int index, string key)
    {
        var empty = new StoreOption(null, "EMPTY", 0, 0f, 0f, 0f, false);
        if (string.IsNullOrEmpty(key)) return empty;
        MountInfo info = Lookup(ProfileOf(definition), index, key);
        return info != null ? Project(info) : new StoreOption(key, "UNKNOWN STORE", 0, 0f, 0f, 0f, false, known: false);
    }

    private static StoreOption Project(MountInfo info) =>
        new StoreOption(info.Key, info.Label, info.Ammo, info.Mass, info.AntiAir, info.AntiSurface, info.Cargo, true, info.EventContent,
            info.Nuclear, info.Strategic, KindOf(info), info.AssetName, info.Disabled);

    private static StoreKind KindOf(MountInfo i) =>
        LoadoutSummary.KindOf(i.Cargo, i.Jammer, i.Gun, i.Bomb, i.AntiAir, i.AntiSurface, i.AntiMissile);

    private static MountInfo Lookup(Profile profile, int index, string key)
    {
        if (profile?.Options == null || index < 0 || index >= profile.Options.Length) return null;
        List<MountInfo> options = profile.Options[index];
        if (options == null) return null;
        for (int i = 0; i < options.Count; i++) if (options[i].Key == key) return options[i];
        // A saved template may reference a retired key. Accept its replacement only on compatible stations.
        if (!string.IsNullOrEmpty(key) && Encyclopedia.WeaponLookup != null &&
            Encyclopedia.WeaponLookup.TryGetValue(key, out WeaponMount replacement) && replacement != null)
            for (int i = 0; i < options.Count; i++) if (options[i].Mount == replacement) return options[i];
        return null;
    }

    public static Loadout BuildFromKeys(AircraftDefinition definition, IReadOnlyList<string> keys)
    {
        Profile profile = ProfileOf(definition);
        if (profile?.Sets == null || profile.Sets.Length == 0) return null;
        var mounts = new List<Loadout.Mount>(profile.Sets.Length);
        bool anyUnknown = false;
        for (int i = 0; i < profile.Sets.Length; i++)
        {
            string key = keys != null && i < keys.Count ? keys[i] : null;
            if (string.IsNullOrEmpty(key)) { mounts.Add(Loadout.Mount.Empty); continue; }
            MountInfo pick = Lookup(profile, i, key);
            if (pick == null) anyUnknown = true;
            // shortcut: a template holds store keys only, so a cargo store launches with an empty hold (0.35 CargoLoad), except
            // the C-75 hold booked with the SKYWELL pallet; keep the carried units in the template if wingmen should fly cargo.
            UnitDefinition pallet = pick != null && pick.Key == AircraftCapabilityState.Skywell.HoldTemplateKey
                ? AircraftCapabilityState.Skywell.Pallet(definition) : null;
            mounts.Add(pallet != null ? new Loadout.Mount(pick.Mount, new CargoLoad(new List<UnitDefinition> { pallet }))
                : Loadout.Mount.FromWeaponMountSafe(pick?.Mount));
        }
        int blocked = ClearBlockedMounts(definition, profile, mounts);
        if (anyUnknown)
            WingLog.Verbose("[Loadout] the saved loadout for " + SafeName(definition) + " names stores this build does not have; those pylons launch empty.");
        if (blocked > 0)
            WingLog.Logger?.LogWarning("[Loadout] removed " + blocked + " blocked " + (blocked == 1 ? "store" : "stores") + " from " + SafeName(definition) + " before spawning.");
        return new Loadout(mounts);
    }

    private static int ClearBlockedMounts(AircraftDefinition definition, Profile profile, List<Loadout.Mount> mounts)
    {
        if (profile?.Sets == null || mounts == null) return 0;
        var loadout = new Loadout(mounts);
        int removed = 0;
        bool changed;
        do
        {
            changed = false;
            for (int i = 0; i < profile.Sets.Length && i < mounts.Count; i++)
            {
                if (mounts[i].MountType == MountType.Empty) continue;
                HardpointSet set = profile.Sets[i];
                if (set == null) continue;
                bool blocked;
                try { blocked = set.BlockedByOtherHardpoint(loadout); }
                catch (Exception e)
                {
                    blocked = true;
                    Fail("validating " + SafeName(definition) + " pylon " + (i + 1) + " failed: " + e.Message);
                }
                if (!blocked) continue;
                mounts[i] = Loadout.Mount.Empty; removed++; changed = true;
            }
        }
        while (changed);
        return removed;
    }

    public static Loadout FillScratch(AircraftDefinition definition, IReadOnlyList<string> keys)
    {
        Profile profile = ProfileOf(definition);
        if (profile?.Sets == null || profile.Sets.Length == 0) return null;
        scratchLoadout.mounts.Clear();
        for (int i = 0; i < profile.Sets.Length; i++)
        {
            string key = keys != null && i < keys.Count ? keys[i] : null;
            scratchLoadout.mounts.Add(Loadout.Mount.FromWeaponMountSafe(string.IsNullOrEmpty(key) ? null : Lookup(profile, i, key)?.Mount));
        }
        return scratchLoadout;
    }

    public static int Vet(Loadout loadout, AircraftDefinition definition, Airbase field, FactionHQ hq)
    {
        Aircraft template = definition != null && definition.unitPrefab != null ? definition.unitPrefab.GetComponent<Aircraft>() : null;
        WeaponManager manager = template != null ? template.weaponManager : null;
        if (loadout == null || manager == null || manager.hardpointSets == null) return 0;
        GameManager.GetLocalPlayer(out Player player);
        int warheads = field != null ? field.GetWarheads() : int.MaxValue;
        int stripped = 0;
        for (int i = 0; i < loadout.mounts.Count && i < manager.hardpointSets.Length; i++)
        {
            WeaponMount mount = loadout.mounts[i].WeaponMount;
            HardpointSet set = manager.hardpointSets[i];
            if (mount == null || set == null) continue;
            int need = mount.info != null && mount.info.nuclear ? (set.hardpoints != null ? set.hardpoints.Count : 0) * mount.ammo : 0;
            if (WeaponChecker.MountAllowedHQ(mount, hq) && WeaponChecker.MountAllowedAirbase(mount, field)
                && WeaponChecker.MountAllowedHardpoint(mount, set) && WeaponChecker.MountAllowedConflict(set, loadout)
                && WeaponChecker.MountAllowedNuclear(mount, set, field, player, hq) && need <= warheads)
            {
                warheads -= need;
                continue;
            }
            loadout.mounts[i] = Loadout.Mount.Empty;
            stripped++;
        }
        if (stripped > 0)
            WingLog.Verbose("[Loadout] " + SafeName(definition) + ": " + stripped + " pylon(s) launch empty (not allowed here)");
        return stripped;
    }

    public static Loadout Build(AircraftDefinition definition, string fit)
    {
        if (fit == null) return null;
        if (fit == CallSpec.YourLoadout) return ClonePlayerDefault(definition);
        LoadoutTemplateRecord template = WingLoadoutTemplates.ById(fit);
        return template != null ? GuardNativeFallback(definition, BuildFromKeys(definition, template.MountKeys)) : null;
    }

    internal static Loadout ClonePlayerDefault(AircraftDefinition definition)
    {
        if (definition == null) return null;
        if (GameManager.aircraftCustomization != null &&
            GameManager.aircraftCustomization.TryGetValue(definition, out AircraftCustomization custom) &&
            custom?.loadout != null && custom.loadout.mounts.Count > 0)
            return CloneLoadout(custom.loadout);
        return CloneLoadout(GameStartLoadout(definition));
    }

    private static Loadout GuardNativeFallback(AircraftDefinition definition, Loadout loadout) =>
        loadout != null && loadout.mounts.Count > 0 ? loadout : EmptyStations(definition) ?? loadout;

    private static Loadout EmptyStations(AircraftDefinition definition)
    {
        int count = PylonCount(definition);
        if (count <= 0) return null;
        var mounts = new List<Loadout.Mount>(count);
        for (int i = 0; i < count; i++) mounts.Add(Loadout.Mount.Empty);
        return new Loadout(mounts);
    }

    // 0.34 spawned players with loadouts[1]; 0.35 names that loadout DefaultPlayerLoadout.
    private static Loadout GameStartLoadout(AircraftDefinition definition) =>
        definition != null && definition.aircraftParameters != null ? definition.aircraftParameters.DefaultPlayerLoadout : null;

    private static Loadout CloneLoadout(Loadout source) => source?.Clone();

    private static Profile ProfileOf(AircraftDefinition definition)
    {
        if (definition == null) return null;
        if (profiles.TryGetValue(definition, out Profile cached)) return cached;
        Profile profile = null;
        try { profile = BuildProfile(definition); }
        catch (Exception e) { Fail("reading " + SafeName(definition) + "'s hardpoints failed: " + e.Message); }
        profiles[definition] = profile;
        return profile;
    }

    private static Profile BuildProfile(AircraftDefinition definition)
    {
        HardpointSet[] sets = HardpointSetsOf(definition);
        if (sets == null || sets.Length == 0) return null;
        var profile = new Profile { Sets = sets, Options = new List<MountInfo>[sets.Length], Layout = LayoutOf(sets) };
        for (int i = 0; i < sets.Length; i++)
        {
            var options = new List<MountInfo>();
            profile.Options[i] = options;
            HardpointSet set = sets[i];
            List<WeaponMount> available = set != null ? set.weaponOptions : null;
            if (available == null) continue;
            for (int j = 0; j < available.Count; j++)
            {
                WeaponMount mount = available[j];
                if (mount == null) continue;
                MountInfo info;
                try { info = Describe(mount); }
                catch (Exception e)
                {
                    WingLog.Logger?.LogWarning("[Loadout] skipped unreadable store " + NameOf(mount) + " on " + SafeName(definition) + ": " + e.Message);
                    continue;
                }
                info.Disabled = !mount.IsAllowed(true);
                info.EventContent = !info.Disabled && !mount.IsAllowed(false);
                if (string.IsNullOrEmpty(info.Key))
                {
                    WingLog.Logger?.LogWarning("[Loadout] skipped store with no persistent identity on " + SafeName(definition) + ": " + NameOf(mount));
                    continue;
                }
                options.Add(info);
                // A carrier's hold can also be booked with the SKYWELL pallet aboard.
                UnitDefinition pallet = info.Cargo && mount.prefab != null && mount.prefab.GetComponent<UnitCargo>() != null
                    ? AircraftCapabilityState.Skywell.Pallet(definition) : null;
                if (pallet != null)
                    options.Add(new MountInfo
                    {
                        Mount = mount, Key = AircraftCapabilityState.Skywell.HoldTemplateKey, Label = pallet.unitName + " (hold)",
                        Mass = info.Mass + pallet.mass, Cargo = true, AssetName = info.AssetName, Disabled = info.Disabled, EventContent = info.EventContent,
                    });
                if (info.Armed) { profile.HasRoleData = true; roleDataSeen = true; }
                if (info.Cargo) profile.HasCargo = true;
            }
        }
        if (!profile.HasRoleData && !profile.HasCargo) NoteBlindProfile(definition);
        return profile;
    }

    private static StationLayout LayoutOf(HardpointSet[] sets)
    {
        int n = sets.Length;
        var names = new string[n]; var withPrev = new bool[n]; var pylons = new int[n]; var precludes = new int[n][];
        for (int i = 0; i < n; i++)
        {
            HardpointSet set = sets[i];
            names[i] = set != null ? set.name : null;
            withPrev[i] = set != null && set.SymmetryWithPrev;
            pylons[i] = set != null && set.hardpoints != null ? set.hardpoints.Count : 0;
            List<byte> p = set != null ? set.precludingHardpointSets : null;
            precludes[i] = new int[p != null ? p.Count : 0];
            for (int j = 0; j < precludes[i].Length; j++) precludes[i][j] = p[j];
        }
        return new StationLayout(names, withPrev, pylons, precludes);
    }

    private static void NoteBlindProfile(AircraftDefinition definition)
    {
        if (roleDataSeen || blindProfilesLogged) return;
        blindProfilesLogged = true;
        WingLog.Verbose("[Loadout] no stock weapon-role data could be read from " + SafeName(definition) + "'s hardpoints; that airframe offers the standard fit only.");
    }

    private static HardpointSet[] HardpointSetsOf(AircraftDefinition definition)
    {
        GameObject prefab = definition.unitPrefab;
        if (prefab == null) return null;
        Component[] managers = prefab.GetComponentsInChildren(typeof(WeaponManager), true);
        if (managers == null) return null;
        for (int i = 0; i < managers.Length; i++)
            if (managers[i] is WeaponManager manager && manager.hardpointSets != null) return manager.hardpointSets;
        return null;
    }

    private static MountInfo Describe(WeaponMount mount)
    {
        var info = new MountInfo
        {
            Mount = mount, Key = StoreKey(mount), Label = NameOf(mount), Ammo = mount.ammo, Mass = mount.mass,
            Cargo = mount.Cargo || mount.Troops, AssetName = mount.name,
        };
        if (mount.info != null) { info.Nuclear = mount.info.nuclear; info.Strategic = mount.info.strategic; }
        WeaponInfo direct = mount.info;
        if (direct != null) Absorb(info, direct);
        List<WeaponStation> stations = StationsOf(mount);
        for (int i = 0; i < stations.Count; i++)
        {
            WeaponStation station = stations[i];
            if (station == null) continue;
            if (station.Cargo) { info.Cargo = true; continue; }
            WeaponInfo weapon = station.WeaponInfo;
            if (weapon != null) Absorb(info, weapon);
        }
        return info;
    }

    private static void Absorb(MountInfo info, WeaponInfo weapon)
    {
        RoleIdentity role = weapon.effectiveness;
        info.AntiAir = Mathf.Max(info.AntiAir, role.antiAir);
        info.AntiSurface = Mathf.Max(info.AntiSurface, role.antiSurface);
        info.AntiMissile = Mathf.Max(info.AntiMissile, role.antiMissile);
        info.MaxRange = Mathf.Max(info.MaxRange, weapon.targetRequirements.maxRange);
        if (weapon.cargo || weapon.troops) info.Cargo = true;
        if (weapon.jammer) info.Jammer = true;
        if (weapon.bomb || weapon.glideBomb) info.Bomb = true;
        if (weapon.gun) info.Gun = true;
    }

    private static List<WeaponStation> StationsOf(WeaponMount mount)
    {
        stationScratch.Clear();
        object boxed = mount;
        if (StationIsComponent && boxed is Component component && component != null)
        {
            Component[] found = component.GetComponentsInChildren(typeof(WeaponStation), true);
            if (found != null)
                for (int i = 0; i < found.Length; i++)
                    if ((object)found[i] is WeaponStation station) stationScratch.Add(station);
        }
        if (stationScratch.Count == 0) ReflectStations(boxed, stationScratch);
        return stationScratch;
    }

    private static void ReflectStations(object mount, List<WeaponStation> into)
    {
        if (mount == null) return;
        Type type = mount.GetType();
        if (!memberCache.TryGetValue(type, out Func<object, object>[] getters))
        {
            var found = new List<Func<object, object>>();
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            foreach (FieldInfo field in type.GetFields(flags))
            {
                if (!Interesting(field.FieldType)) continue;
                Func<object, object> getter = CompileGetter(type, field);
                if (getter != null) found.Add(getter);
            }
            foreach (PropertyInfo prop in type.GetProperties(flags))
            {
                if (prop.GetIndexParameters().Length != 0 || !prop.CanRead || !Interesting(prop.PropertyType)) continue;
                Func<object, object> getter = CompileGetter(type, prop);
                if (getter != null) found.Add(getter);
            }
            getters = found.ToArray();
            memberCache[type] = getters;
        }
        for (int i = 0; i < getters.Length; i++)
        {
            object value = null;
            try { value = getters[i](mount); }
            catch (Exception e) { ModLog.WarnOnce("WingLoadoutCatalog.ReflectStation", e); }
            if (value is WeaponStation station) into.Add(station);
            else if (value is IEnumerable<WeaponStation> many)
                foreach (WeaponStation each in many) if (each != null) into.Add(each);
        }
    }

    private static Func<object, object> CompileGetter(Type ownerType, MemberInfo member)
    {
        try
        {
            var param = System.Linq.Expressions.Expression.Parameter(typeof(object), "m");
            System.Linq.Expressions.Expression typed = ownerType.IsValueType
                ? System.Linq.Expressions.Expression.Unbox(param, ownerType)
                : System.Linq.Expressions.Expression.Convert(param, ownerType);
            System.Linq.Expressions.Expression access = member is FieldInfo f
                ? System.Linq.Expressions.Expression.Field(typed, f)
                : System.Linq.Expressions.Expression.Property(typed, (PropertyInfo)member);
            return System.Linq.Expressions.Expression.Lambda<Func<object, object>>(
                System.Linq.Expressions.Expression.Convert(access, typeof(object)), param).Compile();
        }
        catch (Exception e)
        {
            ModLog.WarnOnce("WingLoadoutCatalog.CompileGetter:" + ownerType.Name + "." + member.Name, e);
            return null;
        }
    }

    private static bool Interesting(Type type) =>
        typeof(WeaponStation).IsAssignableFrom(type) || typeof(IEnumerable<WeaponStation>).IsAssignableFrom(type);

    private static void Fail(string reason)
    {
        if (!probeFailed)
        {
            probeFailed = true;
            WingLog.Logger?.LogWarning("Loadout presets unavailable (" + reason + "). Requisitions will use each airframe's standard fit.");
            return;
        }
        if (WingSettings.Instance != null && WingSettings.Instance.VerboseLogging.Value)
            WingLog.Logger?.LogWarning("[Loadout] " + reason);
    }

    private static string NameOf(WeaponMount mount)
    {
        string name = mount.mountName;
        if (string.IsNullOrEmpty(name)) name = mount.name;
        return string.IsNullOrEmpty(name) ? "STORE" : name;
    }

    private static string StoreKey(WeaponMount mount)
    {
        if (mount == null) return null;
        if (!string.IsNullOrEmpty(mount.jsonKey)) return mount.jsonKey;
        string assetName = mount.name;
        if (string.IsNullOrEmpty(assetName)) assetName = mount.mountName;
        return string.IsNullOrEmpty(assetName) ? null : AssetNameKeyPrefix + assetName;
    }

    private static string SafeName(AircraftDefinition definition) =>
        definition != null && !string.IsNullOrEmpty(definition.unitName) ? definition.unitName : "airframe";
}

/// <summary>
/// The player's saved custom weapon fit and livery per aircraft type for called wingmen, kept in the config file and read
/// when the wingman spawns.
/// </summary>
internal static class WingLoadoutTemplates
{
    private const string CustomName = "CUSTOM";
    private static readonly List<LoadoutTemplateRecord> records = new List<LoadoutTemplateRecord>();
    private static readonly List<(LiveryKey key, string label)> nativeScratch = new List<(LiveryKey, string)>();
    private static readonly List<LiveryOption> spawnScratch = new List<LiveryOption>();
    private static Dictionary<string, string> liveries = new Dictionary<string, string>();
    private static bool loaded;
    private static readonly Dictionary<(AircraftDefinition, Faction), (bool found, LiveryKey key)> savedLiveries =
        new Dictionary<(AircraftDefinition, Faction), (bool, LiveryKey)>();
    private static int savedLiveriesRevision = -1;
    private const int SavedLiveryCeiling = 64;

    public static int Revision { get; private set; }

    public static void Reset()
    {
        records.Clear();
        liveries.Clear();
        savedLiveries.Clear();
        loaded = false;
        savedLiveriesRevision = -1;
        Revision++;
    }

    public struct LiveryOption
    {
        public LiveryKey Key;
        public string Label, Token;
    }

    public static void Liveries(AircraftDefinition definition, Faction faction, List<LiveryOption> into)
    {
        into.Clear();
        into.Add(new LiveryOption { Label = LoadoutWords.Standard });
        if (definition == null || definition.aircraftParameters == null || faction == null) return;
        try
        {
            nativeScratch.Clear();
            LoadoutSelector.GetLiveryOptions(nativeScratch, definition, faction.factionName, true);
            foreach ((LiveryKey key, string label) in nativeScratch)
                into.Add(new LiveryOption
                {
                    Key = key, Token = TokenOf(key), Label = LoadoutWords.Livery(string.IsNullOrEmpty(label) ? "LIVERY " + into.Count : label),
                });
        }
        catch (Exception e)
        {
            WingLog.Verbose("[Loadout] liveries for " + definition.unitName + " could not be listed: " + e.Message);
        }
    }

    public static string TokenOf(LiveryKey key)
    {
        key.Save(out LiveryKey.KeyType type, out int index, out string name);
        return LiveryChoice.Token((LiveryKind)(byte)type, index, name);
    }

    public static string LiveryTokenOf(AircraftDefinition definition)
    {
        EnsureLoaded();
        string key = KeyOf(definition);
        return key != null && liveries.TryGetValue(key, out string token) ? token : null;
    }

    public static void SetLivery(AircraftDefinition definition, string token)
    {
        EnsureLoaded();
        string key = KeyOf(definition);
        if (key == null || LiveryTokenOf(definition) == token) return;
        if (token == null) liveries.Remove(key);
        else liveries[key] = token;
        try { if (!WingSettings.SimRun) WingSettings.Instance.LoadoutLiveries.Value = LiveryChoice.Encode(liveries); }
        catch (Exception e) { WingLog.Logger?.LogWarning("[Loadout] liveries could not be saved: " + e.Message); }
        Revision++;
    }

    public static LiveryKey LiveryFor(AircraftDefinition definition, FactionHQ hq)
    {
        Faction faction = hq != null ? hq.faction : null;
        string token = LiveryTokenOf(definition);
        if (token != null && faction != null)
        {
            if (savedLiveriesRevision != Revision || savedLiveries.Count >= SavedLiveryCeiling)
            {
                savedLiveries.Clear();
                savedLiveriesRevision = Revision;
            }
            var at = (definition, faction);
            if (!savedLiveries.TryGetValue(at, out (bool found, LiveryKey key) hit))
            {
                Liveries(definition, faction, spawnScratch);
                foreach (LiveryOption o in spawnScratch)
                    if (o.Token == token) { hit = (true, o.Key); break; }
                savedLiveries[at] = hit;
            }
            if (hit.found) return hit.key;
        }
        AircraftParameters p = definition != null ? definition.aircraftParameters : null;
        return p != null && faction != null ? new LiveryKey(p.GetRandomLiveryForFaction(faction)) : default;
    }

    private static void EnsureLoaded()
    {
        if (loaded) return;
        loaded = true;
        try
        {
            records.Clear();
            records.AddRange(LoadoutTemplateCodec.Decode(WingSettings.Instance.LoadoutTemplates.Value));
            var seen = new HashSet<string>();
            records.RemoveAll(r => !seen.Add(r.AirframeKey));
        }
        catch (Exception e)
        {
            records.Clear();
            WingLog.Logger?.LogWarning("[Loadout] saved loadouts could not be read and have been ignored: " + e.Message);
        }
        try { liveries = LiveryChoice.Decode(WingSettings.Instance.LoadoutLiveries.Value); }
        catch (Exception e)
        {
            liveries = new Dictionary<string, string>();
            WingLog.Logger?.LogWarning("[Loadout] saved liveries could not be read and have been ignored: " + e.Message);
        }
    }

    private static void Save()
    {
        try { if (!WingSettings.SimRun) WingSettings.Instance.LoadoutTemplates.Value = LoadoutTemplateCodec.Encode(records); }
        catch (Exception e) { WingLog.Logger?.LogWarning("[Loadout] loadouts could not be saved: " + e.Message); }
        Revision++;
    }

    public static LoadoutTemplateRecord CustomFor(AircraftDefinition definition)
    {
        EnsureLoaded();
        string key = KeyOf(definition);
        if (key == null) return null;
        foreach (LoadoutTemplateRecord r in records) if (r.AirframeKey == key) return r;
        return null;
    }

    public static LoadoutTemplateRecord ById(string id)
    {
        EnsureLoaded();
        if (string.IsNullOrEmpty(id)) return null;
        foreach (LoadoutTemplateRecord r in records) if (r.Id == id) return r;
        return null;
    }

    public static LoadoutTemplateRecord Start(AircraftDefinition definition, IEnumerable<string> mountKeys)
    {
        LoadoutTemplateRecord have = CustomFor(definition);
        string key = KeyOf(definition);
        if (have != null || key == null) return have;
        var record = new LoadoutTemplateRecord(NewId(), key, CustomName, mountKeys);
        records.Add(record);
        Save();
        return record;
    }

    public static void SetMounts(LoadoutTemplateRecord record, IReadOnlyList<string> keys)
    {
        EnsureLoaded();
        if (record == null || keys == null) return;
        bool changed = record.MountKeys.Count != keys.Count;
        for (int i = 0; i < keys.Count && !changed; i++) changed = record.KeyAt(i) != keys[i];
        if (!changed) return;
        record.MountKeys.Clear();
        record.MountKeys.AddRange(keys);
        Save();
    }

    private static string KeyOf(AircraftDefinition definition) =>
        definition != null && !string.IsNullOrEmpty(definition.jsonKey) ? definition.jsonKey : null;

    private static string NewId()
    {
        for (int attempt = 0; attempt < 64; attempt++)
        {
            string id = "t" + Guid.NewGuid().ToString("N").Substring(0, 8);
            if (ById(id) == null) return id;
        }
        return "t" + Guid.NewGuid().ToString("N");
    }
}

/// <summary>
/// The wing shop's current choices and lists: aircraft type, fuel, fit and which airbase launches it, plus what to do when
/// the faction's AI aircraft limit is exceeded.
/// </summary>
internal static class WingRequisition
{
    public static float ListSeconds = 1f;
    public static AircraftDefinition Selected;
    public static int FuelPercent = 100;
    public static LaunchMode Mode = LaunchMode.Nearest;

    private static readonly Dictionary<AircraftDefinition, string> fits = new Dictionary<AircraftDefinition, string>();
    private static readonly HashSet<string> off = new HashSet<string>();
    private static readonly Dictionary<AircraftDefinition, byte> kinds = new Dictionary<AircraftDefinition, byte>();
    public static readonly List<AircraftDefinition> Catalogue = new List<AircraftDefinition>();
    public static readonly List<Airbase> Fields = new List<Airbase>();
    private static float listedAt = float.NegativeInfinity;
    private static ShopBase[] bases = new ShopBase[8];
    private static int enemyBonus;
    private static readonly List<Airbase> ownFields = new List<Airbase>();

    public static void Reset()
    {
        Selected = null; FuelPercent = 100; Mode = LaunchMode.Nearest;
        fits.Clear(); off.Clear(); Catalogue.Clear(); Fields.Clear();
        listedAt = float.NegativeInfinity; enemyBonus = 0;
    }

    public static string FitOf(AircraftDefinition definition) =>
        definition != null && fits.TryGetValue(definition, out string fit) ? fit : null;

    public static void SetFit(AircraftDefinition definition, string fit)
    {
        if (definition == null) return;
        if (fit == null) fits.Remove(definition);
        else fits[definition] = fit;
    }

    public static Aircraft CallerOf(WingService w, bool client)
    {
        Aircraft caller = w == null || client ? null : w.Player != null ? w.Player : w.Leader;
        if (caller != null) return caller;
        CombatHUD hud = SceneSingleton<CombatHUD>.i;
        return hud != null ? hud.aircraft : null;
    }

    public static void SelectDefault(Aircraft caller)
    {
        if (Selected != null || caller == null || Catalogue.Count == 0) return;
        string want = WingSettings.Instance.CallAirframe.Value?.Trim();
        foreach (AircraftDefinition d in Catalogue)
            if (!string.IsNullOrEmpty(want) && string.Equals(d.unitName, want, StringComparison.OrdinalIgnoreCase)) Selected = d;
        if (Selected == null && Catalogue.Contains(caller.definition)) Selected = caller.definition;
    }

    public static string KeyOf(Airbase a) => a.SavedAirbase != null && !string.IsNullOrEmpty(a.SavedAirbase.UniqueName) ? a.SavedAirbase.UniqueName : a.name;
    public static string NameOf(Airbase a) => BaseName.Of(a.SavedAirbase != null ? a.SavedAirbase.DisplayName : null,
        a.SavedAirbase != null ? a.SavedAirbase.UniqueName : null, a.name);
    public static bool IsOn(Airbase a) => a != null && !off.Contains(KeyOf(a));

    public static void SetOn(Airbase a, bool on)
    {
        if (a == null) return;
        if (on) off.Remove(KeyOf(a)); else off.Add(KeyOf(a));
    }

    public static FactionHQ HqOf(Aircraft caller) =>
        caller != null ? caller.NetworkHQ : GameManager.GetLocalHQ(out FactionHQ local) ? local : null;

    public static void RefreshLists(Aircraft caller, bool force = false)
    {
        if (!force && Time.time - listedAt < ListSeconds) return;
        listedAt = Time.time;
        Fields.Clear();
        if (caller != null) Fields.AddRange(WingService.FriendlyFields(caller));
        Catalogue.Clear();
        Encyclopedia enc = Encyclopedia.i;
        if (enc == null || enc.aircraft == null) return;
        FactionHQ hq = HqOf(caller);
        bool sandbox = WingSettings.Instance.SandboxFreeCalls.Value;
        foreach (AircraftDefinition d in enc.aircraft)
            if (d != null && ShopRules.Listed(For(d, hq), sandbox)) Catalogue.Add(d);
    }

    public static ShopWing Wing(Aircraft caller)
    {
        WingService wing = WingService.Instance;
        GameManager.GetLocalPlayer(out Player player);
        FactionHQ hq = HqOf(caller);
        var w = new ShopWing
        {
            Host = caller != null ? caller.IsServer : !WingNet.ClientOnly,
            Flying = caller != null && !caller.disabled,
            HasFaction = hq != null,
            Sandbox = WingSettings.Instance.SandboxFreeCalls.Value,
            Members = wing != null ? wing.Members.Count : 0,
            Pending = SpawnService.Instance != null ? SpawnService.Instance.PendingTotal : 0,
            MaxMembers = WingService.MaxMembers,
            Funds = player != null ? player.Allocation : 0f,
            PlayerRank = player != null ? player.PlayerRank : 0,
            Mode = WingSettings.Instance.OverLimit.Value,
        };
        if (hq != null)
        {
            w.FactionAi = FactionAi(hq);
            w.FactionAiLimit = Limit(hq);
            if (w.Mode == OverLimitMode.RtbOne && ShopRules.OverCap(w)) w.RtbCandidate = RtbCandidate(hq) != null;
        }
        foreach (Airbase a in Fields) if (a != null && IsOn(a)) w.BasesOn++;
        return w;
    }

    public static ShopAirframe For(AircraftDefinition d, FactionHQ hq)
    {
        byte kind = KindOf(d);
        var a = new ShopAirframe
        {
            Value = d.value,
            RankRequired = d.aircraftParameters != null ? d.aircraftParameters.rankRequired : 0,
            Restricted = hq != null && hq.restrictedAircraft != null && hq.restrictedAircraft.Contains(d.jsonKey),
            Vtol = kind == 2,
            Placeholder = kind == 3 || AircraftCapabilityState.PlayersOnly(d) || AirframeCatalogPolicy.IsHiddenFromPanels(d.unitName, d.code, d.jsonKey),
            Jet = kind == 1,
            Declared = hq != null && hq.AircraftSupply != null && hq.AircraftSupply.ContainsKey(d),
            FactionStock = hq != null ? hq.GetUnitSupply(d) : 0,
        };
        foreach (Airbase f in Fields) if (f != null && IsOn(f)) a.BasesForClass++;
        return a;
    }

    private static byte KindOf(AircraftDefinition d)
    {
        if (kinds.TryGetValue(d, out byte k)) return k;
        Aircraft t = d.unitPrefab != null ? d.unitPrefab.GetComponent<Aircraft>() : null;
        k = t == null || t.pilots == null || t.pilots.Length == 0 || t.pilots[0] == null ? (byte)3
            : t.pilots[0].pilotType == Pilot.PilotType.VTOL ? (byte)2
            : ProfileReader.ClassOf(t) == AirframeClass.FixedWing ? (byte)1 : (byte)0;
        kinds[d] = k;
        return k;
    }

    public static bool IsJet(AircraftDefinition d) => d != null && KindOf(d) == 1;

    public static Airbase PickField(Aircraft caller, AircraftDefinition d)
    {
        if (caller == null || d == null) return null;
        if (bases.Length < Fields.Count) bases = new ShopBase[Fields.Count];
        Airbase picked = WingService.Instance != null ? WingService.Instance.LaunchField : null;
        Vector3 at = caller.transform.position;
        for (int i = 0; i < Fields.Count; i++)
        {
            Airbase f = Fields[i];
            bases[i] = f == null ? default : new ShopBase
            {
                On = IsOn(f), Carrier = f.AttachedAirbase, HangarReady = HangarReady(f, d), Picked = ReferenceEquals(f, picked),
                Here = WingService.OnDeck(caller, f), DistSq = (f.transform.position - at).sqrMagnitude,
            };
        }
        int k = ShopRules.PickBase(Mode, IsJet(d), bases, Fields.Count);
        return k >= 0 ? Fields[k] : null;
    }

    public static bool HangarReady(Airbase f, AircraftDefinition d)
    {
        if (f.hangars == null || f.CurrentHQ == null) return false;
        foreach (Hangar h in f.hangars)
            if (h != null && !h.Disabled && h.Available && h.CanSpawnAircraft(d)) return true;
        return false;
    }

    public static string Status(Airbase f, AircraftDefinition d) =>
        !IsOn(f) ? "OFF" : IsJet(d) && f.AttachedAirbase ? "AIR START" : d != null && TakeoffRuns.Short(d.unitName, RunwayOf(f), FuelPercent) ? "SHORT"
        : d != null && HangarReady(f, d) ? "READY" : "APRON";

    public static float RunwayOf(Airbase f)
    {
        if (f == null || f.runways == null) return 0f;
        foreach (Airbase.Runway r in f.runways) if (r != null && r.Takeoff) return r.Length;
        return 0f;
    }

    public static AircraftDefinition FindAirframe(string key)
    {
        Encyclopedia enc = Encyclopedia.i;
        if (string.IsNullOrEmpty(key) || enc == null || enc.aircraft == null) return null;
        foreach (AircraftDefinition d in enc.aircraft)
            if (d != null && (d.jsonKey == key || d.unitName == key)) return d;
        return null;
    }

    public static Airbase FindField(string key)
    {
        foreach (Airbase f in Fields) if (f != null && KeyOf(f) == key) return f;
        return null;
    }

    public static int FactionAi(FactionHQ hq)
    {
        List<Aircraft> live = hq.activeAIAircraft;
        return (live != null ? live.Count : 0) + (SpawnService.Instance != null ? SpawnService.Instance.Unspawned : 0);
    }

    public static float Limit(FactionHQ hq)
    {
        int enemies = 0;
        foreach (FactionHQ other in FactionRegistry.GetAllHQs())
            if (other != null && other != hq && other.factionPlayers != null) enemies += other.factionPlayers.Count;
        int friends = hq.factionPlayers != null ? hq.factionPlayers.Count : 0;
        return hq.AIAircraftLimit + enemies * hq.addAIPerEnemyPlayer - friends * hq.reduceAIPerFriendlyPlayer;
    }

    private static PilotBaseState LandingStateFor(Pilot p) =>
        p.pilotType == Pilot.PilotType.Plane ? p.AILandingState
        : p.pilotType == Pilot.PilotType.Helo || p.pilotType == Pilot.PilotType.Tiltwing ? p.AIHeloLandingState : null;

    public static Aircraft RtbCandidate(FactionHQ hq)
    {
        List<Airbase> own = ownFields;
        own.Clear();
        foreach (Airbase f in Fields) if (f != null && f.CurrentHQ == hq) own.Add(f);
        WingService wing = WingService.Instance;
        Aircraft best = null;
        float bestSq = float.MaxValue;
        foreach (Aircraft a in UnitRegistry.allAircraft)
        {
            if (a == null) continue;
            Pilot p = AircraftReadout.PrimaryPilot(a);
            bool landing = p != null && p.currentState != null &&
                (ReferenceEquals(p.currentState, p.AILandingState) || ReferenceEquals(p.currentState, p.AIHeloLandingState));
            if (a.disabled || a.NetworkHQ != hq || a.Player != null || landing || a.radarAlt < 10f ||
                (wing != null && (wing.IsMember(a) || ReferenceEquals(wing.Leader, a))) ||
                (SpawnService.Instance != null && SpawnService.Instance.IsPending(a)) ||
                p == null || p.dead || p.ejected || LandingStateFor(p) == null) continue;
            Vector3 at = a.transform.position;
            float d = float.MaxValue;
            foreach (Airbase f in own) d = Mathf.Min(d, (f.transform.position - at).sqrMagnitude);
            if (own.Count == 0) d = 0f;
            if (d < bestSq) { bestSq = d; best = a; }
        }
        return best;
    }

    public static string ApplyOverLimit(OverLimitMode mode, FactionHQ hq, int n, in ShopWing w)
    {
        switch (mode)
        {
            case OverLimitMode.MatchEnemy:
            {
                int add = ShopRules.EnemyBonus(w, n, enemyBonus);
                if (add <= 0) return "enemy already matched";
                enemyBonus += add;
                foreach (FactionHQ other in FactionRegistry.GetAllHQs())
                    if (other != null && other != hq) other.AIAircraftLimit += add;
                WingLog.Logger?.LogInfo($"[Supply] over the AI limit: every enemy faction may field {add} more");
                return "enemy +" + add;
            }
            case OverLimitMode.RtbOne:
            {
                int sent = 0;
                string last = null;
                for (int i = 0; i < n; i++)
                {
                    Aircraft a = RtbCandidate(hq);
                    Pilot p = a != null ? a.pilots[0] : null;
                    PilotBaseState landing = p != null ? LandingStateFor(p) : null;
                    if (landing == null) break;
                    p.SwitchState(landing);
                    last = a.definition != null ? a.definition.unitName : a.unitName;
                    sent++;
                }
                WingLog.Logger?.LogInfo($"[Supply] over the AI limit: {sent} faction aircraft sent to land ({last})");
                return sent > 0 ? last + " sent to base" : "no AI could go home";
            }
            default:
                return w.Sandbox ? "no surcharge in the sandbox"
                    : "×" + ShopRules.SurchargeMultiplier.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + " cost";
        }
    }
}
