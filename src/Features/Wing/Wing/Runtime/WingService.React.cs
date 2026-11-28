using System;
using BoscaliSummer.Core.Math;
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
        public static float BeamRangeMetres = 60000f;

        private readonly Vec3[] splitSum = new Vec3[ElementRoster.MaxElements];
        private readonly int[] splitCount = new int[ElementRoster.MaxElements];

        public int React(ReactionKind kind, Func<WingMember, bool> who, out string refusal)
        {
            refusal = null;

            for (int e = 0; e < splitSum.Length; e++)
            {
                splitSum[e] = Vec3.Zero;
                splitCount[e] = 0;
            }
            foreach (WingMember m in Members)
                if (InScope(m, who) && CannotReact(m) == null)
                {
                    int e = ElementOf(m);
                    splitSum[e] += m.Last.Pos;
                    splitCount[e]++;
                }
            int started = 0;
            foreach (WingMember m in Members)
            {
                if (!InScope(m, who)) continue;
                string why = CannotReact(m);
                if (why == null)
                {
                    var o = new ReactionOrder { Kind = kind };
                    if (kind == ReactionKind.Split)
                    {
                        int e = ElementOf(m);
                        LeaderEstimate lead = WingOf(e).Frame.Leader;
                        Vec3 centroid = splitCount[e] > 0 ? splitSum[e] * (1f / splitCount[e]) : m.Last.Pos;
                        o.Side = ReactionManeuver.SplitSide(m.Last.Pos, centroid, splitCount[e] >= 2, lead.Pos, lead.Track, m.Seat);
                    }
                    else if (kind == ReactionKind.Beam && NearestAirThreat(m.Aircraft, out Vec3 threat, out _, out _) &&
                             (threat - m.Last.Pos).Length <= BeamRangeMetres)
                    {
                        o.HasThreat = true;
                        o.Threat = threat;
                    }
                    why = m.Brain.React(o, m.Last, m.Last.RadarAlt, m.Profile, missionTime, Events);
                }
                if (why == null) started++;
                else refusal = (refusal == null ? "" : refusal + ", ") + "#" + m.Number + " " + why;
            }
            if (started == 0 && refusal == null) refusal = "nobody in scope";
            return started;
        }

        private static bool InScope(WingMember m, Func<WingMember, bool> who) => !m.Released && m.Alive && (who == null || who(m));

        private static string CannotReact(WingMember m)
        {
            if (m.OnGround) return "on the ground";
            if (m.Settle != null) return "landed";
            if (m.Recovery != null) return "going home";
            if (m.Engaged) return "fighting";
            if (!ReferenceEquals(m.Pilot.currentState, m.State)) return "not in formation";
            return null;
        }
    }
}
