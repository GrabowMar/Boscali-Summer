using System;
using UnityEngine;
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
using BoscaliSummer.Features.Wing.Networking;
using BoscaliSummer.Features.Wing.Runtime;
using BoscaliSummer.Features.Wing.Runtime.Chatter;
using BoscaliSummer.Features.Wing.Runtime.Personnel;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Wing.Presentation.Wmc
{
    internal sealed class WmcContext
    {
        public WingService Wing;
        public readonly SnapshotMember[] Rows = new SnapshotMember[WcSnapshot.MaxMembers];
        public int Count;
        public bool Client, Stale;
        public float MissionTime;

        public readonly WmcSelection Selection = new WmcSelection();
        public WingScope Scope;

        public int ScopeElement;

        public string ScopeLabel = "WING";

        public readonly RouteDraft Draft = new RouteDraft();
        public readonly WmcMapInput Map = new WmcMapInput();

        public void Rescope()
        {
            Scope = Selection.Scope(Count);
            ScopeLabel = Selection.Label(Rows, Count);
            ScopeElement = 0;
            if (Scope.Kind == ScopeKind.Element) ScopeElement = Scope.Element;
            else if (Scope.Kind == ScopeKind.Members)
            {
                int i = WingRows.IndexOf(Rows, Count, Scope.Members[0]);
                if (i >= 0) ScopeElement = Rows[i].Element;
            }
        }

        public bool HasElement(int e)
        {
            for (int i = 0; i < Count; i++)
                if (Rows[i].Element == e) return true;
            return false;
        }

        public bool InScope(in SnapshotMember m)
        {
            switch (Scope.Kind)
            {
                case ScopeKind.Element: return m.Element == Scope.Element;
                case ScopeKind.Members:
                    if (Scope.Members == null) return false;
                    foreach (uint id in Scope.Members)
                        if (id == m.Id) return true;
                    return false;
                default: return true;
            }
        }

        public int ScopeValue(DoctrineAxis axis)
        {
            if (Wing == null || Client) return -1;
            int v = -2;
            for (int i = 0; i < Count; i++)
            {
                if (!InScope(Rows[i])) continue;
                WingMember m = MemberOf(Rows[i].Id);
                if (m == null) continue;
                int x = Wing.DoctrineFor(m).Get(axis);
                if (v == -2) v = x;
                else if (v != x) return -1;
            }
            return v == -2 ? Wing.DoctrineOf(ScopeElement).Get(axis) : v;
        }

        public bool ScopeDoctrine(out WingDoctrine d)
        {
            d = Wing != null && !Client ? Wing.DoctrineOf(ScopeElement) : WingDoctrine.Reserve;
            if (Wing == null || Client) return true;
            bool first = true;
            for (int i = 0; i < Count; i++)
            {
                if (!InScope(Rows[i])) continue;
                WingMember m = MemberOf(Rows[i].Id);
                if (m == null) continue;
                WingDoctrine x = Wing.DoctrineFor(m);
                if (first)
                {
                    d = x;
                    first = false;
                }
                else if (x != d) return false;
            }
            return true;
        }

        public bool CanOrder => !Client && Wing != null && Wing.Selection != null;

        public WingMember MemberOf(uint id)
        {
            if (Wing == null || id == 0u) return null;
            foreach (WingMember m in Wing.Members)
                if (!m.Released && m.Aircraft != null && m.Aircraft.persistentID.Id == id) return m;
            return null;
        }

        public static Unit UnitOf(uint id) => id != 0u && new PersistentID { Id = id }.TryGetUnit(out Unit u) ? u : null;
    }

    internal static class WmcUi
    {
        public static Color LevelColor(string level) =>
            level == "bad" ? AvTheme.RailDanger : level == "warn" ? AvTheme.RailCaution : level == "ok" ? AvTheme.RailReady
            : AvTheme.TextPrimary;

        public static void Order(WmcContext c, Action act)
        {
            if (c == null || !c.CanOrder)
            {
                WingToast.Show(c != null && c.Client ? "WMC: orders are host only for now" : "Wing Command is not ready");
                return;
            }
            act();
        }
    }
}
