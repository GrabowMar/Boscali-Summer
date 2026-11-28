using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Flight.Control;
using BoscaliSummer.Core.Flight.Game;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Wing.Configuration;
using BoscaliSummer.Features.Wing.Domain.Ground;
using BoscaliSummer.Features.Wing.Networking;
using BoscaliSummer.Features.Wing.Runtime;
using System;

namespace BoscaliSummer.Features.Wing.Domain.Economy
{
    internal static class WingRequisition
    {
        public static float ListSeconds = 1f;

        public static AircraftDefinition Selected;
        public static int FuelPercent = 100;
        public static LaunchMode Mode = LaunchMode.Nearest;

        private static readonly Dictionary<AircraftDefinition, string> fits = new Dictionary<AircraftDefinition, string>();
        private static readonly HashSet<string> off = new HashSet<string>();
        private static readonly Dictionary<AircraftDefinition, byte> kinds = new Dictionary<AircraftDefinition, byte>();
        private static readonly HarmonyLib.AccessTools.FieldRef<FactionHQ, List<Aircraft>> ActiveAi =
            HarmonyLib.AccessTools.FieldRefAccess<FactionHQ, List<Aircraft>>("activeAIAircraft");

        public static readonly List<AircraftDefinition> Catalogue = new List<AircraftDefinition>();

        public static readonly List<Airbase> Fields = new List<Airbase>();
        private static float listedAt = float.NegativeInfinity;
        private static ShopBase[] bases = new ShopBase[8];

        private static int enemyBonus;
        private static readonly List<Airbase> ownFields = new List<Airbase>();

        public static void Reset()
        {
            Selected = null;
            FuelPercent = 100;
            Mode = LaunchMode.Nearest;
            fits.Clear();
            off.Clear();
            Catalogue.Clear();
            Fields.Clear();
            listedAt = float.NegativeInfinity;
            enemyBonus = 0;
        }

        public static string FitOf(AircraftDefinition definition) =>
            definition != null && fits.TryGetValue(definition, out string fit) ? fit : null;

        public static void SetFit(AircraftDefinition definition, string fit)
        {
            if (definition == null) return;
            if (fit == null) fits.Remove(definition);
            else fits[definition] = fit;
        }

        public static Aircraft CallerOf(WingService w, bool client)
        {
            Aircraft caller = w == null || client ? null : w.Player != null ? w.Player : w.Leader;
            if (caller != null) return caller;
            CombatHUD hud = SceneSingleton<CombatHUD>.i;
            return hud != null ? hud.aircraft : null;
        }

        public static void SelectDefault(Aircraft caller)
        {
            if (Selected != null || caller == null || Catalogue.Count == 0) return;
            string want = WingSettings.Instance.CallAirframe.Value?.Trim();
            foreach (AircraftDefinition d in Catalogue)
                if (!string.IsNullOrEmpty(want) && string.Equals(d.unitName, want, System.StringComparison.OrdinalIgnoreCase)) Selected = d;
            if (Selected == null && Catalogue.Contains(caller.definition)) Selected = caller.definition;
        }

        public static string KeyOf(Airbase a) => a.SavedAirbase != null && !string.IsNullOrEmpty(a.SavedAirbase.UniqueName) ? a.SavedAirbase.UniqueName : a.name;

        public static string NameOf(Airbase a) => BaseName.Of(a.SavedAirbase != null ? a.SavedAirbase.DisplayName : null,
            a.SavedAirbase != null ? a.SavedAirbase.UniqueName : null, a.name);

        public static bool IsOn(Airbase a) => a != null && !off.Contains(KeyOf(a));

        public static void SetOn(Airbase a, bool on)
        {
            if (a == null) return;
            if (on) off.Remove(KeyOf(a));
            else off.Add(KeyOf(a));
        }

        public static FactionHQ HqOf(Aircraft caller) =>
            caller != null ? caller.NetworkHQ : GameManager.GetLocalHQ(out FactionHQ local) ? local : null;

        public static void RefreshLists(Aircraft caller, bool force = false)
        {
            if (!force && Time.time - listedAt < ListSeconds) return;
            listedAt = Time.time;
            Fields.Clear();
            if (caller != null) Fields.AddRange(WingService.FriendlyFields(caller));
            Catalogue.Clear();
            Encyclopedia enc = Encyclopedia.i;
            if (enc == null || enc.aircraft == null) return;
            FactionHQ hq = HqOf(caller);
            bool sandbox = WingSettings.Instance.SandboxFreeCalls.Value;
            foreach (AircraftDefinition d in enc.aircraft)
                if (d != null && ShopRules.Listed(For(d, hq), sandbox)) Catalogue.Add(d);
        }

        public static ShopWing Wing(Aircraft caller)
        {
            WingService wing = WingService.Instance;
            GameManager.GetLocalPlayer(out NuclearOption.Networking.Player player);
            FactionHQ hq = HqOf(caller);
            var w = new ShopWing
            {
                Host = caller != null ? caller.IsServer : !WingNet.ClientOnly,
                Flying = caller != null && !caller.disabled,
                HasFaction = hq != null,
                Sandbox = WingSettings.Instance.SandboxFreeCalls.Value,
                Members = wing != null ? wing.Members.Count : 0,
                Pending = SpawnService.Instance != null ? SpawnService.Instance.PendingTotal : 0,
                MaxMembers = WingService.MaxMembers,
                Funds = player != null ? player.Allocation : 0f,
                PlayerRank = player != null ? player.PlayerRank : 0,
                Mode = WingSettings.Instance.OverLimit.Value,
            };
            if (hq != null)
            {
                w.FactionAi = FactionAi(hq);
                w.FactionAiLimit = Limit(hq);
                if (w.Mode == OverLimitMode.RtbOne && ShopRules.OverCap(w)) w.RtbCandidate = RtbCandidate(hq) != null;
            }
            foreach (Airbase a in Fields)
                if (a != null && IsOn(a)) w.BasesOn++;
            return w;
        }

        public static ShopAirframe For(AircraftDefinition d, FactionHQ hq)
        {
            byte kind = KindOf(d);
            var a = new ShopAirframe
            {
                Value = d.value,
                RankRequired = d.aircraftParameters != null ? d.aircraftParameters.rankRequired : 0,

                Restricted = hq != null && hq.restrictedAircraft != null && hq.restrictedAircraft.Contains(d.jsonKey),
                Vtol = kind == 2,
                Placeholder = kind == 3 || AirframeCatalogPolicy.IsHiddenFromPanels(d.unitName, d.code, d.jsonKey),
                Jet = kind == 1,
                Declared = hq != null && hq.AircraftSupply != null && hq.AircraftSupply.ContainsKey(d),
                FactionStock = hq != null ? hq.GetUnitSupply(d) : 0,
            };
            foreach (Airbase f in Fields)
                if (f != null && IsOn(f)) a.BasesForClass++;
            return a;
        }

        private static byte KindOf(AircraftDefinition d)
        {
            if (kinds.TryGetValue(d, out byte k)) return k;
            Aircraft t = d.unitPrefab != null ? d.unitPrefab.GetComponent<Aircraft>() : null;
            k = t == null || t.pilots == null || t.pilots.Length == 0 || t.pilots[0] == null ? (byte)3
                : t.pilots[0].pilotType == Pilot.PilotType.VTOL ? (byte)2
                : ProfileReader.ClassOf(t) == AirframeClass.FixedWing ? (byte)1 : (byte)0;
            kinds[d] = k;
            return k;
        }

        public static bool IsJet(AircraftDefinition d) => d != null && KindOf(d) == 1;

        public static Airbase PickField(Aircraft caller, AircraftDefinition d)
        {
            if (caller == null || d == null) return null;
            if (bases.Length < Fields.Count) bases = new ShopBase[Fields.Count];
            Airbase picked = WingService.Instance != null ? WingService.Instance.LaunchField : null;
            Vector3 at = caller.transform.position;
            for (int i = 0; i < Fields.Count; i++)
            {
                Airbase f = Fields[i];
                bases[i] = f == null ? default : new ShopBase
                {
                    On = IsOn(f), Carrier = f.AttachedAirbase, HangarReady = HangarReady(f, d), Picked = ReferenceEquals(f, picked),
                    Here = WingService.OnDeck(caller, f), DistSq = (f.transform.position - at).sqrMagnitude,
                };
            }
            int k = ShopRules.PickBase(Mode, IsJet(d), bases, Fields.Count);
            return k >= 0 ? Fields[k] : null;
        }

        public static bool HangarReady(Airbase f, AircraftDefinition d)
        {
            if (f.hangars == null || f.CurrentHQ == null) return false;
            foreach (Hangar h in f.hangars)
                if (h != null && !h.Disabled && h.Available && h.CanSpawnAircraft(d)) return true;
            return false;
        }

        public static string Status(Airbase f, AircraftDefinition d) =>
            !IsOn(f) ? "OFF" : IsJet(d) && f.AttachedAirbase ? "AIR START" : d != null && TakeoffRuns.Short(d.unitName, RunwayOf(f), FuelPercent) ? "SHORT"
            : d != null && HangarReady(f, d) ? "READY" : "APRON";

        public static float RunwayOf(Airbase f)
        {
            if (f == null || f.runways == null) return 0f;
            foreach (Airbase.Runway r in f.runways)
                if (r != null && r.Takeoff) return r.Length;
            return 0f;
        }

        public static AircraftDefinition FindAirframe(string key)
        {
            Encyclopedia enc = Encyclopedia.i;
            if (string.IsNullOrEmpty(key) || enc == null || enc.aircraft == null) return null;
            foreach (AircraftDefinition d in enc.aircraft)
                if (d != null && (d.jsonKey == key || d.unitName == key)) return d;
            return null;
        }

        public static Airbase FindField(string key)
        {
            foreach (Airbase f in Fields)
                if (f != null && KeyOf(f) == key) return f;
            return null;
        }

        public static int FactionAi(FactionHQ hq)
        {
            List<Aircraft> live = ActiveAi(hq);
            return (live != null ? live.Count : 0) + (SpawnService.Instance != null ? SpawnService.Instance.Unspawned : 0);
        }

        public static float Limit(FactionHQ hq)
        {
            int enemies = 0;
            foreach (FactionHQ other in FactionRegistry.GetAllHQs())
                if (other != null && other != hq && other.factionPlayers != null) enemies += other.factionPlayers.Count;
            int friends = hq.factionPlayers != null ? hq.factionPlayers.Count : 0;
            return hq.AIAircraftLimit + enemies * hq.addAIPerEnemyPlayer - friends * hq.reduceAIPerFriendlyPlayer;
        }

        private static PilotBaseState LandingStateFor(Pilot p) =>
            p.pilotType == Pilot.PilotType.Plane ? p.AILandingState
            : p.pilotType == Pilot.PilotType.Helo || p.pilotType == Pilot.PilotType.Tiltwing ? p.AIHeloLandingState
            : null;

        public static Aircraft RtbCandidate(FactionHQ hq)
        {
            List<Airbase> own = ownFields;
            own.Clear();
            foreach (Airbase f in Fields)
                if (f != null && f.CurrentHQ == hq) own.Add(f);
            WingService wing = WingService.Instance;
            Aircraft best = null;
            float bestSq = float.MaxValue;
            foreach (Aircraft a in UnitRegistry.allAircraft)
            {
                if (a == null) continue;
                Pilot p = AircraftReadout.PrimaryPilot(a);
                bool landing = p != null && p.currentState != null &&
                               (ReferenceEquals(p.currentState, p.AILandingState) || ReferenceEquals(p.currentState, p.AIHeloLandingState));

                if (a.disabled || a.NetworkHQ != hq || a.Player != null || landing || a.radarAlt < 10f ||
                    (wing != null && (wing.IsMember(a) || ReferenceEquals(wing.Leader, a))) ||
                    (SpawnService.Instance != null && SpawnService.Instance.IsPending(a)) ||
                    p == null || p.dead || p.ejected || LandingStateFor(p) == null) continue;
                Vector3 at = a.transform.position;
                float d = float.MaxValue;
                foreach (Airbase f in own)
                    d = Mathf.Min(d, (f.transform.position - at).sqrMagnitude);
                if (own.Count == 0) d = 0f;
                if (d < bestSq)
                {
                    bestSq = d;
                    best = a;
                }
            }
            return best;
        }

        public static string ApplyOverLimit(OverLimitMode mode, FactionHQ hq, int n, in ShopWing w)
        {
            switch (mode)
            {
                case OverLimitMode.MatchEnemy:
                {
                    int add = ShopRules.EnemyBonus(w, n, enemyBonus);
                    if (add <= 0) return "enemy already matched";
                    enemyBonus += add;
                    foreach (FactionHQ other in FactionRegistry.GetAllHQs())
                        if (other != null && other != hq) other.AIAircraftLimit += add;
                    WingLog.Logger.LogInfo($"[Supply] over the AI limit: every enemy faction may field {add} more");
                    return "enemy +" + add;
                }
                case OverLimitMode.RtbOne:
                {
                    int sent = 0;
                    string last = null;
                    for (int i = 0; i < n; i++)
                    {
                        Aircraft a = RtbCandidate(hq);
                        Pilot p = a != null ? a.pilots[0] : null;
                        PilotBaseState landing = p != null ? LandingStateFor(p) : null;
                        if (landing == null) break;
                        p.SwitchState(landing);
                        last = a.definition != null ? a.definition.unitName : a.unitName;
                        sent++;
                    }
                    WingLog.Logger.LogInfo($"[Supply] over the AI limit: {sent} faction aircraft sent to land ({last})");
                    return sent > 0 ? last + " sent to base" : "no AI could go home";
                }
                default:
                    return w.Sandbox ? "no surcharge in the sandbox"
                        : "×" + ShopRules.SurchargeMultiplier.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + " cost";
            }
        }
    }

    internal static class AirframeCatalogPolicy
    {
        public static bool IsHiddenFromPanels(string unitName, string code = null, string jsonKey = null) =>
            IsQuestionMarkPlaceholder(unitName) || IsQuestionMarkPlaceholder(code) || IsQuestionMarkPlaceholder(jsonKey)
            || string.Equals(jsonKey, "UFO", StringComparison.OrdinalIgnoreCase);

        public static bool IsQuestionMarkPlaceholder(string value)
        {
            if (string.IsNullOrEmpty(value)) return false;
            for (int i = 0; i < value.Length; i++)
                if (value[i] != '?') return false;
            return true;
        }
    }
}
