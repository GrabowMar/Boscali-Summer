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
using BoscaliSummer.Features.Wing.Configuration;
using BoscaliSummer.Features.Wing.Domain;
using BoscaliSummer.Features.Wing.Runtime;

namespace BoscaliSummer.Features.Wing.Presentation;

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
        : base(MfdSlots.Sqd, "PILOT", "Pilot", true, MfdMount.Wrap | MfdMount.Plate,
            (AvIcon.User, "PILOT"), (AvIcon.Star, "SKILLS"), (AvIcon.Pencil, "STUDIO"))
    {
        ShortName = "PILOT";
        Rail = new MfdRailInfo("PILOT", AvIcon.Pilot, MfdRailGroup.Sortie, 1);
        progression = manager; squad = squadView; settings = wingSettings;
        emblem = EmblemDesign.Parse(settings?.Emblem?.Value, EmblemDesign.Default);
        squadronName = settings?.SquadronName?.Value ?? "BOSCALI SUMMER";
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
        SyncTabs();
        SetViewOpen(Visible && ProgressionActive);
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
        AttachTabHelp(TabBar);
        BuildPilotPage(console.Page(TabPilot));
        BuildSkillsPage(console.Page(TabSkills));
        studioPageFlow = console.Page(TabStudio);
        console.Orders(TabPilot, ProgressionActive
            ? "Free picks are spent on SKILLS. Tier sets an ace wing's threat; its badges say what it can do to you."
            : "Squadron pilot dossier and known hostile ace wings.");
        console.Orders(TabSkills, "Tap an open grade to read what it buys, then commit it. One pick, no undo.");
        console.Orders(TabStudio, "Roll fresh proofs and tap one to adopt it; FLY AS picks which saved pilot the dossier shows.");
        SyncTabs();
    }

    private static void AttachTabHelp(AvTabBar bar)
    {
        string[] hints =
        {
            "PILOT: your dossier. ID card, this sortie, the pick ledger and the known hostile ace wings with their threat, skills and who they are hunting.",
            "SKILLS: the OPS skill tree, three lanes of six grades. Tap an open grade, read what it buys, then unlock it. One pick, no undo.",
            "STUDIO: the squadron's pilots and their files, the pilot studio, the squadron emblem and name. Saved pilots and art stay on this machine.",
        };
        AvControl[] tabs = bar.Rect.GetComponentsInChildren<AvControl>(true);
        for (int i = 0; i < tabs.Length && i < hints.Length; i++) tabs[i].Help = hints[i];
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
            : bypass ? "DEBUG BYPASS — EVERY GRADE OPEN" : progression != null ? progression.LastResult : string.Empty;
        bool hunted = SquadActive && squad != null && squad.HuntActive;
        if (hunted && (!string.Equals(baseLine, huntBase, StringComparison.Ordinal) || huntLine == null))
        { huntBase = baseLine; huntLine = "ACE HUNT ACTIVE · " + (string.IsNullOrEmpty(baseLine) ? "an ace is after you." : baseLine); }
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
        string profileKey = settings?.PilotProfile?.Value ?? string.Empty;
        if (!string.Equals(localProfileKey, profileKey, StringComparison.OrdinalIgnoreCase))
        { localProfileKey = profileKey; profilePortrait = null; portraitKind = 0; }
        hasLocalProfile = !string.IsNullOrEmpty(profileKey) && WingRosterState.TryGetCustomPilot(profileKey, out localProfile);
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

    private PilotIdCard pilotIdentity;
    private AvSection pickSection;
    private PilotBackgroundRow pilotBackground;
    private SqdStatRow logStats, sortieStats, pickStats;
    private const int LogSortie = 0, LogTime = 1, LogFuel = 2, LogDeaths = 3;
    private const int SortieAirframe = 0, SortieCondition = 1, SortieLife = 2, SortieMission = 3;
    private const int PickNext = 0, PickAce = 1, PickLedger = 2;
    private int idSig, ledgerSig;
    private const string NoBackground = "No service background on file. One can be written in the Wing Command pilot studio.";
    private bool idSigSet, ledgerSigSet;
    private string lastBackground, lastAirframe, airframeText, fuelText, genText, clockText, deathsText, sortieText, missionScoreText;
    private int lastGen = int.MinValue, lastClock = -1, lastDeaths = int.MinValue, lastSortie = int.MinValue, lastMissionScore = int.MinValue, lastFuel = -1;

    private void ResetPilotPage()
    {
        pilotIdentity = null; pickSection = null;
        pilotBackground = null; logStats = sortieStats = pickStats = null; idSigSet = ledgerSigSet = false;
        lastBackground = lastAirframe = airframeText = fuelText = genText = clockText = deathsText = sortieText = missionScoreText = null;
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
        pilotIdentity = p.Add(new PilotIdCard(p.Content));
        pilotBackground = p.Add(new PilotBackgroundRow(p.Content));
        pilotBackground.Set(NoBackground, true);
        p.Section(AvIcon.ListDetails, "Flight log", "This sortie");
        logStats = SqdStatRow.AddTo(p,
            ("SORTIE", AvIcon.FlightPath),
            ("MISSION", AvIcon.Clock),
            ("FUEL", AvIcon.Gauge),
            ("DEATHS", AvIcon.Skull));
        sortieStats = SqdStatRow.AddTo(p,
            ("AIRFRAME", AvIcon.Plane),
            ("CONDITION", AvIcon.Shield),
            ("LIFE MODE", AvIcon.Heart),
            ("SCORE", AvIcon.Star));
        sortieStats.SetHelp(0, "This sortie: the airframe you fly, its condition, whether you respawn or have one life, and the mission score the pick ladder is built from.");
        pickSection = p.Section(AvIcon.Star, "Pick ledger", "skill picks");
        pickStats = SqdStatRow.AddTo(p,
            ("NEXT PICK", AvIcon.Stack2),
            ("ACE BONUS", AvIcon.Crown),
            ("FREE / EARNED", AvIcon.Bolt));
        BuildAceWatch(p);
    }

    private void RefreshPilotPage(bool bypass, int pilotScore, int bonus)
    {
        if (pilotIdentity == null) return;
        bool progOn = ProgressionActive, squadOn = SquadActive;
        PilotView pilot = squadOn && squad != null ? squad.Pilot : default;
        bool profile = hasLocalProfile && !string.IsNullOrEmpty(localProfile.Callsign);
        string callsign = profile ? localProfile.Callsign : pilot.Callsign;
        string name = profile ? localProfile.Name : pilot.Name;
        string background = profile && !string.IsNullOrEmpty(localProfile.Background) ? localProfile.Background : pilot.Background;
        Aircraft playerAircraft = GameManager.GetLocalPlayer<Player>(out Player localPlayer) && localPlayer != null ? localPlayer.Aircraft : null;

        if (!string.Equals(lastBackground, background, StringComparison.Ordinal))
        { lastBackground = background; bool emptyBg = string.IsNullOrEmpty(background); pilotBackground.Set(emptyBg ? NoBackground : background, emptyBg); }

        Sprite portraitSprite = PlayerPortrait(name, callsign);
        int rank = progOn && progression != null ? progression.Rank : (localPlayer != null ? localPlayer.PlayerRank : 0);
        bool kia = pilot.Status != null && pilot.Status.Contains("KIA", StringComparison.OrdinalIgnoreCase);
        int sig = 17;
        sig = Mix(sig, callsign); sig = Mix(sig, name); sig = Mix(sig, pilot.Status); sig = Mix(sig, squadronName);
        sig = Mix(sig, rank); sig = Mix(sig, pilotScore); sig = Mix(sig, pilot.Generation);
        sig = Mix(sig, (profile ? 1 : 0) | (bypass ? 2 : 0) | (kia ? 4 : 0) | (playerAircraft != null ? 8 : 0) | (progOn ? 16 : 0));
        sig = Mix(sig, portraitSprite == null ? 0 : portraitSprite.GetInstanceID());
        sig = Mix(sig, emblemSprite == null ? 0 : emblemSprite.GetInstanceID());
        if (!idSigSet || sig != idSig)
        {
            idSigSet = true; idSig = sig;
            string pilotTitle = progOn && progression != null
                ? PilotTitleCatalog.TitleFor(pilotScore, progression.ScorePerPoint, progression.MaximumPoints)
                : "Pilot";
            if (genText == null || pilot.Generation != lastGen) { lastGen = pilot.Generation; genText = "Gen " + AvNum.Thousands(lastGen); }
            pilotIdentity.Set(profile ? "IDF // PERSONNEL JACKET · LOCAL" : "IDF // PERSONNEL JACKET",
                string.IsNullOrEmpty(callsign) ? "Record pending" : callsign, string.IsNullOrEmpty(name) ? "—" : name,
                rank > 0 ? pilotTitle + " · R" + AvNum.Thousands(rank) : pilotTitle,
                genText, string.IsNullOrEmpty(pilot.Status) ? "Fit to fly" : pilot.Status,
                kia ? AvState.Danger : playerAircraft != null ? AvState.Ready : AvState.Info, portraitSprite, emblemSprite,
                string.IsNullOrEmpty(squadronName) ? "No squadron" : squadronName,
                bypass ? AvState.Caution : kia ? AvState.Danger : AvState.Ready, bypass ? "Debug" : kia ? "KIA" : "Active");
        }
        if (playerAircraft != null)
        {
            string airframe = playerAircraft.definition != null ? playerAircraft.definition.unitName : playerAircraft.unitName;
            if (!string.Equals(airframe, lastAirframe, StringComparison.Ordinal) || airframeText == null)
            { lastAirframe = airframe; airframeText = string.IsNullOrEmpty(airframe) ? "AIRCRAFT" : airframe.ToUpperInvariant(); }
            sortieStats.Set(SortieAirframe, airframeText, state: AvState.Inert);
            bool disabled = playerAircraft.disabled;
            float cond01 = ComputeCondition01(playerAircraft);
            AvState condState = disabled || cond01 < 0.25f ? AvState.Danger : cond01 < 0.50f ? AvState.Caution : AvState.Ready;
            sortieStats.Set(SortieCondition, disabled ? "DISABLED" : playerAircraft.IsLanded() ? "LANDED" : "AIRBORNE", state: condState, fill01: cond01);
            float fuel = Mathf.Clamp01(AircraftReadout.Fuel(playerAircraft));
            int fuelPct = Mathf.RoundToInt(fuel * 100f);
            if (fuelPct != lastFuel || fuelText == null) { lastFuel = fuelPct; fuelText = AvNum.Percent(fuel); }
            AvState fuelState = fuel >= 0.50f ? AvState.Ready : fuel >= 0.25f ? AvState.Info : fuel >= 0.15f ? AvState.Caution : AvState.Danger;
            logStats.Set(LogFuel, fuelText, state: fuelState, fill01: fuel);
            logStats.Set(LogSortie, Num((int)playerAircraft.sortieScore, ref lastSortie, ref sortieText), state: AvState.Inert);
        }
        else
        {
            sortieStats.Set(SortieAirframe, "NO AIRCRAFT", state: AvState.Inert);
            sortieStats.Set(SortieCondition, "GROUND", state: AvState.Inert, fill01: 0f);
            logStats.Set(LogFuel, "—", state: AvState.Inert, fill01: 0f);
            logStats.Set(LogSortie, "—", state: AvState.Inert);
        }

        int clock = Mathf.FloorToInt(Time.timeSinceLevelLoad);
        if (clock != lastClock || clockText == null) { lastClock = clock; clockText = AvNum.Clock(clock); }
        logStats.Set(LogTime, clockText, state: AvState.Inert);
        logStats.Set(LogDeaths, Num(pilot.Deaths, ref lastDeaths, ref deathsText), state: pilot.Deaths > 0 ? AvState.Caution : AvState.Inert);
        sortieStats.Set(SortieLife, !squadOn ? "INACTIVE" : pilot.Respawns ? "RESPAWNING" : "ONE LIFE",
            state: !squadOn ? AvState.Inert : pilot.Respawns ? AvState.Info : AvState.Caution);
        int missionScore = progOn && progression != null ? progression.Score : (localPlayer != null ? Mathf.RoundToInt(localPlayer.PlayerScore) : 0);
        sortieStats.Set(SortieMission, Num(missionScore, ref lastMissionScore, ref missionScoreText), state: AvState.Inert);

        pickSection.SetShown(progOn);
        pickStats.SetShown(progOn);
        if (progOn && progression != null)
        {
            int toNext = PerkPoints.RemainingToNext(pilotScore, progression.ScorePerPoint);
            int earned = progression.EarnedPoints, available = progression.AvailablePoints;
            bool complete = earned >= progression.MaximumPoints || toNext < 0;
            int ledger = Mix(Mix(Mix(Mix(Mix(17, toNext), bonus), available), earned), (bypass ? 1 : 0) | (complete ? 2 : 0));
            if (ledger != ledgerSig || !ledgerSigSet)
            {
                ledgerSig = ledger; ledgerSigSet = true;
                int step = progression.ScorePerPoint;
                int inStep = step > 0 ? pilotScore % step : 0;
                float fill = complete ? 1f : step > 0 ? Mathf.Clamp01(inStep / (float)step) : 0f;
                pickStats.Set(PickNext, bypass ? "DEBUG" : complete ? "MAX" : AvNum.Thousands(inStep) + " / " + AvNum.Thousands(step),
                    state: bypass ? AvState.Caution : AvState.Info, fill01: bypass ? 1f : fill);
                pickStats.Set(PickAce, "+" + AvNum.Thousands(bonus), state: bonus > 0 ? AvState.Ready : AvState.Inert, fill01: bonus > 0 ? 1f : 0f);
                float availFill = bypass ? 1f : earned > 0 ? Mathf.Clamp01(available / (float)earned) : 0f;
                pickStats.Set(PickLedger, bypass ? "ALL" : AvNum.Thousands(available) + " / " + AvNum.Thousands(earned),
                    state: bypass || available > 0 ? AvState.Ready : AvState.Inert, fill01: availFill);
            }
        }
        else ledgerSigSet = false;
        RefreshAceWatch();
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
    private SqdAceEmptyView hostileEmptyCard;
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
        hostileSection = p.Section(AvIcon.Skull, "Ace watch", null);
        hostileEmptyCard = p.Add(new SqdAceEmptyView(p.Content));
        for (int i = 0; i < WingRowsPerPage; i++) wingRows.Add(p.Add(new HostileWingCard(p.Content)));
        wingsPager = p.Add(new AceWatchPager(p.Content,
            () => { wingPage = Math.Max(0, wingPage - 1); RefreshSoon(); },
            () => { int count = squad != null ? squad.EnemyWingCount : 0; if ((wingPage + 1) * WingRowsPerPage < count) wingPage++; RefreshSoon(); }));
        wingsPager.Prev.Help = "Show the previous hostile wing.";
        wingsPager.Next.Help = "Show the next hostile wing.";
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
        hostileSection.SetCaption((hunted ? "Hunt active · " : "") + (count == 0 ? "No aces filed"
            : count == 1 ? "1 enemy ace wing" : AvNum.Thousands(first + 1) + " of " + AvNum.Thousands(count) + " enemy ace wings"));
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
                "Tier " + AvNum.Thousands(wing.Tier) + " · skill " + wing.Skill + (wing.Returns > 0 ? " · return #" + AvNum.Thousands(wing.Returns) : " · first encounter"),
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

    private sealed class PilotBackgroundRow : AvPart
    {
        private const float KeyW = 132f, Gap = 10f, MinH = 34f, PadY = 6f;
        private readonly TMP_Text key, body;
        private readonly Image accentBar, hairline;
        private bool muted;

        public PilotBackgroundRow(RectTransform parent)
        {
            Rect = AvLay.Child(parent, "ServiceBackground");
            key = AvText.Make(Rect, "Key", AvTextRole.Label, "SERVICE BACKGROUND", TextAlignmentOptions.TopLeft);
            AvText.Fit(key, false); key.overflowMode = TextOverflowModes.Ellipsis;
            accentBar = AvLay.Solid(Rect, "AccentBar", Color.clear);
            body = AvText.Make(Rect, "Body", AvTextRole.Prose, "", TextAlignmentOptions.TopLeft, true);
            hairline = AvLay.Solid(Rect, "Hairline", Color.clear);
            Restyle();
        }

        public void Set(string text, bool isEmpty)
        {
            muted = isEmpty;
            if (AvText.Set(body, text)) Changed();
            Restyle();
        }

        public override float Measure(float width)
        {
            float bw = Mathf.Max(40f, width - KeyW - Gap);
            return Mathf.Max(MinH, AvText.Height(body, bw) + PadY * 2f + 2f);
        }

        public override void Place(AvSlot s)
        {
            base.Place(s);
            float innerH = Mathf.Max(16f, s.H - PadY * 2f);
            AvLay.Place(key.rectTransform, 0f, PadY + 1f, KeyW - 6f, innerH);
            AvLay.Place(accentBar.rectTransform, KeyW, PadY, 2f, innerH);
            AvLay.Place(body.rectTransform, KeyW + Gap, PadY, Mathf.Max(40f, s.W - KeyW - Gap), innerH);
            AvLay.Place(hairline.rectTransform, 0f, s.H - 1f, s.W, 1f);
        }

        public override void Restyle()
        {
            key.color = AvInk.Muted;
            accentBar.color = muted ? AvInk.Hairline : AvStyleHost.FuiColor("info", AvTheme.RailInfo).WithAlpha(0.65f);
            body.color = muted ? AvInk.Dim : AvInk.Ink;
            hairline.color = AvInk.Hairline;
        }
    }

    private sealed class PilotIdCard : AvPart
    {
        private static Sprite equipmentArt;
        private const float CardH = 116f, PortraitW = 92f, EmblemColW = 96f, EmblemW = 64f, Pad = 12f;
        private readonly AvFrame frame, rankFrame;
        private readonly AvPortrait portrait, emblem;
        private readonly TMP_Text profileTag, callsignText, nameLine, rankCaption, rankTitle, generationText, statusText, squadronText;
        private readonly AvChip stateChip;
        private AvState status = AvState.Info;
        private AvSlot lastSlot;
        private bool placed;

        public PilotIdCard(RectTransform parent)
        {
            Rect = AvLay.Child(parent, "PilotIdentity");
            frame = AvFrame.Add(Rect, "Frame", default(AvChamfer)); frame.Radius = 4f; frame.Stroke = 0f; frame.Bracket = 0f; AvLay.Fill(frame.rectTransform);
            profileTag = AvText.Make(Rect, "ProfileTag", AvTextRole.Label, "IDF // PERSONNEL JACKET"); AvText.Fit(profileTag, false);
            stateChip = new AvChip(Rect);
            portrait = new AvPortrait(Rect, "Pilot", "NO VISUAL", PortraitW, 4f) { Reticle = true };
            callsignText = AvText.Make(Rect, "Callsign", AvTextRole.Title); AvText.Fit(callsignText, false);
            nameLine = AvText.Make(Rect, "Name", AvTextRole.ProseSmall); AvText.Fit(nameLine, false);
            rankFrame = AvFrame.Add(Rect, "RankFrame", default(AvChamfer)); rankFrame.Radius = 3f; rankFrame.Stroke = 1f;
            rankCaption = AvText.Make(Rect, "RankCaption", AvTextRole.Label, "RANK", TextAlignmentOptions.MidlineLeft); AvText.Fit(rankCaption, false);
            rankTitle = AvText.Make(Rect, "RankTitle", AvTextRole.Head, "", TextAlignmentOptions.MidlineLeft); AvText.Fit(rankTitle, false);
            generationText = AvText.Make(Rect, "Generation", AvTextRole.DataSmall); AvText.Fit(generationText, false);
            statusText = AvText.Make(Rect, "Status", AvTextRole.ProseSmall); AvText.Fit(statusText, false);
            emblem = new AvPortrait(Rect, "Emblem", "NO ART", EmblemW, 32f) { RaisedBack = true };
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
            portrait.Help = photo != null ? "Pilot portrait from the local profile." : "Generic flight equipment illustration. The callsign and service record beside it identify your pilot.";
            emblem.Set(emblemSprite); AvText.Set(squadronText, squadron ?? ""); stateChip.Set(stateWord, state);
            if (layoutChanged && placed) Place(lastSlot);
        }

        public override float Measure(float width) => CardH;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            lastSlot = s;
            placed = true;
            portrait.Place(new AvSlot(Pad, Pad, PortraitW, PortraitW));
            float emblemColX = s.W - Pad - EmblemColW;
            emblem.Place(new AvSlot(emblemColX + (EmblemColW - EmblemW) * 0.5f, Pad, EmblemW, EmblemW));
            AvLay.Place(squadronText.rectTransform, emblemColX - 2f, Pad + EmblemW + 4f, EmblemColW + 4f, Mathf.Max(16f, s.H - Pad - EmblemW - 6f));
            float x = Pad + PortraitW + 12f, w = Mathf.Max(60f, emblemColX - 12f - x);
            float chipW = Mathf.Clamp(stateChip.PreferredWidth, 44f, 84f);
            float tagW = Mathf.Max(80f, Mathf.Min(w - chipW - 6f, AvText.Width(profileTag) + 4f));
            AvLay.Place(profileTag.rectTransform, x, Pad, tagW, 18f);
            stateChip.Place(new AvSlot(x + tagW + 6f, Pad - 2f, chipW, 22f));
            AvLay.Place(callsignText.rectTransform, x, Pad + 19f, w, 22f);
            AvLay.Place(nameLine.rectTransform, x, Pad + 40f, w, 16f);
            float rankY = Pad + 60f;
            float measuredRank = Mathf.Max(AvText.Width(rankTitle), (rankTitle.text != null ? rankTitle.text.Length : 0) * 7.5f);
            float rankW = Mathf.Clamp(measuredRank + 20f, 64f, w * 0.62f);
            AvLay.Place(rankFrame.rectTransform, x, rankY, rankW, 34f);
            AvLay.Place(rankCaption.rectTransform, x + 10f, rankY + 3f, rankW - 20f, 13f);
            AvLay.Place(rankTitle.rectTransform, x + 10f, rankY + 15f, rankW - 20f, 16f);
            float gx = x + rankW + 10f, gw = Mathf.Max(20f, w - rankW - 10f);
            AvLay.Place(generationText.rectTransform, gx, rankY + 2f, gw, 15f);
            AvLay.Place(statusText.rectTransform, gx, rankY + 17f, gw, 15f);
        }

        public override void Restyle()
        {
            frame.SetBracket(5f, AvInk.Select.WithAlpha(0.35f));
            frame.Paint(AvStyleHost.FuiColor("surface", AvTheme.Surface), Color.clear);
            rankFrame.Paint(Color.clear, AvInk.Frame);
            profileTag.color = AvInk.Muted;
            callsignText.color = AvInk.Ink; nameLine.color = AvInk.Dim;
            rankCaption.color = AvInk.Muted; rankTitle.color = AvInk.Ink;
            generationText.color = AvInk.Dim;
            statusText.color = status == AvState.Danger ? SqdTone.Text(status) : AvInk.Dim;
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
            frame = AvFrame.Add(Rect, "Frame", default(AvChamfer)); frame.Radius = 4f; frame.Stroke = 1f; frame.Bracket = 0f; AvLay.Fill(frame.rectTransform);
            portrait = new AvPortrait(Rect, "Ace", "NO ART", PortraitW, 4f) { Reticle = true };
            aceTag = AvText.Make(Rect, "AceTag", AvTextRole.Label, "ACE", TextAlignmentOptions.MidlineLeft); AvText.Fit(aceTag, false);
            aceName = AvText.Make(Rect, "AceName", AvTextRole.Head, "", TextAlignmentOptions.MidlineLeft); AvText.Fit(aceName, false);
            skill = AvText.Make(Rect, "Skill", AvTextRole.DataSmall, "", TextAlignmentOptions.MidlineLeft); AvText.Fit(skill, false);
            threatWord = AvText.Make(Rect, "ThreatWord", AvTextRole.Label, "", TextAlignmentOptions.MidlineRight); AvText.Fit(threatWord, false);
            for (int i = 0; i < pips.Length; i++) { pips[i] = AvFrame.Add(Rect, "Pip" + i, default(AvChamfer)); pips[i].Radius = 1f; pips[i].Stroke = 0f; }
            members = AvText.Make(Rect, "Members", AvTextRole.DataSmall, "", TextAlignmentOptions.MidlineRight); AvText.Fit(members, false);
            aliveBar = SqdTone.MakeSegments(Rect, "Alive", 10, 1.5f);
            target = AvText.Make(Rect, "Target", AvTextRole.ProseSmall, "", TextAlignmentOptions.MidlineLeft); AvText.Fit(target, false);
            for (int i = 0; i < badgeText.Length; i++)
            {
                badgeFrames[i] = AvFrame.Add(Rect, "BadgeFrame" + i, default(AvChamfer)); badgeFrames[i].Radius = 9f; badgeFrames[i].Stroke = 0f;
                badgeText[i] = AvText.Make(Rect, "Badge" + i, AvTextRole.ProseSmall, AceSkillCatalog.All[i].Code, TextAlignmentOptions.Center);
                AvText.Fit(badgeText[i], false); AvText.Size(badgeText[i], AvTypeScale.Floor);
            }
            Restyle();
        }

        public void SetPortrait(Sprite sprite) => portrait.Set(sprite);

        public void Set(string nameText, string skillLine, int alive, int total, string targetName, int tier, int abilityMask)
        {
            AvBind.Text(aceName, nameText ?? "");
            AvBind.Text(skill, skillLine);
            AvBind.Text(members, AvNum.Thousands(alive) + " / " + AvNum.Thousands(total) + " alive");
            aliveFraction = total <= 0 ? 0f : Mathf.Clamp01(alive / (float)total);
            AvBind.Text(target, alive <= 0 ? "Wing no longer active"
                : string.IsNullOrEmpty(targetName) ? "Target: Normal operations" : "Target: " + targetName);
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
            level == 1 ? "LOW" : level == 2 ? "MOD" : level == 3 ? "HIGH" : level == 4 ? "SEVERE" : "EXTREME";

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
            AvLay.Place(threatWord.rectTransform, px0 - 64f, Pad, 58f, 20f);
            AvLay.Place(aceTag.rectTransform, TextX, Pad, 26f, 20f);
            AvLay.Place(aceName.rectTransform, TextX + 30f, Pad, Mathf.Max(40f, px0 - 64f - TextX - 34f), 20f);
            AvLay.Place(skill.rectTransform, TextX, Pad + 22f, tw, 16f);
            const float barW = 74f;
            float row3Y = Pad + 42f;
            AvBind.Place(aliveBar.rectTransform, TextX, row3Y + 6f, Mathf.Max(24f, tw - barW - 8f), 4f);
            SqdTone.SetBar(aliveBar, aliveFraction, AvInk.State(AvState.Danger));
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
            Color rd = AvInk.State(AvState.Danger);
            Color s2 = AvStyleHost.FuiColor("surface", AvTheme.Surface);
            Color s3 = AvStyleHost.FuiColor("surface-raised", AvTheme.SurfaceRaised);
            Color s4 = AvStyleHost.FuiColor("inert", AvTheme.Hairline);
            frame.SetBracket(4f, state == AvState.Inert ? AvInk.Hairline : rd.WithAlpha(0.65f));
            frame.Paint(s2, state == AvState.Inert ? AvInk.Hairline : rd.WithAlpha(0.4f));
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
        private const float BtnW = 92f, RowH = 26f;
        public readonly AvControl Prev, Next;
        private readonly TMP_Text counter;

        public AceWatchPager(RectTransform parent, Action onPrev, Action onNext)
        {
            Rect = AvLay.Child(parent, "AceWatchPager");
            Prev = AvControl.Make(Rect, new AvControl.Spec("‹ Previous", onPrev, AvButtonStyle.Quiet));
            Prev.SingleLine(); Prev.Bracket = 0f;
            Next = AvControl.Make(Rect, new AvControl.Spec("Next ›", onNext, AvButtonStyle.Quiet));
            Next.SingleLine(); Next.Bracket = 0f;
            counter = AvText.Make(Rect, "Counter", AvTextRole.DataSmall, "1 / 1", TextAlignmentOptions.Center);
            AvText.Fit(counter, false);
            Restyle();
        }

        public void Set(int page, int total)
        {
            Prev.Interactable = page > 0;
            Next.Interactable = page + 1 < total;
            AvText.Set(counter, AvNum.Thousands(page + 1) + " / " + AvNum.Thousands(Math.Max(1, total)));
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
    private static readonly string[] Titles = { "Rookie", "Seasoned", "Veteran", "Ace", "Legend" };

    public static string TitleFor(int pilotScore, int scorePerPoint, int maximumPoints)
    {
        long span = (long)scorePerPoint * maximumPoints;
        if (span <= 0 || pilotScore <= 0) return Titles[0];
        float fraction = Math.Min(1f, pilotScore / (float)span);
        int index = (int)(fraction * (Titles.Length - 1) + 0.5f);
        return Titles[Math.Max(0, Math.Min(Titles.Length - 1, index))];
    }
}
