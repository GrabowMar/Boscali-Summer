using System;
using System.Collections.Generic;

namespace BoscaliSummer.Core.Game
{
    internal static class MissionProfile
    {
        public static readonly string[] BattlefieldModules =
        {
            "fire-and-destruction", "urban-combat", "player-spawn-priority", "squad", "progression", "support",
            "dynamic-operations", "high-command", "theater-ops", "air-survival", "trenches", "events",
            "weather", "vanguard", "strategic-command", "combat", "sea"
        };

        private static HashSet<string> disabled = new HashSet<string>(StringComparer.Ordinal);
        private static HashSet<string> requiredDisabled = new HashSet<string>(StringComparer.Ordinal);

        public static event Action Changed;
        public static event Action Preparing;

        public static bool IsCore(string id) =>
            id == "mission-profile" || id == "scenario" || id == "gamemodes" || id == "pmc" || id == "session" || id == "hud" || id == "performance" ||
            id == "compatibility" || id == "sea-content" || id == "megaplane" || id == "nightjar" || id == "effects" || id == "cockpit" || id == "strategic" ||
            id == "maps";

        public static bool IsBattlefield(string id) => Array.IndexOf(BattlefieldModules, id) >= 0;

        public static bool AllowsModule(string id) => id != null && (IsCore(id) || !disabled.Contains(id) && !requiredDisabled.Contains(id));

        internal static bool RequiredOff(string id) => requiredDisabled.Contains(id) && !IsCore(id);

        public static void SetRequiredDisabled(IEnumerable<string> ids)
        {
            var next = new HashSet<string>(ids ?? Array.Empty<string>(), StringComparer.Ordinal);
            next.RemoveWhere(IsCore);
            if (next.SetEquals(requiredDisabled)) return;
            requiredDisabled = next;
            Changed?.Invoke();
        }

        public static bool AllowsFortifications(string missionName) =>
            !string.IsNullOrWhiteSpace(missionName) &&
            !string.Equals(missionName.Trim(), "Free Flight", StringComparison.OrdinalIgnoreCase);

        public static string ContentOwner(string key)
        {
            if (key == null) return null;
            if (key == "AB_Paratroopers_x16") return "urban-combat";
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

        public static void SetDisabled(IEnumerable<string> ids)
        {
            var next = new HashSet<string>(ids ?? Array.Empty<string>(), StringComparer.Ordinal);
            next.RemoveWhere(IsCore);
            if (next.SetEquals(disabled)) return;
            disabled = next;
            Changed?.Invoke();
        }

        public static void PrepareMission() => Preparing?.Invoke();
    }
}
