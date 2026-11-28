using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Core.Modules;
using BoscaliSummer.Features.Vanguard.Domain;
using BoscaliSummer.Features.Vanguard.Presentation;

namespace BoscaliSummer.Features.Vanguard.Runtime
{
    internal static class StormcellPod
    {
        internal static readonly string[] Carriers = { "SpecialFlarePod", "ECMPod1", "ARM1_single" };
        public static readonly Type[] PatchTypes = new Type[0];

        private static readonly AccessTools.FieldRef<PowerSupply, float> MaxCharge = Ref("maxCharge"), ChargeRate = Ref("chargePerRPM");
        private static readonly Dictionary<PowerSupply, RateBoost> Boosts = new Dictionary<PowerSupply, RateBoost>();
        private static readonly List<PowerSupply> Gone = new List<PowerSupply>();
        private static bool logged;

        private sealed class RateBoost
        {
            public float Original, OriginalMax;
            public int Pods;
        }

        public static void Register(ModuleContext context) =>
            RuntimeStores.Add(new StoreRecipe
            {
                Key = VanguardKeys.StormcellMount, Donor = "ECMPod1", Carriers = Carriers,
                Build = mount => HidePod<StormcellUnit>(mount, "PCU-9 Stormcell", 180f, 0.4f, StoreArt.Stormcell)
            });

        internal static void HidePod<T>(WeaponMount mount, string name, float massKg, float cost, string art) where T : Weapon, IHiddenPod
        {
            Debug.Log("[Vanguard] " + name + " donor " + mount.jsonKey + ": emptyMass " + mount.emptyMass + ", emptyCost " + mount.emptyCost);
            foreach (Weapon weapon in mount.prefab.GetComponentsInChildren<Weapon>(true)) UnityEngine.Object.DestroyImmediate(weapon);
            foreach (Countermeasure cm in mount.prefab.GetComponentsInChildren<Countermeasure>(true)) UnityEngine.Object.DestroyImmediate(cm);
            StoreArt.Replace(mount.prefab.transform, art);
            mount.prefab.AddComponent<T>();
            mount.countermeasure = mount.radar = mount.turret = false;
            mount.info = null;
            mount.mountName = name;
            mount.emptyMass = massKg;
            mount.emptyCost = cost;
        }

        internal static float Fit(PowerSupply supply)
        {
            PruneDestroyed();

            if (!Boosts.TryGetValue(supply, out RateBoost boost))
            {
                boost = new RateBoost { Original = ChargeRate != null ? ChargeRate(supply) : 0f, OriginalMax = MaxCharge != null ? MaxCharge(supply) : 0f };
                Boosts[supply] = boost;
                if (ChargeRate != null) ChargeRate(supply) = boost.Original * PodRules.ChargeRateScale;
            }
            boost.Pods++;
            float baseMax = boost.OriginalMax;
            float extra = PodRules.ExtraCapacity(baseMax);
            supply.ModifyCapacitance(extra);
            supply.enabled = true;
            if (!logged)
            {
                logged = true;
                Debug.Log("[Vanguard] STORMCELL: vanilla maxCharge " + baseMax + " -> +" + extra + ", chargePerRPM " + (ChargeRate != null ? ChargeRate(supply) : 0f));
            }
            return extra;
        }

        internal static void Unfit(PowerSupply supply, float extra)
        {
            supply.ModifyCapacitance(-extra);
            if (Boosts.TryGetValue(supply, out RateBoost boost) && --boost.Pods <= 0)
            {
                if (ChargeRate != null) ChargeRate(supply) = boost.Original;
                Boosts.Remove(supply);
            }
            supply.enabled = true;
        }

        private static void PruneDestroyed()
        {
            foreach (PowerSupply key in Boosts.Keys) if (key == null) Gone.Add(key);
            for (int i = 0; i < Gone.Count; i++) Boosts.Remove(Gone[i]);
            Gone.Clear();
        }

        private static AccessTools.FieldRef<PowerSupply, float> Ref(string field)
        {
            try { return AccessTools.Field(typeof(PowerSupply), field) != null ? AccessTools.FieldRefAccess<PowerSupply, float>(field) : null; }
            catch (Exception) { return null; }
        }
    }

    internal sealed class StormcellUnit : Weapon, IHiddenPod
    {
        private PowerSupply supply;
        private float extra;
        private Aircraft carrier;
        private Transform rotor;

        public override void AttachToHardpoint(Aircraft aircraft, Hardpoint hardpoint, WeaponMount weaponMount)
        {
            base.AttachToHardpoint(aircraft, hardpoint, weaponMount);
            carrier = aircraft;
            if (rotor == null) rotor = StoreArt.Joint(transform, "Rotor");
            if (supply != null) return;
            supply = aircraft.GetPowerSupply();
            if (supply != null) extra = StormcellPod.Fit(supply);
        }

        public override float GetMass() => 0f;

        private void Update()
        {
            if (rotor != null && carrier != null)
                rotor.Rotate(transform.forward, Mathf.Min(carrier.speed * 30f, 4300f) * Time.deltaTime, Space.World);
        }

        private void OnDestroy()
        {
            if (supply != null) StormcellPod.Unfit(supply, extra);
            supply = null;
        }
    }
}
