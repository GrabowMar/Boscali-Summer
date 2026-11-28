using System;
using HarmonyLib;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Hud.Domain;
using BoscaliSummer.Features.Hud.Domain.Scope;

namespace BoscaliSummer.Features.Hud.Patches
{
    internal static class EventFeed
    {
        public static readonly EventLog Log = new EventLog();

        public static int LineChars = EventParser.MaxChars;

        public static void Capture(string rich, float arrival, float removeAt, string stamp, string ownPlayer, string ownAircraft)
        {
            EventLine line = EventParser.Parse(rich, ownPlayer, ownAircraft, LineChars);
            if (line.Spans.Length > 0) Log.Add(line, rich, stamp, arrival, removeAt);
        }

        public static string OwnPlayer()
        {
            try { return GameManager.GetLocalPlayer<Player>(out Player player) && player != null ? player.GetDisplayName(PlayerNameContext.ChatOrLeaderboard) : null; }
            catch (Exception) { return null; }
        }

        public static string OwnAircraft()
        {
            CombatHUD hud = SceneSingleton<CombatHUD>.i;
            Aircraft aircraft = hud != null ? hud.aircraft : null;
            return aircraft != null ? aircraft.unitName : null;
        }
    }

    [HarmonyPatch(typeof(MessageFeed), nameof(MessageFeed.Enqueue))]
    internal static class EventFeedPatch
    {
        private static void Postfix(string text, float removeTime)
        {
            try
            {
                if (string.IsNullOrEmpty(text)) return;
                EventFeed.Capture(text, Time.timeSinceLevelLoad, removeTime, EventLog.Stamp(MissionTimeSource.Now()), EventFeed.OwnPlayer(), EventFeed.OwnAircraft());
            }
            catch (Exception e)
            {
                PatchGuard.Report("Hud.EventFeed", e);
            }
        }
    }
}
