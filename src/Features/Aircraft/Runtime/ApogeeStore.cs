using System;
using UnityEngine;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using Mirage;
using NuclearOption.Networking;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>ASAT-79 Apogee: the HAWC-X airframe as a two-stage anti-satellite round on the REMORA's ARM1 station.</summary>
internal static class ApogeeStore
{
    private const string DonorMount = "VG_Remora_ARM1_single";
    private const string Name = "ASAT-79 Apogee";
    private const string Plume = "ApogeePlume";
    private const string Description =
        "Air-launched anti-satellite round. Zoom-climb above 8.5 km, faster than Mach 1, 20 to 75 degrees nose-up, then fire boresight: " +
        "booster and second stage loft the kinetic kill vehicle to 30 km, where it destroys the hostile satellite and blinds enemy space recon. " +
        "Fired outside that envelope it self-destructs. No warhead.";

    private static MissileDefinition definition;
    private static WeaponInfo info;
    private static GameObject prefab;
    private static bool failed;
    private static ClientObjectManager registeredWith;

    internal static void Reset() => registeredWith = null;

    public static void Register() => RuntimeStores.Add(new StoreRecipe
    {
        Key = VanguardKeys.ApogeeMount,
        Donor = DonorMount,
        Carriers = new[] { "ARM1_single" },
        Ready = BuildMissile,
        Build = BuildMount,
    });

    private static bool BuildMissile()
    {
        if (definition != null) return true;
        if (failed || Encyclopedia.Lookup == null ||
            !Encyclopedia.Lookup.TryGetValue(VanguardKeys.HawcX, out UnitDefinition donor) || !(donor is MissileDefinition hawc) || hawc.unitPrefab == null)
            return false;
        try
        {
            prefab = RuntimeStores.Template(hawc.unitPrefab, VanguardKeys.Apogee);
            Missile missile = prefab.GetComponent<Missile>();
            Transform art = UseArt(prefab.transform, station: false);
            if (art != null)
            {
                foreach (Renderer part in prefab.GetComponentsInChildren<Renderer>(true))
                    if (!part.transform.IsChildOf(art)) part.enabled = false;
                if (prefab.TryGetComponent(out CapsuleCollider body))
                {
                    body.radius = 0.22f;
                    body.height = 4.86f;
                    body.center = Vector3.zero;
                }
            }

            info = UnityEngine.Object.Instantiate(missile.GetWeaponInfo());
            info.name = ApogeeRules.Info;
            info.weaponName = Name;
            info.shortName = "ASAT-79";
            info.description = Description;
            info.massPerRound = ApogeeRules.Mass;
            info.costPerRound = VanguardPrices.Munition(VanguardKeys.Apogee);
            info.blastDamage = 0f;
            info.pierceDamage = 0f;
            info.boresight = true;
            info.missile = true;
            info.laserGuided = info.overHorizon = false;
            info.targetRequirements = new TargetRequirements { maxRange = 65000f, maxAltitude = 100000f };
            info.weaponPrefab = prefab;

            definition = UnityEngine.Object.Instantiate(hawc);
            definition.name = definition.jsonKey = VanguardKeys.Apogee;
            definition.unitName = Name;
            definition.description = Description;
            definition.value = VanguardPrices.Munition(VanguardKeys.Apogee);
            definition.mass = ApogeeRules.Mass;
            definition.unitPrefab = prefab;

            missile.definition = definition;
            missile.info = info;
            missile.mass = ApogeeRules.Mass;
            missile.blastYield = 0f;
            missile.pierceDamage = 0f;
            foreach (Missile.Motor motor in missile.motors)
            {
                motor.thrust = ApogeeRules.Thrust;
                motor.burnTime = ApogeeRules.BurnTime;
                motor.fuelMass = ApogeeRules.FuelMass;
            }
            if (art != null) AddPlume(missile, art);
            prefab.GetComponent<NetworkIdentity>().PrefabHash = ApogeeRules.PrefabHash;

            RuntimeStores.AppendMissile(definition);
            EnsureRegistered(false);
            return true;
        }
        catch (Exception error)
        {
            failed = true;
            PatchGuard.Report("Vanguard.ApogeeStore.Missile", error);
            return false;
        }
    }

    private static void BuildMount(WeaponMount mount)
    {
        mount.info = info;
        mount.mountName = Name;
        mount.mass = mount.emptyMass + ApogeeRules.Mass;
        foreach (MountedMissile station in mount.prefab.GetComponentsInChildren<MountedMissile>(true))
        {
            station.info = info;
            Transform art = UseArt(station.transform, station: true);
            if (art != null) Seat(art.localPosition);
        }
    }

    internal static void EnsureRegistered(bool byGame)
    {
        NetworkManagerNuclearOption manager = GameAccess.NetworkManagerOrNull;
        ClientObjectManager objects = manager != null ? manager.ClientObjectManager : null;
        if (objects == null || prefab == null) return;
        if (byGame)
        {
            Encyclopedia encyclopedia = GameAccess.EncyclopediaOrNull;
            if (definition != null && encyclopedia != null && encyclopedia.missiles.Contains(definition)) registeredWith = objects;
            return;
        }
        if (objects == registeredWith || manager.Client == null || !manager.Client.Active) return;
        registeredWith = objects;
        objects.RegisterPrefab(prefab.GetComponent<NetworkIdentity>());
    }

    // On a station the lugs take the donor art's top and centre; the flying round copies that offset so launch does not jump.
    private static Transform UseArt(Transform parent, bool station)
    {
        if (StoreArt.Prefab(StoreArt.Apogee) == null) return null;
        Transform old = parent.Find("VanguardVisual");
        Bounds before = default;
        bool had = old != null && StoreArt.Bounds(parent, old, out before);
        if (old != null) UnityEngine.Object.DestroyImmediate(old.gameObject);
        GameObject art = StoreArt.Spawn(StoreArt.Apogee, parent);
        art.name = "VanguardVisual";
        if (station && had && StoreArt.Bounds(parent, art.transform, out Bounds now))
            art.transform.localPosition = new Vector3(before.center.x - now.center.x, before.max.y - now.max.y, before.center.z - now.center.z);
        return art.transform;
    }

    private static void Seat(Vector3 offset)
    {
        Transform art = prefab != null ? prefab.transform.Find("VanguardVisual") : null;
        if (art == null) return;
        art.localPosition = offset;
        if (prefab.TryGetComponent(out CapsuleCollider body)) body.center = offset;
    }

    // The game's VLS booster plume, driven by the round's own motor: lit at ignition, out at burnout.
    private static void AddPlume(Missile missile, Transform art)
    {
        GameObject plume = PlumeCopy(art);
        if (plume == null)
        {
            Debug.LogWarning("[Vanguard] ASAT-79 has no VLS booster to borrow a plume from; it flies without one");
            return;
        }

        ParticleSystem[] smoke = plume.GetComponentsInChildren<ParticleSystem>(true);
        foreach (ParticleSystem system in smoke)
        {
            ParticleSystem.MainModule main = system.main;
            main.loop = true;
        }
        TrailEmitter[] trails = plume.GetComponentsInChildren<TrailEmitter>(true);
        foreach (TrailEmitter trail in trails)
        {
            trail.rb = prefab.GetComponent<Rigidbody>();
            trail.emitLifetime = ApogeeRules.BurnTime;
        }
        foreach (Missile.Motor motor in missile.motors)
        {
            motor.particleSystems = smoke;
            motor.trailEmitters = trails;
            motor.lights = plume.GetComponentsInChildren<Light>(true);
            motor.audioSources = plume.GetComponentsInChildren<AudioSource>(true);
        }
    }

    // A quiet copy of that plume alone, set at the tail of art; null when the game has none.
    internal static GameObject PlumeCopy(Transform art)
    {
        VLSBooster source = GameAccess.VlsBoosterOrNull();
        if (source == null) return null;
        GameObject plume = UnityEngine.Object.Instantiate(source.gameObject, art);
        plume.name = Plume;
        foreach (MonoBehaviour part in plume.GetComponentsInChildren<MonoBehaviour>(true))
            if (part != null && !(part is TrailEmitter)) UnityEngine.Object.DestroyImmediate(part);
        foreach (Collider collider in plume.GetComponentsInChildren<Collider>(true)) UnityEngine.Object.DestroyImmediate(collider);
        MeshFilter shape = plume.GetComponent<MeshFilter>();
        Vector3 size = Vector3.Scale(shape != null && shape.sharedMesh != null ? shape.sharedMesh.bounds.size : Vector3.forward, plume.transform.localScale);
        int axis = size.x > size.y ? (size.x > size.z ? 0 : 2) : (size.y > size.z ? 1 : 2);
        Vector3 along = axis == 0 ? Vector3.right : axis == 1 ? Vector3.up : Vector3.forward;
        plume.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.FromToRotation(along, Vector3.forward));
        StoreArt.Bounds(art, plume.transform, out Bounds casing);
        StoreArt.Bounds(art, art, out Bounds round, f => f.transform.IsChildOf(plume.transform));
        plume.transform.localPosition = Vector3.forward * (round.min.z - casing.min.z);
        if (plume.TryGetComponent(out MeshRenderer drum)) UnityEngine.Object.DestroyImmediate(drum);
        if (plume.TryGetComponent(out MeshFilter drumShape)) UnityEngine.Object.DestroyImmediate(drumShape);
        TorchFx.Quiet(plume);
        return plume;
    }
}

internal sealed partial class VanguardFlight
{
    private string asatShortfall;
    private Vector3 asatLaunchDirection, asatClimb;

    private void InitAsat()
    {
        Vector3 velocity = launcher != null && launcher.rb != null ? launcher.rb.linearVelocity : missile.transform.forward * missile.speed;
        asatShortfall = ApogeeRules.Verdict(launchPos.y, velocity, LevelInfo.GetSpeedOfSound(launchPos.y));
        asatLaunchDirection = velocity.sqrMagnitude > 1f ? velocity.normalized : missile.transform.forward;
        asatClimb = ApogeeRules.ClimbDirection(bearing);
    }

    private void PlanAsat(GlobalPosition pos, float age)
    {
        bool aborted = asatShortfall != null;
        if (aborted ? age >= ApogeeRules.AbortAt : pos.y >= ApogeeRules.KillAltitude)
        {
            if (!aborted) SupportFrontState.AirAsat.Strike(missile.NetworkHQ);
            Detonate();
            return;
        }
        missile.SetAimpoint(pos + (aborted || age < ApogeeRules.HoldSeconds ? asatLaunchDirection : asatClimb) * 20000f, Vector3.zero);
    }
}
