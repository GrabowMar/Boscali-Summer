using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Modules;
using BoscaliSummer.Core.Services;
using BoscaliSummer.Features.Vanguard.Domain;
using BoscaliSummer.Features.Vanguard.Presentation;

namespace BoscaliSummer.Features.Vanguard.Runtime
{
    internal static class WatchtowerPod
    {
        public static readonly Type[] PatchTypes = Array.Empty<Type>();
        private static readonly Dictionary<Aircraft, int> Fitted = new Dictionary<Aircraft, int>();
        private static MissileWarning raised;
        private static float originalRange, appliedRange;

        public static void Register(ModuleContext context)
        {
            RuntimeStores.Add(new StoreRecipe
            {
                Key = VanguardKeys.WatchtowerMount, Donor = "JammingPod1", Carriers = StormcellPod.Carriers,
                Build = mount => StormcellPod.HidePod<WatchtowerUnit>(mount, "ASQ-30 Watchtower", 150f, 0.5f, StoreArt.Watchtower)
            });
            context.AddSceneService<WatchtowerService>(60);
        }

        public static float LinkScale(Unit launcher) => PodRules.LinkScale(launcher is Aircraft aircraft && IsFitted(aircraft));

        internal static bool IsFitted(Aircraft aircraft) => aircraft != null && !aircraft.disabled && Fitted.ContainsKey(aircraft);

        internal static void Add(Aircraft aircraft)
        {
            if (aircraft == null) return;
            Fitted.TryGetValue(aircraft, out int n);
            Fitted[aircraft] = n + 1;
        }

        internal static void Remove(Aircraft aircraft)
        {
            if (ReferenceEquals(aircraft, null) || !Fitted.TryGetValue(aircraft, out int n)) return;
            if (n > 1) { Fitted[aircraft] = n - 1; return; }
            Fitted.Remove(aircraft);
            MissileWarning warning = aircraft != null ? aircraft.GetMissileWarningSystem() : null;
            if (warning != null && warning == raised) SetWarning(null);
        }

        internal static void Reset()
        {
            Fitted.Clear();
            SetWarning(null);
        }

        internal static void Snapshot(List<Aircraft> into)
        {
            into.Clear();
            foreach (Aircraft aircraft in Fitted.Keys) into.Add(aircraft);
        }

        internal static bool SetWarning(Aircraft aircraft)
        {
            MissileWarning warning = IsFitted(aircraft) ? aircraft.GetMissileWarningSystem() : null;
            if (ReferenceEquals(raised, warning)) return warning != null;
            if (raised != null && Mathf.Approximately(raised.detectionRange, appliedRange)) raised.detectionRange = originalRange;
            raised = warning;
            if (raised == null) return false;
            originalRange = raised.detectionRange;
            appliedRange = PodRules.MawsRange(originalRange);
            raised.detectionRange = appliedRange;
            return true;
        }
    }

    internal sealed class WatchtowerService : MonoBehaviour, ISceneService
    {
        private const string Channel = "vg.watchtower";
        private readonly List<Aircraft> carriers = new List<Aircraft>();
        private readonly List<Unit> scratch = new List<Unit>();
        private readonly HashSet<(FactionHQ, PersistentID)> reported = new HashSet<(FactionHQ, PersistentID)>();
        private float nextMaws, nextIrst, nextEsm;
        private IHudLine line;

        public void ResetForScene()
        {
            WatchtowerPod.Reset();
            nextMaws = nextIrst = nextEsm = 0f;
            line?.Release();
            line = null;
        }

        private void OnDestroy() => ResetForScene();

        private void Update()
        {
            float now = Time.time;
            if (now < nextMaws && now < nextIrst && now < nextEsm) return;
            try
            {
                if (now >= nextMaws)
                {
                    nextMaws = now + 1f;
                    GameManager.GetLocalAircraft(out Aircraft me);
                    bool warning = WatchtowerPod.SetWarning(me);
                    UpdateHud(WatchtowerPod.IsFitted(me), warning);
                }
                bool irst = now >= nextIrst, esm = now >= nextEsm;
                if (irst) nextIrst = now + PodRules.IrstPeriodS;
                if (esm) nextEsm = now + PodRules.EsmPeriodS;
                if ((!irst && !esm) || !GameAccess.IsServer()) return;
                WatchtowerPod.Snapshot(carriers);
                reported.Clear();
                foreach (Aircraft aircraft in carriers)
                {
                    if (aircraft == null || aircraft.disabled || aircraft.NetworkHQ == null) continue;
                    if (irst) Irst(aircraft);
                    if (esm) Esm(aircraft);
                }
            }
            catch (Exception error) { PatchGuard.Report("Vanguard.Watchtower", error); }
        }

        private void UpdateHud(bool fitted, bool warning)
        {
            if (!fitted || !ModuleServices.TryGet(out IHudBoard board))
            {
                line?.Release();
                line = null;
                return;
            }
            VanguardHudFeeds.DeclareChannel(Channel, "WATCHTOWER");
            line ??= VanguardHudFeeds.Acquire(board, "vanguard.watchtower", Channel, "status");
            line?.Set(HudTone.Info, "RELAY ×" + PodRules.RelayScale, warning ? "MAWS/IRST/ESM" : "IRST/ESM", 1f);
        }

        private void Irst(Aircraft aircraft)
        {
            Vector3 pos = aircraft.transform.position, forward = aircraft.transform.forward;
            FactionHQ hq = aircraft.NetworkHQ;
            BattlefieldGrid.GetUnitsInRangeNonAlloc(aircraft.GlobalPosition(), PodRules.IrstRangeM, scratch);
            foreach (Unit unit in scratch)
                if (unit is Aircraft && unit != null && !unit.disabled && unit.NetworkHQ != null && unit.NetworkHQ != hq &&
                    PodRules.InIrst(forward, unit.transform.position - pos, PodRules.IrstRangeM) && unit.LineOfSight(pos, 1000f))
                    Report(hq, unit);
        }

        private void Esm(Aircraft aircraft)
        {
            FactionHQ hq = aircraft.NetworkHQ;
            GlobalPosition origin = aircraft.GlobalPosition();
            BattlefieldGrid.GetUnitsInRangeNonAlloc(origin, PodRules.EsmRangeM, scratch);
            foreach (Unit unit in scratch)
                if (unit != null && !unit.disabled && unit.NetworkHQ != null && unit.NetworkHQ != hq &&
                    (unit.GlobalPosition() - origin).sqrMagnitude <= PodRules.EsmRangeM * PodRules.EsmRangeM && unit.HasRadarEmission())
                    Report(hq, unit);
        }

        private void Report(FactionHQ hq, Unit unit)
        {
            if (reported.Add((hq, unit.persistentID))) hq.RpcUpdateTrackingInfo(unit.persistentID);
        }
    }

    internal sealed class WatchtowerUnit : Weapon, IHiddenPod
    {
        private Aircraft carrier;
        private UnitPart mountedPart;

        public override void AttachToHardpoint(Aircraft aircraft, Hardpoint hardpoint, WeaponMount weaponMount)
        {
            Unfit();
            base.AttachToHardpoint(aircraft, hardpoint, weaponMount);
            carrier = aircraft;
            mountedPart = hardpoint.part;
            if (mountedPart != null) mountedPart.onPartDetached += OnPartDetached;
            WatchtowerPod.Add(aircraft);
        }

        public override float GetMass() => 0f;

        private void OnPartDetached(UnitPart _) => Unfit();

        private void OnDestroy() => Unfit();

        private void Unfit()
        {
            if (mountedPart != null) mountedPart.onPartDetached -= OnPartDetached;
            mountedPart = null;
            WatchtowerPod.Remove(carrier);
            carrier = null;
        }
    }
}
