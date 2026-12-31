using System;
using System.Collections.Generic;
using NuclearOption.Networking;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Wing.Domain;
using BoscaliSummer.Features.Wing.Runtime;

namespace BoscaliSummer.Features.Wing.Presentation;

/// <summary>
/// The part of the PILOT page with its tabs, footer and PILOT tab: identity card, saving the pilot, flight log, engine map,
/// pick ledger and enemy ace watch.
/// </summary>
internal sealed partial class SqdMfdPanel : MfdPage
{
    private const int TabPilot = 0, TabSkills = 1, TabStudio = 2, WingRowsPerPage = 1;

    private readonly ProgressionManager progression;
    private readonly WingSettings settings;
    private readonly SquadManager squad;

    private EmblemDesign emblem = EmblemDesign.Default, emblemDrawn;
    private string squadronName = string.Empty, emblemDrawnFile, cosmeticNameText, cosmeticEmblemText, cosmeticFileText, localProfileKey;
    private int portraitKind, portraitBody, portraitFace, portraitHair, portraitUniform, portraitAccessory, portraitBackdrop, portraitFaction;
    private string portraitName, portraitCallsign;
    private Sprite emblemSprite, profilePortrait;
    private readonly EmblemCanvas emblemCanvas = new EmblemCanvas();
    private string[] emblemFiles = Array.Empty<string>();
    private int emblemFileIndex = -1;
    private WingPilotRecord localProfile;
    private bool hasLocalProfile, viewOpen;
    private string huntBase, huntLine;

    public SqdMfdPanel(ProgressionManager manager, SquadManager squadView, WingSettings wingSettings)
        : base(MfdSlots.Sqd, MfdStrings.Squadron.Pilot, "Pilot", true, MfdMount.Wrap | MfdMount.Plate,
            (AvIcon.User, "Pilot"), (AvIcon.Star, "Skills"), (AvIcon.UsersGroup, "Squadron"))
    {
        ShortName = "PILOT";
        Rail = new MfdRailInfo(MfdStrings.Squadron.Pilot, AvIcon.Pilot, MfdRailGroup.Sortie, 1);
        progression = manager; squad = squadView; settings = wingSettings;
        emblem = EmblemDesign.Parse(settings?.Emblem?.Value, EmblemDesign.Default);
        squadronName = settings?.SquadronName?.Value ?? MfdStrings.Squadron.BoscaliSummer;
    }

    private static bool SquadActive => MissionProfile.AllowsModule("squad");
    private static bool ProgressionActive => MissionProfile.AllowsModule("progression") &&
        (WingSettings.Instance == null || WingSettings.Instance.ProgressionEnabled.Value);

    public override bool Enabled => SquadActive || ProgressionActive;
    protected override float RefreshInterval => 0.2f;

    protected override void Clear()
    {
        ResetSkillRows(); ResetPilotPage(); ResetWingsPage(); ResetStudioPage();
        emblemSprite = profilePortrait = null;
        emblemDrawnFile = cosmeticNameText = cosmeticEmblemText = cosmeticFileText = localProfileKey = portraitName = portraitCallsign = null;
        portraitKind = 0;
        emblemFiles = Array.Empty<string>(); emblemFileIndex = -1; hasLocalProfile = false;
        SetViewOpen(false);
    }

    protected override void Tick()
    {
        bool visible = Visible;
        if (!visible && !viewOpen) return;
        if (visible) SyncTabs();
        SetViewOpen(visible && ProgressionActive);
    }

    private void SetViewOpen(bool open)
    {
        if (viewOpen == open) return;
        viewOpen = open;
        if (progression != null) progression.SetViewOpen(open);
    }

    private void SyncTabs()
    {
        if (TabBar != null) TabBar.SetShown(TabSkills, ProgressionActive);
        if (Console != null && Console.CurrentPage == TabSkills && !ProgressionActive)
            Console.SetPage(TabPilot);
    }

    protected override void Compose(AvConsole console)
    {
        console.PageChanged += OnTabChanged;
        console.SetTabTip(TabPilot, MfdStrings.Squadron.TabPilotTip);
        console.SetTabTip(TabSkills, MfdStrings.Squadron.TabSkillsTip);
        console.SetTabTip(TabStudio, MfdStrings.Squadron.TabStudioTip);
        BuildPilotPage(console.Page(TabPilot));
        BuildSkillsPage(console.Page(TabSkills));
        studioPageFlow = console.Page(TabStudio);
        SyncTabs();
    }


    private void OnTabChanged(int page)
    {
        CancelSkillConfirmation();
        skillSigSet = aceSigSet = false;
        RefreshSoon();
        if (page == TabStudio)
        {
            if (!studioPageBuilt && studioPageFlow != null) { BuildStudioPage(studioPageFlow); studioPageBuilt = true; }
            studioArtDirty = true;
        }
    }

    public override void Refresh()
    {
        AvConsole console = Console;
        if (console == null) return;
        SyncTabs();
        bool progOn = ProgressionActive;
        bool bypass = progOn && progression != null && progression.BypassRequirements;
        int score = progOn && progression != null ? progression.Score : 0, bonus = 0;
        if (GameManager.GetLocalPlayer<Player>(out Player local) && local != null)
        {
            if (!progOn) score = Mathf.Max(0, Mathf.RoundToInt(local.PlayerScore));
            if (SquadActive && squad != null)
            {
                ulong id = PlayerIdentity.Of(local);
                score = Math.Max(0, score - squad.GetScoreOrigin(id));
                bonus = squad.GetBonusPoints(id);
            }
        }
        RefreshCosmetics();
        switch (console.CurrentPage)
        {
            case TabPilot: RefreshPilotPage(bypass, score, bonus); break;
            case TabSkills: RefreshSkillsPage(); break;
            case TabStudio: RefreshStudioPage(); break;
        }
        UpdateFooter();
    }

    private void UpdateFooter()
    {
        AvConsole console = Console;
        if (console == null) return;
        bool progOn = ProgressionActive;
        bool bypass = progOn && progression != null && progression.BypassRequirements;
        string baseLine = console.CurrentPage == TabStudio ? StudioStatusLine()
            : !progOn ? (SquadActive && squad != null ? squad.Status : string.Empty)
            : bypass ? MfdStrings.Squadron.DebugBypassEveryGradeOpen : progression != null ? progression.LastResult : string.Empty;
        bool hunted = SquadActive && squad != null && squad.HuntActive;
        if (hunted && (!string.Equals(baseLine, huntBase, StringComparison.Ordinal) || huntLine == null))
        { huntBase = baseLine; huntLine = string.IsNullOrEmpty(baseLine) ? MfdStrings.Squadron.AceHuntActive : MfdStrings.Squadron.AceHuntWithStatus(baseLine); }
        AvState state = hunted ? AvState.Danger : bypass ? AvState.Caution : AvState.Inert;
        if (!hunted && console.CurrentPage == TabStudio && StudioMessageLive)
            state = studioMessageTone == StudioTone.Ok ? AvState.Ready
                : studioMessageTone == StudioTone.Warn ? AvState.Caution
                : studioMessageTone == StudioTone.Bad ? AvState.Danger : state;
        console.Footer.Set(hunted ? huntLine : baseLine, state);
    }

    private void RefreshCosmetics()
    {
        string wantedName = settings?.SquadronName?.Value ?? string.Empty;
        if (!string.Equals(cosmeticNameText, wantedName, StringComparison.Ordinal))
        {
            cosmeticNameText = wantedName;
            if (wantedName.Length > 24) wantedName = wantedName.Substring(0, 24);
            squadronName = wantedName;
        }
        string wantedEmblem = settings?.Emblem?.Value ?? string.Empty;
        if (!string.Equals(cosmeticEmblemText, wantedEmblem, StringComparison.Ordinal))
        {
            cosmeticEmblemText = wantedEmblem;
            EmblemDesign wanted = EmblemDesign.Parse(wantedEmblem, EmblemDesign.Default);
            if (wanted != emblem) { emblem = wanted; emblemSprite = null; }
        }
        string wantedFile = settings?.EmblemFile?.Value ?? string.Empty;
        if (!string.Equals(cosmeticFileText, wantedFile, StringComparison.Ordinal)) { cosmeticFileText = wantedFile; emblemSprite = null; }
        if (emblemFileIndex < 0 || emblemFileIndex >= emblemFiles.Length ||
            !string.Equals(emblemFiles[emblemFileIndex], wantedFile, StringComparison.OrdinalIgnoreCase))
        {
            emblemFileIndex = -1;
            for (int i = 0; i < emblemFiles.Length; i++)
                if (string.Equals(emblemFiles[i], wantedFile, StringComparison.OrdinalIgnoreCase)) { emblemFileIndex = i; break; }
        }
        if (emblemSprite == null || emblemDrawn != emblem || emblemDrawnFile != wantedFile)
        {
            emblemDrawn = emblem; emblemDrawnFile = wantedFile;
            Sprite file = string.IsNullOrEmpty(wantedFile) ? null : EmblemRenderer.File(wantedFile);
            emblemSprite = file != null ? file : emblemCanvas.Draw(emblem);
        }
        // Without the squad there is no war pilot: the card shows the picked saved one.
        CustomPilotRecord flying = squad != null && SquadActive ? WingSavedPilots.Flying(squad.Pilot) : WingSavedPilots.Picked();
        string profileKey = flying?.Callsign ?? string.Empty;
        if (!string.Equals(localProfileKey, profileKey, StringComparison.OrdinalIgnoreCase))
        { localProfileKey = profileKey; profilePortrait = null; portraitKind = 0; }
        hasLocalProfile = flying != null && WingRosterState.TryGetCustomPilot(profileKey, out localProfile);
    }

    private Sprite PlayerPortrait(string name, string callsign)
    {
        if (hasLocalProfile && localProfile.File != null) return localProfile.File;
        if (hasLocalProfile && localProfile.HasPortrait)
        {
            if (portraitKind != 1 || portraitBody != localProfile.Body || portraitFace != localProfile.Face ||
                portraitHair != localProfile.Hair || portraitUniform != localProfile.Uniform ||
                portraitAccessory != localProfile.Accessory || portraitBackdrop != localProfile.Backdrop)
            {
                portraitKind = 1;
                portraitBody = localProfile.Body; portraitFace = localProfile.Face; portraitHair = localProfile.Hair;
                portraitUniform = localProfile.Uniform; portraitAccessory = localProfile.Accessory; portraitBackdrop = localProfile.Backdrop;
                profilePortrait = WingRosterState.PilotPortraitForSelection(portraitBody, portraitFace, portraitHair,
                    portraitUniform, portraitAccessory, portraitBackdrop);
            }
            if (profilePortrait != null) return profilePortrait;
        }
        int faction = PortraitFactions.Local;
        if (portraitKind != 2 || portraitFaction != faction ||
            !string.Equals(portraitName, name, StringComparison.Ordinal) ||
            !string.Equals(portraitCallsign, callsign, StringComparison.Ordinal))
        {
            portraitKind = 2; portraitFaction = faction; portraitName = name; portraitCallsign = callsign;
            profilePortrait = WingRosterState.PersonnelPortrait(name, callsign, PortraitRole.Pilot, faction);
        }
        return profilePortrait;
    }

    private AvFlow pilotPageFlow;
    private PilotIdCard pilotIdentity;
    private AvSection pickSection;
    private SqdStatRow aircraftStats, recordStats, pickStats;
    private AvSegmented engineMapRow;
    private AvNote engineMapNote, pilotSaveNote;
    private SqdStudioStepper fliesNext;
    private AvButtons savePilotRow;
    private string pilotSaveError;
    private Aircraft engineMapAircraft;
    private const int AircraftType = 0, AircraftCondition = 1, AircraftFuel = 2, AircraftTime = 3;
    private const int RecordSortie = 0, RecordScore = 1, RecordDeaths = 2, RecordLife = 3;
    private const int PickNext = 0, PickAce = 1, PickLedger = 2;
    private int idSig, ledgerSig, engineMapSig;
    private bool idSigSet, ledgerSigSet, engineMapSigSet;
    private string lastAirframe, airframeText, fuelText, genText, clockText, deathsText, sortieText, missionScoreText;
    private int lastGen = int.MinValue, lastClock = -1, lastDeaths = int.MinValue, lastSortie = int.MinValue, lastMissionScore = int.MinValue, lastFuel = -1;

    private void ResetPilotPage()
    {
        pilotPageFlow = null; pilotIdentity = null; pickSection = null;
        fliesNext = null; savePilotRow = null; pilotSaveNote = null; pilotSaveError = null;
        aircraftStats = recordStats = pickStats = null;
        engineMapRow = null; engineMapNote = null; engineMapAircraft = null;
        idSigSet = ledgerSigSet = engineMapSigSet = false;
        lastAirframe = airframeText = fuelText = genText = clockText = deathsText = sortieText = missionScoreText = null;
        lastGen = lastDeaths = lastSortie = lastMissionScore = int.MinValue; lastClock = lastFuel = -1;
    }

    private static string Num(int value, ref int last, ref string text)
    {
        if (text == null || value != last) { last = value; text = AvNum.Thousands(value); }
        return text;
    }

    private static int Mix(int h, int v) => unchecked(h * 31 + v);
    private static int Mix(int h, string s) => unchecked(h * 31 + (s == null ? 0 : s.GetHashCode()));

    private void BuildPilotPage(AvFlow p)
    {
        pilotPageFlow = p;
        pilotIdentity = p.Add(new PilotIdCard(p.Content));
        AvTip.Set(pilotIdentity.Rect, MfdStrings.Squadron.PilotIdentityTip);
        fliesNext = p.Add(new SqdStudioStepper(p.Content, AvIcon.Pilot, MfdStrings.Squadron.FliesNext, FliesNextText,
            () => StepFliesNext(-1), () => StepFliesNext(1), valueMax: 160f));
        savePilotRow = p.Buttons(new AvControl.Spec(MfdStrings.Squadron.SavePilot, SavePilot, AvButtonStyle.Default, AvIcon.DeviceFloppy));
        AvTip.Set(fliesNext.Rect, MfdStrings.Tips.FliesNext);
        AvTip.Set(savePilotRow.Controls[0].Rect, MfdStrings.Tips.SavePilot);
        pilotSaveNote = p.Add(new AvNote(p.Content, AvTextRole.Micro));
        p.Section(AvIcon.ListDetails, MfdStrings.Squadron.FlightLog, null);
        aircraftStats = SqdStatRow.AddTo(p,
            (MfdStrings.Squadron.Airframe, AvIcon.None),
            (MfdStrings.Squadron.Condition, AvIcon.None),
            (MfdStrings.Squadron.Fuel, AvIcon.None),
            (MfdStrings.Squadron.Mission, AvIcon.None));
        recordStats = SqdStatRow.AddTo(p,
            (MfdStrings.Squadron.Sortie, AvIcon.None),
            (MfdStrings.Squadron.Score, AvIcon.None),
            (MfdStrings.Squadron.Deaths, AvIcon.None),
            (MfdStrings.Squadron.LifeMode, AvIcon.None));
        recordStats.CellHeight = 46f;
        engineMapRow = p.Add(new AvSegmented(p.Content, MfdStrings.Squadron.EngineMap, new[] { MfdStrings.Squadron.EngineStock, MfdStrings.Squadron.EngineRange }, CurrentEngineMapIndex, PickEngineMap));
        engineMapNote = p.Add(new AvNote(p.Content, AvTextRole.Micro) { CollapseEmpty = true });
        engineMapRow.SetShown(false);
        engineMapNote.SetShown(false);
        pickSection = p.Section(AvIcon.Star, MfdStrings.Squadron.PickLedger, null);
        pickStats = SqdStatRow.AddTo(p,
            (MfdStrings.Squadron.NextPick, AvIcon.None),
            (MfdStrings.Squadron.AceBonus, AvIcon.None),
            (MfdStrings.Squadron.FreeEarned, AvIcon.None));
        AvTip.Set(aircraftStats.Rect, MfdStrings.Squadron.AircraftStatsTip);
        AvTip.Set(recordStats.Rect, MfdStrings.Squadron.RecordStatsTip);
        AvTip.Set(pickStats.Rect, MfdStrings.Squadron.PickStatsTip);
        BuildAceWatch(p);
    }

    private void RefreshPilotPage(bool bypass, int pilotScore, int bonus)
    {
        if (pilotIdentity == null) return;
        bool progOn = ProgressionActive, squadOn = SquadActive;
        PilotView pilot = squadOn && squad != null ? squad.Pilot : default;
        bool saved = hasLocalProfile;
        string callsign = pilot.Callsign ?? (saved ? localProfile.Callsign : null);
        string name = pilot.Name ?? (saved ? localProfile.Name : null);
        RefreshKeepRow(squadOn, pilot);
        Aircraft playerAircraft = GameManager.GetLocalPlayer<Player>(out Player localPlayer) && localPlayer != null ? localPlayer.Aircraft : null;

        Sprite portraitSprite = saved ? PlayerPortrait(localProfile.Name, localProfile.Callsign) : PlayerPortrait(name, callsign);
        int rank = progOn && progression != null ? progression.Rank : (localPlayer != null ? localPlayer.PlayerRank : 0);
        bool kia = pilot.Status != null && pilot.Status.Contains("KIA", StringComparison.OrdinalIgnoreCase);
        int sig = 17;
        sig = Mix(sig, callsign); sig = Mix(sig, name); sig = Mix(sig, pilot.Status); sig = Mix(sig, squadronName);
        sig = Mix(sig, rank); sig = Mix(sig, pilotScore); sig = Mix(sig, pilot.Generation);
        sig = Mix(sig, (saved ? 1 : 0) | (bypass ? 2 : 0) | (kia ? 4 : 0) | (playerAircraft != null ? 8 : 0) | (progOn ? 16 : 0));
        sig = Mix(sig, portraitSprite == null ? 0 : portraitSprite.GetInstanceID());
        sig = Mix(sig, emblemSprite == null ? 0 : emblemSprite.GetInstanceID());
        if (!idSigSet || sig != idSig)
        {
            idSigSet = true; idSig = sig;
            string pilotTitle = progOn && progression != null
                ? PilotTitleCatalog.TitleFor(pilotScore, progression.ScorePerPoint, progression.MaximumPoints)
                : MfdStrings.Squadron.PilotLabel;
            if (genText == null || pilot.Generation != lastGen) { lastGen = pilot.Generation; genText = MfdStrings.Squadron.PilotGeneration(AvNum.Thousands(lastGen)); }
            pilotIdentity.Set(saved ? MfdStrings.Squadron.SavedPilot : MfdStrings.Squadron.Pilot,
                string.IsNullOrEmpty(callsign) ? MfdStrings.Squadron.RecordPending : callsign, string.IsNullOrEmpty(name) ? "—" : name,
                rank > 0 ? MfdStrings.Squadron.R(pilotTitle, AvNum.Thousands(rank)) : pilotTitle,
                genText, string.IsNullOrEmpty(pilot.Status) ? MfdStrings.Squadron.FitToFly : pilot.Status,
                kia ? AvState.Danger : playerAircraft != null ? AvState.Ready : AvState.Info, portraitSprite, emblemSprite,
                string.IsNullOrEmpty(squadronName) ? MfdStrings.Squadron.NoSquadron : squadronName,
                bypass ? AvState.Caution : kia ? AvState.Danger : AvState.Ready, bypass ? MfdStrings.Squadron.Debug : kia ? MfdStrings.Squadron.KilledInAction : string.Empty);
        }
        if (playerAircraft != null)
        {
            string airframe = playerAircraft.definition != null ? playerAircraft.definition.unitName : playerAircraft.unitName;
            if (!string.Equals(airframe, lastAirframe, StringComparison.Ordinal) || airframeText == null)
            { lastAirframe = airframe; airframeText = string.IsNullOrEmpty(airframe) ? MfdStrings.Squadron.AircraftFallback : airframe; }
            aircraftStats.Set(AircraftType, airframeText, state: AvState.Inert);
            bool disabled = playerAircraft.disabled;
            float cond01 = ComputeCondition01(playerAircraft);
            AvState condState = disabled || cond01 < 0.25f ? AvState.Danger : cond01 < 0.50f ? AvState.Caution : AvState.Ready;
            aircraftStats.Set(AircraftCondition, disabled ? MfdStrings.Squadron.Disabled : playerAircraft.IsLanded() ? MfdStrings.Squadron.Landed : MfdStrings.Squadron.Airborne, state: condState, fill01: cond01);
            float fuel = Mathf.Clamp01(AircraftReadout.Fuel(playerAircraft));
            int fuelPct = Mathf.RoundToInt(fuel * 100f);
            if (fuelPct != lastFuel || fuelText == null) { lastFuel = fuelPct; fuelText = AvNum.Percent(fuel); }
            AvState fuelState = fuel >= 0.50f ? AvState.Ready : fuel >= 0.25f ? AvState.Info : fuel >= 0.15f ? AvState.Caution : AvState.Danger;
            aircraftStats.Set(AircraftFuel, fuelText, state: fuelState, fill01: fuelPct / 100f);
            recordStats.Set(RecordSortie, Num((int)playerAircraft.sortieScore, ref lastSortie, ref sortieText), state: AvState.Inert);
        }
        else
        {
            aircraftStats.Set(AircraftType, MfdStrings.Squadron.NoAircraft, state: AvState.Inert);
            aircraftStats.Set(AircraftCondition, MfdStrings.Squadron.Ground, state: AvState.Inert);
            aircraftStats.Set(AircraftFuel, "—", state: AvState.Inert);
            recordStats.Set(RecordSortie, "—", state: AvState.Inert);
        }

        RefreshEngineMap(progOn, playerAircraft);
        int clock = Mathf.FloorToInt(Time.timeSinceLevelLoad);
        if (clock != lastClock || clockText == null) { lastClock = clock; clockText = AvNum.Clock(clock); }
        aircraftStats.Set(AircraftTime, clockText, state: AvState.Inert);
        recordStats.Set(RecordDeaths, Num(pilot.Deaths, ref lastDeaths, ref deathsText), state: pilot.Deaths > 0 ? AvState.Caution : AvState.Inert);
        recordStats.Set(RecordLife, !squadOn ? MfdStrings.Squadron.Inactive : pilot.Respawns ? MfdStrings.Squadron.Respawning : MfdStrings.Squadron.OneLife,
            state: !squadOn ? AvState.Inert : pilot.Respawns ? AvState.Info : AvState.Caution);
        int missionScore = progOn && progression != null ? progression.Score : (localPlayer != null ? Mathf.RoundToInt(localPlayer.PlayerScore) : 0);
        recordStats.Set(RecordScore, Num(missionScore, ref lastMissionScore, ref missionScoreText), state: AvState.Inert);

        pickSection.SetShown(progOn);
        pickStats.SetShown(progOn);
        if (progOn && progression != null)
        {
            int toNext = AuthorizationPoints.RemainingToNext(pilotScore, progression.ScorePerPoint);
            int earned = progression.EarnedPoints, available = progression.AvailablePoints;
            bool complete = earned >= progression.MaximumPoints || toNext < 0;
            int ledger = Mix(Mix(Mix(Mix(Mix(17, toNext), bonus), available), earned), (bypass ? 1 : 0) | (complete ? 2 : 0));
            if (ledger != ledgerSig || !ledgerSigSet)
            {
                ledgerSig = ledger; ledgerSigSet = true;
                int step = progression.ScorePerPoint;
                int inStep = step > 0 ? pilotScore % step : 0;
                float fill = complete ? 1f : step > 0 ? Mathf.Clamp01(inStep / (float)step) : 0f;
                pickStats.Set(PickNext, bypass ? MfdStrings.Squadron.Debug : complete ? MfdStrings.Squadron.Max : MfdStrings.Squadron.Ratio(AvNum.Thousands(inStep), AvNum.Thousands(step)),
                    state: bypass ? AvState.Caution : AvState.Info, fill01: bypass ? 1f : fill);
                pickStats.Set(PickAce, "+" + AvNum.Thousands(bonus), state: bonus > 0 ? AvState.Ready : AvState.Inert);
                pickStats.Set(PickLedger, bypass ? MfdStrings.Squadron.All : MfdStrings.Squadron.Ratio(AvNum.Thousands(available), AvNum.Thousands(earned)),
                    state: bypass || available > 0 ? AvState.Ready : AvState.Inert);
            }
        }
        else ledgerSigSet = false;
        RefreshAceWatch();
    }

    // SAVE PILOT keeps the pilot you fly; FLIES NEXT picks who you fly in the next war.
    private void RefreshKeepRow(bool squadOn, PilotView pilot)
    {
        bool shown = squadOn && WingRosterState.SquadAvailable;
        fliesNext.SetShown(shown); savePilotRow.SetShown(shown); pilotSaveNote.SetShown(shown);
        if (!shown) return;
        fliesNext.Refresh();
        CustomPilotRecord record = WingSavedPilots.Flying(pilot);
        bool next = record != null && WingSavedPilots.IsMe(record.Callsign);
        AvControl button = savePilotRow.Controls[0];
        button.Label = record == null ? MfdStrings.Squadron.SavePilot : next ? MfdStrings.Squadron.Saved : MfdStrings.Squadron.FlyNext;
        button.Interactable = !next && !string.IsNullOrEmpty(pilot.Callsign);
        button.Latched = next;
        pilotSaveNote.Set(pilotSaveError ?? MfdStrings.Squadron.SaveKeeps, pilotSaveError != null ? AvState.Danger : AvState.Inert);
    }

    private void SavePilot()
    {
        if (squad == null) return;
        pilotSaveError = WingSavedPilots.Keep(squad.Pilot, out _, out string why) ? null : why;
        RefreshSoon();
    }

    private static string FliesNextText() =>
        WingSavedPilots.Picked() is CustomPilotRecord picked ? picked.Callsign : MfdStrings.Squadron.NewRandomPilot;

    // Steps through "new random pilot" and the saved pilots. Returns the pick, "" for random.
    private string StepFliesNext(int direction)
    {
        IReadOnlyList<CustomPilotRecord> pilots = WingSavedPilots.Store.Records;
        string picked = WingSavedPilots.Picked()?.Callsign ?? string.Empty;
        int at = 0;
        for (int i = 0; i < pilots.Count; i++)
            if (string.Equals(pilots[i].Callsign, picked, StringComparison.OrdinalIgnoreCase)) at = i + 1;
        int count = pilots.Count + 1;
        at = ((at + direction) % count + count) % count;
        picked = at == 0 ? string.Empty : pilots[at - 1].Callsign;
        WingSavedPilots.SetMe(picked);
        pilotSaveError = null;
        RefreshSoon();
        return picked;
    }

    private int CurrentEngineMapIndex()
    {
        if (progression == null || engineMapAircraft == null) return 0;
        return progression.TuneFor(engineMapAircraft) == PlaneEngineMap.Range ? 1 : 0;
    }

    private void PickEngineMap(int index)
    {
        Aircraft aircraft = engineMapAircraft;
        byte mode = index == 1 ? PlaneEngineMap.Range : PlaneEngineMap.Stock;
        if (progression == null || aircraft == null || aircraft.disabled || !aircraft.IsLanded() || !PlaneEngineMap.IsDefined(mode)) return;
        if (progression.TuneFor(aircraft) == mode) return;
        engineMapNote.Set(MfdStrings.Squadron.EngineRequestSent, AvState.Info);
        engineMapSigSet = false;
        progression.RequestTune(aircraft, mode);
        RefreshSoon();
    }

    private void RefreshEngineMap(bool progOn, Aircraft aircraft)
    {
        if (engineMapRow == null || engineMapNote == null) return;
        bool show = progOn && progression != null && aircraft != null;
        if (engineMapRow.Shown != show)
        {
            engineMapRow.SetShown(show);
            engineMapNote.SetShown(show);
            pilotPageFlow?.RequestRelayout();
        }
        if (!show) { engineMapAircraft = null; engineMapSigSet = false; return; }
        engineMapAircraft = aircraft;
        int active = progression.TuneFor(aircraft);
        bool landed = aircraft.IsLanded() && !aircraft.disabled;
        bool feedback = aircraft.persistentID.Id == progression.TuneFeedbackAircraft && Time.unscaledTime < progression.TuneFeedbackUntil;
        string feedbackText = feedback ? progression.TuneFeedback : null;
        int sig = Mix(Mix(Mix(Mix(17, (int)aircraft.persistentID.Id), active), (landed ? 1 : 0) | (feedback ? 2 : 0)), feedbackText);
        if (engineMapSigSet && sig == engineMapSig) return;
        engineMapSigSet = true; engineMapSig = sig;
        string tip = landed ? MfdStrings.Squadron.EngineMapTip : MfdStrings.Squadron.EngineLandToChangeTip;
        for (int i = 0; i < engineMapRow.Options.Length; i++)
        {
            engineMapRow.Options[i].Interactable = landed;
            AvTip.Set(engineMapRow.Options[i].Rect, tip);
        }
        engineMapRow.Refresh();
        string effect = active == PlaneEngineMap.Range ? MfdStrings.Squadron.EngineRangeEffect : MfdStrings.Squadron.EngineStockEffect;
        string note = feedback ? feedbackText : (landed ? "" : MfdStrings.Squadron.EngineLandPrefix) + effect;
        AvState tone = feedback ? AvState.Info : active == PlaneEngineMap.Range ? AvState.Ready : AvState.Inert;
        engineMapNote.Set(note, tone);
    }

    private static float ComputeCondition01(Aircraft aircraft)
    {
        if (aircraft == null || aircraft.disabled) return 0f;
        List<UnitPart> parts = aircraft.partLookup;
        if (parts == null || parts.Count == 0) return 1f;
        float sum = 0f;
        int count = 0;
        for (int i = 0; i < parts.Count; i++)
        {
            float c = PlaneDossier.PartCondition(parts[i]);
            if (float.IsNaN(c)) continue;
            sum += c;
            count++;
        }
        return count > 0 ? sum / count : 1f;
    }

    private AvSection hostileSection;
    private AvEmpty hostileEmptyCard;
    private AceWatchPager wingsPager;
    private int wingPage, aceSig;
    private readonly List<HostileWingCard> wingRows = new List<HostileWingCard>(WingRowsPerPage);
    private readonly string[] wingPortraitKeys = new string[WingRowsPerPage];
    private bool aceSigSet;

    private void ResetWingsPage()
    {
        hostileSection = null; hostileEmptyCard = null; wingsPager = null; wingPage = 0;
        wingRows.Clear(); Array.Clear(wingPortraitKeys, 0, wingPortraitKeys.Length); aceSigSet = false;
    }

    private void BuildAceWatch(AvFlow p)
    {
        hostileSection = p.Section(AvIcon.Skull, MfdStrings.Squadron.AceWatch, null);
        hostileEmptyCard = p.Add(new AvEmpty(p.Content, AvIcon.Skull, MfdPlate.Ace, MfdStrings.Squadron.NoAceWingsOnRecord, MfdStrings.Squadron.NoAceWingsHint, artSide: 108f));
        for (int i = 0; i < WingRowsPerPage; i++) wingRows.Add(p.Add(new HostileWingCard(p.Content)));
        wingsPager = p.Add(new AceWatchPager(p.Content,
            () => { wingPage = Math.Max(0, wingPage - 1); RefreshSoon(); },
            () => { int count = squad != null ? squad.EnemyWingCount : 0; if ((wingPage + 1) * WingRowsPerPage < count) wingPage++; RefreshSoon(); }));
    }

    private void RefreshAceWatch()
    {
        if (hostileSection == null) return;
        if (!SquadActive)
        {
            hostileSection.SetShown(false);
            hostileEmptyCard.SetShown(false);
            wingsPager.SetShown(false);
            for (int i = 0; i < wingRows.Count; i++) wingRows[i].SetShown(false);
            aceSigSet = false;
            return;
        }
        hostileSection.SetShown(true);
        bool hunted = squad != null && squad.HuntActive;
        int count = Math.Max(0, squad != null ? squad.EnemyWingCount : 0);
        wingPage = Math.Min(wingPage, Math.Max(0, (count - 1) / WingRowsPerPage));
        int first = wingPage * WingRowsPerPage, last = Math.Min(first + WingRowsPerPage, count);
        int sig = Mix(Mix(Mix(17, count), wingPage), hunted ? 1 : 0);
        for (int i = first; i < last; i++)
        {
            EnemyWingView w = squad.GetEnemyWing(i);
            sig = Mix(Mix(Mix(Mix(sig, w.Tier), w.MembersAlive), w.MemberCount), w.AbilityMask);
            sig = Mix(Mix(Mix(Mix(sig, w.Returns), w.Skill), w.Symbol), w.WingName);
            sig = Mix(Mix(Mix(sig, w.AceName), w.TargetName), w.Status);
        }
        if (aceSigSet && sig == aceSig) return;
        aceSigSet = true; aceSig = sig;
        string aceSummary = count == 0 ? ""
            : count == 1 ? MfdStrings.Squadron.OneEnemyAceWing
            : MfdStrings.Squadron.AceWingPageSummary(AvNum.Thousands(first + 1), AvNum.Thousands(count));
        hostileSection.SetCaption(hunted ? (aceSummary.Length > 0 ? MfdStrings.Squadron.HuntActive(aceSummary) : MfdStrings.Squadron.HuntActiveLabel) : aceSummary);
        hostileEmptyCard.SetShown(count == 0); wingsPager.SetShown(count > WingRowsPerPage);
        wingsPager.Set(wingPage, count);
        int faction = PortraitFactions.OpposingLocal;
        for (int i = 0; i < wingRows.Count; i++)
        {
            HostileWingCard card = wingRows[i];
            bool visible = first + i < count;
            card.SetShown(visible);
            if (!visible) continue;
            EnemyWingView wing = squad.GetEnemyWing(first + i);
            card.Set(wing.AceName,
                MfdStrings.Squadron.AceWingMeta(AvNum.Thousands(wing.Tier), wing.Skill, wing.Returns > 0, AvNum.Thousands(wing.Returns)),
                wing.MembersAlive, wing.MemberCount, wing.TargetName, wing.Tier, wing.AbilityMask & AceSkillCatalog.MaskWindow);
            string portraitKey = wing.AceName + "|" + faction;
            if (!string.Equals(wingPortraitKeys[i], portraitKey, StringComparison.Ordinal))
            {
                wingPortraitKeys[i] = portraitKey;
                string ace = wing.AceName ?? string.Empty;
                int separator = ace.IndexOf(" / ", StringComparison.Ordinal);
                string name = separator < 0 ? ace : ace.Substring(0, separator);
                string handle = separator < 0 ? string.Empty : ace.Substring(separator + 3);
                card.SetPortrait(WingRosterState.PersonnelPortrait(name, handle, PortraitRole.Pilot, faction));
            }
        }
    }

    private sealed class PilotIdCard : AvPart
    {
        private static Sprite equipmentArt;
        private const float CardH = 138f, PortraitW = 132f, EmblemW = 54f, Pad = 10f;
        private readonly AvFrame frame;
        private readonly Image identityRule;
        private readonly AvPortrait portrait, emblem;
        private readonly TMP_Text profileTag, callsignText, nameLine, rankCaption, rankTitle, generationText, statusText, squadronText;
        private readonly AvChip stateChip;
        private AvState status = AvState.Info;
        private AvSlot lastSlot;
        private bool placed;

        public PilotIdCard(RectTransform parent)
        {
            Rect = AvLay.Child(parent, "PilotIdentity");
            frame = AvFrame.Add(Rect, "Frame", default(AvChamfer)); frame.Radius = 0f; frame.Stroke = 0f; frame.Bracket = 0f; AvLay.Fill(frame.rectTransform);
            identityRule = AvLay.Solid(Rect, "Identity rule", Color.clear);
            profileTag = AvText.Make(Rect, "ProfileTag", AvTextRole.Label, MfdStrings.Squadron.Pilot); AvText.Fit(profileTag, false);
            stateChip = new AvChip(Rect);
            portrait = new AvPortrait(Rect, "Pilot", MfdStrings.Squadron.NoVisual, PortraitW, 0f);
            callsignText = AvText.Make(Rect, "Callsign", AvTextRole.Headline); AvText.Fit(callsignText, false);
            nameLine = AvText.Make(Rect, "Name", AvTextRole.ProseSmall); AvText.Fit(nameLine, false);
            rankCaption = AvText.Make(Rect, "RankCaption", AvTextRole.Label, MfdStrings.Squadron.Rank, TextAlignmentOptions.MidlineLeft); AvText.Fit(rankCaption, false);
            rankTitle = AvText.Make(Rect, "RankTitle", AvTextRole.Head, "", TextAlignmentOptions.MidlineLeft); AvText.Fit(rankTitle, false);
            generationText = AvText.Make(Rect, "Generation", AvTextRole.DataSmall); AvText.Fit(generationText, false);
            statusText = AvText.Make(Rect, "Status", AvTextRole.ProseSmall); AvText.Fit(statusText, false);
            emblem = new AvPortrait(Rect, "Emblem", MfdStrings.Squadron.NoArt, EmblemW, 0f) { Cover = false };
            squadronText = AvText.Make(Rect, "Squadron", AvTextRole.ProseSmall, "", TextAlignmentOptions.Top, true); AvText.Fit(squadronText, true);
            Restyle();
        }

        public void Set(string profileTagText, string callsign, string name, string rankText,
            string generation, string statusLine, AvState statusState, Sprite photo, Sprite emblemSprite,
            string squadron, AvState state, string stateWord)
        {
            bool layoutChanged = AvText.Set(profileTag, profileTagText) | AvText.Set(rankTitle, rankText);
            AvText.Set(callsignText, callsign); AvText.Set(nameLine, name);
            AvText.Set(generationText, generation); AvText.Set(statusText, statusLine);
            if (statusState != status) { status = statusState; Restyle(); }
            if (photo == null && equipmentArt == null)
            {
                Texture2D texture = AvBundle.Illustration("pilot-helmet");
                if (texture != null) equipmentArt = Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height), new Vector2(0.5f, 0.5f));
            }
            portrait.Set(photo != null ? photo : equipmentArt);
            emblem.Set(emblemSprite); AvText.Set(squadronText, squadron ?? "");
            bool showChip = !string.IsNullOrEmpty(stateWord);
            layoutChanged |= stateChip.Shown != showChip;
            stateChip.SetShown(showChip);
            if (showChip) stateChip.Set(stateWord, state);
            if (layoutChanged && placed) Place(lastSlot);
        }

        public override float Measure(float width) => CardH;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            lastSlot = s;
            placed = true;
            bool narrow = s.W < 356f;
            float photo = narrow ? Mathf.Clamp(s.W * .25f, 48f, 82f) : PortraitW;
            float photoX = narrow ? Pad : 3f;
            float crest = narrow ? 30f : EmblemW;
            float emblemColumn = narrow ? 56f : 84f;
            float emblemX = s.W - emblemColumn - Pad;
            float x = photoX + photo + 10f;
            float w = Mathf.Max(1f, emblemX - x - 8f);
            portrait.Place(new AvSlot(photoX, narrow ? Pad : (s.H - photo) * .5f, photo, photo));
            emblem.Place(new AvSlot(emblemX + (emblemColumn - crest) * .5f, Pad, crest, crest));
            AvLay.Place(squadronText.rectTransform, emblemX, Pad + crest + 4f, emblemColumn, narrow ? 34f : 58f);
            float chipW = stateChip.Shown ? Mathf.Min(w * .5f, stateChip.PreferredWidth) : 0f;
            if (stateChip.Shown) stateChip.Place(new AvSlot(x + w - chipW, Pad, chipW, 18f));
            AvLay.Place(profileTag.rectTransform, x, Pad, Mathf.Max(1f, w - chipW - 4f), 15f);
            AvLay.Place(callsignText.rectTransform, x, Pad + 16f, w, 31f);
            AvLay.Place(nameLine.rectTransform, x, Pad + 47f, w, 18f);
            float lowerX = narrow ? Pad : x;
            // A wrapped squadron name owns the full crest column on the standard panel.
            float lowerW = narrow ? s.W - 2f * Pad : w;
            AvLay.Place(identityRule.rectTransform, lowerX, 82f, lowerW, 1f);
            float rankW = Mathf.Min(lowerW * .52f, 140f);
            AvLay.Place(rankCaption.rectTransform, lowerX, 87f, rankW, 14f);
            AvLay.Place(rankTitle.rectTransform, lowerX, 104f, rankW, 22f);
            float gx = lowerX + rankW + 8f, gw = Mathf.Max(1f, lowerW - rankW - 8f);
            AvLay.Place(generationText.rectTransform, gx, 86f, gw, 16f);
            AvLay.Place(statusText.rectTransform, gx, 104f, gw, 22f);
        }

        public override void Restyle()
        {
            frame.Paint(Color.clear, Color.clear);

            identityRule.color = AvInk.Hairline;
            profileTag.color = AvInk.Select;
            callsignText.color = AvInk.Ink; nameLine.color = AvInk.Dim;
            rankCaption.color = AvInk.Dim; rankTitle.color = AvInk.Ink;
            generationText.color = AvInk.Dim;
            statusText.color = status == AvState.Info ? AvInk.Ink : SqdTone.Text(status);
            squadronText.color = AvInk.Dim; portrait.Restyle(); emblem.Restyle(); stateChip.Restyle();
        }
    }

    private sealed class HostileWingCard : AvPart
    {
        private const float CardH = 108f, PortraitW = 64f, TextX = 88f, Pad = 12f;
        private const int ThreatPips = 5;
        private readonly AvFrame frame;
        private readonly AvPortrait portrait;
        private readonly TMP_Text aceTag, aceName, skill, threatWord, members, target;
        private readonly AvFrame[] pips = new AvFrame[ThreatPips];
        private readonly AvGaugeGraphic aliveBar;
        private readonly AvFrame[] badgeFrames = new AvFrame[AceSkillCatalog.MaximumSkills];
        private readonly TMP_Text[] badgeText = new TMP_Text[AceSkillCatalog.MaximumSkills];
        private AvState state = AvState.Inert;
        private int threat, mask;
        private float aliveFraction;
        private AvSlot lastSlot;
        private bool placed;

        public HostileWingCard(RectTransform parent)
        {
            Rect = AvLay.Child(parent, "HostileWing");
            frame = AvFrame.Add(Rect, "Frame", default(AvChamfer)); frame.Radius = 0f; frame.Stroke = 1f; frame.Bracket = 0f; AvLay.Fill(frame.rectTransform);
            portrait = new AvPortrait(Rect, "Ace", MfdStrings.Squadron.NoArt, PortraitW, 0f);
            aceTag = AvText.Make(Rect, "AceTag", AvTextRole.Label, MfdStrings.Squadron.Ace, TextAlignmentOptions.MidlineLeft); AvText.Fit(aceTag, false);
            aceName = AvText.Make(Rect, "AceName", AvTextRole.Title, "", TextAlignmentOptions.MidlineLeft); AvText.Fit(aceName, false);
            skill = AvText.Make(Rect, "Skill", AvTextRole.DataSmall, "", TextAlignmentOptions.MidlineLeft); AvText.Fit(skill, false);
            threatWord = AvText.Make(Rect, "ThreatWord", AvTextRole.Label, "", TextAlignmentOptions.MidlineRight); AvText.Fit(threatWord, false);
            for (int i = 0; i < pips.Length; i++) { pips[i] = AvFrame.Add(Rect, "Pip" + i, default(AvChamfer)); pips[i].Radius = 0f; pips[i].Stroke = 0f; }
            members = AvText.Make(Rect, "Members", AvTextRole.DataSmall, "", TextAlignmentOptions.MidlineRight); AvText.Fit(members, false);
            aliveBar = SqdTone.MakeSegments(Rect, "Alive", 10, 1.5f);
            target = AvText.Make(Rect, "Target", AvTextRole.ProseSmall, "", TextAlignmentOptions.MidlineLeft); AvText.Fit(target, false);
            for (int i = 0; i < badgeText.Length; i++)
            {
                badgeFrames[i] = AvFrame.Add(Rect, "BadgeFrame" + i, default(AvChamfer)); badgeFrames[i].Radius = 0f; badgeFrames[i].Stroke = 0f;
                badgeText[i] = AvText.Make(Rect, "Badge" + i, AvTextRole.Micro, AceSkillCatalog.All[i].Code, TextAlignmentOptions.Center);
                AvText.Fit(badgeText[i], false);
            }
            Restyle();
        }

        public void SetPortrait(Sprite sprite) => portrait.Set(sprite);

        public void Set(string nameText, string skillLine, int alive, int total, string targetName, int tier, int abilityMask)
        {
            AvBind.Text(aceName, nameText ?? "");
            AvBind.Text(skill, skillLine);
            AvBind.Text(members, MfdStrings.Squadron.Alive(AvNum.Thousands(alive), AvNum.Thousands(total)));
            aliveFraction = total <= 0 ? 0f : Mathf.Clamp01(alive / (float)total);
            AvBind.Text(target, alive <= 0 ? MfdStrings.Squadron.WingNoLongerActive
                : string.IsNullOrEmpty(targetName) ? MfdStrings.Squadron.TargetNormalOperations : MfdStrings.Squadron.Target(targetName));
            threat = Mathf.Clamp(tier, 1, ThreatPips); AvBind.Text(threatWord, ThreatWordOf(threat));
            mask = abilityMask;
            for (int i = 0; i < badgeText.Length; i++)
            {
                bool active = AceSkillCatalog.Has(mask, i);
                AvBind.Active(badgeText[i], active); AvBind.Active(badgeFrames[i], active);
            }
            state = alive <= 0 ? AvState.Inert : !string.IsNullOrEmpty(targetName) ? AvState.Danger : AvState.Caution;
            if (placed) Place(lastSlot);
            Restyle();
        }

        private static string ThreatWordOf(int level) =>
            level == 1 ? MfdStrings.Squadron.Low : level == 2 ? MfdStrings.Squadron.Mod : level == 3 ? MfdStrings.Squadron.High : level == 4 ? MfdStrings.Squadron.Severe : MfdStrings.Squadron.Extreme;

        public override float Measure(float width) => CardH;

        public override void Place(AvSlot s)
        {
            base.Place(s); lastSlot = s; placed = true;
            float tw = s.W - TextX - Pad;
            portrait.Place(new AvSlot(Pad, Pad, PortraitW, PortraitW));
            const float pipSize = 8f, pipGap = 2f;
            float pipsW = pips.Length * pipSize + (pips.Length - 1) * pipGap;
            float px0 = s.W - Pad - pipsW;
            for (int i = 0; i < pips.Length; i++) AvLay.Place(pips[i].rectTransform, px0 + i * (pipSize + pipGap), Pad + 6f, pipSize, pipSize);
            AvLay.Place(threatWord.rectTransform, px0 - 80f, Pad, 74f, 20f);
            AvLay.Place(aceTag.rectTransform, TextX, Pad, 34f, 20f);
            AvLay.Place(aceName.rectTransform, TextX + 38f, Pad, Mathf.Max(40f, px0 - 80f - TextX - 42f), 20f);
            AvLay.Place(skill.rectTransform, TextX, Pad + 22f, tw, 16f);
            const float barW = 74f;
            float row3Y = Pad + 42f;
            AvBind.Place(aliveBar.rectTransform, TextX, row3Y + 6f, Mathf.Max(24f, tw - barW - 8f), 4f);
            AvLay.Place(members.rectTransform, s.W - Pad - barW, row3Y, barW, 16f);
            float row4Y = Pad + 62f;
            float bx = s.W - Pad;
            for (int i = badgeText.Length - 1; i >= 0; i--)
            {
                if (!AceSkillCatalog.Has(mask, i)) continue;
                float bw = Mathf.Clamp(AvText.Width(badgeText[i]) + 14f, 48f, 76f);
                bx -= bw;
                AvLay.Place(badgeFrames[i].rectTransform, bx, row4Y + 1f, bw, 18f);
                AvLay.Place(badgeText[i].rectTransform, bx, row4Y + 1f, bw, 18f);
                bx -= 4f;
            }
            AvLay.Place(target.rectTransform, TextX, row4Y, Mathf.Max(40f, bx - TextX), 20f);
        }

        public override void Restyle()
        {
            Color rd = state == AvState.Inert ? AvInk.Dim : AvInk.State(state);
            Color s3 = AvStyleHost.FuiColor("surface-raised", AvTheme.SurfaceRaised);
            Color s4 = AvStyleHost.FuiColor("inert", AvTheme.Hairline);

            AvRowChrome.Flat(frame);
            frame.SetLeftBar(state == AvState.Danger ? 3f : 0f, rd);
            AvBind.Color(aceTag, rd); AvBind.Color(aceName, AvInk.Ink);
            AvBind.Color(skill, AvInk.Dim); AvBind.Color(threatWord, rd);
            for (int i = 0; i < pips.Length; i++) pips[i].Paint(i < threat && state != AvState.Inert ? rd : s4, Color.clear);
            AvBind.Color(members, AvInk.Ink); SqdTone.SetBar(aliveBar, aliveFraction, rd);
            AvBind.Color(target, state == AvState.Danger ? rd : AvInk.Dim);
            for (int i = 0; i < badgeText.Length; i++)
            { AvBind.Color(badgeText[i], AvInk.Dim); badgeFrames[i].Paint(s3, Color.clear); }
            portrait.Restyle();
        }
    }

    private sealed class AceWatchPager : AvPart
    {
        private const float BtnW = 108f, RowH = 26f;
        public readonly AvControl Prev, Next;
        private readonly TMP_Text counter;

        public AceWatchPager(RectTransform parent, Action onPrev, Action onNext)
        {
            Rect = AvLay.Child(parent, "AceWatchPager");
            Prev = AvControl.Make(Rect, new AvControl.Spec(MfdStrings.Squadron.Previous, onPrev, AvButtonStyle.Quiet));
            Prev.SingleLine(); Prev.Bracket = 0f;
            Next = AvControl.Make(Rect, new AvControl.Spec(MfdStrings.Squadron.Next, onNext, AvButtonStyle.Quiet));
            Next.SingleLine(); Next.Bracket = 0f;
            counter = AvText.Make(Rect, "Counter", AvTextRole.DataSmall, "1 / 1", TextAlignmentOptions.Center);
            AvText.Fit(counter, false);
            Restyle();
        }

        public void Set(int page, int total)
        {
            Prev.Interactable = page > 0;
            Next.Interactable = page + 1 < total;
            AvText.Set(counter, MfdStrings.Squadron.Ratio(AvNum.Thousands(page + 1), AvNum.Thousands(Math.Max(1, total))));
        }

        public override float Measure(float width) => RowH;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            AvLay.Place(Prev.Rect, 0f, 0f, BtnW, s.H);
            AvLay.Place(counter.rectTransform, BtnW + 8f, 0f, Mathf.Max(40f, s.W - 2f * BtnW - 16f), s.H);
            AvLay.Place(Next.Rect, s.W - BtnW, 0f, BtnW, s.H);
        }

        public override void Restyle()
        {
            counter.color = AvInk.Dim;
            Prev.Restyle(); Next.Restyle();
        }
    }
}

internal static class PilotTitleCatalog
{
    private static readonly string[] Titles =
    {
        MfdStrings.Squadron.TitleRookie,
        MfdStrings.Squadron.TitleSeasoned,
        MfdStrings.Squadron.TitleVeteran,
        MfdStrings.Squadron.TitleAce,
        MfdStrings.Squadron.TitleLegend,
    };

    public static string TitleFor(int pilotScore, int scorePerPoint, int maximumPoints)
    {
        long span = (long)scorePerPoint * maximumPoints;
        if (span <= 0 || pilotScore <= 0) return Titles[0];
        float fraction = Math.Min(1f, pilotScore / (float)span);
        int index = (int)(fraction * (Titles.Length - 1) + 0.5f);
        return Titles[Math.Max(0, Math.Min(Titles.Length - 1, index))];
    }
}
