using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Features.Support.Domain.Cyber;
using BoscaliSummer.Features.Support.Domain.Fronts;
using BoscaliSummer.Features.Support.Domain.Ops;
using BoscaliSummer.Features.Support.Domain.Space;
using BoscaliSummer.Features.Support.Presentation.Ops;
using BoscaliSummer.Features.Support.Runtime;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Support.Presentation.Fronts
{
    internal static partial class FrontViews
    {
        internal static void Satellites(FrontRoomView v, in FrontInputs c, IReadOnlyList<OpsSiteRow> sites)
        {
            v.Pads.Clear(); v.Fleet.Clear(); v.Hostile.Clear(); v.Ghosts.Clear();
            OpsStateData ops = SupportManager.Active != null && SupportManager.Active.OpsMirror.Known ? SupportManager.Active.OpsMirror.State : null;
            Pads(v, c, sites, ops);
            QueuedCounts queued = FrontLadder.Queued(v.Row.Queue);
            v.BirdsUp = 0;
            for (int k = 0; k < Kinds.Length; k++)
            {
                bool found = TryOwn(v, k, out OrbitTrackView b), up = found && b.Alive;
                string state = FleetState(v, k, up, found && !b.Alive, b, out AvState tone);
                if (up) v.BirdsUp++;
                v.Fleet.Add(new FleetCardView
                {
                    Kind = k, Bus = b.Bus, Callsign = Names[k], State = state, Tone = tone, Up = up, Fuel = up ? b.Fuel : 0f, Covers = up ? Covers(v, b) : "", Perk = PerkLine(v, k),
                    CanRelocate = up && !b.Relocating && b.Geo.DeltaV >= GeoOrbit.NodeDeltaV(b.Kind, GeoOrbit.MinimumNodeChange),
                    Launch = LaunchOffer(k, v.Row, queued, c),
                });
            }
            for (int i = 0; i < v.Row.Queue.Count; i++)
            {
                FrontQueueRow q = v.Row.Queue[i];
                if (q.Id != ProgrammeId.LaunchSatellite || !q.HasPoint || !GeoSpace.TryUnpackLaunch(q.Kind, out BirdKind kind, out SatelliteBus bus)) continue;
                v.Ghosts.Add(new MapGhostView
                {
                    U = c.Frame.U(q.X), V = c.Frame.V(q.Z), Radius = GeoSpace.Footprint(kind, bus),
                    Label = "FIRST CROSSING · " + Names[(int)kind]
                });
            }
            v.BirdCap = ops != null ? ops.SatCap : 0;
            v.Asat = Offer(Front.Space, ProgrammeId.Asat, 0, v.Row, queued, c);
            for (int i = 0; ops != null && ops.Active && i < OpsWire.SlotCount; i++)
            {
                if (ops.EnemyTrackIds[i] <= 0) continue;
                int kind = (int)ops.Geo[OpsWire.SlotCount + i].Payload;
                if (kind >= Kinds.Length) continue;
                v.Hostile.Add(new HostileBirdView { Kind = kind, Id = ops.EnemyTrackIds[i], Word = GeoSpace.Names[kind] });
            }
            v.CoverageGap = "";

            for (int i = 0; v.BirdsUp > 0 && (c.SpaceLinked || c.WorldKnown) && i < v.Airbases.Count; i++)
            {
                MapAirbaseView a = v.Airbases[i];
                if (a.Side != AirbaseSide.Own || UnderOwn(v, a)) continue;
                v.CoverageGap = "GAP · " + a.Name + " NOT COVERED";
                break;
            }
        }

        internal static bool PadUp(SiteState s) => s == SiteState.Up || s == SiteState.Damaged;
        internal static bool PadBuilding(SiteState s) => s == SiteState.Building || s == SiteState.Rebuilding;

        private static void Pads(FrontRoomView v, in FrontInputs c, IReadOnlyList<OpsSiteRow> sites, OpsStateData ops)
        {
            int present = 0, down = 0, taken = 0;
            for (int i = 0; sites != null && i < sites.Count; i++)
            {
                if (sites[i].Slot >= FrontRules.PadCap) continue;
                present |= 1 << sites[i].Slot;
                if (!PadUp(sites[i].State)) down |= 1 << sites[i].Slot;
            }
            for (int i = 0; i < v.Queue.Count; i++)
            {
                FrontQueueRow q = v.Row.Queue[i];
                if (q.Id != ProgrammeId.UplinkSite) continue;
                int slot = q.Slot >= 0 && q.Slot < FrontRules.PadCap && (taken & (1 << q.Slot)) == 0 ? q.Slot : FrontLadder.PadSlot(present, down, ref taken);
                if (slot < 0) continue;
                taken |= 1 << slot;
                FrontQueueView qv = v.Queue[i];
                var p = new PadView
                {
                    Slot = slot, Tier = 1, Name = SiteName(slot), Building = !q.Upgrade, Upgrading = q.Upgrade, Up = q.Upgrade,
                    Row = qv.Row, Progress = qv.Progress, BuildLeft = qv.BuildLeft, Links = "",
                    U = q.HasPoint ? c.Frame.U(q.X) : -1f, V = q.HasPoint ? c.Frame.V(q.Z) : -1f, Place = q.HasPoint ? PlaceOf(q.X, q.Z, c) : "AUTO PLACE",
                };
                if (q.Upgrade && sites != null)
                {
                    foreach (OpsSiteRow sr in sites)
                        if (sr.Slot == slot) { p.Tier = sr.Tier; p.U = c.Frame.U(sr.X); p.V = c.Frame.V(sr.Z); p.Place = PlaceOf(sr.X, sr.Z, c); break; }
                }
                v.Pads.Add(p);
                if (q.HasPoint && !q.Upgrade) v.Ghosts.Add(new MapGhostView { U = p.U, V = p.V, Label = p.Name + " · " + p.Place + " · " + (qv.Building ? FrontPanels.Clocked("", qv.BuildLeft) : Pct(qv.Progress)) });
            }
            for (int i = 0; sites != null && i < sites.Count; i++)
            {
                OpsSiteRow s = sites[i];
                if (s.Slot >= FrontRules.PadCap || (taken & (1 << s.Slot)) != 0) continue;
                bool up = PadUp(s.State), building = PadBuilding(s.State), unplaced = s.State == SiteState.Building; // a first build has no host position yet
                v.Pads.Add(new PadView { Slot = s.Slot, Tier = Math.Max((byte)1, s.Tier), Name = SiteName(s.Slot), Up = up, Building = building, Upgrading = s.Upgrading, Lost = !up && !building,
                    U = unplaced ? -1f : c.Frame.U(s.X), V = unplaced ? -1f : c.Frame.V(s.Z), Place = unplaced ? "AUTO PLACE" : PlaceOf(s.X, s.Z, c), Links = "" });
            }
            v.Pads.Sort((a, b) => a.Slot.CompareTo(b.Slot));
            v.PadsUp = 0;
            int used = ops != null ? ops.AliveMask | ops.LaunchingMask : 0;
            for (int i = 0; i < v.Pads.Count; i++)
            {
                PadView p = v.Pads[i];
                if (!p.Up) continue;
                v.PadsUp++;
                int load = 0;
                for (int s = p.Slot * SpaceProgression.MaxSatsPerPad; s < (p.Slot + 1) * SpaceProgression.MaxSatsPerPad; s++) if ((used & (1 << s)) != 0) load++;
                int cap = SpaceProgression.SatsForTier(p.Tier);
                p.Links = "LINKS " + load + "/" + cap;
                v.Pads[i] = p;
            }
        }

        private static FrontOfferView LaunchOffer(int k, FrontRow row, in QueuedCounts queued, in FrontInputs c)
        {
            // The legacy card launches STANDARD from the AUTO pad: (byte)k == PackLaunch(k, Balanced, 0).
            FrontOfferView o = Offer(Front.Space, ProgrammeId.LaunchSatellite, (byte)k, row, queued, c);
            o.Cost = SpaceProgression.Cost((BirdKind)k, SatelliteBus.Balanced, c.CostScale);
            o.BuildSeconds = (int)SpaceProgression.BuildSeconds((BirdKind)k, SatelliteBus.Balanced);
            return o;
        }

        private static string Pct(float share) => (int)(Mathf.Clamp01(share) * 100f) + " %";

        private static bool TryOwn(FrontRoomView v, int k, out OrbitTrackView b)
        {
            foreach (OrbitTrackView t in v.Birds) if (t.Own && (int)t.Kind == k) { b = t; return true; }
            b = default;
            return false;
        }

        private static string FleetState(FrontRoomView v, int k, bool up, bool lost, in OrbitTrackView b, out AvState tone)
        {
            if (up)
            {
                tone = b.Relocating ? AvState.Caution : AvState.Ready;
                return b.Relocating ? "TRANSFERRING " + FrontRules.Clock(b.EtaSeconds) : "IN ORBIT";
            }
            for (int i = 0; i < v.Queue.Count; i++)
            {
                FrontQueueRow q = v.Row.Queue[i];
                if (q.Id != ProgrammeId.LaunchSatellite || !GeoSpace.TryUnpackLaunch(q.Kind, out BirdKind queuedKind, out _) || (int)queuedKind != k) continue;
                FrontQueueView qv = v.Queue[i];
                tone = !qv.Building && q.Waiting ? AvState.Caution : AvState.Info;
                return qv.Building ? FrontPanels.Clocked("LAUNCHING ", qv.BuildLeft) : q.Waiting ? "WAITS FOR A PAD" : "QUEUED · " + Pct(qv.Progress);
            }
            tone = lost ? AvState.Danger : AvState.Inert;
            return lost ? "LOST" : "NOT LAUNCHED";
        }

        private static string Covers(FrontRoomView v, in OrbitTrackView b)
        {
            string names = "";
            int n = 0;
            foreach (MapAirbaseView a in v.Airbases)
            {
                if (GeoBird.Distance(b.U, b.V, a.U, a.V) > b.Radius) continue;
                if (n++ < 3) names += (names.Length > 0 ? ", " : "") + a.Name;
            }
            return n == 0 ? "COVERS NOTHING" : "COVERS " + names + (n > 3 ? " +" + (n - 3) : "");
        }

        private static bool UnderOwn(FrontRoomView v, in MapAirbaseView a)
        {
            foreach (OrbitTrackView b in v.Birds) if (b.Own && b.Alive && GeoBird.Distance(b.U, b.V, a.U, a.V) <= b.Radius) return true;
            return false;
        }

        private static string PerkLine(FrontRoomView v, int k)
        {
            int pick = -1;
            for (int i = 0; i < v.Perks.Count; i++)
            {
                if (PerkBird(v.Perks[i].Id) != k) continue;
                if (v.Perks[i].Reason.Length == 0) { pick = i; break; }
                if (pick < 0) pick = i;
            }
            if (pick < 0) return "";
            FrontPerkView p = v.Perks[pick];
            return p.Name + (p.Reason.Length == 0 ? " READY" : p.Reason.StartsWith("NEEDS", StringComparison.Ordinal) ? " " + p.Reason : " · " + p.Reason);
        }

        private static string PlaceOf(float x, float z, in FrontInputs c)
        {
            string best = null;
            float bestD = 2f * FrontRules.PadPickMetres;
            for (int i = 0; c.Airbases != null && i < c.Airbases.Count; i++)
            {
                float d = Dist(c.Airbases[i].X, c.Airbases[i].Z, x, z);
                if (d <= bestD) { bestD = d; best = c.Airbases[i].Name; }
            }
            return best != null ? ShortName(best) : "GRID " + OpsKit.Grid(x, z);
        }

        internal static string SiteName(int slot) => "PAD-" + (Math.Min(Math.Max(slot, 0), FrontRules.PadCap - 1) + 1);

        private static void Sites(FrontRoomView v, in FrontInputs c)
        {
            SupportManager m = SupportManager.Active;
            IReadOnlyList<BoscaliSummer.Features.Support.Domain.Ops.OpsSiteRow> own = m != null ? m.OpsMirror.Sites : null;
            IReadOnlyList<CyberNodeRow> foe = m != null && m.CyberMirror.Known ? m.CyberMirror.State.Nodes : null;
            int up = 0, n = own != null ? own.Count : 0;
            for (int i = 0; i < n; i++) if (PadUp(own[i].State)) up++;
            string space = c.Family == SpaceFamilyState.Dark ? "DARK" : "DEGRADED";
            for (int i = 0; i < n; i++)
            {
                BoscaliSummer.Features.Support.Domain.Ops.OpsSiteRow s = own[i];
                if (s.State == SiteState.Building) continue; // not placed yet: no position to draw, the queue row reports the build
                bool live = PadUp(s.State), rebuilding = PadBuilding(s.State);
                v.Sites.Add(new OrbitSiteView
                {
                    X = c.Frame.U(s.X), Y = c.Frame.V(s.Z), Own = true, Live = live, Rebuilding = rebuilding, Name = SiteName(s.Slot),
                    State = live ? "LIVE" : rebuilding ? "REBUILDING" : "DESTROYED", Grid = "GRID " + OpsKit.Grid(s.X, s.Z),
                    Cost = live ? (up <= 1 ? "LAST SITE · LOSS DARKENS SPACE" : "LOSS DEGRADES SPACE")
                        : rebuilding ? "SPACE " + space + " UNTIL REBUILT" : "SPACE " + space + " · QUEUE A LAUNCH PAD",
                });
            }
            for (int i = 0; foe != null && i < foe.Count && v.Sites.Count < 6; i++)
            {
                if (foe[i].Kind != NodeKind.Uplink) continue;
                v.Sites.Add(new OrbitSiteView
                {
                    X = c.Frame.U(foe[i].X), Y = c.Frame.V(foe[i].Z), Own = false, Live = true, Name = "HOSTILE " + NodeTag(NodeKind.Uplink, foe[i].Id), State = "REVEALED",
                    Grid = "GRID " + OpsKit.Grid(foe[i].X, foe[i].Z), Cost = "STRIKE IT TO DEGRADE THEIR SPACE",
                });
            }
        }
    }
}
