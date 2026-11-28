using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Modules;
using BoscaliSummer.Features.Vanguard.Domain;

namespace BoscaliSummer.Features.Vanguard.Runtime
{
    internal static class WatchtowerPod
    {
        public static readonly Type[] PatchTypes = new Type[0];

        private static readonly AccessTools.FieldRef<MissileWarning, float> DetectionRange = Ref();

        private static readonly Dictionary<Aircraft, int> Fitted = new Dictionary<Aircraft, int>();

        private static readonly Dictionary<MissileWarning, float> Raised = new Dictionary<MissileWarning, float>();

        public static void Register(ModuleContext context)
        {
            RuntimeStores.Add(new StoreRecipe
            {
                Key = VanguardKeys.WatchtowerMount, Donor = "JammingPod1", Carriers = StormcellPod.Carriers,
                Build = mount => StormcellPod.HidePod<WatchtowerUnit>(mount, "ASQ-30 Watchtower", 150f, 0.5f, StoreArt.Watchtower)
            });
            context.AddSceneService<WatchtowerService>(60);
        }

        public static float LinkScale(Unit launcher)
        {
            WeaponMount pod = RuntimeStores.Mount(VanguardKeys.WatchtowerMount);
            HardpointSet[] sets = pod != null && launcher is Aircraft aircraft && aircraft.weaponManager != null ? aircraft.weaponManager.hardpointSets : null;
            if (sets != null)
                foreach (HardpointSet set in sets)
                    if (set != null && set.weaponMount == pod) return PodRules.LinkScale(true);
            return PodRules.LinkScale(false);
        }

        internal static void Add(Aircraft aircraft)
        {
            Fitted.TryGetValue(aircraft, out int n);
            Fitted[aircraft] = n + 1;
        }

        internal static void Remove(Aircraft aircraft)
        {
            if (!Fitted.TryGetValue(aircraft, out int n)) return;
            if (n > 1) { Fitted[aircraft] = n - 1; return; }
            Fitted.Remove(aircraft);
            MissileWarning warning = aircraft != null ? aircraft.GetMissileWarningSystem() : null;
            if (warning != null && Raised.TryGetValue(warning, out float original))
            {
                if (DetectionRange != null) DetectionRange(warning) = original;
                Raised.Remove(warning);
            }
        }

        internal static void Reset()
        {
            Fitted.Clear();
            Raised.Clear();
        }

        internal static void Snapshot(List<Aircraft> into)
        {
            into.Clear();
            foreach (Aircraft aircraft in Fitted.Keys) into.Add(aircraft);
        }

        internal static void RaiseWarning(Aircraft aircraft)
        {
            MissileWarning warning = aircraft.GetMissileWarningSystem();
            if (DetectionRange == null || warning == null || Raised.ContainsKey(warning) || !GameManager.GetLocalAircraft(out Aircraft me) || me != aircraft) return;
            float original = DetectionRange(warning);
            Raised[warning] = original;
            DetectionRange(warning) = PodRules.MawsRange(original);
            Debug.Log("[Vanguard] WATCHTOWER MAWS: detectionRange " + original + " -> " + DetectionRange(warning));
        }

        private static AccessTools.FieldRef<MissileWarning, float> Ref()
        {
            try { return AccessTools.Field(typeof(MissileWarning), "detectionRange") != null ? AccessTools.FieldRefAccess<MissileWarning, float>("detectionRange") : null; }
            catch (Exception) { return null; }
        }
    }

    internal sealed class WatchtowerService : MonoBehaviour, ISceneService
    {
        private readonly List<Aircraft> carriers = new List<Aircraft>();
        private readonly List<Unit> scratch = new List<Unit>();
        private float nextMaws, nextIrst, nextEsm;

        public void ResetForScene()
        {
            WatchtowerPod.Reset();
            nextMaws = nextIrst = nextEsm = 0f;
        }

        private void Update()
        {
            float now = Time.time;
            if (now < nextMaws && now < nextIrst && now < nextEsm) return;
            WatchtowerPod.Snapshot(carriers);
            if (carriers.Count == 0) return;
            try
            {
                if (now >= nextMaws)
                {
                    nextMaws = now + 1f;
                    foreach (Aircraft aircraft in carriers) if (aircraft != null && !aircraft.disabled) WatchtowerPod.RaiseWarning(aircraft);
                }
                bool irst = now >= nextIrst, esm = now >= nextEsm;
                if (irst) nextIrst = now + PodRules.IrstPeriodS;
                if (esm) nextEsm = now + PodRules.EsmPeriodS;
                if (!GameAccess.IsServer()) return;
                foreach (Aircraft aircraft in carriers)
                {
                    if (aircraft == null || aircraft.disabled || aircraft.NetworkHQ == null) continue;
                    if (irst) Irst(aircraft);
                    if (esm) Esm(aircraft);
                }
            }
            catch (Exception error) { PatchGuard.Report("Vanguard.Watchtower", error); }
        }

        private void Irst(Aircraft aircraft)
        {
            Vector3 pos = aircraft.transform.position, forward = aircraft.transform.forward;
            FactionHQ hq = aircraft.NetworkHQ;
            BattlefieldGrid.GetUnitsInRangeNonAlloc(aircraft.GlobalPosition(), PodRules.IrstRangeM, scratch);
            foreach (Unit unit in scratch)
                if (unit is Aircraft && !unit.disabled && unit.NetworkHQ != null && unit.NetworkHQ != hq &&
                    PodRules.InIrst(forward, unit.transform.position - pos, PodRules.IrstRangeM) && unit.LineOfSight(pos, 1000f))
                    hq.RpcUpdateTrackingInfo(unit.persistentID);
        }

        private void Esm(Aircraft aircraft)
        {
            FactionHQ hq = aircraft.NetworkHQ;
            BattlefieldGrid.GetUnitsInRangeNonAlloc(aircraft.GlobalPosition(), PodRules.EsmRangeM, scratch);
            foreach (Unit unit in scratch)
                if (!unit.disabled && unit.NetworkHQ != null && unit.NetworkHQ != hq && unit.HasRadarEmission())
                    hq.RpcUpdateTrackingInfo(unit.persistentID);
        }
    }

    internal sealed class WatchtowerUnit : Weapon, IHiddenPod
    {
        private Aircraft carrier;
        private bool counted;

        public override void AttachToHardpoint(Aircraft aircraft, Hardpoint hardpoint, WeaponMount weaponMount)
        {
            base.AttachToHardpoint(aircraft, hardpoint, weaponMount);
            if (counted) return;
            counted = true;
            carrier = aircraft;
            WatchtowerPod.Add(aircraft);
        }

        public override float GetMass() => 0f;

        private void OnDestroy()
        {
            if (counted) WatchtowerPod.Remove(carrier);
            counted = false;
        }
    }
}
