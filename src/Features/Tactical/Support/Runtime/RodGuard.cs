using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Support.Domain.Space;

namespace BoscaliSummer.Features.Support.Runtime
{
    internal static class RodGuard
    {
        public static readonly RodFlightEstimate Flight = new RodFlightEstimate();
        private static MissileDefinition estimateFor;

        public static void Track(MissileDefinition definition)
        {
            if (ReferenceEquals(estimateFor, definition)) return;
            estimateFor = definition;
            Flight.Reset();
        }

        public static void Reset()
        {
            estimateFor = null;
            Flight.Reset();
            Said.Clear();
        }

        public static string Describe(MissileDefinition definition)
        {
            try
            {
                Missile prefab = definition != null && definition.unitPrefab != null ? definition.unitPrefab.GetComponent<Missile>() : null;
                if (prefab == null) return "no missile component";
                string top;
                try { top = prefab.GetTopSpeed(RodTiming.ReleaseAltitude, 0f).ToString("0"); } catch { top = "?"; }
                return definition.jsonKey + " thrust " + prefab.GetThrust().ToString("0") + " N, burn " +
                    prefab.GetTotalBurnTime().ToString("0.0") + " s, deltaV " + prefab.CalcDeltaV().ToString("0") + " m/s, topSpeed " + top + " m/s";
            }
            catch (System.Exception e) { return "unreadable (" + e.Message + ")"; }
        }

        public static float StandoffRadius() => SpaceStandoff.Radius(TheaterFrame.Resolve().magnitude);

        public static bool FriendlyNear(FactionHQ owner, GlobalPosition impact)
        {
            if (owner == null) return true;
            float radius = StandoffRadius();
            System.Collections.Generic.List<Player> players = owner.GetPlayers(false);
            for (int i = 0; i < players.Count; i++)
            {
                Aircraft aircraft = players[i] != null ? players[i].Aircraft : null;
                if (aircraft == null || aircraft.disabled) continue;
                GlobalPosition at = aircraft.transform.GlobalPosition();
                if (SpaceStandoff.Violates(impact.x, impact.z, radius, at.x, at.z)) return true;
            }
            return false;
        }

        public static int Warn(FactionHQ owner, string text)
        {
            MessageManager messages = NetworkSceneSingleton<MessageManager>.i;
            if (messages == null || owner == null) return 0;
            int told = 0;
            foreach (FactionHQ hq in FactionRegistry.GetAllHQs())
            {
                if (hq == null || hq == owner || hq.GetPlayers(false).Count == 0) continue;
                try { messages.RpcHQMessage(hq, text); Note(hq, text, true); told++; }
                catch (System.Exception e) { Plugin.Logger?.LogWarning("[Support] Rod warning not delivered: " + e.Message); }
            }
            return told;
        }

        public static bool Tell(FactionHQ hq, string text)
        {
            MessageManager messages = NetworkSceneSingleton<MessageManager>.i;
            if (hq == null) return false;
            if (messages == null || hq.GetPlayers(false).Count == 0) { Note(hq, text, false); return false; }
            try { messages.RpcHQMessage(hq, text); Note(hq, text, true); return true; }
            catch (System.Exception e) { Plugin.Logger?.LogWarning("[Support] HQ message not delivered: " + e.Message); return false; }
        }

        internal static readonly System.Collections.Generic.List<string> Said = new System.Collections.Generic.List<string>(32);

        private static void Note(FactionHQ hq, string text, bool sent)
        {
            if (Said.Count >= 32) Said.RemoveAt(0);
            Said.Add(hq.name + "|" + text + "|" + (sent ? "sent" : "unheard"));
        }

        public static string InboundText(float leadSeconds) =>
            "ORBITAL STRIKE INBOUND — IMPACT IN " + Mathf.Max(1, Mathf.FloorToInt(leadSeconds + 0.001f)) + " S";

        public const string CancelledText = "ORBITAL STRIKE CANCELLED";
    }
}
