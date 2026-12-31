using System;
using System.Collections.Generic;

namespace BoscaliSummer.Core.Game
{
    internal static class MissionProfile
    {
        public static readonly string[] BattlefieldModules =
        {
            "aircraft", "fire-and-destruction", "mission", "support", "theater", "wing", "world"
        };

        private static readonly Dictionary<string, string> LegacyParentById = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["megaplane"] = "aircraft",
            ["nightjar"] = "aircraft",
            ["gigafly"] = "aircraft",
            ["skylark"] = "aircraft",
            ["sv78"] = "aircraft",
            ["rh68"] = "aircraft",
            ["km24"] = "aircraft",
            ["kr37"] = "aircraft",
            ["hx42"] = "aircraft",
            ["qv7"] = "aircraft",
            ["cb43"] = "aircraft",
            ["vx77"] = "aircraft",
            ["uc48"] = "aircraft",
            ["fs9"] = "aircraft",
            ["tr59"] = "aircraft",
            ["ch56"] = "aircraft",
            ["uh14"] = "aircraft",
            ["fs76"] = "aircraft",
            ["jf45"] = "aircraft",
            ["kr41"] = "aircraft",
            ["sf92"] = "aircraft",
            ["ff12"] = "aircraft",
            ["fs83"] = "aircraft",
            ["palaglider"] = "aircraft",
            ["boscalloon"] = "aircraft",
            ["hc90"] = "aircraft",
            ["sb91"] = "aircraft",
            ["kr77"] = "aircraft",
            ["ground"] = "aircraft",
            ["vanguard"] = "aircraft",
            ["tuning"] = "aircraft",
            ["autopilot"] = "cockpit",
            ["hud"] = "cockpit",
            ["performance"] = "cockpit",
            ["qol"] = "cockpit",
            ["strategic-command"] = "command",
            ["scenario"] = "mission",
            ["gamemodes"] = "mission",
            ["pmc"] = "mission",
            ["spooktober"] = "mission",
            ["ares"] = "mission",
            ["kaiju"] = "mission",
            ["session"] = "multiplayer",
            ["comms"] = "multiplayer",
            ["player-spawn-priority"] = "multiplayer",
            ["compatibility"] = "multiplayer",
            ["chatter"] = "radio",
            ["strategic"] = "theater",
            ["living-war"] = "theater",
            ["events"] = "theater",
            ["trenches"] = "theater",
            ["theater-ops"] = "theater",
            ["air-survival"] = "theater",
            ["combat"] = "theater",
            ["urban-combat"] = "theater",
            ["squad"] = "wing",
            ["progression"] = "wing",
            ["unit-control"] = "wing",
            ["maps"] = "world",
            ["sea-content"] = "world",
            ["sea"] = "world",
            ["weather"] = "world",
        };

        private static HashSet<string> disabled = new HashSet<string>(StringComparer.Ordinal);
        private static HashSet<string> requiredDisabled = new HashSet<string>(StringComparer.Ordinal);
        private static HashSet<string> remoteDisabledBattlefield = new HashSet<string>(StringComparer.Ordinal);
        private static bool remoteBattlefieldOverrideActive;
        private static bool mapsHeld;

        public static event Action Changed;
        public static event Action Preparing;

        public static bool IsCore(string id) => id == "mission-profile" || id == "effects";

        public static string ParentModuleOf(string id) =>
            id != null && LegacyParentById.TryGetValue(id, out string parent) ? parent : null;

        public static bool IsBattlefield(string id)
        {
            if (id == null) return false;
            if (Array.IndexOf(BattlefieldModules, id) >= 0) return true;
            string parent = ParentModuleOf(id);
            return parent != null && Array.IndexOf(BattlefieldModules, parent) >= 0;
        }

        /// <summary>The battlefield modules an ordinary mission runs by default (vanilla+). Fire &amp; Destruction and Theater stay off; WarBox runs them all.</summary>
        public static readonly string[] VanillaPlus =
            { "aircraft", "mission", "support", "wing", "world" };

        /// <summary>The default switched-off list: every battlefield module but <see cref="VanillaPlus"/>.</summary>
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

        private static bool IsIdBlocked(string key, HashSet<string> remoteSet, bool useRemote) =>
            requiredDisabled.Contains(key) ||
            (useRemote && IsBattlefield(key) ? remoteSet.Contains(key) : disabled.Contains(key));

        private static bool WouldAllow(string id, HashSet<string> remoteSet, bool useRemote)
        {
            if (string.IsNullOrEmpty(id)) return false;
            if (IsCore(id)) return true;
            if (IsIdBlocked(id, remoteSet, useRemote)) return false;
            string parent = ParentModuleOf(id);
            if (parent != null && parent != id && IsIdBlocked(parent, remoteSet, useRemote)) return false;
            return true;
        }

        private static bool SwitchedOn(string id) =>
            WouldAllow(id, remoteDisabledBattlefield, remoteBattlefieldOverrideActive);

        public static bool AllowsModule(string id) => (mapsHeld && id == "world") || SwitchedOn(id);

        /// <summary>Keeps World loaded while the mission is on one of the mod's own maps: World builds them. Its weather and sea still obey the switches.</summary>
        public static void HoldMaps(bool hold)
        {
            if (hold == mapsHeld) return;
            mapsHeld = hold;
            if (!SwitchedOn("world")) Changed?.Invoke();
        }

        internal static bool RequiredOff(string id) => requiredDisabled.Contains(id) && !IsRequiredProtected(id);

        private static bool IsRequiredProtected(string id) =>
            IsCore(id) || id == "mission" || id == "gamemodes" || id == "scenario";

        internal static bool IsLocallyDisabled(string id) => id != null && disabled.Contains(id);

        internal static string[] GetArcadePresetDisabled()
        {
            var list = new List<string>(BattlefieldModules.Length + 2);
            for (int i = 0; i < BattlefieldModules.Length; i++)
            {
                string id = BattlefieldModules[i];
                if (id != "mission") list.Add(id);
            }
            list.Add("kaiju");
            list.Add("spooktober");
            return list.ToArray();
        }

        public static void SetRequiredDisabled(IEnumerable<string> ids)
        {
            var next = new HashSet<string>(ids ?? Array.Empty<string>(), StringComparer.Ordinal);
            next.RemoveWhere(IsRequiredProtected);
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

        /// <summary>The modules switched off for this mission, in the form <see cref="Parse"/> reads back.</summary>
        public static string DisabledList => Format(disabled);

        public static string[] GetDisabledBattlefieldModules()
        {
            var list = new List<string>();
            for (int i = 0; i < BattlefieldModules.Length; i++)
            {
                string id = BattlefieldModules[i];
                if (!SwitchedOn(id)) list.Add(id);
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

        private static bool HasBattlefieldDelta(HashSet<string> candidateRemote, bool useRemoteAfter, IEnumerable<string> extraIds)
        {
            for (int i = 0; i < BattlefieldModules.Length; i++)
            {
                string id = BattlefieldModules[i];
                if (SwitchedOn(id) != WouldAllow(id, candidateRemote, useRemoteAfter))
                    return true;
            }
            foreach (string id in remoteDisabledBattlefield)
                if (SwitchedOn(id) != WouldAllow(id, candidateRemote, useRemoteAfter))
                    return true;
            if (extraIds != null)
            {
                foreach (string id in extraIds)
                    if (IsBattlefield(id) && SwitchedOn(id) != WouldAllow(id, candidateRemote, useRemoteAfter))
                        return true;
            }
            return false;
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

            bool changed = HasBattlefieldDelta(next, useRemoteAfter: true, extraIds: next);
            remoteBattlefieldOverrideActive = true;
            remoteDisabledBattlefield = next;
            if (changed) Changed?.Invoke();
        }

        public static void ClearRemoteBattlefieldOverrides()
        {
            if (!remoteBattlefieldOverrideActive) return;

            bool changed = HasBattlefieldDelta(remoteDisabledBattlefield, useRemoteAfter: false, extraIds: disabled);
            remoteBattlefieldOverrideActive = false;
            remoteDisabledBattlefield.Clear();
            if (changed) Changed?.Invoke();
        }

        public static void PrepareMission() => Preparing?.Invoke();
    }
}
