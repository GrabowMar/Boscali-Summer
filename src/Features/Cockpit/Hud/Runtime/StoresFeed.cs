using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Hud.Domain;
using BoscaliSummer.Features.Hud.Domain.Scope;
using BoscaliSummer.Features.Hud.Presentation;
using BoscaliSummer.Features.Hud.Presentation.Scope;
using BoscaliSummer.Features.Hud.Presentation.Scope.Pages;
using BoscaliSummer.Core.Util;

namespace BoscaliSummer.Features.Hud.Runtime
{
    internal sealed class StoresFeed
    {
        private static readonly AccessTools.FieldRef<WeaponManager, bool> GunsLinked = FieldRefs.OrNull<WeaponManager, bool>("gunsLinked");
        private static readonly AccessTools.FieldRef<Gun, float> GunReload = FieldRefs.OrNull<Gun, float>("reloadTime");
        private static readonly AccessTools.FieldRef<MissileLauncher, float> LauncherReload = FieldRefs.OrNull<MissileLauncher, float>("reloadTime");
        private static readonly AccessTools.FieldRef<PowerSupply, float> MaxCharge = FieldRefs.OrNull<PowerSupply, float>("maxCharge");
        private static readonly AccessTools.FieldRef<CombatHUD, HUDWeaponState> WeaponStateRef = FieldRefs.OrNull<CombatHUD, HUDWeaponState>("weaponState");

        private static readonly AccessTools.FieldRef<HUDMissileState, bool> AllMet = FieldRefs.OrNull<HUDMissileState, bool>("allRequirementsMet");

        private readonly StoreStation[] stations = new StoreStation[StoresScope.MaxStations];
        private readonly string[] names = new string[StoresScope.MaxStations];
        private readonly int[] icons = new int[StoresScope.MaxStations];
        private readonly WeaponInfo[] namedFor = new WeaponInfo[StoresScope.MaxStations];
        private readonly bool[] namedCargo = new bool[StoresScope.MaxStations];
        private readonly CapacitorTrend trend = new CapacitorTrend();
        private StoresScope cache;
        private bool valid;

        public bool Read(out StoresScope data)
        {
            data = cache;
            return valid;
        }

        public void Update(Aircraft aircraft, BoardFrame frame, CombatHUD combat)
        {
            cache = default;
            valid = false;
            if (aircraft == null || aircraft.disabled) { trend.Reset(); return; }
            cache.Stations = stations;
            cache.Selected = -1;
            cache.Cm = frame.Cm;
            cache.CmCount = frame.CmCount;
            if (aircraft.weaponManager != null && aircraft.weaponStations != null) Stations(aircraft, aircraft.weaponManager, combat);
            Capacitor(aircraft, frame.Now);
            valid = cache.Selected >= 0 || cache.CmCount > 0 || cache.HasCap;
        }

        private void Stations(Aircraft aircraft, WeaponManager manager, CombatHUD combat)
        {
            List<WeaponStation> list = aircraft.weaponStations;
            WeaponStation current = manager.currentWeaponStation;
            float level = Time.timeSinceLevelLoad;
            int count = 0, slot = 0;

            for (int i = 0; i < list.Count && count < stations.Length; i++)
            {
                WeaponStation s = list[i];
                WeaponInfo info = s != null ? s.WeaponInfo : null;
                if (info == null) continue;
                var flags = new WeaponFlags
                {
                    Gun = info.gun, Energy = info.energy, Bomb = info.bomb || info.glideBomb, Missile = info.missile, Jammer = info.jammer,
                    Cargo = info.cargo || info.troops || info.sling, Launcher = s.Weapons.Count > 0 && s.Weapons[0] is MissileLauncher,
                    AntiAir = info.effectiveness.antiAir, AntiSurface = info.effectiveness.antiSurface,
                };
                StoreClass cls = StoresMath.ClassOf(flags);
                CargoStationRead.ReadAmmo(s, out int ammo, out int max);
                var q = new StoreStation
                {
                    Class = cls, Name = NameOf(count, s, info), Ammo = ammo, Max = max, Slot = cls == StoreClass.Gun ? 0 : ++slot,
                    Reloading = s.Reloading, ReloadElapsed = float.NaN, ReloadLeftS = float.NaN, FiredAgeS = level - s.LastFiredTime, Icon = icons[count],
                };
                if (s.Reloading) Reload(s, ref q);
                stations[count] = q;
                if (ReferenceEquals(s, current))
                {
                    cache.Selected = count;
                    cache.Safe = s.SafetyIsOn(aircraft);
                    cache.Link = manager.HasMultipleGuns() && NativeRefs.Get(GunsLinked, manager);
                    cache.TurretAuto = s.HasTurret() && combat != null && combat.turretAutoControl;
                    cache.Targets = manager.GetTargetList()?.Count ?? 0;
                    cache.Salvo = Salvo(info);
                    cache.InRange = InRange(cache.Safe, cache.Targets, combat);
                }
                count++;
            }
            cache.StationCount = count;
        }

        internal static bool Salvo(WeaponInfo info) => !info.gun && !info.sling && info.fireInterval != 0f;

        internal static bool InRange(bool safe, int targets, CombatHUD combat) =>
            !safe && targets > 0 && combat != null && NativeRefs.Get(WeaponStateRef, combat) is HUDMissileState ms && NativeRefs.Get(AllMet, ms);

        private string NameOf(int index, WeaponStation s, WeaponInfo info)
        {
            if (!ReferenceEquals(namedFor[index], info) || namedCargo[index] != s.Cargo || names[index] == null)
            {
                namedFor[index] = info;
                namedCargo[index] = s.Cargo;
                icons[index] = StoreIcons.Id(info.weaponIcon);
                names[index] = (s.Cargo ? "Cargo (" + info.weaponName + ")" : info.weaponName ?? "").ToUpperInvariant();
            }
            return names[index];
        }

        private static void Reload(WeaponStation s, ref StoreStation q)
        {
            if (s.Weapons.Count == 0) return;
            float progress = Mathf.Clamp01(s.GetReloadStatusMax());
            float total;
            if (s.Weapons[0] is Gun gun)
            {
                total = NativeRefs.Get(GunReload, gun);
                q.ReloadElapsed = 1f - progress;
                if (total > 0f) q.ReloadLeftS = progress * total;
            }
            else if (s.Weapons[0] is MissileLauncher launcher)
            {
                total = NativeRefs.Get(LauncherReload, launcher);
                q.ReloadElapsed = progress;
                if (total > 0f) q.ReloadLeftS = (1f - progress) * total;
            }
        }

        private void Capacitor(Aircraft aircraft, float now)
        {
            PowerSupply supply = aircraft.GetPowerSupply();
            if (supply == null || supply.Users <= 0) { trend.Reset(); return; }
            float kj = supply.GetChargeKJ(), max = NativeRefs.Get(MaxCharge, supply);
            if (!(max > 0f))
            {
                float share = supply.GetCharge();
                max = share > 0.001f ? kj / share : kj;
            }
            cache.HasCap = true;
            cache.CapKj = kj;
            cache.CapMaxKj = max;
            cache.CapRate = trend.Push(now, kj);
        }

        public void Clear()
        {
            valid = false;
            trend.Reset();
        }
    }
}
