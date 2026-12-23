using System;
using System.Collections.Generic;

namespace BoscaliSummer.Core.Game
{
    internal static class MissionProfile
    {
        public static readonly string[] BattlefieldModules =
        {
            "fire-and-destruction", "urban-combat", "player-spawn-priority", "squad", "progression", "support",
            "theater-ops", "air-survival", "trenches", "events",
            "weather", "vanguard", "strategic-command", "living-war", "combat", "sea", "tuning",
            "skylark", "gigafly", "kaiju", "spooktober"
        };

        private static HashSet<string> disabled = new HashSet<string>(StringComparer.Ordinal);
        private static HashSet<string> requiredDisabled = new HashSet<string>(StringComparer.Ordinal);
        private static HashSet<string> remoteDisabledBattlefield = new HashSet<string>(StringComparer.Ordinal);
        private static bool remoteBattlefieldOverrideActive;

        public static event Action Changed;
        public static event Action Preparing;

        public static bool IsCore(string id) =>
            id == "mission-profile" || id == "scenario" || id == "gamemodes" || id == "pmc" || id == "session" || id == "hud" || id == "performance" ||
            id == "compatibility" || id == "sea-content" || id == "megaplane" || id == "nightjar" || id == "kr37" || id == "sv78" || id == "rh68" || id == "hx42" || id == "cb43" || id == "vx77" || id == "fs76" || id == "palaglider" || id == "effects" || id == "cockpit" || id == "strategic" ||
            id == "maps";

        public static bool IsBattlefield(string id) => Array.IndexOf(BattlefieldModules, id) >= 0;

        /// <summary>The battlefield systems an ordinary mission runs by default (vanilla+): STR, OPS, weather, sea structures,
        /// spawn priority, squads, Vanguard kit and the Skylark. The living war stays off (read-only STR). WarBox runs them all.</summary>
        public static readonly string[] VanillaPlus =
            { "strategic-command", "support", "weather", "sea", "player-spawn-priority", "squad", "vanguard", "skylark" };

        /// <summary>The default switched-off list: every battlefield system but <see cref="VanillaPlus"/>.</summary>
        public static string VanillaPlusOff
        {
            get
            {
                var off = new List<string>();
                foreach (string id in BattlefieldModules)
                    if (Array.IndexOf(VanillaPlus, id) < 0) off.Add(id);
                return Format(off);
            }
        }

        /// <summary><paramref name="off"/> for everything but the battlefield, whose ids come from <paramref name="battlefieldFrom"/>.
        /// Keeps a gamemode's own battlefield out of the ordinary-mission default, and the default's out of a gamemode.</summary>
        public static HashSet<string> WithBattlefieldOf(IEnumerable<string> off, IEnumerable<string> battlefieldFrom)
        {
            var merged = new HashSet<string>(StringComparer.Ordinal);
            if (off != null)
                foreach (string id in off)
                    if (!IsBattlefield(id)) merged.Add(id);
            if (battlefieldFrom != null)
                foreach (string id in battlefieldFrom)
                    if (IsBattlefield(id)) merged.Add(id);
            return merged;
        }

        public static bool HasRemoteBattlefieldOverrides => remoteBattlefieldOverrideActive;

        public static bool AllowsModule(string id)
        {
            if (id == null) return false;
            if (IsCore(id)) return true;
            if (requiredDisabled.Contains(id)) return false;
            if (remoteBattlefieldOverrideActive && IsBattlefield(id))
                return !remoteDisabledBattlefield.Contains(id);
            return !disabled.Contains(id);
        }

        internal static bool RequiredOff(string id) => requiredDisabled.Contains(id) && !IsCore(id);

        internal static bool IsLocallyDisabled(string id) => id != null && disabled.Contains(id);

        public static void SetRequiredDisabled(IEnumerable<string> ids)
        {
            var next = new HashSet<string>(ids ?? Array.Empty<string>(), StringComparer.Ordinal);
            next.RemoveWhere(IsCore);
            if (next.SetEquals(requiredDisabled)) return;
            requiredDisabled = next;
            Changed?.Invoke();
        }

        public static bool IsFreeFlightName(string missionName)
        {
            // Direct resource loads keep the map suffix. A workshop mission may share the prefix.
            string name = missionName?.Trim();
            return string.Equals(name, "Free Flight", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name, "Free Flight - Heartland", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name, "Free Flight - Ignus Archipelago", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name, "Free Flight - Inverno Highlands", StringComparison.OrdinalIgnoreCase);
        }

        public static bool AllowsFortifications(string missionName) =>
            !string.IsNullOrWhiteSpace(missionName) && !IsFreeFlightName(missionName);

        public static string ContentOwner(string key)
        {
            if (key == null) return null;
            if (key == "AB_Paratroopers_x16" || key == "AB_Paratroopers_x8") return "urban-combat";
            return key.StartsWith("VG_", StringComparison.Ordinal) || key == "BS_ContainerFeeder" ? "vanguard" : null;
        }

        public static bool BlocksContent(string key)
        {
            string owner = ContentOwner(key);
            return owner != null && !AllowsModule(owner);
        }

        public static string[] Parse(string list) =>
            (list ?? "").Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries);

        public static string Format(IEnumerable<string> ids)
        {
            var sorted = new List<string>(ids);
            sorted.Sort(StringComparer.Ordinal);
            return string.Join(",", sorted);
        }

        /// <summary>The systems switched off for this mission, in the form <see cref="Parse"/> reads back.</summary>
        public static string DisabledList => Format(disabled);

        public static string[] GetDisabledBattlefieldModules()
        {
            var list = new List<string>();
            for (int i = 0; i < BattlefieldModules.Length; i++)
            {
                string id = BattlefieldModules[i];
                if (!AllowsModule(id)) list.Add(id);
            }
            return list.ToArray();
        }

        public static string DisabledBattlefieldList => Format(GetDisabledBattlefieldModules());

        public static void SetDisabled(IEnumerable<string> ids)
        {
            var next = new HashSet<string>(ids ?? Array.Empty<string>(), StringComparer.Ordinal);
            next.RemoveWhere(IsCore);
            if (next.SetEquals(disabled)) return;
            disabled = next;
            Changed?.Invoke();
        }

        public static void ApplyRemoteBattlefieldOverrides(IEnumerable<string> hostDisabledBattlefieldIds)
        {
            var next = new HashSet<string>(StringComparer.Ordinal);
            if (hostDisabledBattlefieldIds != null)
            {
                foreach (string id in hostDisabledBattlefieldIds)
                    if (IsBattlefield(id)) next.Add(id);
            }

            if (remoteBattlefieldOverrideActive && next.SetEquals(remoteDisabledBattlefield)) return;

            bool changed = false;
            for (int i = 0; i < BattlefieldModules.Length; i++)
            {
                string id = BattlefieldModules[i];
                if (AllowsModule(id) != (!requiredDisabled.Contains(id) && !next.Contains(id)))
                {
                    changed = true;
                    break;
                }
            }

            remoteBattlefieldOverrideActive = true;
            remoteDisabledBattlefield = next;
            if (changed) Changed?.Invoke();
        }

        public static void ClearRemoteBattlefieldOverrides()
        {
            if (!remoteBattlefieldOverrideActive) return;

            bool changed = false;
            for (int i = 0; i < BattlefieldModules.Length; i++)
            {
                string id = BattlefieldModules[i];
                if (AllowsModule(id) != (!requiredDisabled.Contains(id) && !disabled.Contains(id)))
                {
                    changed = true;
                    break;
                }
            }

            remoteBattlefieldOverrideActive = false;
            remoteDisabledBattlefield.Clear();
            if (changed) Changed?.Invoke();
        }

        public static void PrepareMission() => Preparing?.Invoke();
    }
}
