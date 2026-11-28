using System.Collections.Generic;
using HarmonyLib;

namespace BoscaliSummer.Features.Wing.Runtime
{
    internal static class NativeLandingBridge
    {
        private static readonly AccessTools.FieldRef<PilotBaseState, Airbase> NearestField =
            AccessTools.FieldRefAccess<PilotBaseState, Airbase>("nearestAirbase");

        private static readonly System.Reflection.FieldInfo ModeField = AccessTools.Field(typeof(AIPilotLandingState), "landingMode");

        public static string Mode(Pilot p) =>
            p != null && p.currentState is AIPilotLandingState s && ModeField != null ? ModeField.GetValue(s)?.ToString() ?? "" : "";

        public static bool Begin(WingMember m)
        {
            Pilot p = m.Pilot;
            PilotBaseState landing;
            if (p.pilotType == Pilot.PilotType.Plane) landing = p.AILandingState ?? (p.AILandingState = new AIPilotLandingState());
            else if (p.pilotType == Pilot.PilotType.Helo || p.pilotType == Pilot.PilotType.Tiltwing)
                landing = p.AIHeloLandingState ?? (p.AIHeloLandingState = new AIHeloLandingState());
            else return false;
            p.SwitchState(landing);
            return ReferenceEquals(p.currentState, landing);
        }

        public static bool Landing(Pilot p) =>
            p != null && p.currentState != null &&
            (ReferenceEquals(p.currentState, p.AILandingState) || ReferenceEquals(p.currentState, p.AIHeloLandingState));

        public static void TakeBack(WingMember m) => m.Pilot.SwitchState(m.State);

        public static Airbase Field(Pilot p)
        {
            if (p == null) return null;
            if (p.AILandingState != null && ReferenceEquals(p.currentState, p.AILandingState))
                return GameAccess.TryGetLandingAirbase(p.AILandingState, out Airbase field) ? field : null;
            if (p.AIHeloLandingState != null && ReferenceEquals(p.currentState, p.AIHeloLandingState)) return NearestField(p.AIHeloLandingState);
            return null;
        }

        public static void LeavePad(Pilot p, Aircraft a)
        {
            Airbase.VerticalLandingPoint pad = p != null && p.AIHeloLandingState != null &&
                GameAccess.TryGetLandingPad(p.AIHeloLandingState, out Airbase.VerticalLandingPoint picked) ? picked : null;
            Queue<Aircraft> queue = pad?.GetLandingQueue();
            if (queue == null) return;
            for (int i = queue.Count; i > 0; i--)
            {
                Aircraft x = queue.Dequeue();
                if (!ReferenceEquals(x, a)) queue.Enqueue(x);
            }
        }

        public static void Deregister(Airbase airbase, Aircraft a)
        {
            if (airbase == null || airbase.runways == null) return;
            foreach (Airbase.Runway r in airbase.runways)
                if (r != null) r.DeregisterLanding(a);
        }
    }
}
