using System.Collections.Generic;
using CoreGameAccess = BoscaliSummer.Core.Game.GameAccess;
using BoscaliSummer.Features.Wing.Domain;
using BoscaliSummer.Features.Wing.Domain.Ai;
using BoscaliSummer.Features.Wing.Domain.Chatter;
using BoscaliSummer.Features.Wing.Domain.Combat;
using BoscaliSummer.Features.Wing.Domain.Diagnostics;
using BoscaliSummer.Features.Wing.Domain.Economy;
using BoscaliSummer.Features.Wing.Domain.Flight;
using BoscaliSummer.Features.Wing.Domain.Formation;
using BoscaliSummer.Features.Wing.Domain.Ground;
using BoscaliSummer.Features.Wing.Domain.Orders;
using BoscaliSummer.Features.Wing.Domain.Personnel;
using BoscaliSummer.Features.Wing.Domain.Plans;
using BoscaliSummer.Features.Wing.Domain.Tasks;
using BoscaliSummer.Features.Wing.Domain.Ui;
using BoscaliSummer.Features.Wing.Domain.Ui.Wmc;

namespace BoscaliSummer.Features.Wing.Runtime
{
    internal sealed partial class WingService
    {
        private static readonly Dictionary<WeaponInfo, bool> sarh = new Dictionary<WeaponInfo, bool>();
        private static readonly Dictionary<WeaponInfo, StoreClass> storeClass = new Dictionary<WeaponInfo, StoreClass>();

        private void DisciplineRadars(float dt)
        {
            foreach (WingMember m in Members)
            {
                if (m.Released || !m.Alive) continue;
                Aircraft a = m.Aircraft;
                if (!a.IsServer || !(a.radar is Radar r) || r == null) continue;
                bool want = RadarDiscipline.Wanted(DoctrineFor(m).Radar, m.Engaged);
                if (!RadarDiscipline.Step(ref m.RadarGate, true, r.activated, want, dt)) continue;

                a.UserCode_CmdToggleRadar_1821461427();
                r.activated = want;
            }
        }

        private static void RestoreRadar(WingMember m)
        {
            Aircraft a = m.Aircraft;
            if (a == null || a.disabled || a.HasEjected() || !a.IsServer || !(a.radar is Radar r) || r == null || r.activated) return;
            a.UserCode_CmdToggleRadar_1821461427();
            r.activated = true;
        }

        internal static bool UsableBy(WingMember m, in WingDoctrine d, WeaponStation w) => Usable(m.Aircraft, w) && Allowed(d, m.Engaged, w);

        private static bool Allowed(in WingDoctrine d, bool engaged, WeaponStation w)
        {
            if (w == null || w.WeaponInfo == null) return false;
            WeaponInfo i = w.WeaponInfo;
            return WeaponsFilter.AllowsStation(d.Weapons, StoreOf(i), Sarh(i), RadarDiscipline.Wanted(d.Radar, engaged));
        }

        private static StoreClass StoreOf(WeaponInfo i)
        {
            if (i == null) return StoreClass.Other;
            if (!storeClass.TryGetValue(i, out StoreClass c))
                storeClass[i] = c = StoreClasses.Of(i.gun, i.jammer, i.missile, i.bomb || i.glideBomb, i.effectiveness.antiAir, i.effectiveness.antiSurface);
            return c;
        }

        private static bool Sarh(WeaponInfo i)
        {
            if (sarh.TryGetValue(i, out bool known)) return known;
            bool s = i.weaponPrefab != null && i.weaponPrefab.GetComponent<SARHSeeker>() != null;
            sarh[i] = s;
            return s;
        }

        internal static bool IsAir(Unit u) => u is Missile || (u != null && u.definition != null && u.definition.typeIdentity.air > 0.5f);

        internal bool AllowsTarget(WingMember m, Unit u) => u == null || WeaponsFilter.AllowsTarget(DoctrineFor(m).Weapons, IsAir(u));

        internal bool FilterStations(Aircraft a, List<WeaponStation> stations, List<WeaponStation> into)
        {
            WingMember m = MemberOf(a);
            if (m == null || m.Released || stations == null) return false;
            WingDoctrine d = DoctrineFor(m);
            if (!WeaponsFilter.Restricts(d.Weapons, RadarDiscipline.Wanted(d.Radar, m.Engaged))) return false;
            into.Clear();

            for (int i = 0; i < stations.Count; i++)
                if (Allowed(d, m.Engaged, stations[i])) into.Add(stations[i]);
            return true;
        }

        internal void Veto(Aircraft a, ref CombatAI.TargetSearchResults result)
        {
            if (result.target == null) return;
            WingMember m = MemberOf(a);
            if (m != null && !AllowsTarget(m, result.target)) result = new CombatAI.TargetSearchResults(null, null, 0f, result.outOfAmmo);
        }

        public void Rechoose(System.Func<WingMember, bool> who)
        {
            foreach (WingMember m in Members)
            {
                if (!m.Engaged || m.Released || !m.Alive || (who != null && !who(m))) continue;
                PilotBaseState state = m.Pilot.currentState;
                if (state is AIPilotCombatModes plane) CoreGameAccess.SetAiCurrentTarget(plane, null);
                else if (state is AIHeloCombatState helo) CoreGameAccess.SetAiHeloCurrentTarget(helo, null);
                m.Aircraft.weaponManager?.ClearTargetList();
                if (m.AssignedTarget != null && !AllowsTarget(m, m.AssignedTarget)) Assign(m, null);
            }
        }
    }
}
