using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using HarmonyLib;
using Newtonsoft.Json;
using NuclearOption.SavedMission;
using UnityEngine;

namespace BoscaliSummer.Core.Game;

/// <summary>
/// Decides which mod systems are off when a mission is selected, loaded or synced from the host, flags when the start
/// question is due, and adds the Boscali Summer group to the mission menu.
/// </summary>
internal static class BoscaliMission
{
    private static SettingsRegistry settings;
    private static string answered;

    internal static string PendingMission { get; private set; }

    /// <summary>The mission brings its own rules (a gamemode or a script), so its battlefield is not the ordinary-mission default.</summary>
    internal static bool OwnRules { get; private set; }

    /// <summary>The default list to save after <paramref name="off"/> was chosen in this mission.</summary>
    internal static string DefaultAfter(IEnumerable<string> off, string saved) => MissionProfile.Format(OwnRules
        ? MissionProfile.WithBattlefieldOf(off, MissionProfile.Parse(saved)) : new HashSet<string>(off, StringComparer.Ordinal));

    internal static bool FortificationsAllowed
    {
        get
        {
            Mission mission = MissionManager.CurrentMission;
            return mission != null && !ReferenceEquals(mission, Mission.NullMission) &&
                MissionProfile.AllowsFortifications(mission.Name);
        }
    }

    internal static Func<IReadOnlyList<MissionGroup>> ExtraGroups;
    internal static Func<MissionKey, string> Labels;

    private static OneGroup one;

    private sealed class OneGroup : MissionGroup
    {
        private readonly Dictionary<string, MissionKey> own = new Dictionary<string, MissionKey>(StringComparer.Ordinal);

        internal OneGroup() : base("Boscali Summer") { }

        private static string Label(MissionKey key)
        {
            if (Labels != null)
                foreach (Func<MissionKey, string> provider in Labels.GetInvocationList())
                {
                    string label = provider(key);
                    if (!string.IsNullOrEmpty(label)) return label;
                }
            return "CAMPAIGN / " + key.Name;
        }

        private static int Rank(string label) =>
            label.StartsWith("CAMPAIGN /", StringComparison.Ordinal) ? 0 : label.StartsWith("WARBOX /", StringComparison.Ordinal) ? 1 :
            label.StartsWith("FREE FLIGHT /", StringComparison.Ordinal) ? 3 : 2;

        public override IEnumerable<MissionKey> GetMissions()
        {
            var listed = new List<MissionKey>();
            own.Clear();
            if (ExtraGroups != null)
                foreach (Func<IReadOnlyList<MissionGroup>> provider in ExtraGroups.GetInvocationList())
                    foreach (MissionGroup group in provider() ?? Array.Empty<MissionGroup>())
                    {
                        if (group == null) continue;
                        foreach (MissionKey key in group.GetMissions())
                        {
                            if (own.ContainsKey(key.Key)) continue;
                            own[key.Key] = key;
                            listed.Add(new MissionKey(key.Key, Label(key), null, this));
                        }
                    }
            return listed.OrderBy(k => Rank(k.Name)).ToArray();
        }

        private bool Find(string key, out MissionKey found)
        {
            if (!own.ContainsKey(key)) GetMissions();
            return own.TryGetValue(key, out found);
        }

        public override bool TryGetJson(MissionKey key, out string json)
        {
            json = null;
            return Find(key.Key, out MissionKey found) && found.Group.TryGetJson(found, out json);
        }

        public override UniTask<Sprite> GetPreview(string key, CancellationToken token = default(CancellationToken)) =>
            Find(key, out MissionKey found) ? found.Group.GetPreview(found.Key, token) : UniTask.FromResult<Sprite>(null);
    }

    internal static Func<Mission, string[]> PresetModulesOff;
    internal static Func<Mission, string[]> ScriptedModulesOff;
    internal static Func<Mission, IEnumerable<KeyValuePair<string, string>>> ScriptedPeace;

    internal static readonly Type[] PatchTypes =
    [
        typeof(MissionGroupsPatch), typeof(MissionSelectGroupsPatch), typeof(SetMissionPatch), typeof(SceneLoadedPatch),
        typeof(SyncMissionPatch), typeof(StopMissionPatch), typeof(MissionEnvironmentPatch),
        .. MissionContentPatches.PatchTypes,
        typeof(MissileMotorGuardPatch), typeof(ThreatItemNoAircraftPatch), typeof(AutopilotAutoAimGuardPatch),
    ];

    internal static void EnsureRegistered(SettingsRegistry registry) => settings = registry;

    internal static void Unregister()
    {
        settings = null;
        PendingMission = answered = null;
        OwnRules = false;
    }

    private static Dictionary<string, string> Remembered()
    {
        try
        {
            return JsonConvert.DeserializeObject<Dictionary<string, string>>(settings.Core.MissionRemembered.Value) ??
                new Dictionary<string, string>();
        }
        catch (JsonException) { return new Dictionary<string, string>(); }
    }

    private static void SelectFor(Mission mission)
    {
        if (mission == null) return;
        bool ownMap = mission.MapKey.Path != null && mission.MapKey.Path.StartsWith("bs.", StringComparison.OrdinalIgnoreCase);
        // Taken before the switches change and let go after, so World is never unloaded in between.
        if (ownMap) MissionProfile.HoldMaps(true);
        try
        {
            FactionPeace.Set(null);
            FactionPeace.Set(ScriptedPeace?.Invoke(mission));
            string[] preset = PresetModulesOff?.Invoke(mission);
            string[] scripted = preset == null ? ScriptedModulesOff?.Invoke(mission) : null;
            OwnRules = preset != null || scripted != null;
            MissionProfile.SetRequiredDisabled(preset ?? scripted);
            if (settings == null) return;
            if (BattleSaves.IsSave(mission))
            {
                if (BattleSaves.ModulesOff(mission) is string[] saved) MissionProfile.SetDisabled(saved);
                PendingMission = null;
                return;
            }
            string name = mission.Name ?? "";
            bool remembered = Remembered().TryGetValue(name, out string list);
            if (preset != null)
            {
                // A gamemode sets its own battlefield (WarBox runs all of it); from the default it takes only the rest.
                MissionProfile.SetDisabled(remembered ? MissionProfile.Parse(list) :
                    MissionProfile.WithBattlefieldOf(MissionProfile.Parse(settings.Core.MissionDisabledModules.Value), null));
                PendingMission = null;
                return;
            }
            if (scripted != null)
            {
                MissionProfile.SetDisabled(scripted);
                PendingMission = null;
                return;
            }
            MissionProfile.SetDisabled(MissionProfile.Parse(remembered ? list : settings.Core.MissionDisabledModules.Value));

            bool sim = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NOMODKIT_SIM_SCENARIO"));
            PendingMission = !sim && !remembered && settings.Core.MissionAskAtStart.Value && name != answered ? name : null;
        }
        catch (Exception e) { PatchGuard.Report("MissionProfile", e); }
        finally { MissionProfile.HoldMaps(ownMap); }
    }

    /// <summary>Drops the question which systems run, for a mission that starts without the menu it is asked in.</summary>
    internal static void DontAsk() => PendingMission = null;

    internal static void Confirm(string mission, IEnumerable<string> disabled, bool rememberMission, bool neverAsk,
        IEnumerable<string> offered = null)
    {
        var optional = new HashSet<string>(disabled, StringComparer.Ordinal);
        optional.RemoveWhere(MissionProfile.RequiredOff);
        if (MissionProfile.HasRemoteBattlefieldOverrides)
        {
            foreach (string id in MissionProfile.BattlefieldModules)
            {
                if (MissionProfile.IsLocallyDisabled(id)) optional.Add(id);
                else optional.Remove(id);
            }
        }
        string prior = Remembered().TryGetValue(mission, out string saved) ? saved : settings.Core.MissionDisabledModules.Value;
        HashSet<string> offeredSet = offered != null ? new HashSet<string>(offered, StringComparer.Ordinal) : null;
        foreach (string id in MissionProfile.Parse(prior))
            if (MissionProfile.RequiredOff(id) || (offeredSet != null && !offeredSet.Contains(id))) optional.Add(id);
        string list = MissionProfile.Format(optional);
        if (rememberMission)
        {
            Dictionary<string, string> map = Remembered();
            map[mission] = list;
            settings.Core.MissionRemembered.Value = JsonConvert.SerializeObject(map);
        }
        else settings.Core.MissionDisabledModules.Value = DefaultAfter(optional, settings.Core.MissionDisabledModules.Value);
        if (neverAsk) settings.Core.MissionAskAtStart.Value = false;
        if (settings.File.SaveOnConfigSet) settings.File.Save();
        answered = mission;
        PendingMission = null;
        MissionProfile.SetDisabled(MissionProfile.Parse(list));
    }

    [HarmonyPatch(typeof(MissionGroup), nameof(MissionGroup.AllGroups), MethodType.Getter)]
    private static class MissionGroupsPatch
    {
        [HarmonyPostfix]
        private static void Postfix(ref MissionGroup[] __result) => AddGroups(ref __result);
    }

    [HarmonyPatch(typeof(MissionGroup), nameof(MissionGroup.MissionSelectGroups), MethodType.Getter)]
    private static class MissionSelectGroupsPatch
    {
        [HarmonyPostfix]
        private static void Postfix(ref MissionGroup[] __result) => AddGroups(ref __result);
    }

    [HarmonyPatch(typeof(MissionManager), nameof(MissionManager.SetMission))]
    private static class SetMissionPatch
    {
        [HarmonyPrefix]
        private static void Prefix(Mission mission)
        {
            try { SelectFor(mission); }
            catch (Exception e) { PatchGuard.Report("SetMission", e); }
        }
    }

    [HarmonyPatch(typeof(Mission), nameof(Mission.OnSceneLoaded))]
    private static class SceneLoadedPatch
    {
        [HarmonyPrefix]
        private static void Prefix(Mission __instance)
        {
            if (__instance == null) return;
            try
            {
                SelectFor(__instance);
                BattleSaves.OnSceneLoaded(__instance);
            }
            catch (Exception e) { PatchGuard.Report("MissionSceneLoaded", e); }
        }
    }

    [HarmonyPatch(typeof(MissionManager), "OnSyncMissionChanged")]
    private static class SyncMissionPatch
    {
        [HarmonyPrefix]
        private static void Prefix((NetworkMission.SyncMission syncMission, NetworkMission.State state, bool stateChangeOnly) tuple)
        {
            try
            {
                if (tuple.state == NetworkMission.State.Unloaded) PendingMission = answered = null;
                else if (!tuple.stateChangeOnly) SelectFor(tuple.syncMission.Mission);
            }
            catch (Exception e) { PatchGuard.Report("SyncMission", e); }
        }
    }

    [HarmonyPatch(typeof(MissionManager), "StopMission")]
    private static class StopMissionPatch
    {
        [HarmonyPostfix]
        private static void Postfix()
        {
            try { PendingMission = answered = null; }
            catch (Exception e) { PatchGuard.Report("StopMission", e); }
        }
    }

    [HarmonyPatch(typeof(LevelInfo), nameof(LevelInfo.LoadFromMission))]
    private static class MissionEnvironmentPatch
    {
        [HarmonyPrefix]
        private static void Prefix()
        {
            try { MissionProfile.PrepareMission(); }
            catch (Exception e) { PatchGuard.Report("MissionEnvironment", e); }
        }
    }

    private static void AddGroups(ref MissionGroup[] __result)
    {
        if (__result == null || ExtraGroups == null) return;
        try
        {
            one = one ?? new OneGroup();
            if (Array.IndexOf(__result, one) < 0)
            {
                var updated = new MissionGroup[__result.Length + 1];
                Array.Copy(__result, updated, __result.Length);
                updated[__result.Length] = one;
                __result = updated;
            }
        }
        catch (Exception e) { PatchGuard.Report("MissionGroups", e); }
    }
}
