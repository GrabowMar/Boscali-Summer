using System;
using UnityEngine;
using BoscaliSummer.Features.Support.Domain.Fronts;
using BoscaliSummer.Features.Support.Domain.Space;

namespace BoscaliSummer.Features.Support.Presentation.Fronts
{
    internal static class FrontPanels
    {
        private const int Chip = 25;

        public static FrontOfferView OfferOf(FrontRoomView v, ProgrammeId id)
        {
            foreach (FrontOfferView o in v.Offers) if (o.Id == id) return o;
            return new FrontOfferView { Id = id, Refusal = "WAITING FOR THE HOST" };
        }

        public static bool QueueRow(FrontRoomView v, ushort row, out FrontQueueView q)
        {
            foreach (FrontQueueView r in v.Queue) if (r.Row == row) { q = r; return true; }
            q = default;
            return false;
        }

        public static bool LaunchRow(FrontRoomView v, int kind, out FrontQueueView q)
        {
            for (int i = 0; i < v.Queue.Count && i < v.Row.Queue.Count; i++)
                if (v.Row.Queue[i].Id == ProgrammeId.LaunchSatellite && GeoSpace.TryUnpackLaunch(v.Row.Queue[i].Kind, out BirdKind queuedKind, out _) && (int)queuedKind == kind) { q = v.Queue[i]; return true; }
            q = default;
            return false;
        }

        public static int ChipAp(in FrontQueueView q)
        {
            if (q.Building) return 0;
            int total = Mathf.RoundToInt(q.Cost);
            return ChipFor(total - Mathf.Min(total, Mathf.RoundToInt(q.Cost * q.Progress)));
        }

        public static int ChipFor(int need) => need <= 0 ? 0 : Mathf.Min(Chip, Mathf.CeilToInt(need / FrontRules.DonateRate));

        public static string Pays(int ap) => ap + " AP → " + Mathf.RoundToInt(ap * FrontRules.DonateRate) + " FUNDS";

        public static void Donate(IFrontActions actions, Front front, FrontRoomView v, ushort row)
        {
            actions.Touch();
            if (v != null && QueueRow(v, row, out FrontQueueView q) && ChipAp(q) > 0) actions.Donate(front, row, ChipAp(q));
        }

        public static string Clocked(string prefix, int left, string done = "ROLLING OUT") => left > 0 ? prefix + FrontKit.Clock(left) : done;

        public const string AnyMoment = "ANY MOMENT NOW";

        public static bool SameName(string by, string callsign)
        {
            if (string.IsNullOrEmpty(by) || callsign == null) return false;
            string mine = Domain.Space.SpaceWire.Clean(callsign, Domain.Space.SpaceReply.MaxClaimant).Trim();
            if (mine.Length > FrontWire.MaxName) mine = mine.Substring(0, FrontWire.MaxName);
            return string.Equals(by, mine, StringComparison.OrdinalIgnoreCase);
        }

        public static string LockWord(bool mine, string by, float left) =>
            mine ? "HELD BY YOU · " + FrontKit.Clock(left) : "LOCKED · " + (string.IsNullOrEmpty(by) ? "?" : by) + " · " + FrontKit.Clock(left);

        public static string Describe(Front f, FrontDirective d)
        {
            switch (f)
            {
                case Front.Space:
                    return d == FrontDirective.Recon ? "Radar and optical passes over the front; contacts reveal themselves."
                        : d == FrontDirective.Strike ? "Keeps the kinetic bird ready and marks high-value targets."
                        : "Hardens the pads and rephases the satellites to dodge ASAT.";
                case Front.Cyber:
                    return d == FrontDirective.Defend ? "Hunts intrusions and protects the data centers."
                        : d == FrontDirective.Balanced ? "Splits effort between hunting intrusions and probing SAM nodes."
                        : "Hops SAM and radar nodes and burns them near friendly pilots.";
                default:
                    return d == FrontDirective.Recon ? "Teams sweep the ground near the front."
                        : d == FrontDirective.Sabotage ? "Hunts enemy anchors: uplinks, trucks, launch sites."
                        : "Seizes buildings and keeps them.";
            }
        }
    }
}
