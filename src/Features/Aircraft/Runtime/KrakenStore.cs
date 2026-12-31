using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using Mirage;
using NuclearOption.Networking;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>
/// Builds the AGM-166 Kraken from the game's heavy air-to-ground missile, and the guided dart it releases, with their
/// mount, labels, icon and network registration.
/// </summary>
internal static class KrakenStore
{
    private static readonly string[] Carriers = { "AGM_heavy_single", "ARM1_single", "bomb_500_single" };

    private static MissileDefinition krakenDef, dartDef;
    private static WeaponInfo krakenInfo, dartInfo;
    private static GameObject krakenPrefab, dartPrefab;
    private static ClientObjectManager krakenRegisteredWith, dartRegisteredWith;
    private static bool failed;

    internal static MissileDefinition Dart => dartDef;

    public static void Register() => RuntimeStores.Add(new StoreRecipe
    {
        Key = VanguardKeys.KrakenMount,
        Donor = "AGM_heavy_single",
        Carriers = Carriers,
        Ready = BuildMissiles,
        Build = BuildMount,
        AiPicks = true,
    });

    internal static void Reset() => krakenRegisteredWith = dartRegisteredWith = null;

    internal static void EnsureRegistered(bool byGame)
    {
        WaspHornetStore.RegisterNetworkPrefab(krakenDef, krakenPrefab, byGame, ref krakenRegisteredWith);
        WaspHornetStore.RegisterNetworkPrefab(dartDef, dartPrefab, byGame, ref dartRegisteredWith);
    }

    internal static void ApplyLabels()
    {
        if (krakenDef != null) Label(krakenDef, krakenInfo, KrakenProfile.Name, KrakenProfile.ShortName, KrakenProfile.Description);
        if (dartDef != null) Label(dartDef, dartInfo, KrakenProfile.DartName, KrakenProfile.DartShortName, KrakenProfile.DartDescription);
    }

    private static void Label(MissileDefinition def, WeaponInfo info, string name, string shortName, string description)
    {
        def.unitName = info.weaponName = name;
        info.shortName = shortName;
        def.description = info.description = description;
        def.value = info.costPerRound = VanguardPrices.Munition(def.jsonKey);
        Sprite icon = AssetStore.Sprite("BoscaliSummer.Vanguard.Icons.Kraken_Icon.png", 100f, 1024 * 1024);
        if (icon != null) info.weaponIcon = icon;
    }

    private static bool BuildMissiles()
    {
        if (krakenDef != null) return true;
        if (failed || Encyclopedia.Lookup == null) return false;
        if (!WaspHornetStore.TryFindMissileDonor("AGM_heavy", "AGM1", out MissileDefinition heavy)) return false;
        if (!WaspHornetStore.TryFindMissileDonor("AGM1", "Rocket1", out MissileDefinition light)) return false;

        try
        {
            BuildDart(light);
            BuildCarrier(heavy);
            RuntimeStores.AppendMissile(dartDef);
            RuntimeStores.AppendMissile(krakenDef);
            EnsureRegistered(false);
            return true;
        }
        catch (Exception ex)
        {
            krakenDef = null;
            failed = true;
            PatchGuard.Report("Vanguard.KrakenStore.Missiles", ex);
            return false;
        }
    }

    // The stock seeker stays: loft, data link and terrain avoidance are the game's own.
    private static void BuildCarrier(MissileDefinition donor)
    {
        krakenPrefab = RuntimeStores.Template(donor.unitPrefab, VanguardKeys.Kraken);
        Missile m = krakenPrefab.GetComponent<Missile>();
        StoreArt.Replace(krakenPrefab.transform, StoreArt.Kraken, f => f.GetComponent<ParticleSystemRenderer>() != null);
        krakenPrefab.AddComponent<KrakenSplitter>().Carrier = m;
        krakenPrefab.AddComponent<KrakenRig>();

        krakenDef = Finish(m, donor, VanguardKeys.Kraken, VanguardKeys.KrakenInfo, VanguardPrefabHashes.Kraken,
            KrakenProfile.MassKg, KrakenProfile.BlastYield, KrakenProfile.PierceDamage,
            KrakenProfile.LengthM, KrakenProfile.DiameterM, out krakenInfo);
        krakenInfo.effectiveness = new RoleIdentity { antiSurface = 0.95f, antiAir = 0f, antiMissile = 0f };
        krakenInfo.targetRequirements.minRange = KrakenProfile.MinRangeM;
        Label(krakenDef, krakenInfo, KrakenProfile.Name, KrakenProfile.ShortName, KrakenProfile.Description);
    }

    private static void BuildDart(MissileDefinition donor)
    {
        dartPrefab = RuntimeStores.Template(donor.unitPrefab, VanguardKeys.KrakenDart);
        Missile m = dartPrefab.GetComponent<Missile>();
        if (StoreArt.Replace(dartPrefab.transform, StoreArt.KrakenDart, f => f.GetComponent<ParticleSystemRenderer>() != null) == null)
            WaspHornetStore.ScaleVisualChildren(dartPrefab.transform, 0.5f);

        foreach (MissileSeeker old in dartPrefab.GetComponents<MissileSeeker>())
            UnityEngine.Object.DestroyImmediate(old);
        WaspSmartSeeker seeker = dartPrefab.AddComponent<WaspSmartSeeker>();
        seeker.missile = m;
        seeker.triggerMissileWarning = true;
        m.seeker = seeker;

        dartDef = Finish(m, donor, VanguardKeys.KrakenDart, VanguardKeys.KrakenDartInfo, VanguardPrefabHashes.KrakenDart,
            KrakenProfile.DartMassKg, KrakenProfile.DartBlastYield, KrakenProfile.DartPierceDamage,
            KrakenProfile.DartLengthM, KrakenProfile.DartDiameterM, out dartInfo);
        dartDef.radarSize = 0.02f;
        m.gLimit = KrakenProfile.DartGLimit;
        m.maxTurnRate = KrakenProfile.DartTurnRateDegS;
        for (int i = 0; m.motors != null && i < m.motors.Length; i++)
        {
            m.motors[i].thrust = KrakenProfile.DartThrustN;
            m.motors[i].burnTime = KrakenProfile.DartBurnS;
            m.motors[i].fuelMass = KrakenProfile.DartFuelKg;
        }
        Label(dartDef, dartInfo, KrakenProfile.DartName, KrakenProfile.DartShortName, KrakenProfile.DartDescription);
    }

    private static MissileDefinition Finish(Missile m, MissileDefinition donor, string key, string infoName, int prefabHash,
        float massKg, float blastYield, float pierceDamage, float lengthM, float diameterM, out WeaponInfo info)
    {
        info = UnityEngine.Object.Instantiate(m.GetWeaponInfo());
        info.name = infoName;
        info.massPerRound = massKg;
        info.blastDamage = blastYield;
        info.pierceDamage = pierceDamage;
        info.weaponPrefab = m.gameObject;

        MissileDefinition def = UnityEngine.Object.Instantiate(donor);
        def.name = def.jsonKey = key;
        def.mass = massKg;
        def.length = lengthM;
        def.width = def.height = diameterM;
        def.unitPrefab = m.gameObject;

        m.definition = def;
        m.info = info;
        m.mass = massKg;
        m.blastYield = blastYield;
        m.pierceDamage = pierceDamage;
        m.impactFuse = true;
        m.impactFuseDelay = 0f;
        m.GetComponent<NetworkIdentity>().PrefabHash = prefabHash;
        return def;
    }

    private static void BuildMount(WeaponMount mount)
    {
        mount.info = krakenInfo;
        mount.mountName = KrakenProfile.Name;
        mount.ammo = 1;
        mount.emptyMass = KrakenProfile.EmptyRackKg;
        mount.mass = KrakenProfile.EmptyRackKg + KrakenProfile.MassKg;
        mount.emptyCost = 0f;
        foreach (MountedMissile station in mount.prefab.GetComponentsInChildren<MountedMissile>(true))
        {
            station.info = krakenInfo;
            StoreArt.Replace(station.transform, StoreArt.Kraken);
        }
    }
}

/// <summary>
/// Opens a Kraken near its target on the simulating host: picks the hostile vehicles, ships and buildings around the last
/// known target position and releases the eight darts at them.
/// </summary>
internal sealed class KrakenSplitter : MonoBehaviour
{
    [SerializeField] internal Missile Carrier;
    private readonly List<Unit> near = new List<Unit>(64);
    private readonly List<Unit> contacts = new List<Unit>(KrakenProfile.MaxTargets);
    private GlobalPosition mark;
    private bool marked;
    private float openedAt = -1f, nextCheck;
    private int sent;

    private void FixedUpdate()
    {
        if (!Carrier.IsServer || Carrier.disabled || sent == KrakenProfile.DartCount || !MissionProfile.AllowsModule("vanguard")) return;
        float age = Carrier.timeSinceSpawn;
        if (openedAt < 0f)
        {
            if (age < nextCheck || Carrier.NetworkHQ == null) return;
            nextCheck = age + .1f;
            // The seeker clears the missile's target whenever it loses sight, but remembers the unit.
            Unit main = Carrier.seeker.targetUnit;
            if (main != null && Carrier.NetworkHQ.TryGetKnownPosition(main, out GlobalPosition known))
            {
                mark = known;
                marked = true;
            }
            if (!marked || !KrakenProfile.CanOpen(age, (mark - Carrier.GlobalPosition()).magnitude)) return;
            FindContacts(main);
            if (contacts.Count == 0) return;
            openedAt = age;
            GlaiveOpening.Send(Carrier);
        }
        if (age - openedAt < KrakenProfile.OpenSeconds) return;
        for (int i = 0; i < KrakenProfile.DartsPerTick && sent < KrakenProfile.DartCount; i++) Release(sent++);
    }

    private void FindContacts(Unit main)
    {
        FactionHQ own = Carrier.NetworkHQ;
        BattlefieldGrid.GetUnitsInRangeNonAlloc(mark, KrakenProfile.SearchRadiusM, near);
        near.RemoveAll(unit => unit == main || !GlaiveContacts.Surface(unit, own) || Distance(unit) > KrakenProfile.SearchRadiusM ||
            !unit.LineOfSight(transform.position, 1000f));
        near.Sort((a, b) => KrakenProfile.Rank(Distance(a), a is Building).CompareTo(KrakenProfile.Rank(Distance(b), b is Building)));
        if (GlaiveContacts.Surface(main, own)) contacts.Add(main);
        for (int i = 0; i < near.Count && contacts.Count < KrakenProfile.MaxTargets; i++) contacts.Add(near[i]);
    }

    private float Distance(Unit unit) => (unit.GlobalPosition() - mark).magnitude;

    // shortcut: darts keep the target they leave with; hand out new ones in flight if salvos waste too many on wrecks.
    private void Release(int ordinal)
    {
        contacts.RemoveAll(unit => !GlaiveContacts.Surface(unit, Carrier.NetworkHQ));
        Spawner spawner = NetworkSceneSingleton<Spawner>.i;
        // A dart without a target would fly off to the horizon, so it stays aboard.
        if (contacts.Count == 0 || spawner == null) return;
        Vector3 forward = transform.forward;
        Vector3 outward = Quaternion.AngleAxis(KrakenProfile.RingAngleDeg(ordinal), forward) * transform.up;
        Vector3 heading = Vector3.RotateTowards(forward, outward, KrakenProfile.ConeDeg * Mathf.Deg2Rad, 0f);
        // The carrier is the owner because the game places a new missile relative to its owner; it then passes the
        // ownership, and with it the kill credit, on to the launch aircraft.
        spawner.SpawnMissile(KrakenStore.Dart, transform.position + outward * KrakenProfile.RingRadiusM,
            Quaternion.LookRotation(heading, outward), Carrier.rb.linearVelocity + outward * KrakenProfile.EjectSpeedMs,
            contacts[KrakenProfile.Share(ordinal, contacts.Count)], Carrier);
    }
}
