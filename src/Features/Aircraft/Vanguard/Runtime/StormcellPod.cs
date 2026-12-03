using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Modules;
using BoscaliSummer.Features.Vanguard.Domain;

namespace BoscaliSummer.Features.Vanguard.Runtime
{
    internal static class StormcellPod
    {
        internal static readonly string[] Carriers = { "SpecialFlarePod", "ECMPod1", "ARM1_single" };
        public static readonly Type[] PatchTypes = Array.Empty<Type>();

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
                boost = new RateBoost { Original = supply.chargePerRPM, OriginalMax = supply.maxCharge };
                Boosts[supply] = boost;
                supply.chargePerRPM = boost.Original * PodRules.ChargeRateScale;
            }
            boost.Pods++;
            float baseMax = boost.OriginalMax;
            float extra = PodRules.ExtraCapacity(baseMax);
            supply.ModifyCapacitance(extra);
            supply.enabled = true;
            if (!logged)
            {
                logged = true;
                Debug.Log("[Vanguard] STORMCELL: vanilla maxCharge " + baseMax + " -> +" + extra + ", chargePerRPM " + supply.chargePerRPM);
            }
            return extra;
        }

        internal static void Unfit(PowerSupply supply, float extra)
        {
            supply.ModifyCapacitance(-extra);
            supply.charge = Mathf.Min(supply.charge, supply.maxCharge);
            if (Boosts.TryGetValue(supply, out RateBoost boost) && --boost.Pods <= 0)
            {
                supply.chargePerRPM = boost.Original;
                Boosts.Remove(supply);
            }
            supply.enabled = true;
        }

        internal static int Fitted(PowerSupply supply) =>
            supply != null && Boosts.TryGetValue(supply, out RateBoost boost) ? boost.Pods : 0;

        private static void PruneDestroyed()
        {
            foreach (PowerSupply key in Boosts.Keys) if (key == null) Gone.Add(key);
            for (int i = 0; i < Gone.Count; i++) Boosts.Remove(Gone[i]);
            Gone.Clear();
        }
    }

    internal sealed class StormcellUnit : Weapon, IHiddenPod
    {
        private PowerSupply supply;
        private float extra;
        private Aircraft carrier;
        private UnitPart mountedPart;
        private Transform rotor;

        public override void AttachToHardpoint(Aircraft aircraft, Hardpoint hardpoint, WeaponMount weaponMount)
        {
            if (mountedPart != null) mountedPart.onPartDetached -= OnPartDetached;
            base.AttachToHardpoint(aircraft, hardpoint, weaponMount);
            carrier = aircraft;
            mountedPart = hardpoint.part;
            if (mountedPart != null) mountedPart.onPartDetached += OnPartDetached;
            if (rotor == null) rotor = StoreArt.Joint(transform, "Rotor");
            if (isActiveAndEnabled) BindSupply();
        }

        public override float GetMass() => 0f;

        private void Update()
        {
            if (rotor != null && carrier != null && !carrier.disabled)
                rotor.Rotate(transform.forward, Mathf.Min(carrier.speed * 30f, 4300f) * Time.deltaTime, Space.World);
        }

        private void OnEnable() => BindSupply();

        private void BindSupply()
        {
            bool attached = mountedPart == null || !mountedPart.IsDetached();
            PowerSupply next = carrier != null && !carrier.disabled && attached ? carrier.GetPowerSupply() : null;
            if (next == supply) return;
            ReleaseSupply();
            supply = next;
            if (supply != null) extra = StormcellPod.Fit(supply);
        }

        private void OnDisable() => ReleaseSupply();

        private void OnPartDetached(UnitPart _) => ReleaseSupply();

        private void OnDestroy()
        {
            if (mountedPart != null) mountedPart.onPartDetached -= OnPartDetached;
            ReleaseSupply();
        }

        private void ReleaseSupply()
        {
            if (supply != null) StormcellPod.Unfit(supply, extra);
            supply = null;
            extra = 0f;
        }
    }
}
