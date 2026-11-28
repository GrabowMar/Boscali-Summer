using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;
using BoscaliSummer.Core.Util;

namespace BoscaliSummer.Features.Command.Presentation.MapUi
{
    internal sealed class TacticalLog : ITacticalLog
    {
        private const int MaximumEntries = 120;
        private static readonly List<TacticalLogEntry> entries = new List<TacticalLogEntry>(MaximumEntries + 1);
        private static int revision;
        private static string killCategory;
        private static bool killPlaced;
        private static Vector3 killAt;

        internal static event Action<string> GameLine;

        public IReadOnlyList<TacticalLogEntry> Entries => entries;
        public int Revision => revision;
        public void Radio(string text) => Add(TacticalLogEntry.RadioTraffic, text);

        internal static void Game(string rich)
        {
            string plain = TextClean.Plain(rich).Trim();
            if (plain.Length == 0) return;
            Add(killCategory ?? Classify(plain), plain, killPlaced, killAt.x, killAt.z);
            EndKill();
            GameLine?.Invoke(rich);
        }

        internal static void Add(string category, string text, bool placed = false, float x = 0f, float z = 0f)
        {
            text = TextClean.Plain(text).Trim();
            if (text.Length == 0) return;
            string stamp = MissionTimeSource.TryNow(out float time) ? AvNum.Clock(time) : "--:--";
            entries.Insert(0, new TacticalLogEntry(stamp, category, text, placed, x, z));
            if (entries.Count > MaximumEntries) entries.RemoveAt(entries.Count - 1);
            revision++;
        }

        internal static void BeginKill(PersistentID killedId, KillType type)
        {
            killCategory = type == KillType.Aircraft || type == KillType.Missile ? TacticalLogEntry.Air : TacticalLogEntry.Ground;
            GameManager.GetLocalHQ(out FactionHQ hq);
            killPlaced = UnitRegistry.TryGetPersistentUnit(killedId, out PersistentUnit victim) && victim.unit != null &&
                         MapUiAccess.TryPosition(victim.unit, hq, out killAt);
        }

        internal static void EndKill()
        {
            killCategory = null;
            killPlaced = false;
        }

        internal static void Reset()
        {
            entries.Clear();
            EndKill();
            revision++;
        }

        private static readonly string[] AirWords = { " shot down ", " intercepted ", " crashed", " was rescued by ", " was captured by " };
        private static readonly string[] GroundWords = { " destroyed", " demolished ", " sank", " collapsed" };

        private static string Classify(string plain)
        {
            int colon = plain.IndexOf(": ", StringComparison.Ordinal);
            if (colon > 0 && colon < 40) return TacticalLogEntry.RadioTraffic;
            if (Has(plain, AirWords)) return TacticalLogEntry.Air;
            return Has(plain, GroundWords) ? TacticalLogEntry.Ground : TacticalLogEntry.News;
        }

        private static bool Has(string line, string[] words)
        {
            foreach (string word in words)
                if (line.IndexOf(word, StringComparison.OrdinalIgnoreCase) > 0) return true;
            return false;
        }
    }

    [HarmonyPatch(typeof(MessageFeed), nameof(MessageFeed.Enqueue))]
    internal static class TacticalLogFeedPatch
    {
        private static void Postfix(string text)
        {
            try
            {
                if (!string.IsNullOrEmpty(text)) TacticalLog.Game(text);
            }
            catch (Exception e)
            {
                PatchGuard.Report("Command.TacticalLog", e);
            }
        }
    }

    [HarmonyPatch]
    internal static class TacticalLogKillPatch
    {
        private static MethodBase TargetMethod()
        {
            foreach (MethodInfo method in AccessTools.GetDeclaredMethods(typeof(MessageManager)))
                if (method.Name.StartsWith("UserCode_RpcKillMessage_", StringComparison.Ordinal)) return method;
            return null;
        }

        [HarmonyAfter("com.marci.boscalisummer.module.chatter", "com.marci.boscalisummer.module.wing")]
        private static void Prefix(PersistentID killedID, KillType killedType)
        {
            try
            {
                TacticalLog.BeginKill(killedID, killedType);
            }
            catch (Exception e)
            {
                TacticalLog.EndKill();
                PatchGuard.Report("Command.TacticalLogKill", e);
            }
        }

        private static void Postfix() => TacticalLog.EndKill();
    }
}
