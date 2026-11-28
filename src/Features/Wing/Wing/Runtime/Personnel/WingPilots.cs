using System;
using System.Collections.Generic;


using Random = UnityEngine.Random;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Wing.Configuration;
using BoscaliSummer.Features.Wing.Domain;
using BoscaliSummer.Features.Wing.Domain.Ai;
using BoscaliSummer.Features.Wing.Domain.Chatter;
using BoscaliSummer.Features.Wing.Domain.Combat;
using BoscaliSummer.Features.Wing.Domain.Diagnostics;
using BoscaliSummer.Features.Wing.Domain.Economy;
using BoscaliSummer.Features.Wing.Domain.Flight;
using BoscaliSummer.Features.Wing.Domain.Formation;
using BoscaliSummer.Features.Wing.Domain.Ground;
using BoscaliSummer.Features.Wing.Domain.Orders;
using BoscaliSummer.Features.Wing.Domain.Personnel;
using BoscaliSummer.Features.Wing.Domain.Plans;
using BoscaliSummer.Features.Wing.Domain.Tasks;
using BoscaliSummer.Features.Wing.Domain.Ui;
using BoscaliSummer.Features.Wing.Domain.Ui.Wmc;
using BoscaliSummer.Features.Wing.Presentation;
using BoscaliSummer.Features.Wing.Presentation.Wmc;

namespace BoscaliSummer.Features.Wing.Runtime.Personnel
{
    internal sealed class WingPilot
    {
        public string Name;
        public string Callsign;

        public int PortraitFaction = -1;

        public ChatterPersona Persona;

        public string DialogueTag;

        public string Background;

        public int Xp;
        public int Kills;
        public int Sorties;

        public bool Lost;
        public PilotRecoveryStatus RecoveryStatus;
        public readonly List<PilotPerk> Perks = new List<PilotPerk>();
        public string LastAircraft;
        public string LossCause;
        public string KilledBy;

        public PortraitSelection? PortraitSelection;
        public bool HasCustomPortrait => PortraitSelection.HasValue;

        public WingRank Rank => WingPilotRoster.RankFor(Xp);
    }

    internal static class WingPilotRoster
    {
        private static readonly HashSet<WingPilot> reserved = new HashSet<WingPilot>();
        private static readonly Dictionary<PersistentID, WingPilot> assigned =
            new Dictionary<PersistentID, WingPilot>();
        private static readonly Dictionary<PersistentID, WingPilot> losses =
            new Dictionary<PersistentID, WingPilot>();

        private static readonly List<WingPilot> roster = new List<WingPilot>();

        private static WingPilot selectedPilot;

        public static int Version { get; private set; }

        internal static void Touch() => Version++;

        public static int LookVersion { get; private set; }

        public static void Roster(List<WingPilot> into)
        {
            into.Clear();
            into.AddRange(roster);
        }

        public static WingPilot Upcoming
        {
            get
            {
                if (IsFree(selectedPilot)) return selectedPilot;
                WingPilot best = null;
                for (int i = 0; i < roster.Count; i++)
                {
                    WingPilot p = roster[i];
                    if (IsFree(p) && (best == null || p.Xp > best.Xp)) best = p;
                }
                return best;
            }
        }

        private static readonly Comparison<WingPilot> ByXp = CompareByXp;

        public static void FreePilots(List<WingPilot> into)
        {
            into.Clear();
            for (int i = 0; i < roster.Count; i++)
                if (IsFree(roster[i])) into.Add(roster[i]);
            into.Sort(ByXp);
        }

        public static bool ContainsCallsign(string callsign) => FindByCallsign(callsign) != null;

        public static WingPilot FindByCallsign(string callsign)
        {
            if (string.IsNullOrWhiteSpace(callsign)) return null;
            for (int i = 0; i < roster.Count; i++)
            {
                if (string.Equals(roster[i]?.Callsign, callsign, StringComparison.OrdinalIgnoreCase))
                    return roster[i];
            }
            return null;
        }

        public static bool IsSelectable(WingPilot pilot) =>
            pilot != null && !pilot.Lost && pilot.RecoveryStatus == PilotRecoveryStatus.None && roster.Contains(pilot);

        public static bool IsFlying(WingPilot pilot) =>
            pilot != null && assigned.ContainsValue(pilot);

        public static bool IsReserved(WingPilot pilot) =>
            pilot != null && reserved.Contains(pilot);

        public static bool IsFree(WingPilot pilot) =>
            IsSelectable(pilot) && !IsFlying(pilot) && !IsReserved(pilot);

        public static void Select(WingPilot pilot)
        {
            if (!IsSelectable(pilot)) return;
            selectedPilot = pilot;
            Version++;
        }

        public static void AdvanceSelected(WingPilot from = null)
        {
            List<WingPilot> selectable = SelectablePilots();
            if (selectable.Count == 0)
            {
                selectedPilot = null;
                Version++;
                return;
            }

            WingPilot reference = from ?? selectedPilot;
            int startIndex = reference != null ? selectable.IndexOf(reference) : -1;
            int nextIndex = PilotSelectionPolicy.NextIndex(startIndex, selectable.Count, i => IsFree(selectable[i]));
            selectedPilot = nextIndex >= 0 && nextIndex < selectable.Count ? selectable[nextIndex] : null;
            Version++;
        }

        public static WingPilot ReserveForRequisition()
        {
            WingPilot pick = Upcoming ?? Create();
            if (pick != null)
            {
                reserved.Add(pick);
                AdvanceSelected(pick);
            }
            Version++;
            return pick;
        }

        public static void ReleaseReservation(WingPilot pilot, bool restoreSelection = false)
        {
            if (pilot == null) return;
            reserved.Remove(pilot);
            if (restoreSelection && !IsFlying(pilot) && IsSelectable(pilot))
            {
                selectedPilot = pilot;
            }
            Version++;
        }

        public static void Reset()
        {
            WingSearchAndRescue.Reset();
            WingSurvivalPerks.Reset();
            PilotPortrait.Reset();
            reserved.Clear();
            assigned.Clear();
            losses.Clear();
            roster.Clear();

            selectedPilot = null;
            Version++;
        }

        internal static bool AnyAssigned => assigned.Count > 0;

        public static WingPilot Of(Aircraft aircraft)
        {
            if (aircraft == null) return null;
            return assigned.TryGetValue(aircraft.persistentID, out WingPilot pilot) ? pilot : null;
        }

        public static WingPilot Of(WingMember member) =>
            member != null ? Of(member.Aircraft) : null;

        internal static WingPilot Of(PersistentID id) =>
            assigned.TryGetValue(id, out WingPilot pilot) ? pilot : null;

        public static WingPilot Assign(Aircraft aircraft, WingPilot preferred = null)
        {
            if (aircraft == null) return null;

            PersistentID id = aircraft.persistentID;
            int faction = PortraitFactions.Of(aircraft.NetworkHQ);
            if (assigned.TryGetValue(id, out WingPilot existing))
            {
                RememberPortraitFaction(existing, faction);
                return existing;
            }

            WingPilot pilot = (IsSelectable(preferred) && !IsFlying(preferred))
                ? preferred
                : Upcoming ?? Create();

            reserved.Remove(pilot);
            assigned[id] = pilot;
            losses.Remove(id);
            RememberPortraitFaction(pilot, faction);
            pilot.LastAircraft = aircraft.definition != null ? aircraft.definition.unitName : aircraft.unitName;
            pilot.LossCause = null;
            pilot.KilledBy = null;

            if (selectedPilot == pilot || !IsFree(selectedPilot))
            {
                AdvanceSelected(pilot);
            }
            Version++;
            return pilot;
        }

        private static void RememberPortraitFaction(WingPilot pilot, int faction)
        {
            if (pilot.PortraitFaction == faction) return;
            pilot.PortraitFaction = faction;
            LookVersion++;
        }

        internal static void Retire(PersistentID id, bool survived)
        {
            if (!assigned.TryGetValue(id, out WingPilot pilot)) return;
            assigned.Remove(id);
            Version++;

            if (survived)
            {
                WingSearchAndRescue.Forget(id);
                return;
            }

            if (WingSearchAndRescue.MarkDowned(id, pilot))
            {
                reserved.Remove(pilot);
                if (selectedPilot == pilot) AdvanceSelected(pilot);
                return;
            }

            pilot.Lost = true;
            losses[id] = pilot;
            if (selectedPilot == pilot)
            {
                AdvanceSelected(pilot);
            }
            WingToast.Show(
                pilot.Callsign + " (" + pilot.Name + ") was lost - " + RankName(pilot.Rank) +
                ", " + pilot.Kills + " kill(s)");
            WingLog.Logger.LogWarning(
                "[Pilot] " + pilot.Callsign + " lost after " + pilot.Sorties + " sortie(s), " +
                pilot.Xp + " XP; aircraft=" + pilot.LastAircraft +
                "; cause=" + (pilot.LossCause ?? "unknown") +
                "; killer=" + (pilot.KilledBy ?? "unknown"));
        }

        internal static void RecordKiller(PersistentID killedID, PersistentID killerID)
        {
            if (!assigned.TryGetValue(killedID, out WingPilot pilot) &&
                !losses.TryGetValue(killedID, out pilot)) return;
            if (!UnitRegistry.TryGetPersistentUnit(killerID, out var killer)) return;
            pilot.KilledBy = killer.definition != null ? killer.definition.unitName : killer.unitName;
            Version++;
        }

        public const int MaxRoster = 48;

        public static WingPilot RecruitManual()
        {
            if (roster.Count >= MaxRoster)
            {
                WingToast.Show("The squadron keeps " + MaxRoster + " pilots at most.");
                return null;
            }
            WingPilot pilot = Create();
            if (pilot != null && selectedPilot == null) selectedPilot = pilot;
            return pilot;
        }

        public static void StartMission(IReadOnlyList<CustomPilotRecord> saved)
        {
            Reset();
            if (saved == null) return;
            for (int i = 0; i < saved.Count; i++) Enlist(saved[i]);
        }

        public static WingPilot Enlist(CustomPilotRecord record)
        {
            if (record == null || string.IsNullOrWhiteSpace(record.Callsign) || ContainsCallsign(record.Callsign)) return null;
            var pilot = new WingPilot
            {
                Name = record.Name,
                Callsign = record.Callsign,
                DialogueTag = record.ResolvedDialogueTag,
                Persona = record.Persona,
                Background = record.Background,
            };
            if (record.HasCustomPortrait) pilot.PortraitSelection = record.Selection;
            roster.Add(pilot);
            if (selectedPilot == null) selectedPilot = pilot;
            Version++;
            return pilot;
        }

        public static bool UpdateIdentity(WingPilot live, CustomPilotRecord record)
        {
            if (live == null || record == null || string.IsNullOrWhiteSpace(record.Callsign)) return false;
            WingPilot other = FindByCallsign(record.Callsign);
            if (other != null && !ReferenceEquals(other, live)) return false;
            live.Callsign = record.Callsign;
            ApplyIdentity(live, record);
            return true;
        }

        public static Func<string, bool> SavedTaken { get; set; }

        public static void ApplyIdentity(WingPilot live, CustomPilotRecord record)
        {
            if (live == null || record == null) return;
            live.Name = record.Name;
            live.Persona = record.Persona;
            live.DialogueTag = record.ResolvedDialogueTag;
            live.Background = record.Background;
            if (record.HasCustomPortrait) live.PortraitSelection = record.Selection;
            Version++;
            LookVersion++;
        }

        public static bool RemoveFromSquadron(WingPilot pilot)
        {
            if (!IsFree(pilot)) return false;
            bool removed = roster.Remove(pilot);
            if (selectedPilot == pilot) AdvanceSelected(null);
            Version++;
            return removed;
        }

        private static WingPilot Create()
        {
            WingPilot pilot = null;
            try
            {
                pilot = DefaultProvider();
            }
            catch (Exception e)
            {
                WingLog.Logger.LogWarning("[Pilot] pilot provider failed: " + e.Message);
            }

            pilot = pilot ?? DefaultProvider();
            if (pilot != null)
            {
                roster.Add(pilot);
                GrantPerks(pilot);
                Version++;
            }
            return pilot;
        }

        public static void Award(Aircraft aircraft, int xp, string reason)
        {
            if (xp <= 0 || !WingSettings.Instance.PilotProgression.Value) return;

            WingPilot pilot = Of(aircraft);
            if (pilot == null) return;

            WingRank before = pilot.Rank;
            xp = PilotPerks.Experience(xp, WingSurvivalPerks.Has(aircraft, PilotPerk.FastLearner));
            pilot.Xp = PilotPerks.AddXp(pilot.Xp, xp);
            Version++;

            if (WingSettings.Instance.VerboseLogging.Value)
                WingLog.Verbose(
                    "[Pilot] " + pilot.Callsign + " +" + xp + " XP (" + reason + ")");

            if (pilot.Rank == before) return;

            int previousPerks = pilot.Perks.Count;
            GrantPerks(pilot);
            string gained = "";
            for (int i = previousPerks; i < pilot.Perks.Count; i++)
                gained += (i == previousPerks ? " — " : ", ") + PilotPerks.Name(pilot.Perks[i]);
            WingToast.Show(
                pilot.Callsign + " promoted to " + RankName(pilot.Rank) + gained);
        }

        private static void GrantPerks(WingPilot pilot) =>
            PilotPerks.GrantThroughRank(pilot.Perks, pilot.Rank, n => Random.Range(0, n));

        internal static void SettleRescue(PersistentID id, WingPilot pilot, PilotRecoveryStatus status,
                                          bool killed, string message)
        {
            if (pilot == null || pilot.Lost) return;
            assigned.Remove(id);
            reserved.Remove(pilot);
            pilot.RecoveryStatus = status;
            pilot.Lost = killed;
            if (IsSelectable(pilot))
            {
                pilot.LossCause = null;
                pilot.KilledBy = null;
                if (selectedPilot == null) selectedPilot = pilot;
            }
            else if (selectedPilot == pilot) AdvanceSelected(pilot);
            if (killed) losses[id] = pilot;
            Version++;
            WingToast.Show(pilot.Callsign + " — " + message);
        }

        public static event System.Action<Aircraft, uint, string> Killed;

        public static void NoteKill(Aircraft aircraft, uint victimId, string victimType, bool award)
        {
            WingPilot pilot = Of(aircraft);
            if (pilot == null) return;
            if (award)
            {
                pilot.Kills++;
                Version++;
                Award(aircraft, WingTuning.XpPerKill, "kill");
            }
            WingLog.Verbose($"[Pilot] {pilot.Callsign}: splash {victimType}");
            Killed?.Invoke(aircraft, victimId, victimType);
        }

        public static void NoteSortie(Aircraft aircraft)
        {
            WingPilot pilot = Of(aircraft);
            if (pilot == null) return;

            pilot.Sorties++;
            Version++;
            Award(aircraft, WingTuning.XpPerSortie, "sortie");
        }

        public static WingRank RankFor(int xp) => PilotPerks.RankFor(xp);

        public static string RankName(WingRank rank) => PilotPerks.RankName(rank);

        public static List<WingPilot> SelectablePilots()
        {
            var list = new List<WingPilot>();
            for (int i = 0; i < roster.Count; i++)
            {
                if (IsSelectable(roster[i])) list.Add(roster[i]);
            }
            list.Sort(CompareByXp);
            return list;
        }

        private static int CompareByXp(WingPilot a, WingPilot b)
        {
            int byXp = b.Xp.CompareTo(a.Xp);
            return byXp != 0 ? byXp : roster.IndexOf(a).CompareTo(roster.IndexOf(b));
        }

        private static WingPilot DefaultProvider()
        {
            string callsign = PilotIdentity.Callsign(n => Random.Range(0, n), c => ContainsCallsign(c) || (SavedTaken != null && SavedTaken(c)));
            var persona = (ChatterPersona)Random.Range(0, ChatterPersonas.Count);
            return new WingPilot
            {
                Name = PilotIdentity.Name(n => Random.Range(0, n)),
                Callsign = callsign,
                DialogueTag = callsign,
                Persona = persona,
                Background = PilotIdentity.Background(n => Random.Range(0, n), persona),
            };
        }
    }
}
