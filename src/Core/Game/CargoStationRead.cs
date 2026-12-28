using System;
using UnityEngine;

namespace BoscaliSummer.Core.Game;

internal enum CargoKind : byte { None, Cargo, Troops, Paratroopers, Glider }

/// <summary>
/// Tells whether a weapon station carries cargo, troops, paratroopers or a glider, whether it drops on a landing zone, and
/// how many soldiers are still aboard.
/// </summary>
internal static class CargoStationRead
{
    public static WeaponMount Mount(Weapon weapon) => weapon != null ? weapon.mount : null;

    private static string Key(Weapon weapon) => Mount(weapon) is WeaponMount mount ? mount.jsonKey : null;

    private static bool Is(string key, string root) => key != null &&
        (key == root || key.StartsWith(root + "_", StringComparison.Ordinal));

    public static CargoKind KindOf(WeaponStation station)
    {
        if (station == null) return CargoKind.None;
        CargoKind kind = station.Cargo || station.WeaponInfo != null &&
            (station.WeaponInfo.cargo || station.WeaponInfo.sling) ? CargoKind.Cargo : CargoKind.None;
        if (station.WeaponInfo != null && station.WeaponInfo.troops) kind = CargoKind.Troops;
        foreach (Weapon weapon in station.Weapons)
        {
            string key = Key(weapon);
            if (Is(key, "VG_Hamilcar") || Is(key, "VG_HawcX") || Is(key, "VG_Kestrel")) return CargoKind.Glider;
            if (key == "AB_Paratroopers_x16" || key == "AB_Paratroopers_x8") return CargoKind.Paratroopers;
            if (weapon is MountedTroops) kind = CargoKind.Troops;
        }
        return kind;
    }

    public static bool UsesLandingZone(WeaponStation station)
    {
        if (station == null) return false;
        foreach (Weapon weapon in station.Weapons)
        {
            string key = Key(weapon);
            if (key == "AB_Paratroopers_x16" || key == "AB_Paratroopers_x8" || Is(key, "VG_Hamilcar") || Is(key, "VG_HawcX")) return true;
        }
        return false;
    }

    public static bool IsHamilcar(WeaponStation station)
    {
        if (station == null) return false;
        foreach (Weapon weapon in station.Weapons) if (Is(Key(weapon), "VG_Hamilcar")) return true;
        return false;
    }

    public static void ReadAmmo(WeaponStation station, out int ammo, out int max)
    {
        ammo = station != null ? Mathf.Max(0, station.Ammo) : 0;
        max = station != null ? Mathf.Max(ammo, station.FullAmmo) : 0;
        if (station == null) return;
        int aboard = 0, capacity = 0;
        bool troops = false;
        foreach (Weapon weapon in station.Weapons)
        {
            if (!(weapon is MountedTroops passengers)) continue;
            troops = true;
            if (passengers.IsAttached()) aboard += Mathf.Max(0, passengers.ammo);
            capacity += Mathf.Max(0, Mount(passengers) is WeaponMount mount ? mount.ammo : passengers.ammo);
        }
        if (!troops) return;
        ammo = aboard;
        max = Mathf.Max(aboard, capacity);
    }
}
