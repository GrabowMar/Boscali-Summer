using System;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Features.Airframes.Domain;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>
/// Builds the SC-70 Hailstorm flechette gunpod from the stock 57 mm pod: a ring of muzzles fired together, ballistics,
/// collider, price and icon.
/// </summary>
internal static class HailstormStore
{
    private const string Donor = "gun_57mm_pod";
    private static readonly string[] Carriers =
    {
        "gun_57mm_pod",
        "gun_30mm_rotary_pod",
        "gun_20mm_pod",
        "gun_20mm_VTOLTrainer1_pod",
        "gun_12.7mm_pod",
        "RocketPod1_single",
        "AGM1_single",
    };

    private static Sprite cachedIcon;
    private static bool iconLookedUp;

    internal static void Reset()
    {
        cachedIcon = null;
        iconLookedUp = false;
    }

    public static void Register()
    {
        RuntimeStores.Add(new StoreRecipe
        {
            Key = VanguardKeys.HailstormMount,
            Donor = Donor,
            Carriers = Carriers,
            Build = Build,
            AiPicks = true,
        });
    }

    internal static bool IsHailstorm(Gun gun) =>
        gun != null && gun.info != null && gun.info.name == VanguardKeys.HailstormInfo;

    internal static void ApplyLabel(WeaponInfo info)
    {
        if (info == null || info.name != VanguardKeys.HailstormInfo) return;
        info.weaponName = HailstormProfile.Name;
        info.shortName = HailstormProfile.ShortName;
        info.description = HailstormProfile.Description;
        info.massPerRound = 0f;
        info.costPerRound = HailstormProfile.CostPerMuzzle;
        Sprite icon = GetIcon();
        if (icon != null) info.weaponIcon = icon;
    }

    private static void Build(WeaponMount mount)
    {
        GameObject root = mount.prefab;
        Gun gun = root.GetComponentInChildren<Gun>(true);
        if (gun == null) throw new InvalidOperationException("gun_57mm_pod prefab has no Gun component");

        WeaponInfo info = UnityEngine.Object.Instantiate(mount.info);
        info.name = VanguardKeys.HailstormInfo;
        info.weaponName = HailstormProfile.Name;
        info.shortName = HailstormProfile.ShortName;
        info.description = HailstormProfile.Description;
        // Mandatory Gun.SpawnBullet 12-muzzle mitigation: zero massPerRound here (HailstormMassTracker deducts
        // 1.79 kg once per shell) and split the $0.35M pod price across 24 shells x 12 muzzles.
        info.massPerRound = 0f;
        info.costPerRound = HailstormProfile.CostPerMuzzle;
        info.fireInterval = HailstormProfile.FireIntervalS;
        info.muzzleVelocity = HailstormProfile.MuzzleVelocityMs;
        info.maxSpeed = HailstormProfile.MuzzleVelocityMs;
        info.dragCoef = HailstormProfile.DragCoef;
        info.pierceDamage = HailstormProfile.PierceDamage;
        info.blastDamage = HailstormProfile.BlastDamage;
        info.effectiveness = new RoleIdentity
        {
            antiAir = 0.65f,
            antiMissile = 0.45f,
            antiSurface = 0.45f,
        };
        info.targetRequirements = new TargetRequirements
        {
            minRange = 50f,
            maxRange = 900f,
            maxSpeed = 320f,
        };
        Sprite icon = GetIcon();
        if (icon != null) info.weaponIcon = icon;

        gun.info = info;
        gun.fireRate = HailstormProfile.FireRateRpm;
        gun.fireInterval = HailstormProfile.FireIntervalS;
        gun.ammo = HailstormProfile.ShellCount;
        gun.magazineCapacity = HailstormProfile.ShellCount;
        gun.maxMagazines = 0;
        gun.magazines = 0;
        gun.muzzleVelocity = HailstormProfile.MuzzleVelocityMs;
        gun.bulletSpread = HailstormProfile.BulletSpreadMs;
        gun.bulletSelfDestruct = HailstormProfile.SelfDestructS;
        gun.recoilImpulse = HailstormProfile.RecoilImpulse;
        gun.tracerRatio = 2;
        gun.tracerColor = new Color(1f, 0.82f, 0.35f, 1f);
        gun.tracerSize = 0.42f;
        gun.guidedProjectile = null;

        Transform anchorMuzzle = gun.muzzles != null && gun.muzzles.Length > 0 && gun.muzzles[0] != null
            ? gun.muzzles[0]
            : gun.transform;
        Transform muzzleParent = anchorMuzzle.parent != null ? anchorMuzzle.parent : gun.transform;
        // Only the place comes from the art: its joints keep Blender's axes under a hundredfold scale.
        Vector3 basePos = anchorMuzzle.position;
        Quaternion baseRot = anchorMuzzle.rotation;

        GameObject art = StoreArt.Replace(root.transform, StoreArt.Hailstorm, f => f.GetComponent<ParticleSystemRenderer>() != null);
        if (art != null && StoreArt.Bounds(root.transform, art.transform, out Bounds hung))
        {
            art.transform.localPosition -= Vector3.up * hung.max.y;
            if (StoreArt.Bounds(root.transform, art.transform, out Bounds fitted))
            {
                // Replace the tall donor gun_57mm_pod collider (-1.10 m) with a box fitted to the Hailstorm art (-0.45 m).
                foreach (Collider oldCol in root.GetComponentsInChildren<Collider>(true))
                    if (oldCol != null) UnityEngine.Object.DestroyImmediate(oldCol);
                BoxCollider podCol = root.AddComponent<BoxCollider>();
                podCol.center = fitted.center;
                podCol.size = fitted.size;
            }
        }
        if (art != null)
        {
            Transform artMuzzle = StoreArt.Joint(art.transform, "Muzzle");
            if (artMuzzle != null) basePos = artMuzzle.position;
        }

        var muzzles = new Transform[HailstormProfile.MuzzleCount];
        for (int i = 0; i < HailstormProfile.MuzzleCount; i++)
        {
            var go = new GameObject("HailstormMuzzle_" + i);
            go.transform.SetParent(muzzleParent, false);
            go.transform.SetPositionAndRotation(
                basePos + baseRot * HailstormProfile.MuzzleRingOffset(i),
                baseRot);
            muzzles[i] = go.transform;
        }
        gun.muzzles = muzzles;

        if (gun.gameObject.GetComponent<HailstormMassTracker>() == null)
            gun.gameObject.AddComponent<HailstormMassTracker>();

        mount.info = info;
        mount.mountName = HailstormProfile.Name;
        mount.ammo = HailstormProfile.ShellCount;
        mount.emptyMass = HailstormProfile.EmptyMassKg;
        mount.mass = HailstormProfile.LoadedMassKg;
        mount.emptyCost = VanguardPrices.Mount(VanguardKeys.HailstormMount);
    }

    private static Sprite GetIcon()
    {
        if (iconLookedUp) return cachedIcon;
        iconLookedUp = true;
        cachedIcon = AssetStore.Sprite("BoscaliSummer.Vanguard.Icons.Hailstorm_Icon.png", 100f, 1024 * 1024);
        return cachedIcon;
    }
}

internal sealed class HailstormMassTracker : MonoBehaviour
{
    private Hardpoint boundHardpoint;
    private float appliedMassKg;

    internal float AppliedMassKg => appliedMassKg;

    internal void OnAttached(Gun gun, Hardpoint hardpoint)
    {
        ReleaseMass();
        boundHardpoint = hardpoint;
        SyncAmmoMass(gun != null ? gun.ammo : HailstormProfile.ShellCount);
    }

    internal void OnShotFired(Gun gun)
    {
        if (gun == null) return;
        // Gun.FixedUpdate decrements ammo right after SpawnBullet returns, so deduct for (ammo - 1).
        SyncAmmoMass(Mathf.Max(0, gun.ammo - 1));
    }

    // Gun.Rearm restores ammo without calling SpawnBullet; the pod weighs full again.
    internal void OnRearmed(Gun gun) => SyncAmmoMass(gun != null ? gun.ammo : 0);

    // Partial loadout level changes alter Gun.ammo directly; keep the hardpoint mass matched.
    internal void OnAmmoLevelChanged(Gun gun) => SyncAmmoMass(gun != null ? gun.ammo : 0);

    internal void SyncAmmoMass(int remainingShells)
    {
        if (boundHardpoint == null) return;
        float desired = HailstormProfile.RemainingAmmoMassKg(remainingShells);
        float delta = desired - appliedMassKg;
        if (Mathf.Abs(delta) < 1e-3f) return;
        boundHardpoint.ModifyMass(delta);
        appliedMassKg = desired;
    }

    private void OnDestroy() => ReleaseMass();

    private void ReleaseMass()
    {
        if (boundHardpoint != null && appliedMassKg > 0f)
            boundHardpoint.ModifyMass(-appliedMassKg);
        appliedMassKg = 0f;
        boundHardpoint = null;
    }
}
