using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Cysharp.Text;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Random = UnityEngine.Random;
using BoscaliSummer.Core.Ai.Chatter;
using BoscaliSummer.Core.Ai.Tactical;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Storage;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Wing.Domain;
using BoscaliSummer.Features.Wing.Presentation;
using BoscaliSummer.Core.Effects;

namespace BoscaliSummer.Features.Wing.Runtime;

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

/// <summary>
/// The mission's squadron of AI pilots on the host: who is free, reserved, flying or lost, which pilot gets the next
/// aircraft, and their XP, kills, ranks and promotions.
/// </summary>
internal static class WingPilotRoster
{
    private static readonly HashSet<WingPilot> reserved = new HashSet<WingPilot>();
    private static readonly Dictionary<PersistentID, WingPilot> assigned = new Dictionary<PersistentID, WingPilot>();
    private static readonly Dictionary<PersistentID, WingPilot> losses = new Dictionary<PersistentID, WingPilot>();
    private static readonly List<WingPilot> roster = new List<WingPilot>();
    private static WingPilot selectedPilot;
    private static readonly Comparison<WingPilot> ByXp = CompareByXp;

    public const int MaxRoster = 48;
    public static int Version { get; private set; }
    public static int LookVersion { get; private set; }
    internal static bool AnyAssigned => assigned.Count > 0;
    public static Func<string, bool> SavedTaken { get; set; }
    /// <summary>Callsigns the players fly under; wingmen never take one.</summary>
    public static Func<string, bool> PlayerTaken { get; set; }
    public static event Action<Aircraft, uint, string> Killed;

    internal static void Touch() => Version++;

    public static void Roster(List<WingPilot> into)
    {
        into.Clear();
        into.AddRange(roster);
    }

    public static WingPilot Upcoming
    {
        get
        {
            int selectedIndex = selectedPilot != null ? roster.IndexOf(selectedPilot) : -1;
            int idx = PilotCareerRules.PickUpcomingIndex(selectedIndex, roster.Count, i => IsFree(roster[i]), i => roster[i].Xp);
            return idx >= 0 ? roster[idx] : null;
        }
    }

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
            if (string.Equals(roster[i]?.Callsign, callsign, StringComparison.OrdinalIgnoreCase)) return roster[i];
        return null;
    }

    public static bool IsSelectable(WingPilot pilot) =>
        pilot != null && !pilot.Lost && pilot.RecoveryStatus == PilotRecoveryStatus.None && roster.Contains(pilot);

    public static bool IsFlying(WingPilot pilot) => pilot != null && assigned.ContainsValue(pilot);
    public static bool IsReserved(WingPilot pilot) => pilot != null && reserved.Contains(pilot);
    public static bool IsFree(WingPilot pilot) => IsSelectable(pilot) && !IsFlying(pilot) && !IsReserved(pilot);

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
        if (restoreSelection && !IsFlying(pilot) && IsSelectable(pilot)) selectedPilot = pilot;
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

    public static WingPilot Of(Aircraft aircraft) =>
        aircraft == null ? null : assigned.TryGetValue(aircraft.persistentID, out WingPilot pilot) ? pilot : null;

    public static WingPilot Of(WingMember member) => member != null ? Of(member.Aircraft) : null;
    internal static WingPilot Of(PersistentID id) => assigned.TryGetValue(id, out WingPilot pilot) ? pilot : null;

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
        WingPilot pilot = (IsSelectable(preferred) && !IsFlying(preferred)) ? preferred : Upcoming ?? Create();
        reserved.Remove(pilot);
        assigned[id] = pilot;
        losses.Remove(id);
        RememberPortraitFaction(pilot, faction);
        pilot.LastAircraft = aircraft.definition != null ? aircraft.definition.unitName : aircraft.unitName;
        pilot.LossCause = null;
        pilot.KilledBy = null;
        if (selectedPilot == pilot || !IsFree(selectedPilot)) AdvanceSelected(pilot);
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
        if (survived) { WingSearchAndRescue.Forget(id); return; }
        if (WingSearchAndRescue.MarkDowned(id, pilot))
        {
            reserved.Remove(pilot);
            if (selectedPilot == pilot) AdvanceSelected(pilot);
            return;
        }
        pilot.Lost = true;
        losses[id] = pilot;
        if (selectedPilot == pilot) AdvanceSelected(pilot);
        WingToast.Show(PilotCareerRules.LossToast(pilot.Callsign, pilot.Name, pilot.Rank, pilot.Kills));
        WingLog.Logger?.LogWarning(PilotCareerRules.LossLog(
            pilot.Callsign, pilot.Sorties, pilot.Xp, pilot.LastAircraft, pilot.LossCause, pilot.KilledBy));
    }

    internal static void RecordKiller(PersistentID killedID, PersistentID killerID)
    {
        if (!assigned.TryGetValue(killedID, out WingPilot pilot) && !losses.TryGetValue(killedID, out pilot)) return;
        if (!UnitRegistry.TryGetPersistentUnit(killerID, out PersistentUnit killer)) return;
        pilot.KilledBy = killer.definition != null ? killer.definition.unitName : killer.unitName;
        Version++;
    }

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
        // The pilot the player flies (or picked to fly) is not also a wingman.
        if (record == null || string.IsNullOrWhiteSpace(record.Callsign) || ContainsCallsign(record.Callsign) ||
            WingSavedPilots.IsMe(record.Callsign) || (PlayerTaken != null && PlayerTaken(record.Callsign))) return null;
        var pilot = new WingPilot
        {
            Name = record.Name, Callsign = record.Callsign, DialogueTag = record.ResolvedDialogueTag,
            Persona = record.Persona, Background = record.Background,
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
        try { pilot = DefaultProvider(); }
        catch (Exception e) { WingLog.Logger?.LogWarning("[Pilot] pilot provider failed: " + e.Message); }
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
        AwardOutcome outcome = PilotCareerRules.ApplyAward(
            pilot.Xp, pilot.Perks, xp, WingSurvivalPerks.Has(aircraft, PilotPerk.FastLearner),
            n => Random.Range(0, n), out int nextXp);
        pilot.Xp = nextXp;
        Version++;
        if (WingSettings.Instance.VerboseLogging.Value)
            WingLog.Verbose("[Pilot] " + pilot.Callsign + " +" + outcome.AppliedXp + " XP (" + reason + ")");
        if (!outcome.Promoted) return;
        WingToast.Show(pilot.Callsign + " promoted to " + RankName(outcome.NewRank) + outcome.GainedSummary);
    }

    private static void GrantPerks(WingPilot pilot) =>
        PilotPerks.GrantThroughRank(pilot.Perks, pilot.Rank, n => Random.Range(0, n));

    internal static void SettleRescue(PersistentID id, WingPilot pilot, PilotRecoveryStatus status, bool killed, string message)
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
        WingToast.Show(pilot.Callsign + " " + message);
    }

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
        for (int i = 0; i < roster.Count; i++) if (IsSelectable(roster[i])) list.Add(roster[i]);
        list.Sort(CompareByXp);
        return list;
    }

    private static int CompareByXp(WingPilot a, WingPilot b) =>
        PilotCareerRules.CompareByXp(a.Xp, roster.IndexOf(a), b.Xp, roster.IndexOf(b));

    private static WingPilot DefaultProvider()
    {
        string callsign = PilotIdentity.Callsign(n => Random.Range(0, n),
            c => ContainsCallsign(c) || (SavedTaken != null && SavedTaken(c)) || (PlayerTaken != null && PlayerTaken(c)));
        var persona = (ChatterPersona)Random.Range(0, ChatterPersonas.Count);
        return new WingPilot
        {
            Name = PilotIdentity.Name(n => Random.Range(0, n)),
            Callsign = callsign, DialogueTag = callsign, Persona = persona,
            Background = PilotIdentity.Background(n => Random.Range(0, n), persona),
        };
    }
}

/// <summary>
/// The player's saved pilots on disk: load, save, rename, import, export and portraits, which one the player flies, and
/// career sorties, kills and XP for both the player and wingmen.
/// </summary>
internal static class WingSavedPilots
{
    public const string UserFile = "pilots.user.json", ExportFile = "exported_pilots.json";
    private static SavedPilotStore store;
    private static bool tallied, locked;
    public static string Problem { get; private set; }
    public static string FilePath => Path.Combine(WingSettings.RecordsRoot, UserFile);
    public static string Folder => Path.Combine(WingSettings.RecordsRoot, "Pilots");
    public static SavedPilotStore Store => store ?? Load();
    public static BepInEx.Configuration.ConfigEntry<string> Me;

    public static SavedPilotStore Load()
    {
        var problems = new List<string>();
        string json = null;
        bool unreadable = false;
        try { if (File.Exists(FilePath)) json = File.ReadAllText(FilePath); }
        catch (Exception e) { problems.Add(e.Message); unreadable = true; }
        store = SavedPilotStore.FromJson(json, problems);
        locked = false;
        Problem = null;
        if (unreadable || problems.Count > 0)
        {
            bool partial = !unreadable && !SavedPilotStore.Unreadable(json);
            string kept = FilePath + ".bad";
            try
            {
                File.Copy(FilePath, kept, overwrite: true);
                Problem = Path.GetFileName(FilePath) + (partial ? " loaded with problems. The original is kept as " + Path.GetFileName(kept)
                    : " could not be read. Kept as " + Path.GetFileName(kept) + ". SAVE starts a new file");
            }
            catch (Exception e)
            {
                locked = true;
                Problem = Path.GetFileName(FilePath) + (partial ? " loaded with problems and could not be kept aside" : " could not be read or kept aside")
                    + ". Saving is off until it is fixed";
                problems.Add(e.Message);
            }
            WingLog.Logger?.LogWarning("[Pilots] " + Problem);
        }
        foreach (string p in problems) WingLog.Logger?.LogWarning("[Pilots] " + Path.GetFileName(FilePath) + ": " + p);
        WingPilotRoster.SavedTaken = c => store != null && store.Find(c) != null;
        tallied = false;
        return store;
    }

    public static bool IsSaved(string callsign) => Store.Find(callsign) != null;

    public static bool Save(CustomPilotRecord draft, string original, WingPilot live, out string why)
    {
        // The pilot you are flying, if this edits their record: the war pilot keeps their old identity until the next war.
        SquadManager squad = SquadRuntime.Active;
        PilotView war = squad != null ? squad.Pilot : default;
        bool flown = original != null && Flying(war) is CustomPilotRecord mine && string.Equals(mine.Callsign, original, StringComparison.OrdinalIgnoreCase);
        SavedPilotStore s = Store;
        string backup = s.ToJson();
        string target = draft != null ? PilotText.Callsign(draft.Callsign) : null;
        if (draft != null && !draft.HasCustomPortrait)
        {
            int faction = live != null && live.PortraitFaction >= 0 ? live.PortraitFaction : PortraitFactions.Local;
            draft = draft.Clone();
            draft.ApplySelection(PilotStudio.Frozen(draft.Name, draft.Callsign, null, faction));
        }
        if (!s.Save(draft, original, c => LiveUnsaved(c, live), out why)) return false;
        if (!Write())
        {
            store = SavedPilotStore.FromJson(backup, null);
            why = StudioWords.SaveFailed;
            return false;
        }
        CustomPilotRecord saved = s.Find(target);
        if (live != null && saved != null) WingPilotRoster.UpdateIdentity(live, saved);
        if (original != null && target != null && !string.Equals(original, target, StringComparison.OrdinalIgnoreCase))
        {
            MovePortrait(original, target);
            if (IsMe(original)) SetMe(target);
        }
        if (flown && saved != null) renamed = (war.Name, war.Callsign, saved.Callsign);
        WingPilotRoster.Touch();
        return true;
    }

    /// <summary>The saved pilot this machine's player picked to fly, or null for a new random pilot every war.</summary>
    public static CustomPilotRecord Picked() =>
        Me == null || string.IsNullOrWhiteSpace(Me.Value) ? null : Store.Find(Me.Value);

    /// <summary>The saved record of the pilot shown as <paramref name="flown"/>, or null for an unsaved (random) one.</summary>
    public static CustomPilotRecord Flying(PilotView flown)
    {
        if (renamed.Record != null && flown.Name == renamed.Name && flown.Callsign == renamed.Callsign &&
            Store.Find(renamed.Record) is CustomPilotRecord linked) return linked;
        return PlayerPilot.Find(Store.Records, flown.Name, flown.Callsign);
    }

    // The war pilot's identity and the record they are saved under, after an edit in the studio renamed it.
    private static (string Name, string Callsign, string Record) renamed;

    /// <summary>Saves the pilot the player flies (if not saved yet) and puts them up to fly next. A callsign another saved
    /// pilot has gets a number.</summary>
    public static bool Keep(PilotView flown, out string callsign, out string why)
    {
        why = null;
        CustomPilotRecord record = Flying(flown);
        if (record == null)
        {
            record = PlayerPilot.Accept(flown.Name, flown.Callsign, flown.Persona, flown.Background);
            if (record == null) { callsign = string.Empty; why = "No pilot to save yet."; return false; }
            // The face on the card stays, even when the callsign below has to take a number.
            record.ApplySelection(PilotStudio.Frozen(record.Name, record.Callsign, null, PortraitFactions.Local));
            record.Callsign = PlayerPilot.Free(record.Callsign, c => Store.Find(c) != null);
            if (!Save(record, null, null, out why)) { callsign = record.Callsign; return false; }
        }
        callsign = record.Callsign;
        SetMe(callsign);
        return true;
    }

    /// <summary>Adds the player's own flying to the saved pilot they fly. False when they fly no saved pilot or nothing
    /// could be written.</summary>
    public static bool Credit(PilotView flown, int war, int sorties, int kills, int xp)
    {
        CustomPilotRecord record = Flying(flown);
        if (record == null) return false;
        SavedPilotStore s = Store;
        string backup = s.ToJson();
        if (!s.Credit(record.Callsign, war, sorties, kills, xp)) return false;
        if (Write()) { WingPilotRoster.Touch(); return true; }
        store = SavedPilotStore.FromJson(backup, null);
        return false;
    }

    public static bool Delete(string callsign, out string why)
    {
        why = null;
        SavedPilotStore s = Store;
        string backup = s.ToJson();
        if (!s.Remove(callsign)) { why = callsign + " is not a saved pilot."; return false; }
        if (Write())
        {
            if (IsMe(callsign)) SetMe(string.Empty);
            WingPilotRoster.Touch();
            return true;
        }
        store = SavedPilotStore.FromJson(backup, null);
        why = StudioWords.SaveFailed;
        return false;
    }

    public static void Import(out int added, out int skipped, out int files)
    {
        List<CustomPilotRecord> incoming = LoadFolder(Folder, out files);
        SavedPilotStore s = Store;
        string backup = s.ToJson();
        s.Import(incoming, c => LiveUnsaved(c, null), out added, out skipped);
        if (added > 0 && !Write())
        {
            store = SavedPilotStore.FromJson(backup, null);
            skipped += added;
            added = 0;
        }
        if (added > 0) WingPilotRoster.Touch();
    }

    public static bool Export(out int pilots)
    {
        pilots = Store.Records.Count;
        bool ok = AtomicFile.WriteAllText(Path.Combine(Folder, ExportFile), CustomPilotCodec.Encode(Store.Records), out string error);
        if (!ok) WingLog.Logger?.LogWarning("[Pilots] could not export: " + error);
        return ok;
    }

    public static void Tally()
    {
        if (tallied || store == null) return;
        tallied = true;
        var roster = new List<WingPilot>();
        WingPilotRoster.Roster(roster);
        var lines = new List<MissionLine>(roster.Count);
        foreach (WingPilot p in roster) lines.Add(MissionLine.Of(p.Callsign, p.LastAircraft != null, p.Sorties, p.Kills, p.Xp));
        if (store.Tally(lines) && Write()) WingLog.Verbose("[Pilots] service records written");
    }

    private static List<CustomPilotRecord> LoadFolder(string dir, out int files)
    {
        var pilots = new List<CustomPilotRecord>();
        files = 0;
        try
        {
            if (!Directory.Exists(dir)) return pilots;
            foreach (string file in Directory.GetFiles(dir, "*.json", SearchOption.TopDirectoryOnly))
            {
                try { pilots.AddRange(CustomPilotCodec.Decode(File.ReadAllText(file)).Pilots); files++; }
                catch (Exception e) { WingLog.Logger?.LogWarning("[Pilots] could not read " + Path.GetFileName(file) + ": " + e.Message); }
            }
        }
        catch (Exception e) { WingLog.Logger?.LogWarning("[Pilots] could not list " + dir + ": " + e.Message); }
        return pilots;
    }

    public static void OpenFolder()
    {
        try
        {
            Directory.CreateDirectory(Folder);
            Process.Start(new ProcessStartInfo { FileName = Folder, UseShellExecute = true });
            WingToast.Show("Opened the Pilots folder");
        }
        catch (Exception e)
        {
            WingLog.Logger?.LogWarning("[Pilots] could not open the folder: " + e.Message);
            WingToast.Show("Pilots folder: " + Folder);
        }
    }

    public static void Reset()
    {
        store = null;
        Problem = null;
        tallied = false;
        locked = false;
        Me = null;
        WingPilotRoster.SavedTaken = null;
    }

    public static bool IsMe(string callsign) =>
        Me != null && !string.IsNullOrEmpty(callsign) && string.Equals(Me.Value, callsign, StringComparison.OrdinalIgnoreCase);

    public static void SetMe(string callsign) { if (Me != null) Me.Value = callsign ?? ""; }
    public static string PortraitFolder => Path.Combine(Folder, "Portraits");
    public static string PortraitPath(string callsign) => Path.Combine(PortraitFolder, PilotText.Callsign(callsign) + ".png");

    public static bool HasPortraitFile(string callsign)
    {
        try { return !string.IsNullOrEmpty(callsign) && File.Exists(PortraitPath(callsign)); }
        catch (Exception e) { ModLog.WarnOnce("WingSavedPilots.HasPortraitFile", e); return false; }
    }

    public static bool LoadPortrait(string callsign, string source, out string why)
    {
        why = null;
        try
        {
            var info = new FileInfo(source);
            if (!info.Exists || info.Length > 32L * 1024 * 1024) { why = "Pick a PNG or JPG under 32 MB."; return false; }
            byte[] png = PilotPortrait.ToPortraitPng(File.ReadAllBytes(source));
            if (png == null) { why = Path.GetFileName(source) + " is not a PNG or JPG image."; return false; }
            Directory.CreateDirectory(PortraitFolder);
            File.WriteAllBytes(PortraitPath(callsign), png);
            PilotPortrait.Recheck(callsign);
            return true;
        }
        catch (Exception e) { why = "Could not read " + Path.GetFileName(source) + ": " + e.Message; return false; }
    }

    public static bool SavePortrait(string callsign, PortraitSelection look, string target, out string why)
    {
        why = null;
        try
        {
            byte[] png = HasPortraitFile(callsign) ? File.ReadAllBytes(PortraitPath(callsign)) : PilotPortrait.SelectionPng(look);
            if (png == null) { why = "The portrait could not be drawn."; return false; }
            File.WriteAllBytes(target, png);
            return true;
        }
        catch (Exception e) { why = "Could not write " + Path.GetFileName(target) + ": " + e.Message; return false; }
    }

    public static bool ClearPortrait(string callsign)
    {
        try
        {
            string path = PortraitPath(callsign);
            if (!File.Exists(path)) return false;
            string old = path + ".old";
            if (File.Exists(old)) File.Delete(old);
            File.Move(path, old);
            PilotPortrait.Recheck(callsign);
            return true;
        }
        catch (Exception e)
        {
            WingLog.Logger?.LogWarning("[Pilots] could not clear the portrait of " + callsign + ": " + e.Message);
            return false;
        }
    }

    private static void MovePortrait(string from, string to)
    {
        try
        {
            string a = PortraitPath(from), b = PortraitPath(to);
            if (!File.Exists(a) || File.Exists(b)) return;
            File.Move(a, b);
            PilotPortrait.Recheck(from);
            PilotPortrait.Recheck(to);
        }
        catch (Exception e) { WingLog.Logger?.LogWarning("[Pilots] could not carry the portrait of " + from + " to " + to + ": " + e.Message); }
    }

    private static bool LiveUnsaved(string callsign, WingPilot self)
    {
        WingPilot p = WingPilotRoster.FindByCallsign(callsign);
        return p != null && !ReferenceEquals(p, self) && (store == null || store.Find(callsign) == null);
    }

    private static bool Write()
    {
        if (locked) { WingLog.Logger?.LogWarning("[Pilots] not writing " + Path.GetFileName(FilePath) + ": " + Problem); return false; }
        bool ok = AtomicFile.WriteAllText(FilePath, Store.ToJson(), out string error);
        if (!ok) WingLog.Logger?.LogWarning("[Pilots] could not write " + Path.GetFileName(FilePath) + ": " + error);
        else Problem = null;
        return ok;
    }
}

/// <summary>
/// Tracks the host's wing pilots after they eject: downed, missing, captured, rescued or killed; pays the rescue bounty and
/// runs the paid LOCAL SAR recovery.
/// </summary>
internal static class WingSearchAndRescue
{
    public const float LocalRecoveryDuration = 300f;

    private sealed class Survivor
    {
        public WingPilot Pilot;
        public float Value;
        public PilotDismounted Native;
        public Aircraft PendingAircraft;
        public float PendingUntil;
        public bool EscapeRolled, EscapeCompleting;
        public float EscapeAt = float.PositiveInfinity;
        public bool LocalRecoveryCompleting;
        public float LocalRecoveryAt = float.PositiveInfinity;
    }

    private static readonly Dictionary<PersistentID, Survivor> survivors = new Dictionary<PersistentID, Survivor>();
    private static readonly List<PersistentID> tickIds = new List<PersistentID>();
    private static float nextTick;

    public static void Reset() { survivors.Clear(); nextTick = 0f; }
    public static void Forget(PersistentID id) => survivors.Remove(id);

    internal static WingPilot PilotOf(PilotDismounted native) =>
        native != null && native.pilotNumber.IsPrimary &&
        survivors.TryGetValue(native.parentUnit, out Survivor survivor) && survivor.Native == native ? survivor.Pilot : null;

    internal static void CollectDowned(List<Unit> into)
    {
        foreach (Survivor survivor in survivors.Values)
            if (survivor.Native != null && !survivor.Native.disabled && survivor.Pilot.RecoveryStatus == PilotRecoveryStatus.Downed)
                into.Add(survivor.Native);
    }

    internal static void Track(PilotDismounted native)
    {
        if (native == null || !native.IsServer || !native.pilotNumber.IsPrimary) return;
        if (survivors.TryGetValue(native.parentUnit, out Survivor pending))
        {
            if (pending.Native != null || pending.Pilot.Lost) return;
            pending.Native = native;
            pending.PendingAircraft = null;
            pending.Pilot.RecoveryStatus = PilotRecoveryStatus.Downed;
            WingPilotRoster.Touch();
            WingToast.Show(pending.Pilot.Callsign + " ejected alive. SAR needed");
            return;
        }
        WingPilot pilot = WingPilotRoster.Of(native.parentUnit);
        if (pilot == null || pilot.Lost || survivors.ContainsKey(native.parentUnit)) return;
        survivors.Add(native.parentUnit, new Survivor { Pilot = pilot, Native = native, Value = ValueOf(native.parentUnit) });
        WingPilotRoster.Touch();
    }

    private static float ValueOf(PersistentID id) =>
        UnitRegistry.TryGetUnit(id, out Unit u) && u is Aircraft a && a.definition != null ? a.definition.value : 0f;

    internal static bool MarkDowned(PersistentID id, WingPilot pilot)
    {
        if (!survivors.TryGetValue(id, out Survivor survivor))
        {
            if (!UnitRegistry.TryGetUnit(id, out Unit unit) || !(unit is Aircraft aircraft) || !aircraft.IsServer) return false;
            Pilot seated = AircraftReadout.PrimaryPilot(aircraft);
            if (seated == null || seated.dead) return false;
            survivors.Add(id, new Survivor
            {
                Pilot = pilot, PendingAircraft = aircraft,
                Value = aircraft.definition != null ? aircraft.definition.value : 0f,
                PendingUntil = Time.timeSinceLevelLoad + 30f,
            });
            pilot.RecoveryStatus = PilotRecoveryStatus.Missing;
            WingToast.Show(pilot.Callsign + " unavailable. Checking ejection");
            return true;
        }
        if (survivor.Pilot != pilot || survivor.Native == null || survivor.Native.animationState == PilotDismounted.PilotState.dead) return false;
        pilot.RecoveryStatus = PilotRecoveryStatus.Downed;
        WingToast.Show(pilot.Callsign + " ejected alive. SAR needed");
        return true;
    }

    private static void Settle(PersistentID id, PilotRecoveryStatus status, bool killed, string message)
    {
        if (!survivors.TryGetValue(id, out Survivor survivor)) return;
        survivors.Remove(id);
        if (killed) survivor.Pilot.LossCause = "Killed after ejection";
        WingPilotRoster.SettleRescue(id, survivor.Pilot, status, killed, message);
    }

    private static void AwardRescueBounty(Survivor survivor)
    {
        float bounty = SarRules.Bounty(survivor.Value);
        if (bounty > 0f && GameManager.GetLocalPlayer(out Player player) && player != null)
        {
            player.AddAllocation(bounty);
            string call = !string.IsNullOrWhiteSpace(survivor.Pilot.Callsign) ? survivor.Pilot.Callsign : "Pilot";
            WingToast.Show("CSAR: " + call + " rescued · +" + Credits.Text(bounty) + " bounty");
        }
    }

    internal static void Observe(PilotDismounted native)
    {
        if (native == null || !native.IsServer || !native.pilotNumber.IsPrimary) return;
        if (native.animationState == PilotDismounted.PilotState.dead)
            Settle(native.parentUnit, PilotRecoveryStatus.None, true, "was KIA after ejection");
        else if (native.unitState == Unit.UnitState.Returned)
        {
            bool escaped = survivors.TryGetValue(native.parentUnit, out Survivor survivor) && survivor.EscapeCompleting;
            bool local = survivors.TryGetValue(native.parentUnit, out survivor) && survivor.LocalRecoveryCompleting;
            if (!escaped && !local && survivors.TryGetValue(native.parentUnit, out Survivor s))
                AwardRescueBounty(s);
            Settle(native.parentUnit, PilotRecoveryStatus.None, false, SarDecisionRules.RescueOutcomeMessage(escaped, local));
        }
    }

    internal static void Captured(PilotDismounted native, Unit captor)
    {
        if (ReferenceEquals(native, null) || !native.IsServer || captor == null || !native.pilotNumber.IsPrimary) return;
        if (native.animationState == PilotDismounted.PilotState.dead) return;
        bool friendly = native.NetworkHQ != null && captor.NetworkHQ == native.NetworkHQ;
        if (friendly && survivors.TryGetValue(native.parentUnit, out Survivor survivor)) AwardRescueBounty(survivor);
        Settle(native.parentUnit, friendly ? PilotRecoveryStatus.None : PilotRecoveryStatus.Captured,
            false, friendly ? "was rescued and returned to pilot pool" : "was captured and is unavailable");
    }

    public static void Tick()
    {
        if (survivors.Count == 0 || Time.timeSinceLevelLoad < nextTick) return;
        nextTick = Time.timeSinceLevelLoad + 0.5f;
        tickIds.Clear();
        tickIds.AddRange(survivors.Keys);
        foreach (PersistentID id in tickIds)
        {
            if (!survivors.TryGetValue(id, out Survivor survivor)) continue;
            PilotDismounted native = survivor.Native;
            if (native == null)
            {
                if (survivor.PendingAircraft != null)
                {
                    Pilot seated = AircraftReadout.PrimaryPilot(survivor.PendingAircraft);
                    if (seated != null && seated.dead) { Settle(id, PilotRecoveryStatus.None, true, "was KIA before ejection"); continue; }
                    if (Time.timeSinceLevelLoad < survivor.PendingUntil) continue;
                }
                if (Time.timeSinceLevelLoad >= survivor.LocalRecoveryAt)
                {
                    Settle(id, PilotRecoveryStatus.None, false, "was returned to pilot pool after the local search");
                    continue;
                }
                if (!float.IsPositiveInfinity(survivor.PendingUntil))
                {
                    survivor.PendingAircraft = null;
                    survivor.PendingUntil = float.PositiveInfinity;
                    WingPilotRoster.SettleRescue(id, survivor.Pilot, PilotRecoveryStatus.Missing, false,
                        "is MIA. Survivor signal lost, local SAR available");
                }
                continue;
            }
            if (!native.IsServer) continue;
            Observe(native);
            if (!survivors.ContainsKey(id) || native.disabled) continue;
            if (Time.timeSinceLevelLoad >= survivor.LocalRecoveryAt)
            {
                survivor.LocalRecoveryCompleting = true;
                native.NetworkunitState = Unit.UnitState.Returned;
                native.Networkdisabled = true;
                UnityEngine.Object.Destroy(native.gameObject);
                Settle(id, PilotRecoveryStatus.None, false, "was recovered locally and returned to pilot pool");
                continue;
            }
            bool landed = native.animationState == PilotDismounted.PilotState.landing &&
                native.radarAlt <= 3f && native.speed < 3f && !native.IsSlung();
            if (!landed) continue;
            if (!survivor.EscapeRolled)
            {
                survivor.EscapeRolled = true;
                SarDecisionRules.TryRollEscape(WingSurvivalPerks.HasOnWing(survivor.Pilot, PilotPerk.Commando),
                    Random.value, Time.timeSinceLevelLoad, out survivor.EscapeAt);
            }
            if (Time.timeSinceLevelLoad < survivor.EscapeAt || !WingSurvivalPerks.HasOnWing(survivor.Pilot, PilotPerk.Commando)) continue;
            survivor.EscapeCompleting = true;
            native.NetworkunitState = Unit.UnitState.Returned;
            native.Networkdisabled = true;
            UnityEngine.Object.Destroy(native.gameObject);
            Settle(id, PilotRecoveryStatus.None, false, "escaped independently and returned to pilot pool");
        }
    }

    public static float LocalRecoveryRemaining(WingPilot pilot)
    {
        foreach (Survivor survivor in survivors.Values)
            if (survivor.Pilot == pilot && !float.IsPositiveInfinity(survivor.LocalRecoveryAt))
                return Mathf.Max(0f, survivor.LocalRecoveryAt - Time.timeSinceLevelLoad);
        return -1f;
    }

    private static string FormatTime(float seconds) => SarDecisionRules.FormatCountdown(seconds);

    internal static PilotDismounted SurvivorOf(WingPilot pilot) => RecordOf(pilot)?.Native;

    private static Survivor RecordOf(WingPilot pilot)
    {
        if (pilot == null) return null;
        foreach (Survivor candidate in survivors.Values)
            if (candidate.Pilot == pilot) return candidate;
        return null;
    }

    public static float LocalCost(WingPilot pilot)
    {
        Survivor survivor = RecordOf(pilot);
        return survivor != null ? SarRules.LocalCost(survivor.Value, WingSettings.Instance.SandboxFreeCalls.Value) : -1f;
    }

    public static bool CanOrganizeLocalRecovery(WingPilot pilot, out string why)
    {
        Survivor survivor = RecordOf(pilot);
        PilotDismounted native = survivor?.Native;
        float cost = survivor != null ? SarRules.LocalCost(survivor.Value, WingSettings.Instance.SandboxFreeCalls.Value) : 0f;
        bool hasPlayer = GameManager.GetLocalPlayer(out Player player) && player != null;
        why = SarDecisionRules.LocalRecoveryRefusal(
            pilot == null || pilot.Lost,
            pilot != null ? pilot.RecoveryStatus : PilotRecoveryStatus.None,
            survivor != null,
            survivor != null && !float.IsPositiveInfinity(survivor.LocalRecoveryAt),
            survivor != null && survivor.PendingAircraft != null,
            native != null && (native.disabled || !native.IsServer || native.animationState == PilotDismounted.PilotState.dead),
            native != null,
            cost,
            hasPlayer,
            hasPlayer ? player.Allocation : 0f);
        return why == null;
    }

    public static bool OrganizeLocalRecovery(WingPilot pilot)
    {
        if (!CanOrganizeLocalRecovery(pilot, out string why))
        {
            if (pilot != null) WingToast.Show("LOCAL SAR · " + why);
            return false;
        }
        Survivor survivor = RecordOf(pilot);
        float cost = SarRules.LocalCost(survivor.Value, WingSettings.Instance.SandboxFreeCalls.Value);
        if (cost > 0f && GameManager.GetLocalPlayer(out Player player) && player != null) player.AddAllocation(-cost);
        survivor.LocalRecoveryAt = Time.timeSinceLevelLoad + LocalRecoveryDuration;
        WingPilotRoster.Touch();
        WingToast.Show("LOCAL SAR for " + pilot.Callsign + ": " + Credits.Price(cost) + " · back in " + FormatTime(LocalRecoveryDuration));
        return true;
    }
}

internal static class SarRules
{
    public const float Floor = 10f, Share = 0.5f;
    public static float LocalCost(float value, bool sandbox) => sandbox ? 0f : Bounty(value);
    public static float Bounty(float value) => (float)Math.Round(Math.Max(value, Floor) * Share, MidpointRounding.AwayFromZero);
}

/// <summary>
/// Applies pilot perks that keep someone alive, for wingmen, enemy aces and players with an OPS base: less pilot damage,
/// and missiles that miss through Ghost or notching.
/// </summary>
internal static class WingSurvivalPerks
{
    // Keyed by the pilot, or by the aircraft when a human flies it (they have no WingPilot), so each flyer rolls once per missile.
    private sealed class MissileRolls { public readonly Dictionary<object, Vector3> Offsets = new Dictionary<object, Vector3>(); }
    private static ConditionalWeakTable<Missile, MissileRolls> rolls = new ConditionalWeakTable<Missile, MissileRolls>();
    private static readonly Dictionary<Aircraft, WingPilot> aces = new Dictionary<Aircraft, WingPilot>();
    private static readonly List<Aircraft> staleAces = new List<Aircraft>(8);
    private static readonly PilotPerk[] acePerks = { PilotPerk.Toughness, PilotPerk.Countermeasures, PilotPerk.NotchExpert, PilotPerk.Ghost };

    internal static void RegisterAce(Aircraft aircraft, int tier)
    {
        if (aircraft == null || !aircraft.IsServer) return;
        if (aces.Count >= 16 && !aces.ContainsKey(aircraft))
        {
            staleAces.Clear();
            foreach (KeyValuePair<Aircraft, WingPilot> kv in aces)
                if (kv.Key == null || kv.Key.disabled) staleAces.Add(kv.Key);
            for (int i = 0; i < staleAces.Count; i++) aces.Remove(staleAces[i]);
            staleAces.Clear();
            if (aces.Count >= 16) return;
        }
        var pilot = new WingPilot();
        for (int i = 0; i < Math.Min(Math.Max(tier, 1), acePerks.Length); i++) pilot.Perks.Add(acePerks[i]);
        aces[aircraft] = pilot;
    }

    internal static void RemoveAce(Aircraft aircraft) { if (!ReferenceEquals(aircraft, null)) aces.Remove(aircraft); }
    internal static void ClearAces() => aces.Clear();

    internal static int AceAbilityMask(Aircraft aircraft)
    {
        if (aircraft == null || !aces.ContainsKey(aircraft)) return 0;
        int mask = 0;
        for (int i = 0; i < acePerks.Length; i++) if (Has(aircraft, acePerks[i])) mask |= 1 << i;
        return mask;
    }

    private static WingPilot PilotOf(Aircraft aircraft) =>
        (MissionProfile.AllowsModule("wing") ? WingPilotRoster.Of(aircraft) : null) ??
        (MissionProfile.AllowsModule("squad") && aircraft != null && aces.TryGetValue(aircraft, out WingPilot pilot) ? pilot : null);

    public static void Reset() { rolls = new ConditionalWeakTable<Missile, MissileRolls>(); ClearAces(); }

    public static bool Has(WingPilot pilot, PilotPerk perk) =>
        pilot != null && !pilot.Lost && PerksOn && pilot.Perks.Contains(perk);

    // Pilot and ace perks are the host's. A base perk also flies with a human, on every machine that runs their aircraft
    // or their flares: the host and the joined pilot must agree.
    public static bool Has(Aircraft aircraft, PilotPerk perk) =>
        aircraft != null && !aircraft.disabled &&
        ((aircraft.IsServer && aircraft.LocalSim && Has(PilotOf(aircraft), perk)) ||
         ((aircraft.Player != null || (aircraft.IsServer && aircraft.LocalSim)) && BaseGrants(OwnerOf(aircraft), perk)));

    /// <summary>The perk for a pilot of the local player's own wing: their own, or one the player's OPS base grants.</summary>
    public static bool HasOnWing(WingPilot pilot, PilotPerk perk) =>
        pilot != null && (Has(pilot, perk) || (!pilot.Lost && BaseGrants(LocalOwner(), perk)));

    /// <summary>
    /// A wing pilot's perks with the ones the player's OPS base grants (the SKILL path) added; the pilot's own list when
    /// the base grants none that apply.
    /// </summary>
    public static List<PilotPerk> WithBasePerks(List<PilotPerk> own)
    {
        if (!BaseBenefitState.AnyPerks || !PerksOn) return own;
        uint mask = BaseBenefitState.PerkMask(LocalOwner());
        if (mask == 0u) return own;
        var merged = new List<PilotPerk>(own);
        for (int i = 0; i < PilotPerks.Count; i++)
            if ((mask & (1u << i)) != 0u && !merged.Contains((PilotPerk)i)) merged.Add((PilotPerk)i);
        return merged;
    }

    // A base's perks follow the same switches as every pilot perk: a host that turned perks off turned the base's off too.
    private static bool PerksOn =>
        WingSettings.Instance != null && WingSettings.Instance.PilotProgression.Value && WingSettings.Instance.RankEffect.Value > 0f;

    private static bool BaseGrants(ulong owner, PilotPerk perk) =>
        BaseBenefitState.AnyPerks && PerksOn && BaseBenefitState.Has(owner, (BasePerk)perk);

    private static ulong LocalOwner() =>
        GameManager.GetLocalPlayer(out Player local) && local != null ? PlayerIdentity.Of(local) : PlayerIdentity.None;

    // shortcut: every wing aircraft counts as the local player's (the wing runs on the host for its own player); upgrade when a wing can belong to a remote player.
    /// <summary>Whose base speaks for the aircraft: the human flying it, or the local player when it is one of their wing's.</summary>
    private static ulong OwnerOf(Aircraft aircraft)
    {
        if (aircraft == null || !BaseBenefitState.AnyPerks) return PlayerIdentity.None;
        if (aircraft.Player != null) return PlayerIdentity.Of(aircraft.Player);
        return WingPilotRoster.Of(aircraft) != null ? LocalOwner() : PlayerIdentity.None;
    }

    internal static void ProtectPilotDamage(Aircraft aircraft, ref float pierce, ref float blast, ref float fire, ref float impact)
    {
        bool tough = Has(aircraft, PilotPerk.Toughness);
        pierce = PilotPerks.PilotDamage(pierce, tough);
        blast = PilotPerks.PilotDamage(blast, tough);
        fire = PilotPerks.PilotDamage(fire, tough);
        impact = PilotPerks.PilotDamage(impact, tough);
    }

    internal static bool AnyActive => aces.Count != 0 || WingPilotRoster.AnyAssigned || BaseBenefitState.AnyPerks || PilotTierState.Any;

    internal static void BiasGuidance(Missile missile, ref GlobalPosition aimPoint)
    {
        if (!AnyActive) return;
        if (missile == null || !missile.IsServer || !missile.LocalSim || missile.disabled ||
            !UnitRegistry.TryGetUnit(missile.targetID, out Unit target) || !(target is Aircraft aircraft) ||
            aircraft.disabled) return;
        WingPilot owned = PilotOf(aircraft);
        object flyer = owned != null ? owned : (object)aircraft;
        TierPilot tier = PilotTierState.Of(aircraft);
        float miss = tier != null ? PilotTiers.Profile(tier.Tier).GuidanceMiss : 0f;
        if (miss <= 0f && !Has(aircraft, PilotPerk.Ghost) && !Has(aircraft, PilotPerk.NotchExpert)) return;
        MissileRolls perMissile = rolls.GetValue(missile, _ => new MissileRolls());
        if (!perMissile.Offsets.TryGetValue(flyer, out Vector3 offset))
        {
            offset = Vector3.zero;
            string seeker = missile.GetSeekerType();
            bool radar = seeker == "ARH" || seeker == "SARH";
            Vector3 direction = aircraft.GlobalPosition() - missile.GlobalPosition();
            bool beaming = aircraft.rb != null && aircraft.rb.linearVelocity.sqrMagnitude > 900f &&
                Math.Abs(Vector3.Dot(aircraft.rb.linearVelocity.normalized, direction.normalized)) < 0.258819f;
            float chance = PilotPerks.MissileErrorChance(Has(aircraft, PilotPerk.Ghost),
                radar && beaming && Has(aircraft, PilotPerk.NotchExpert));
            chance = 1f - (1f - chance) * (1f - miss);
            if (chance > 0f && Random.value < chance)
            {
                Vector3 sideways = Vector3.Cross(direction.normalized, Vector3.up);
                if (sideways.sqrMagnitude < 0.01f) sideways = Vector3.right;
                offset = sideways.normalized * PilotPerks.GuidanceOffset;
            }
            perMissile.Offsets.Add(flyer, offset);
        }
        aimPoint += offset;
    }
}

internal static class WingKillCredit
{
    public static void Credit(PersistentID killerID, PersistentID killedID)
    {
        if (!Kill(killerID, killedID, out Aircraft shooter, out PersistentUnit victim) || !shooter.IsServer) return;
        string type = victim.definition != null ? victim.definition.unitName : victim.unitName;
        WingPilotRoster.NoteKill(shooter, killedID.Id, type, WingSettings.Instance.PilotProgression.Value);
    }

    /// <summary>This machine's own player's kill, host or joined: it goes into the saved pilot they fly.</summary>
    public static void CreditPlayer(PersistentID killerID, PersistentID killedID)
    {
        if (SquadRuntime.Active == null || !Kill(killerID, killedID, out Aircraft shooter, out _) ||
            !GameManager.GetLocalAircraft(out Aircraft mine) || shooter != mine) return;
        SquadRuntime.Active.NotePlayerKill();
    }

    private static bool Kill(PersistentID killerID, PersistentID killedID, out Aircraft shooter, out PersistentUnit victim)
    {
        shooter = null; victim = null;
        if (!UnitRegistry.TryGetPersistentUnit(killerID, out PersistentUnit k) || !(k.unit is Aircraft aircraft)) return false;
        shooter = aircraft;
        return UnitRegistry.TryGetPersistentUnit(killedID, out victim) && !(victim.unit is Missile) && victim.GetHQ() != shooter.NetworkHQ;
    }
}

internal static class WingAdoption
{
    private static readonly HashSet<PersistentID> paidAircraft = new HashSet<PersistentID>();

    public static CallQuote Quote(Aircraft aircraft, float committed = 0f)
    {
        GameManager.GetLocalPlayer(out Player player);
        return CallCost.Recruit(aircraft != null && aircraft.definition != null ? aircraft.definition.value : 0f,
            WingSettings.Instance.RecruitmentCostRate.Value, (player != null ? player.Allocation : 0f) - committed,
            WingSettings.Instance.SandboxFreeCalls.Value, aircraft != null && paidAircraft.Contains(aircraft.persistentID));
    }

    public static bool TryAdopt(WingService wing, Aircraft aircraft, out WingMember member, out string reason)
    {
        member = null;
        if (wing == null) { reason = "Wing Command is not ready"; return false; }
        if (!wing.CanRecruit(aircraft, out reason)) return false;
        if (!GameManager.GetLocalPlayer(out Player player) || player == null || !player.IsServer) { reason = "Host or single-player only"; return false; }
        CallQuote quote = Quote(aircraft);
        if (!quote.Allowed) { reason = quote.Reason; return false; }
        member = wing.Recruit(aircraft);
        if (member == null) { reason = "the wing could not take it over"; return false; }
        if (quote.Charge > 0f) player.AddAllocation(-quote.Charge);
        paidAircraft.Add(aircraft.persistentID);
        WingLog.Logger?.LogInfo($"[Adopt] {aircraft.unitName} joined the wing for {CallCost.Money(quote.Charge)}");
        return true;
    }

    public static void Reset() => paidAircraft.Clear();
}

/// <summary>
/// Makes the face pictures of pilots, composed from layered art by name or studio choice, or loaded from the player's own
/// image file, and caches them as sprites.
/// </summary>
internal static class PilotPortrait
{
    private const int MaxCachedPortraits = 256;
    private static readonly Dictionary<PortraitSelection, Sprite> portraits = new Dictionary<PortraitSelection, Sprite>();
    private static byte[] layers;
    private static bool loadAttempted;
    private static Texture2D previewTexture;
    private static Sprite previewSprite;
    private static PortraitSelection lastPreview;
    private static bool hasPreview;

    public static Sprite ForSelection(PortraitSelection selection)
    {
        selection = PilotPortraitGenerator.Normalize(selection);
        if (portraits.TryGetValue(selection, out Sprite portrait)) return portrait;
        if (portraits.Count >= MaxCachedPortraits || !LoadLayers()) return null;
        portrait = Create(PortraitFramingMath.SelectionKey(selection), PilotPortraitGenerator.Compose(selection, layers));
        portraits.Add(selection, portrait);
        return portrait;
    }

    public static Sprite Preview(PortraitSelection selection)
    {
        if (!LoadLayers()) return null;
        selection = PilotPortraitGenerator.Normalize(selection);
        if (hasPreview && previewTexture != null && previewSprite != null && lastPreview.Equals(selection))
            return previewSprite;
        byte[] pixels = PilotPortraitGenerator.Compose(selection, layers);
        if (previewTexture == null || previewSprite == null ||
            previewTexture.width != PilotPortraitGenerator.Width || previewTexture.height != PilotPortraitGenerator.Height)
        {
            DestroyPreview();
            previewTexture = new Texture2D(PilotPortraitGenerator.Width, PilotPortraitGenerator.Height, TextureFormat.RGBA32, mipChain: false)
            {
                name = "WingCommand_Pilot_Preview", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave,
            };
            previewSprite = Sprite.Create(previewTexture, new Rect(0, 0, previewTexture.width, previewTexture.height), new Vector2(0.5f, 0.5f), 100f);
            previewSprite.hideFlags = HideFlags.HideAndDontSave;
        }
        previewTexture.LoadRawTextureData(pixels);
        previewTexture.Apply(updateMipmaps: false, makeNoLongerReadable: false);
        lastPreview = selection;
        hasPreview = true;
        return previewSprite;
    }

    public static Sprite For(WingPilot pilot)
    {
        Sprite file = pilot != null ? FromFile(pilot.Callsign) : null;
        if (file != null) return file;
        if (pilot != null && pilot.HasCustomPortrait) return ForSelection(pilot.PortraitSelection.Value);
        int faction = pilot != null && pilot.PortraitFaction >= 0 ? pilot.PortraitFaction : PortraitFactions.Local;
        return ForIdentity(pilot == null ? "WingCommand" : pilot.Name + "|" + pilot.Callsign, PortraitRole.Pilot, faction);
    }

    public static Sprite ForIdentity(string identity, PortraitRole role, int faction = -1) =>
        ForSelection(PilotPortraitGenerator.Select(identity, role, faction));

    private static Sprite Create(string key, byte[] pixels)
    {
        var texture = new Texture2D(PilotPortraitGenerator.Width, PilotPortraitGenerator.Height, TextureFormat.RGBA32, mipChain: false)
        {
            name = "WingCommand_Pilot_" + key, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp,
            hideFlags = HideFlags.HideAndDontSave,
        };
        texture.LoadRawTextureData(pixels);
        texture.Apply(updateMipmaps: false, makeNoLongerReadable: true);
        Sprite portrait = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), new Vector2(0.5f, 0.5f), 100f);
        portrait.name = texture.name;
        portrait.hideFlags = HideFlags.HideAndDontSave;
        return portrait;
    }

    private static bool LoadLayers()
    {
        if (loadAttempted) return layers != null;
        loadAttempted = true;
        var texture = new Texture2D(2, 2, TextureFormat.RGBA32, mipChain: false);
        try
        {
            using (Stream stream = AssetStore.Open("WingCommand.PilotLayers.png"))
            using (var bytes = new MemoryStream())
            {
                if (stream == null) throw new InvalidDataException("Embedded portrait layers missing.");
                stream.CopyTo(bytes);
                if (!ImageConversion.LoadImage(texture, bytes.ToArray(), false) ||
                    texture.width != PilotPortraitGenerator.AtlasWidth || texture.height != PilotPortraitGenerator.AtlasHeight)
                    throw new InvalidDataException("Invalid portrait atlas dimensions.");
                Color32[] pixels = texture.GetPixels32();
                if (pixels.Length != PilotPortraitGenerator.AtlasWidth * PilotPortraitGenerator.AtlasHeight)
                    throw new InvalidDataException("Invalid portrait atlas pixel count.");
                var loadedLayers = new byte[pixels.Length * 4];
                for (int i = 0; i < pixels.Length; i++)
                {
                    loadedLayers[i * 4] = pixels[i].r;
                    loadedLayers[i * 4 + 1] = pixels[i].g;
                    loadedLayers[i * 4 + 2] = pixels[i].b;
                    loadedLayers[i * 4 + 3] = pixels[i].a;
                }
                layers = loadedLayers;
            }
        }
        catch (Exception e) { WingLog.Logger?.LogWarning("[Pilot] Could not load portrait layers: " + e.Message); }
        finally { DestroyObject(texture); }
        return layers != null;
    }

    private sealed class FilePortrait { public DateTime Stamp; public float CheckedAt; public Sprite Sprite; }
    private static readonly Dictionary<string, FilePortrait> files = new Dictionary<string, FilePortrait>(StringComparer.OrdinalIgnoreCase);

    public static Sprite FromFile(string callsign)
    {
        if (string.IsNullOrEmpty(callsign)) return null;
        if (!files.TryGetValue(callsign, out FilePortrait f))
        {
            if (files.Count >= MaxCachedPortraits) return null;
            files.Add(callsign, f = new FilePortrait { CheckedAt = float.NegativeInfinity });
        }
        if (Time.unscaledTime - f.CheckedAt < 2f) return f.Sprite;
        f.CheckedAt = Time.unscaledTime;
        string path = WingSavedPilots.PortraitPath(callsign);
        DateTime stamp;
        try { stamp = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : default; }
        catch (Exception e) { ModLog.WarnOnce("PilotPortrait.FileStamp", e); stamp = default; }
        if (stamp == f.Stamp) return f.Sprite;
        f.Stamp = stamp;
        if (f.Sprite != null) { DestroyObject(f.Sprite.texture); DestroyObject(f.Sprite); f.Sprite = null; }
        if (stamp == default) return null;
        try
        {
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, mipChain: false)
            {
                name = "WingCommand_PilotFile_" + callsign, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave,
            };
            if (!ImageConversion.LoadImage(texture, File.ReadAllBytes(path), markNonReadable: true))
            {
                DestroyObject(texture);
                return null;
            }
            f.Sprite = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), new Vector2(0.5f, 0.5f), 100f);
            f.Sprite.hideFlags = HideFlags.HideAndDontSave;
        }
        catch (Exception e) { WingLog.Logger?.LogWarning("[Pilot] Could not read portrait " + path + ": " + e.Message); }
        return f.Sprite;
    }

    public static void Recheck(string callsign)
    {
        if (!string.IsNullOrEmpty(callsign) && files.TryGetValue(callsign, out FilePortrait f)) f.CheckedAt = float.NegativeInfinity;
    }

    public static byte[] ToPortraitPng(byte[] image)
    {
        var source = new Texture2D(2, 2, TextureFormat.RGBA32, mipChain: false);
        RenderTexture rt = null;
        Texture2D target = null;
        RenderTexture was = RenderTexture.active;
        bool activeSet = false;
        try
        {
            if (image == null || !ImageConversion.LoadImage(source, image, markNonReadable: false)) return null;
            int w = PilotPortraitGenerator.Width, h = PilotPortraitGenerator.Height;
            PortraitFramingMath.CropScaleOffset(source.width, source.height, w, h,
                out float scaleX, out float scaleY, out float offsetX, out float offsetY);
            rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            source.filterMode = FilterMode.Bilinear;
            Graphics.Blit(source, rt, new Vector2(scaleX, scaleY), new Vector2(offsetX, offsetY));
            RenderTexture.active = rt;
            activeSet = true;
            target = new Texture2D(w, h, TextureFormat.RGBA32, mipChain: false);
            target.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            target.Apply(false);
            return ImageConversion.EncodeToPNG(target);
        }
        finally
        {
            if (activeSet) RenderTexture.active = was;
            if (rt != null) RenderTexture.ReleaseTemporary(rt);
            DestroyObject(source);
            DestroyObject(target);
        }
    }

    public static byte[] SelectionPng(PortraitSelection selection)
    {
        if (!LoadLayers()) return null;
        var texture = new Texture2D(PilotPortraitGenerator.Width, PilotPortraitGenerator.Height, TextureFormat.RGBA32, mipChain: false);
        try
        {
            texture.LoadRawTextureData(PilotPortraitGenerator.Compose(PilotPortraitGenerator.Normalize(selection), layers));
            texture.Apply(false);
            return ImageConversion.EncodeToPNG(texture);
        }
        finally { DestroyObject(texture); }
    }

    public static void Reset()
    {
        foreach (FilePortrait f in files.Values)
            if (f.Sprite != null) { DestroyObject(f.Sprite.texture); DestroyObject(f.Sprite); }
        files.Clear();
        foreach (Sprite portrait in portraits.Values)
            if (portrait != null) { DestroyObject(portrait.texture); DestroyObject(portrait); }
        portraits.Clear();
        DestroyPreview();
        layers = null;
        loadAttempted = false;
    }

    private static void DestroyPreview()
    {
        DestroyObject(previewTexture);
        DestroyObject(previewSprite);
        previewTexture = null;
        previewSprite = null;
        lastPreview = default;
        hasPreview = false;
    }

    private static void DestroyObject(UnityEngine.Object value)
    {
        if (value == null) return;
        if (Application.isPlaying) UnityEngine.Object.Destroy(value);
        else UnityEngine.Object.DestroyImmediate(value);
    }
}

internal static class FileDialog
{
    private const string ImageFilter = "Images (*.png;*.jpg;*.jpeg)\0*.png;*.jpg;*.jpeg\0All files\0*.*\0\0";

    public static string OpenImage(string title, string folder) => Run(title, folder, null, save: false);
    public static string SavePng(string title, string folder, string fileName) => Run(title, folder, fileName, save: true);

    private static string Run(string title, string folder, string fileName, bool save)
    {
        const int Chars = 1024;
        IntPtr buffer = Marshal.AllocHGlobal(Chars * 2);
        try
        {
            byte[] zero = new byte[Chars * 2];
            Marshal.Copy(zero, 0, buffer, zero.Length);
            if (!string.IsNullOrEmpty(fileName))
            {
                char[] name = fileName.ToCharArray();
                Marshal.Copy(name, 0, buffer, Math.Min(name.Length, Chars - 1));
            }
            var ofn = new OpenFileName
            {
                lStructSize = Marshal.SizeOf(typeof(OpenFileName)), hwndOwner = GetActiveWindow(),
                lpstrFilter = ImageFilter, nFilterIndex = 1, lpstrFile = buffer, nMaxFile = Chars,
                lpstrInitialDir = folder, lpstrTitle = title, lpstrDefExt = save ? "png" : null,
                Flags = Explorer | NoChangeDir | PathMustExist | (save ? OverwritePrompt : FileMustExist),
            };
            bool ok = save ? GetSaveFileNameW(ref ofn) : GetOpenFileNameW(ref ofn);
            return ok ? Marshal.PtrToStringUni(buffer) : null;
        }
        catch (Exception e) { WingLog.Logger?.LogWarning("[Pilots] the file dialog could not open: " + e.Message); return null; }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    private const int OverwritePrompt = 0x2, NoChangeDir = 0x8, PathMustExist = 0x800, FileMustExist = 0x1000, Explorer = 0x80000;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct OpenFileName
    {
        public int lStructSize;
        public IntPtr hwndOwner, hInstance;
        public string lpstrFilter, lpstrCustomFilter;
        public int nMaxCustFilter, nFilterIndex;
        public IntPtr lpstrFile;
        public int nMaxFile;
        public string lpstrInitialDir, lpstrTitle;
        public int Flags;
        public string lpstrDefExt;
    }

    [DllImport("comdlg32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool GetOpenFileNameW(ref OpenFileName ofn);
    [DllImport("comdlg32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool GetSaveFileNameW(ref OpenFileName ofn);
    [DllImport("user32.dll")]
    private static extern IntPtr GetActiveWindow();
}

/// <summary>
/// The PILOT DOWN window after the player's aircraft is lost: pick a surviving wingman's aircraft to fly next, or decline;
/// holds back the mission defeat meanwhile; host only.
/// </summary>
internal static class WingTakeover
{
    private const float PanelWidth = 720f, Pad = 24f, HeaderHeight = 36f, CardHeight = 70f, CardGap = 12f;
    private const float CardStride = CardHeight + CardGap, CardsTop = 118f, LowFuel = 0.2f;
    private const int MaxCards = 8;

    private static WingService wing;
    private static Aircraft lostLeader;
    private static GlobalPosition lossPosition;
    private static bool active, defeatSuppressed;
    private static GameObject canvasRoot;
    private static RectTransform panel, content, footerHint;
    private static AvControl declineButton;
    private static readonly List<Card> cards = new List<Card>();
    private static readonly List<WingMember> candidates = new List<WingMember>();
    private static float nextRefresh;
    private static int lastCardCount = -1;

    public static bool Active => active;

    public static bool Begin(WingService registry, Aircraft previousLeader, GlobalPosition lostAt)
    {
        if (!CanOffer(registry)) return false;
        wing = registry; lostLeader = previousLeader; lossPosition = lostAt; active = true;
        try { DynamicMap map = SceneSingleton<DynamicMap>.i; if (map != null && !DynamicMap.mapMaximized) map.Maximize(); }
        catch (Exception e) { ModLog.WarnOnce("WingTakeover.MaximizeMap", e); }
        Build();
        WingLog.Verbose($"[Takeover] leader lost; offering {CandidateCount()} aircraft");
        return true;
    }

    public static bool CanSuppressPlayerLoss() => CanOffer(WingService.Instance);

    public static void FinishSuppressedDefeat()
    {
        if (!defeatSuppressed || active) return;
        defeatSuppressed = false;
        if (GameManager.gameResolution == GameResolution.Ongoing) GameManager.FinishGame(GameResolution.Defeat);
    }

    public static void MarkDefeatSuppressed()
    {
        defeatSuppressed = true;
        WingLog.Verbose("[Takeover] delayed player-loss defeat while a wing aircraft is available");
    }

    public static void Tick()
    {
        if (!active) return;
        if (CandidateCount() == 0) { ContinueWithoutTakeover("No surviving wing aircraft remain"); return; }
        bool typing = WmcNameField.Typing || NuclearOption.MissionEditorScripts.InputFieldChecker.InsideInputField;
        CurrentCandidates();
        for (int i = 0; i < candidates.Count && i < MaxCards; i++)
        {
            KeyCode alpha = (KeyCode)((int)KeyCode.Alpha1 + i);
            KeyCode keypad = (KeyCode)((int)KeyCode.Keypad1 + i);
            if (!typing && (Input.GetKeyDown(alpha) || Input.GetKeyDown(keypad))) { TakeControl(candidates[i]); return; }
        }
        if (!typing && Input.GetKeyDown(KeyCode.R)) { ContinueWithoutTakeover("Returning to aircraft selection"); return; }
        if (GameManager.GetLocalAircraft(out Aircraft local) && local != null && local != lostLeader && !local.disabled)
        {
            LeaderRestored(local);
            return;
        }
        if (Time.unscaledTime < nextRefresh && candidates.Count == lastCardCount) return;
        nextRefresh = Time.unscaledTime + 0.2f;
        Refresh();
    }

    public static void LeaderRestored(Aircraft leader)
    {
        if (!active) return;
        Close();
        WingLog.Verbose("[Takeover] player acquired " + leader.unitName + " through the normal game flow");
    }

    private sealed class Card
    {
        public GameObject Root;
        public TMP_Text Key, Callsign, Type, Meta;
        public Image FuelTrack, FuelFill;
        public WingMember Bound;
        public ulong MetaHash;
    }

    private static readonly string[] CardKeys = { "1", "2", "3", "4", "5", "6", "7", "8" };

    private static void Build()
    {
        if (canvasRoot != null) return;
        canvasRoot = new GameObject("WingCommand_Takeover", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        UnityEngine.Object.DontDestroyOnLoad(canvasRoot);
        var canvas = canvasRoot.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 5000;
        var scaler = canvasRoot.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0.5f;

        var panelObject = new GameObject("Panel", typeof(RectTransform));
        panel = panelObject.GetComponent<RectTransform>();
        panel.SetParent(canvasRoot.transform, worldPositionStays: false);
        panel.anchorMin = panel.anchorMax = new Vector2(0.5f, 0.5f);
        panel.pivot = new Vector2(0.5f, 0.5f);
        panel.localScale = Vector3.one;
        WingUi.Backdrop(panel);

        var contentObject = new GameObject("Content", typeof(RectTransform));
        content = contentObject.GetComponent<RectTransform>();
        content.SetParent(panel, worldPositionStays: false);
        AvLay.Fill(content);

        BuildHeader();
        BuildCards();
        BuildFooter();
        lastCardCount = -1;
        nextRefresh = 0f;
        Refresh();
    }

    private static void BuildHeader()
    {
        float width = PanelWidth - Pad * 2f;
        WingUi.Label(content, "WING COMMAND  /  AIRFRAME RECOVERY", new Rect(Pad, -10f, width, 20f),
            AvTheme.Accent, AvTokens.FontLead, FontStyles.Normal, TextAlignmentOptions.Left);
        WingUi.Rule(content, new Rect(Pad, -HeaderHeight, width, 1f), AvTheme.Accent);
        WingUi.Label(content, "PILOT DOWN", new Rect(Pad, -48f, width, 28f),
            AvTheme.Alert, AvTokens.FontTitle + 4f, FontStyles.Normal, TextAlignmentOptions.Left);
        WingUi.Label(content, "Select a surviving wing aircraft. A fresh player airframe will replace it in position.",
            new Rect(Pad, -82f, width, 20f), AvTheme.Friendly, AvTokens.FontBody, FontStyles.Normal, TextAlignmentOptions.Left);
    }

    private static void BuildCards()
    {
        float cardWidth = (PanelWidth - Pad * 2f - CardGap) * 0.5f;
        for (int i = 0; i < MaxCards; i++)
        {
            int column = i % 2, row = i / 2;
            var rect = new Rect(Pad + column * (cardWidth + CardGap), -(CardsTop + row * CardStride), cardWidth, CardHeight);
            var go = new GameObject("Card" + i, typeof(RectTransform));
            RectTransform rt = go.GetComponent<RectTransform>();
            rt.SetParent(content, worldPositionStays: false);
            AvLay.Place(rt, rect.x, -rect.y, rect.width, rect.height);
            WingUi.Panel(rt, new Rect(0f, 0f, cardWidth, CardHeight), AvTheme.Friendly.WithAlpha(0.58f));
            var card = new Card { Root = go };
            WingUi.HitButton(rt, new Rect(0f, 0f, cardWidth, CardHeight), () => { if (card.Bound != null) TakeControl(card.Bound); });
            card.Key = WingUi.Label(rt, "", new Rect(12f, -8f, 26f, 22f), AvTheme.Accent, 15f, FontStyles.Normal, TextAlignmentOptions.Center);
            AvFrame keyOutline = AvFrame.Add(rt, "Outline", default);
            AvLay.Place(keyOutline.rectTransform, 10f, 6f, 30f, 26f);
            keyOutline.Fill = false; keyOutline.Paint(Color.clear, AvTheme.Frame); keyOutline.raycastTarget = false;
            card.Callsign = WingUi.Label(rt, "", new Rect(50f, -7f, 90f, 22f), AvTheme.Friendly, 15f, FontStyles.Normal, TextAlignmentOptions.Left);
            card.Type = WingUi.Label(rt, "", new Rect(144f, -8f, cardWidth - 156f, 20f), AvTheme.Friendly, 13f, FontStyles.Normal, TextAlignmentOptions.Right);
            card.Meta = WingUi.Label(rt, "", new Rect(50f, -34f, cardWidth - 62f, 18f), AvTheme.Dim, 10f, FontStyles.Normal, TextAlignmentOptions.Left);
            card.FuelTrack = WingUi.Rule(rt, new Rect(50f, -58f, cardWidth - 62f, 2f), Color.grey.WithAlpha(0.35f));
            card.FuelFill = WingUi.Rule(rt, new Rect(50f, -58f, cardWidth - 62f, 2f), AvTheme.Friendly);
            go.SetActive(false);
            cards.Add(card);
        }
    }

    private static void BuildFooter()
    {
        footerHint = WingUi.Label(content, "[1-8]  SELECT AIRCRAFT", new Rect(Pad, 0f, PanelWidth - Pad * 2f - 220f, 20f),
            AvTheme.Dim, 10f, FontStyles.Normal, TextAlignmentOptions.Left).rectTransform;
        declineButton = WingUi.Button(content, "", new Rect(PanelWidth - Pad - 210f, 0f, 210f, AvTokens.RowHeight),
            () => ContinueWithoutTakeover("Returning to aircraft selection"));
    }

    private static void Refresh()
    {
        if (canvasRoot == null) return;
        CurrentCandidates();
        int rows = TakeoverRules.CardRows(candidates.Count);
        float height = TakeoverRules.PanelHeight(rows, CardsTop, CardStride);
        panel.sizeDelta = new Vector2(PanelWidth, height);
        if (candidates.Count != lastCardCount)
        {
            lastCardCount = candidates.Count;
            float footerY = -(CardsTop + rows * CardStride + 4f);
            if (footerHint != null) footerHint.anchoredPosition = new Vector2(Pad, footerY - 5f);
            if (declineButton != null) ((RectTransform)declineButton.transform).anchoredPosition = new Vector2(PanelWidth - Pad - 210f, footerY);
        }
        if (declineButton != null) declineButton.Label = TakeoverRules.DeclineLabel(MissionHelper.CanRespawn);
        for (int i = 0; i < cards.Count; i++)
        {
            Card card = cards[i];
            if (i >= candidates.Count) { card.Bound = null; if (card.Root.activeSelf) card.Root.SetActive(false); continue; }
            WingMember member = candidates[i];
            card.Bound = member;
            if (!card.Root.activeSelf) card.Root.SetActive(true);
            Aircraft aircraft = member.Aircraft;
            AvBind.Text(card.Key, CardKeys[i]);
            AvBind.Text(card.Callsign, Callsign(member));
            AvBind.Text(card.Type, BoscaliSummer.Core.Util.TextClean.Clip(TypeName(member), 22));
            float fuelLevel = aircraft != null ? aircraft.GetFuelLevel() : 0f;
            int stores = aircraft != null ? Mathf.RoundToInt(WingService.AmmoFraction(aircraft) * 100f) : 0;
            float range = aircraft != null ? Mathf.Sqrt(FastMath.SquareDistance(aircraft.GlobalPosition(), lossPosition)) : 0f;
            var sb = ZString.CreateStringBuilder();
            try
            {
                sb.Append("FUEL ");
                sb.Append((int)Math.Round(fuelLevel * 100f));
                sb.Append("%     STORES ");
                sb.Append(stores);
                sb.Append("%     RANGE ");
                AppendDistanceReading(ref sb, range);
                AvZString.Set(card.Meta, ref sb, ref card.MetaHash);
            }
            finally
            {
                sb.Dispose();
            }
            bool low = fuelLevel <= LowFuel;
            RectTransform fill = card.FuelFill.rectTransform;
            float trackWidth = card.FuelTrack.rectTransform.sizeDelta.x;
            fill.sizeDelta = new Vector2(trackWidth * Mathf.Clamp01(fuelLevel), fill.sizeDelta.y);
            card.FuelFill.color = low ? AvTheme.Warning : AvTheme.Friendly;
        }
    }

    private static void AppendDistanceReading(ref Utf16ValueStringBuilder sb, float distance)
    {
        if (PlayerSettings.unitSystem == PlayerSettings.UnitSystem.Metric)
        {
            if (distance > 10000f) { sb.Append(distance * 0.001f, "F0"); sb.Append("km"); }
            else if (distance > 1000f) { sb.Append(distance * 0.001f, "F1"); sb.Append("km"); }
            else { sb.Append(distance, "F0"); sb.Append("m"); }
            return;
        }
        float yd = distance * 1.09361f;
        if (yd < 1000f) { sb.Append(yd, "F0"); sb.Append("yd"); }
        else { sb.Append(distance * 0.000539957f, "F1"); sb.Append("nm"); }
    }

    private static string TypeName(WingMember member)
    {
        Aircraft aircraft = member.Aircraft;
        if (aircraft == null || aircraft.definition == null) return "?";
        return !string.IsNullOrEmpty(aircraft.definition.code) ? aircraft.definition.code : aircraft.definition.unitName;
    }

    private static void Teardown()
    {
        if (canvasRoot != null) UnityEngine.Object.Destroy(canvasRoot);
        canvasRoot = null; panel = null; content = null; declineButton = null; footerHint = null;
        cards.Clear(); candidates.Clear(); lastCardCount = -1; nextRefresh = 0f;
    }

    private static void CurrentCandidates()
    {
        candidates.Clear();
        if (wing == null) return;
        foreach (WingMember member in wing.Members) if (IsCandidate(member)) candidates.Add(member);
    }

    private static void TakeControl(WingMember member)
    {
        if (!active || wing == null || !IsCandidate(member)) return;
        if (!GameManager.GetLocalPlayer<Player>(out Player player) || player == null || !player.IsServer)
        { WingToast.Show("Aircraft takeover is host/single-player only"); return; }
        Aircraft target = member.Aircraft;
        Spawner spawner = NetworkSceneSingleton<Spawner>.i;
        if (spawner == null) { WingToast.Show("Unable to access the aircraft spawner"); return; }
        Aircraft replacement = null;
        try
        {
            Loadout loadout = CloneLoadout(target.Networkloadout);
            Vector3 velocity = target.rb != null ? target.rb.linearVelocity : Vector3.zero;
            Vector3 angularVelocity = target.rb != null ? target.rb.angularVelocity : Vector3.zero;
            replacement = spawner.SpawnAircraft(
                player: player, prefab: target.definition.unitPrefab, loadout: loadout, fuelLevel: target.GetFuelLevel(),
                livery: target.NetworkLiveryKey, globalPosition: target.GlobalPosition(), rotation: target.transform.rotation,
                startingVel: velocity, spawningHangar: null, HQ: target.NetworkHQ,
                uniqueName: "WingCommand_Takeover_" + Guid.NewGuid().ToString("N").Substring(0, 8),
                skill: target.skill, bravery: target.bravery);
            if (replacement == null) throw new InvalidOperationException("the game spawner returned no aircraft");
            if (replacement.rb != null) replacement.rb.angularVelocity = angularVelocity;
            if (!wing.TakenOver(member)) throw new InvalidOperationException("selected aircraft left the wing during replacement");
            NetworkManagerNuclearOption.i.ServerObjectManager.Destroy(target.Identity, !target.Identity.IsSceneObject);
            Close();
            WingToast.Show("Replacement aircraft ready: " + replacement.unitName);
            WingLog.Verbose("[Takeover] spawned player copy of " + target.unitName + " and removed the AI source");
        }
        catch (Exception ex)
        {
            WingLog.Logger?.LogError("[Takeover] aircraft replacement failed: " + ex);
            WingToast.Show("Aircraft replacement failed; see LogOutput.log");
            if (wing != null && replacement != null && GameManager.GetLocalAircraft(out Aircraft current) && current == replacement)
            {
                wing.TakenOver(member);
                Close();
            }
        }
    }

    private static bool CanOffer(WingService registry)
    {
        if (!WingSettings.Instance.TakeoverOnDeath.Value || registry == null || NetworkSceneSingleton<Spawner>.i == null) return false;
        if (!GameManager.GetLocalPlayer<Player>(out Player player) || player == null || !player.IsServer) return false;
        foreach (WingMember member in registry.Members) if (IsCandidate(member)) return true;
        return false;
    }

    private static Loadout CloneLoadout(Loadout source) => source?.Clone();

    private static bool IsCandidate(WingMember member) =>
        member != null && TakeoverRules.IsCandidate(
            member.Alive, member.Released, member.OnGround, member.Recovery != null,
            member.Aircraft.LocalSim, member.Aircraft.Player != null);

    private static int CandidateCount()
    {
        if (wing == null) return 0;
        int count = 0;
        foreach (WingMember member in wing.Members) if (IsCandidate(member)) count++;
        return count;
    }

    private static void ContinueWithoutTakeover(string reason)
    {
        bool finishDefeat = defeatSuppressed && GameManager.gameResolution == GameResolution.Ongoing;
        Close();
        WingToast.Show(reason);
        WingLog.Verbose("[Takeover] " + reason);
        if (finishDefeat) GameManager.FinishGame(GameResolution.Defeat);
    }

    private static void Close()
    {
        active = false; defeatSuppressed = false; lostLeader = null; lossPosition = default; wing = null;
        Teardown();
    }

    public static void Reset() => Close();

    private static string Callsign(WingMember member) => TakeoverRules.Callsign(member.Number);
}
