using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Features.Vanguard.Domain;
using UnityEngine;

namespace BoscaliSummer.Features.Vanguard.Runtime
{
    internal sealed class GlaiveRoster : MonoBehaviour, ISceneService
    {
        private float next;

        public void ResetForScene()
        {
            next = 0f;
            HideRetiredMounts();
        }

        private void Update()
        {
            if (Time.unscaledTime < next) return;
            next = Time.unscaledTime + 1f;
            HideRetiredMounts();
        }

        private static bool Retired(WeaponMount mount) =>
            mount != null && GlaiveProfile.RetiredMount(mount.jsonKey);

        private static void HideRetiredMounts()
        {
            Encyclopedia encyclopedia = GameAccess.EncyclopediaOrNull;
            if (encyclopedia == null) return;
            foreach (AircraftDefinition def in encyclopedia.aircraft)
                if (def != null && def.unitPrefab != null)
                    HideRetiredMounts(def.unitPrefab.GetComponentInChildren<WeaponManager>(true));
            foreach (Aircraft aircraft in UnitRegistry.allAircraft)
                if (aircraft != null) HideRetiredMounts(aircraft.weaponManager);
        }

        private static void HideRetiredMounts(WeaponManager manager)
        {
            if (manager == null || manager.hardpointSets == null) return;
            foreach (HardpointSet set in manager.hardpointSets)
                set?.weaponOptions?.RemoveAll(Retired);
        }

        internal static void Sanitize(Aircraft aircraft, WeaponManager manager)
        {
            if (aircraft == null || aircraft.loadout?.weapons == null || manager == null) return;
            List<WeaponMount> weapons = aircraft.loadout.weapons;
            HardpointSet[] sets = manager.hardpointSets;
            for (int i = 0; i < weapons.Count; i++)
            {
                if (!Retired(weapons[i])) continue;
                string replacement = GlaiveProfile.SpectreMount(weapons[i].jsonKey);
                HardpointSet set = sets != null && i < sets.Length ? sets[i] : null;
                WeaponMount allowed = null;
                if (set?.weaponOptions != null)
                    foreach (WeaponMount option in set.weaponOptions)
                        if (option != null && string.Equals(option.jsonKey, replacement, StringComparison.Ordinal))
                        {
                            allowed = option;
                            break;
                        }
                weapons[i] = allowed;
            }
        }
    }
}
