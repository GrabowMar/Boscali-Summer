using System.Collections.Generic;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Domain;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

// Weapons and armour a ground vehicle does not take over from its donor. Runs once on the inactive template prefab. Every
// WeaponInfo and armour changed here is a private copy: the stock vehicles keep theirs.
internal static class GroundArms
{
    private static readonly List<WeaponInfo> infos = new List<WeaponInfo>();

    internal static void Release()
    {
        foreach (WeaponInfo info in infos)
            if (info != null) Object.Destroy(info);
        infos.Clear();
    }

    // The donor's gun in another calibre; its flash, sound, tracer colour and icon stay.
    internal static void SetGun(Turret turret, Gun gun, GroundGun calibre)
    {
        if (gun == null || gun.info == null || calibre == null) return;
        WeaponInfo info = Object.Instantiate(gun.info);
        infos.Add(info);
        info.name = calibre.Key;
        info.weaponName = calibre.Name;
        info.shortName = calibre.ShortName;
        info.description = calibre.Description;
        info.muzzleVelocity = info.maxSpeed = calibre.VelocityMs; // a gun's -1 breaks the aim solver's lead
        info.dragCoef = calibre.Drag;
        info.fireInterval = calibre.IntervalS;
        info.pierceDamage = calibre.Pierce;
        info.blastDamage = calibre.Blast;
        info.armorTierEffectiveness = calibre.ArmorTier;
        info.massPerRound = calibre.RoundKg;
        info.costPerRound = calibre.RoundCost;
        info.effectiveness = new RoleIdentity { antiSurface = calibre.AntiSurface, antiAir = calibre.AntiAir, antiMissile = calibre.AntiMissile };
        info.targetRequirements.minAltitude = 0f;
        info.targetRequirements.maxAltitude = Mathf.Max(info.targetRequirements.maxAltitude, calibre.RangeM);
        info.targetRequirements.minRange = 0f;
        info.targetRequirements.maxRange = calibre.RangeM; // Turret.SetTarget copies this over the turret's own range
        info.targetRequirements.maxSpeed = calibre.MaxTargetSpeedMs;

        gun.info = info;
        gun.muzzleVelocity = calibre.VelocityMs;
        gun.fireRate = calibre.RateRpm; // Gun.Awake derives the interval from it
        gun.fireInterval = calibre.IntervalS;
        gun.startLoaded = true;
        gun.magazineCapacity = gun.ammo = calibre.Rounds; // one belt
        gun.magazines = gun.maxMagazines = 0;
        gun.bulletSpread = calibre.SpreadMs;
        gun.bulletSelfDestruct = calibre.LifeS;
        gun.recoilImpulse = calibre.ImpulseNs;
        gun.tracerSize = calibre.TracerSize;
        Arm(turret, gun, info, calibre.Rounds);
    }

    // The destroyer's railgun as our mount has it. Mounts of one kind share the weapon info: the HUD counts them as one group.
    internal static void SetRailgun(Gun gun, GroundRailgun rail)
    {
        if (gun == null || gun.info == null) return;
        WeaponInfo info = infos.Find(known => known != null && known.name == rail.Key);
        if (info == null)
        {
            info = Object.Instantiate(gun.info);
            infos.Add(info);
            info.name = rail.Key;
            info.weaponName = rail.Name;
            info.shortName = rail.ShortName;
            info.description = rail.Description;
            info.muzzleVelocity = info.maxSpeed = rail.VelocityMs;
            info.fireInterval = rail.IntervalS;
            info.dragCoef = Mathf.Min(info.dragCoef, rail.Drag);
            info.gravMult = 1f;
            info.pierceDamage = Mathf.Max(info.pierceDamage, rail.Pierce);
            info.blastDamage = Mathf.Max(info.blastDamage, rail.Blast);
            info.armorTierEffectiveness = Mathf.Max(info.armorTierEffectiveness, rail.ArmorTier);
            info.targetRequirements.minRange = rail.MinRangeM;
            info.targetRequirements.maxRange = rail.MaxRangeM;
            info.targetRequirements.minAltitude = 0f;
            info.effectiveness.antiSurface = Mathf.Max(info.effectiveness.antiSurface, rail.AntiSurface);
            info.gun = true;
        }
        gun.info = info;
        gun.muzzleVelocity = rail.VelocityMs;
        gun.fireRate = rail.RateRpm;
        gun.fireInterval = rail.IntervalS;
        gun.startLoaded = true;
        gun.magazineCapacity = gun.ammo = rail.Rounds;
        gun.magazines = gun.maxMagazines = 0;
        gun.bulletSpread = rail.SpreadMs;
        gun.bulletSelfDestruct = rail.LifeS;
        gun.recoilImpulse = rail.ImpulseNs;
        gun.guidedProjectile = null;
    }

    // The missile of a stock launcher, its weapon info, rate and kick, in the donor's launcher. Without that vehicle the
    // donor's own missile stays.
    internal static void SetMissile(Turret turret, MissileLauncher launcher, string stockKey, int rounds)
    {
        if (launcher == null) return;
        SetRounds(turret, launcher, rounds);
        MissileLauncher stock = Encyclopedia.Lookup.TryGetValue(stockKey, out UnitDefinition found) && found != null && found.unitPrefab != null
            ? found.unitPrefab.GetComponentInChildren<MissileLauncher>(true) : null;
        if (stock == null || stock.missile == null || stock.info == null)
        {
            ModLog.WarnOnce("ground.missile." + stockKey, "stock launcher on " + stockKey + " not found; its missile is not used");
            return;
        }
        launcher.missile = stock.missile;
        launcher.info = stock.info;
        Copy(GameRefs.GroundRefs.LauncherFireIntervalRef, stock, launcher);
        Copy(GameRefs.GroundRefs.LauncherReloadTimeRef, stock, launcher);
        Copy(GameRefs.GroundRefs.LauncherEjectionVelocityRef, stock, launcher);
        Arm(turret, launcher, stock.info, rounds);
    }

    // Missiles on board, in the launcher and in the station that counts them.
    internal static void SetRounds(Turret turret, MissileLauncher launcher, int rounds)
    {
        if (launcher == null) return;
        launcher.ammo = rounds;
        Arm(turret, launcher, launcher.info, rounds);
    }

    // Takes a weapon the vehicle does not carry off the donor's turret, its station and its object with it.
    internal static void Drop(Turret turret, Weapon weapon)
    {
        if (turret == null || weapon == null || turret.weaponStations == null) return;
        var kept = new List<WeaponStation>(turret.weaponStations.Length);
        foreach (WeaponStation station in turret.weaponStations)
        {
            if (station != null && station.Weapons != null && station.Weapons.Remove(weapon) && station.Weapons.Count == 0) continue;
            kept.Add(station);
        }
        if (kept.Count == 0) return; // its only weapon: an unarmed Turret would throw
        turret.weaponStations = kept.ToArray();
        if (turret.currentWeaponStation != null && !kept.Contains(turret.currentWeaponStation)) turret.currentWeaponStation = kept[0];
        Object.DestroyImmediate(weapon.gameObject);
    }

    // Every part of the vehicle gets the hull armour of a stock one: a pickup on an 8x8's prefab would shrug off rifle fire.
    internal static void SetArmor(GroundBuild build, string stockKey)
    {
        if (stockKey == null) return;
        UnitPart hull = Encyclopedia.Lookup.TryGetValue(stockKey, out UnitDefinition found) && found != null && found.unitPrefab != null
            ? found.unitPrefab.GetComponentInChildren<UnitPart>(true) : null;
        if (hull == null || hull.armorProperties == null)
        {
            ModLog.WarnOnce("ground.armor." + stockKey, "armour of " + stockKey + " not found; " + build.Spec.Code + " keeps its donor's");
            return;
        }
        ArmorProperties worn = hull.armorProperties;
        foreach (UnitPart part in build.Prefab.GetComponentsInChildren<UnitPart>(true))
            part.armorProperties = new ArmorProperties
            {
                pierceArmor = worn.pierceArmor,
                blastArmor = worn.blastArmor,
                fireArmor = worn.fireArmor,
                pierceTolerance = worn.pierceTolerance,
                blastTolerance = worn.blastTolerance,
                fireTolerance = worn.fireTolerance,
                overpressureLimit = worn.overpressureLimit,
            };
    }

    // The turret aims, chooses targets and counts rounds by its station, not by the weapon.
    private static void Arm(Turret turret, Weapon weapon, WeaponInfo info, int rounds)
    {
        if (turret == null || turret.weaponStations == null) return;
        foreach (WeaponStation station in turret.weaponStations)
        {
            if (station == null || station.Weapons == null || !station.Weapons.Contains(weapon)) continue;
            station.WeaponInfo = info;
            station.Ammo = station.FullAmmo = rounds;
        }
    }

    private static void Copy<T>(HarmonyLib.AccessTools.FieldRef<MissileLauncher, T> field, MissileLauncher from, MissileLauncher to)
    {
        if (field != null) field(to) = field(from);
    }
}
