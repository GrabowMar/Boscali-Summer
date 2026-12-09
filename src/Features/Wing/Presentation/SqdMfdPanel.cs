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
    private const int TabPilot = 0, TabSkills = 1, TabStudio = 2, WingRowsPerPage = 2;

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
        : base(MfdSlots.Sqd, "PILOT", "BoscaliSquadron.Screen", true, MfdMount.Wrap | MfdMount.Plate,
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
    private AvCard serviceCard, sortieCard, pickCard, aceCard;
    private AvSection pickSection;
    private AvRow pilotBackground;
    private AvStatRow logStats, sortieStats, modeStats, pickStats;
    private const int LogSortie = 0, LogTime = 1, LogFuel = 2, LogDeaths = 3;
    private const int SortieAirframe = 0, SortieCondition = 1, ModeLife = 0, ModeMission = 1;
    private const int PickNext = 0, PickAce = 1, PickLedger = 2;
    private int idSig, ledgerSig;
    private const string NoBackground = "No service background on file. One can be written in the Wing Command pilot studio.";
    private bool idSigSet, ledgerSigSet;
    private string lastBackground, lastAirframe, airframeText, fuelText, genText, clockText, deathsText, sortieText, missionScoreText;
    private int lastGen = int.MinValue, lastClock = -1, lastDeaths = int.MinValue, lastSortie = int.MinValue, lastMissionScore = int.MinValue, lastFuel = -1;

    private void ResetPilotPage()
    {
        pilotIdentity = null; serviceCard = sortieCard = pickCard = aceCard = null; pickSection = null;
        pilotBackground = null; logStats = sortieStats = modeStats = pickStats = null; idSigSet = ledgerSigSet = false;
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

        serviceCard = p.Add(new AvCard(p.Content, Console.Ticker, p.Inner, "SERVICE RECORD"));
        serviceCard.Flow.Section(AvIcon.Clipboard, "DOSSIER FILE", "SQUADRON RECORD");
        pilotBackground = serviceCard.Flow.Add(new AvRow(serviceCard.Flow.Content));
        pilotBackground.Set("SERVICE BACKGROUND", NoBackground, "", AvState.Info);

        sortieCard = p.Add(new AvCard(p.Content, Console.Ticker, p.Inner, "SORTIE TELEMETRY"));
        sortieCard.Flow.Section(AvIcon.ListDetails, "FLIGHT LOG", "THIS SORTIE");
        sortieStats = AvStatRow.AddTo(sortieCard.Flow, "AIRFRAME", "CONDITION");
        sortieStats.SetHelp(0, "This sortie: the airframe you fly and its condition.");
        modeStats = AvStatRow.AddTo(sortieCard.Flow, "LIFE MODE", "MISSION SCORE");
        modeStats.SetHelp(0, "Whether you respawn or have one life, and the mission score the pick ladder is built from.");
        logStats = AvStatRow.AddTo(sortieCard.Flow, "SORTIE", "MISSION", "FUEL", "DEATHS");

        pickCard = p.Add(new AvCard(p.Content, Console.Ticker, p.Inner, "AIRCRAFT PICK LEDGER"));
        pickSection = pickCard.Flow.Section(AvIcon.Star, "PICK LEDGER", "MISSION SCORE TO PICKS");
        pickStats = AvStatRow.AddTo(pickCard.Flow, "NEXT PICK", "ACE BONUS", "FREE / EARNED");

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
        { lastBackground = background; pilotBackground.Set("SERVICE BACKGROUND", string.IsNullOrEmpty(background) ? NoBackground : background, "", AvState.Info); }

        Sprite portraitSprite = PlayerPortrait(name, callsign);
        int rank = progOn && progression != null ? progression.Rank : (localPlayer != null ? localPlayer.PlayerRank : 0);
        bool kia = pilot.Status != null && pilot.Status.Contains("KIA", StringComparison.OrdinalIgnoreCase);
        int sig = 17;
        sig = Mix(sig, callsign); sig = Mix(sig, name); sig = Mix(sig, pilot.Status); sig = Mix(sig, squadronName);
        sig = Mix(sig, rank); sig = Mix(sig, pilotScore); sig = Mix(sig, bonus); sig = Mix(sig, pilot.Generation);
        sig = Mix(sig, pilot.Deaths);
        sig = Mix(sig, profile ? localProfile.Xp : 0);
        sig = Mix(sig, profile ? localProfile.Kills * 31 + localProfile.Sorties : 0);
        sig = Mix(sig, (profile ? 1 : 0) | (bypass ? 2 : 0) | (kia ? 4 : 0) | (playerAircraft != null ? 8 : 0) | (progOn ? 16 : 0));
        sig = Mix(sig, portraitSprite == null ? 0 : portraitSprite.GetInstanceID());
        sig = Mix(sig, emblemSprite == null ? 0 : emblemSprite.GetInstanceID());
        if (!idSigSet || sig != idSig)
        {
            idSigSet = true; idSig = sig;
            string pilotTitle = progOn && progression != null
                ? PilotTitleCatalog.TitleFor(pilotScore, progression.ScorePerPoint, progression.MaximumPoints)
                : profile ? WingPilotRoster.RankName(PilotPerks.RankFor(localProfile.Xp)).ToUpperInvariant() : "SQUADRON PILOT";
            if (genText == null || pilot.Generation != lastGen) { lastGen = pilot.Generation; genText = "GEN " + AvNum.Thousands(lastGen); }
            float xpFraction; string xpLine;
            if (progOn && progression != null)
            {
                int perPoint = Math.Max(1, progression.ScorePerPoint);
                int inTier = Math.Max(0, pilotScore) % perPoint;
                bool maxEarned = progression.EarnedPoints >= progression.MaximumPoints;
                xpFraction = maxEarned ? 1f : Mathf.Clamp01(inTier / (float)perPoint);
                xpLine = maxEarned ? "MAX GRADE · " + AvNum.Thousands(pilotScore) + " PTS"
                    : "NEXT PICK " + AvNum.Thousands(inTier) + " / " + AvNum.Thousands(perPoint);
            }
            else if (profile)
            {
                xpFraction = PilotXp.Fill(localProfile.Xp);
                xpLine = PilotXp.RankLine(localProfile.Xp);
            }
            else
            {
                xpFraction = Mathf.Clamp01((rank % 5) / 4f);
                xpLine = "SCORE " + AvNum.Thousands(pilotScore) + " · " + genText;
            }
            int kills = profile ? localProfile.Kills : bonus * 5;
            int sorties = profile ? localProfile.Sorties : Math.Max(pilot.Generation, progOn && progression != null ? progression.EarnedPoints : 0);
            int rankTier = profile ? (int)PilotPerks.RankFor(localProfile.Xp) : Mathf.Clamp(rank, 0, 4);
            string serviceRecord = profile
                ? genText + " · " + AvNum.Thousands(localProfile.Sorties) + " SRT · " + AvNum.Thousands(localProfile.Kills) + " KILLS"
                : genText + " · " + AvNum.Thousands(pilot.Deaths) + (pilot.Deaths == 1 ? " DEATH" : " DEATHS")
                    + (bonus > 0 ? " · +" + AvNum.Thousands(bonus) + " ACE" : "");
            pilotIdentity.Set(profile ? "PERSONNEL JACKET · LOCAL PROFILE" : "PERSONNEL JACKET",
                string.IsNullOrEmpty(callsign) ? "RECORD PENDING" : callsign, string.IsNullOrEmpty(name) ? "—" : name,
                AvNum.Thousands(rank), pilotTitle, serviceRecord, string.IsNullOrEmpty(pilot.Status) ? "NO STATUS ON FILE" : pilot.Status,
                kia ? AvState.Danger : playerAircraft != null ? AvState.Ready : AvState.Info, portraitSprite, emblemSprite,
                string.IsNullOrEmpty(squadronName) ? "NO SQUADRON NAME" : squadronName,
                bypass ? AvState.Caution : kia ? AvState.Danger : AvState.Ready, bypass ? "DEBUG" : kia ? "KIA" : "ACTIVE",
                xpFraction, xpLine, kills, sorties, rankTier);
        }
        if (playerAircraft != null)
        {
            string airframe = playerAircraft.definition != null ? playerAircraft.definition.unitName : playerAircraft.unitName;
            if (!string.Equals(airframe, lastAirframe, StringComparison.Ordinal) || airframeText == null)
            { lastAirframe = airframe; airframeText = string.IsNullOrEmpty(airframe) ? "AIRCRAFT" : airframe.ToUpperInvariant(); }
            sortieStats.Set(SortieAirframe, airframeText, state: AvState.Inert);
            bool disabled = playerAircraft.disabled;
            sortieStats.Set(SortieCondition, disabled ? "DISABLED" : playerAircraft.IsLanded() ? "LANDED" : "AIRBORNE", state: disabled ? AvState.Danger : AvState.Ready);
            float fuel = AircraftReadout.Fuel(playerAircraft);
            int fuelPct = Mathf.RoundToInt(fuel * 100f);
            if (fuelPct != lastFuel || fuelText == null) { lastFuel = fuelPct; fuelText = AvNum.Percent(fuel); }
            logStats.Set(LogFuel, fuelText, state: fuel <= .15f ? AvState.Caution : AvState.Inert);
            logStats.Set(LogSortie, Num((int)playerAircraft.sortieScore, ref lastSortie, ref sortieText), state: AvState.Inert);
        }
        else
        {
            sortieStats.Set(SortieAirframe, "NO AIRCRAFT", state: AvState.Inert);
            sortieStats.Set(SortieCondition, "GROUND", state: AvState.Inert);
            logStats.Set(LogFuel, "—", state: AvState.Inert);
            logStats.Set(LogSortie, "—", state: AvState.Inert);
        }

        int clock = Mathf.FloorToInt(Time.timeSinceLevelLoad);
        if (clock != lastClock || clockText == null) { lastClock = clock; clockText = AvNum.Clock(clock); }
        logStats.Set(LogTime, clockText, state: AvState.Inert);
        logStats.Set(LogDeaths, Num(pilot.Deaths, ref lastDeaths, ref deathsText), state: pilot.Deaths > 0 ? AvState.Caution : AvState.Inert);
        modeStats.Set(ModeLife, !squadOn ? "INACTIVE" : pilot.Respawns ? "RESPAWNING" : "ONE LIFE",
            state: !squadOn ? AvState.Inert : pilot.Respawns ? AvState.Info : AvState.Caution);
        int missionScore = progOn && progression != null ? progression.Score : (localPlayer != null ? Mathf.RoundToInt(localPlayer.PlayerScore) : 0);
        modeStats.Set(ModeMission, Num(missionScore, ref lastMissionScore, ref missionScoreText), state: AvState.Inert);

        pickCard.SetShown(progOn);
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
                pickStats.Set(PickNext, bypass ? "DEBUG" : complete ? "MAX" : AvNum.Thousands(toNext), state: bypass ? AvState.Caution : AvState.Info);
                pickStats.Set(PickAce, "+" + AvNum.Thousands(bonus), state: bonus > 0 ? AvState.Ready : AvState.Inert);
                pickStats.Set(PickLedger, bypass ? "ALL" : AvNum.Thousands(available) + " / " + AvNum.Thousands(earned),
                    state: bypass || available > 0 ? AvState.Ready : AvState.Inert);
            }
        }
        else ledgerSigSet = false;
        RefreshAceWatch();
    }

    private AvSection hostileSection;
    private AvRow hostileEmpty;
    private AvButtons wingsPager;
    private AvControl previousWings, nextWings;
    private int wingPage, aceSig;
    private readonly List<HostileWingCard> wingRows = new List<HostileWingCard>(WingRowsPerPage);
    private readonly string[] wingPortraitKeys = new string[WingRowsPerPage];
    private bool aceSigSet;

    private void ResetWingsPage()
    {
        hostileSection = null; hostileEmpty = null; wingsPager = null; previousWings = nextWings = null; wingPage = 0;
        wingRows.Clear(); Array.Clear(wingPortraitKeys, 0, wingPortraitKeys.Length); aceSigSet = false;
    }

    private void BuildAceWatch(AvFlow p)
    {
        aceCard = p.Add(new AvCard(p.Content, Console.Ticker, p.Inner, "ACE WATCH"));
        hostileSection = aceCard.Flow.Section(AvIcon.Skull, "HOSTILE WINGS", null);
        hostileEmpty = aceCard.Flow.Add(new AvRow(aceCard.Flow.Content));
        hostileEmpty.Set("NO ACE WINGS ON RECORD", "Aces are filed here as you meet them. An ace kill earns +1 skill point.", "", AvState.Inert);
        for (int i = 0; i < WingRowsPerPage; i++) wingRows.Add(aceCard.Flow.Add(new HostileWingCard(aceCard.Flow.Content)));
        wingsPager = aceCard.Flow.Buttons(
            new AvControl.Spec("PREVIOUS", () => { wingPage = Math.Max(0, wingPage - 1); RefreshSoon(); }, AvButtonStyle.Quiet, AvIcon.ChevronLeft),
            new AvControl.Spec("NEXT", () => { int count = squad != null ? squad.EnemyWingCount : 0; if ((wingPage + 1) * WingRowsPerPage < count) wingPage++; RefreshSoon(); }, AvButtonStyle.Quiet, AvIcon.ChevronRight, true));
        previousWings = wingsPager.Controls[0]; nextWings = wingsPager.Controls[1];
        previousWings.Help = "Show the previous two hostile wings."; nextWings.Help = "Show the next two hostile wings, including previous encounters.";
    }

    private void RefreshAceWatch()
    {
        if (hostileSection == null) return;
        if (!SquadActive)
        {
            if (aceCard != null) aceCard.SetShown(false);
            hostileSection.SetShown(false);
            hostileEmpty.SetShown(false);
            wingsPager.SetShown(false);
            for (int i = 0; i < wingRows.Count; i++) wingRows[i].SetShown(false);
            aceSigSet = false;
            return;
        }
        if (aceCard != null) aceCard.SetShown(true);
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
        hostileSection.SetCaption((hunted ? "HUNT ACTIVE · " : "") + (count == 0 ? "NO ACES FILED"
            : count == 1 ? "1 WING" : AvNum.Thousands(first + 1) + "–" + AvNum.Thousands(last) + " OF " + AvNum.Thousands(count) + " WINGS"));
        hostileEmpty.SetShown(count == 0); wingsPager.SetShown(count > WingRowsPerPage);
        previousWings.Interactable = wingPage > 0; nextWings.Interactable = first + WingRowsPerPage < count;
        int faction = PortraitFactions.OpposingLocal;
        for (int i = 0; i < wingRows.Count; i++)
        {
            HostileWingCard card = wingRows[i];
            bool visible = first + i < count;
            card.SetShown(visible);
            if (!visible) continue;
            EnemyWingView wing = squad.GetEnemyWing(first + i);
            card.Set(wing.Symbol, wing.WingName, wing.AceName,
                "TIER " + AvNum.Thousands(wing.Tier) + " · SKILL " + wing.Skill + (wing.Returns > 0 ? " · RETURN #" + AvNum.Thousands(wing.Returns) : " · FIRST ENCOUNTER"),
                wing.Status, wing.MembersAlive, wing.MemberCount, wing.TargetName, wing.Tier, wing.AbilityMask & AceSkillCatalog.MaskWindow);
            string crestKey = (wing.Symbol ?? string.Empty) + "|" + (wing.WingName ?? string.Empty);
            if (card.CrestKey != crestKey) { card.CrestKey = crestKey; card.SetCrest(EmblemRenderer.Procedural(EmblemDesign.Hostile(crestKey))); }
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
        private const float CardH = 188f, StripH = 26f, PortraitW = 86f, PortraitH = 114f, EmblemW = 64f, Pad = 10f;
        private readonly AvFrame frame, rankFrame;
        private readonly Image headerShelf, headerPip, strip;
        private readonly AvPortrait portrait, emblem;
        private readonly AvVector art;
        private readonly AvGaugeGraphic xpBar;
        private readonly TMP_Text profileTag, callsignText, nameLine, rankCaption, rankNumber, rankTitle, generationText, statusText, squadronText, statusIcon, xpLabel, ribbonCaption;
        private readonly Image ribbonHit;
        private readonly AvChip stateChip;
        private readonly RibbonId[] rack = new RibbonId[Ribbons.Max];
        private int ribbonCount, rankTier;
        private float xpFraction, cardWidth = 480f;
        private AvState status = AvState.Info;
        private AvIcon statusGlyph = AvIcon.None;

        public PilotIdCard(RectTransform parent)
        {
            Rect = AvLay.Child(parent, "PilotIdentity");
            frame = AvFrame.Add(Rect, "Frame", AvChamfer.Diagonal(8f)); frame.Bracket = 8f; AvLay.Fill(frame.rectTransform);
            headerShelf = AvLay.Solid(Rect, "HeaderShelf", Color.clear);
            headerPip = AvLay.Solid(Rect, "HeaderPip", Color.clear);
            strip = AvLay.Solid(Rect, "Rule", Color.clear);
            profileTag = AvText.Make(Rect, "ProfileTag", AvTextRole.Head); AvText.Fit(profileTag, false);
            stateChip = new AvChip(Rect);
            portrait = new AvPortrait(Rect, "Pilot");
            callsignText = AvText.Make(Rect, "Callsign", AvTextRole.Headline); AvText.Fit(callsignText, false);
            nameLine = AvText.Make(Rect, "Name", AvTextRole.Prose); AvText.Fit(nameLine, false);
            rankFrame = AvFrame.Add(Rect, "RankFrame", AvChamfer.Diagonal(5f));
            rankCaption = AvText.Make(Rect, "RankCaption", AvTextRole.Micro, "RANK", TextAlignmentOptions.Center); AvText.Fit(rankCaption, false);
            rankNumber = AvText.Make(Rect, "RankNumber", AvTextRole.Title, "", TextAlignmentOptions.Center); AvText.Fit(rankNumber, false);
            rankTitle = AvText.Make(Rect, "RankTitle", AvTextRole.Head); AvText.Fit(rankTitle, false);
            generationText = AvText.Make(Rect, "Generation", AvTextRole.DataSmall); AvText.Fit(generationText, false);
            statusIcon = AvIcons.Make(Rect, AvIcon.Circle, AvGridTokens.IconInline, Color.white);
            statusText = AvText.Make(Rect, "Status", AvTextRole.ProseSmall); AvText.Fit(statusText, false);
            xpLabel = AvText.Make(Rect, "XpLabel", AvTextRole.Micro); AvText.Fit(xpLabel, false);
            xpBar = SqdTone.MakeBar(Rect, "XpBar");
            ribbonCaption = AvText.Make(Rect, "RibbonCaption", AvTextRole.Micro, "", TextAlignmentOptions.MidlineLeft); AvText.Fit(ribbonCaption, false);
            ribbonHit = AvLay.Solid(Rect, "RibbonHit", Color.clear); ribbonHit.raycastTarget = true; AvHelpTip.Attach(ribbonHit.gameObject, "");
            art = AvVector.Create(Rect, "DossierArt", 160);
            emblem = new AvPortrait(Rect, "Emblem", "NO ART");
            squadronText = AvText.Make(Rect, "Squadron", AvTextRole.Micro, "", TextAlignmentOptions.Top, true); AvText.Fit(squadronText, true);
            Restyle();
        }

        public void Set(string profileTagText, string callsign, string name, string rank, string title,
            string generation, string statusLine, AvState statusState, Sprite photo, Sprite emblemSprite,
            string squadron, AvState state, string stateWord,
            float xpFrac, string xpText, int kills, int sorties, int tier)
        {
            AvText.Set(profileTag, profileTagText); AvText.Set(callsignText, callsign); AvText.Set(nameLine, name);
            AvText.Set(rankNumber, rank); AvText.Set(rankTitle, title); AvText.Set(generationText, generation); AvText.Set(statusText, statusLine);
            AvText.Set(xpLabel, xpText);
            xpFraction = Mathf.Clamp01(xpFrac);
            rankTier = Mathf.Clamp(tier, 0, 4);
            ribbonCount = Ribbons.For(kills, sorties, rankTier, rack);
            AvText.Set(ribbonCaption, ribbonCount > 0 ? AvNum.Thousands(ribbonCount) + (ribbonCount == 1 ? " RIBBON" : " RIBBONS") : "NO RIBBONS");
            AvHelpTip.Attach(ribbonHit.gameObject, RibbonHelp(ribbonCount));
            if (statusState != status || statusGlyph == AvIcon.None)
            { status = statusState; statusGlyph = SqdTone.Glyph(statusState); AvIcons.Set(statusIcon, statusGlyph, AvGridTokens.IconInline); }
            if (photo == null && equipmentArt == null)
            {
                Texture2D texture = AvBundle.Illustration("pilot-helmet");
                if (texture != null) equipmentArt = Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height), new Vector2(0.5f, 0.5f));
            }
            portrait.Set(photo != null ? photo : equipmentArt);
            portrait.Help = photo != null ? "Pilot portrait from the local profile." : "Generic flight equipment illustration. The callsign and service record beside it identify your pilot.";
            emblem.Set(emblemSprite); AvText.Set(squadronText, squadron ?? ""); stateChip.Set(stateWord, state);
            Restyle(); DrawArt();
        }

        private string RibbonHelp(int n)
        {
            if (n == 0) return "No service ribbons yet: kills, sorties, or rank progression earn ribbons.";
            var sb = new System.Text.StringBuilder("Service Ribbons:");
            for (int i = 0; i < n; i++) sb.Append(i == 0 ? " " : " · ").Append(Ribbons.Word(rack[i]));
            return sb.ToString();
        }

        public override float Measure(float width) => CardH;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            cardWidth = s.W;
            AvLay.Place(headerShelf.rectTransform, 1f, 1f, Mathf.Max(0f, s.W - 2f), StripH - 1f);
            AvLay.Place(headerPip.rectTransform, 0f, 4f, 2f, StripH - 8f);
            AvLay.Place(profileTag.rectTransform, 12f, 4f, Mathf.Max(0f, s.W - 122f), 18f);
            stateChip.Place(new AvSlot(s.W - Pad - 96f, 4f, 96f, AvGridTokens.ChipStrip));
            AvLay.Place(strip.rectTransform, 6f, StripH, Mathf.Max(0f, s.W - 12f), 1f);

            float top = StripH + 8f;
            portrait.Place(new AvSlot(Pad, top, PortraitW, PortraitH));
            AvLay.Place(ribbonCaption.rectTransform, Pad, top + PortraitH + 6f, PortraitW, 18f);
            AvLay.Place(ribbonHit.rectTransform, Pad, top + PortraitH + 4f, Mathf.Max(0f, s.W - 2f * Pad), 26f);

            float emblemX = s.W - Pad - EmblemW;
            emblem.Place(new AvSlot(emblemX, top, EmblemW, EmblemW));
            AvLay.Place(squadronText.rectTransform, emblemX - 6f, top + EmblemW + 4f, EmblemW + 12f, 46f);

            float x = Pad + PortraitW + 10f, w = Mathf.Max(40f, emblemX - 10f - x);
            AvLay.Place(callsignText.rectTransform, x, top - 2f, w, 28f);
            AvLay.Place(nameLine.rectTransform, x, top + 27f, w, 18f);

            float rankY = top + 49f;
            AvLay.Place(rankFrame.rectTransform, x, rankY, 52f, 46f);
            AvLay.Place(rankCaption.rectTransform, x, rankY + 2f, 52f, 12f);
            AvLay.Place(rankNumber.rectTransform, x, rankY + 14f, 52f, 20f);
            float tx = x + 60f, tw = Mathf.Max(0f, w - 60f);
            AvLay.Place(rankTitle.rectTransform, tx + 20f, rankY, Mathf.Max(0f, tw - 20f), 16f);
            AvLay.Place(generationText.rectTransform, tx, rankY + 17f, tw, 15f);
            AvLay.Place(statusIcon.rectTransform, tx, rankY + 33f, 14f, 14f);
            AvLay.Place(statusText.rectTransform, tx + 18f, rankY + 32f, Mathf.Max(0f, tw - 18f), 16f);

            float xpY = rankY + 51f;
            AvLay.Place(xpLabel.rectTransform, x, xpY, w, 14f);
            AvLay.Place(xpBar.rectTransform, x, xpY + 15f, w, 5f);
            DrawArt();
        }

        private void DrawArt()
        {
            AvQuadBuffer b = art.Buffer; b.Clear();
            var ink = new Wmc.WingInk(b, CardH);
            float x = Pad + PortraitW + 10f, tx = x + 60f, rankY = StripH + 8f + 49f;
            var wr = (WingRank)rankTier;
            Color rankColor = Wmc.WingRankColor.Of(wr);
            ink.Rank(x + 26f, rankY + 38f, 12f, wr, rankColor);
            ink.Rank(tx + 9f, rankY + 8f, 14f, wr, rankColor);
            float rx = x, ry = StripH + 8f + PortraitH + 9f, maxR = cardWidth - Pad - 24f;
            for (int i = 0; i < ribbonCount && rx <= maxR; i++)
            {
                RibbonColors(rack[i], out Color field, out Color stripe);
                ink.Ribbon(rx, ry, 24f, 11f, field, stripe);
                rx += 27f;
            }
            if (ribbonCount == 0) ink.Rect(x, ry + 5f, 28f, 1f, AvStyleHost.FuiColor("hairline", AvTheme.Hairline));
            art.Commit();
        }

        private static void RibbonColors(RibbonId id, out Color field, out Color stripe)
        {
            Color danger = AvInk.State(AvState.Danger), info = AvInk.State(AvState.Info), warn = AvInk.State(AvState.Caution), live = AvInk.State(AvState.Ready);
            Color ink = AvInk.Ink, dark = AvStyleHost.FuiColor("surface-inert", AvTheme.SurfaceInert);
            switch (id)
            {
                case RibbonId.Kills5: field = danger; stripe = ink; break;
                case RibbonId.Kills10: field = danger; stripe = warn; break;
                case RibbonId.Sorties5: field = info; stripe = dark; break;
                case RibbonId.Sorties20: field = info; stripe = warn; break;
                case RibbonId.Wingman: field = live; stripe = ink; break;
                case RibbonId.Veteran: field = warn; stripe = dark; break;
                case RibbonId.Ace: field = live; stripe = warn; break;
                default: field = warn; stripe = danger; break;
            }
        }

        public override void Restyle()
        {
            frame.PaintCard("card raised", AvTheme.SurfaceRaised, AvTheme.Frame);
            Color bc = AvStyleHost.FuiFill("card-bracket", AvTheme.Frame);
            if (frame.BracketColor != bc) { frame.BracketColor = bc; frame.SetVerticesDirty(); }
            AvStyle headStyle = AvStyleHost.FuiStyle("card-header");
            headerShelf.color = AvStyleHost.Resolve(headStyle.Background, AvTheme.Surface);
            headerPip.color = AvStyleHost.FuiColor("select", AvTheme.Accent);
            strip.color = AvStyleHost.Resolve(headStyle.Border, AvTheme.Hairline);
            rankFrame.PaintCard("card inert", AvTheme.SurfaceInert, AvTheme.Hairline);
            profileTag.color = AvStyleHost.FuiInk("title", AvTheme.TextPrimary);
            callsignText.color = AvStyleHost.FuiInk("title", AvTheme.TextPrimary); nameLine.color = AvInk.Ink;
            rankCaption.color = AvInk.Muted; rankNumber.color = AvStyleHost.FuiInk("title", AvTheme.TextPrimary);
            rankTitle.color = AvInk.Key; generationText.color = AvInk.Dim;
            statusText.color = SqdTone.Text(status);
            if (statusIcon != null) statusIcon.color = SqdTone.Rail(status);
            xpLabel.color = AvInk.Dim;
            SqdTone.SetBar(xpBar, xpFraction, AvStyleHost.FuiFill("metric-fill", AvState.Ready, AvTheme.Accent), AvStyleHost.FuiFill("metric-track", AvTheme.Hairline));
            ribbonCaption.color = AvInk.Dim;
            squadronText.color = AvInk.Muted; portrait.Restyle(); emblem.Restyle(); stateChip.Restyle();
            DrawArt();
        }
    }

    private sealed class HostileWingCard : AvPart
    {
        private const float BaseH = 128f, LeftW = 54f, TextX = 72f, Pad = 10f, StatusW = 122f;
        private const int ThreatPips = 5, TallyMax = 12;
        private readonly AvFrame frame, statusFrame;
        private readonly Image rail;
        private readonly AvPortrait crest, portrait;
        private readonly TMP_Text symbol, wing, ace, skill, status, threatWord, members, target, noSkills;
        private readonly Image[] pips = new Image[ThreatPips], tally = new Image[TallyMax];
        private readonly AvGaugeGraphic aliveBar;
        private readonly AvFrame[] badgeFrames = new AvFrame[AceSkillCatalog.MaximumSkills];
        private readonly TMP_Text[] badgeText = new TMP_Text[AceSkillCatalog.MaximumSkills];
        private AvState state = AvState.Inert;
        private int threat, mask, aliveCount, totalCount, activeBadgeCount;
        private float aliveFraction;
        public string CrestKey;

        public HostileWingCard(RectTransform parent)
        {
            Rect = AvLay.Child(parent, "HostileWing");
            frame = AvFrame.Add(Rect, "Frame", AvChamfer.Diagonal(6f)); frame.Bracket = 5f; AvLay.Fill(frame.rectTransform);
            rail = AvLay.Solid(Rect, "Rail", Color.clear);
            crest = new AvPortrait(Rect, "Crest", ""); portrait = new AvPortrait(Rect, "Ace");
            symbol = AvText.Make(Rect, "Symbol", AvTextRole.Head, "", TextAlignmentOptions.Center);
            wing = AvText.Make(Rect, "Wing", AvTextRole.Head); AvText.Fit(wing, false);
            ace = AvText.Make(Rect, "Ace", AvTextRole.ProseSmall); AvText.Fit(ace, false);
            skill = AvText.Make(Rect, "Skill", AvTextRole.Micro); AvText.Fit(skill, false);
            statusFrame = AvFrame.Add(Rect, "StatusBadge", AvChamfer.Diagonal(3f));
            status = AvText.Make(Rect, "Status", AvTextRole.Micro, "", TextAlignmentOptions.Center); AvText.Fit(status, false);
            threatWord = AvText.Make(Rect, "ThreatWord", AvTextRole.DataSmall); AvText.Fit(threatWord, false);
            for (int i = 0; i < pips.Length; i++) pips[i] = AvLay.Solid(Rect, "Pip" + i, Color.clear);
            members = AvText.Make(Rect, "Members", AvTextRole.DataSmall); AvText.Fit(members, false);
            aliveBar = SqdTone.MakeBar(Rect, "Alive");
            for (int i = 0; i < tally.Length; i++) tally[i] = AvLay.Solid(Rect, "Tally" + i, Color.clear);
            target = AvText.Make(Rect, "Target", AvTextRole.Micro); AvText.Fit(target, false);
            noSkills = AvText.Make(Rect, "NoSkills", AvTextRole.Micro, "NO ACTIVE THREAT SKILLS"); AvText.Fit(noSkills, false);
            for (int i = 0; i < badgeText.Length; i++)
            {
                badgeFrames[i] = AvFrame.Add(Rect, "BadgeFrame" + i, AvChamfer.Diagonal(3f));
                badgeText[i] = AvText.Make(Rect, "Badge" + i, AvTextRole.Micro, AceSkillCatalog.All[i].Code, TextAlignmentOptions.Center);
                AvText.Fit(badgeText[i], false);
            }
            Restyle();
        }

        public void SetCrest(Sprite sprite) => crest.Set(sprite);
        public void SetPortrait(Sprite sprite) => portrait.Set(sprite);

        public void Set(string symbolText, string wingName, string aceName, string skillLine, string statusText,
            int alive, int total, string targetName, int tier, int abilityMask)
        {
            AvBind.Text(symbol, symbolText); AvBind.Text(wing, wingName); AvBind.Text(ace, "ACE  " + (aceName ?? ""));
            AvBind.Text(skill, skillLine); AvBind.Text(status, statusText);
            AvBind.Text(members, AvNum.Thousands(alive) + " / " + AvNum.Thousands(total) + " ALIVE");
            aliveFraction = total <= 0 ? 0f : Mathf.Clamp01(alive / (float)total);
            aliveCount = Mathf.Max(0, alive); totalCount = Mathf.Max(0, total);
            AvBind.Text(target, alive <= 0 ? "WING NO LONGER ACTIVE"
                : string.IsNullOrEmpty(targetName) ? "TARGET: NORMAL OPERATIONS" : "TARGET: " + targetName);
            threat = Mathf.Clamp(tier, 1, ThreatPips); AvBind.Text(threatWord, ThreatWordOf(threat));
            mask = abilityMask;
            int before = activeBadgeCount;
            activeBadgeCount = 0;
            for (int i = 0; i < badgeText.Length; i++)
            {
                bool active = AceSkillCatalog.Has(mask, i);
                AvBind.Active(badgeText[i], active); AvBind.Active(badgeFrames[i], active);
                if (active) activeBadgeCount++;
            }
            AvBind.Active(noSkills, activeBadgeCount == 0);
            state = alive <= 0 ? AvState.Inert : !string.IsNullOrEmpty(targetName) ? AvState.Danger : AvState.Caution;
            if ((before > 6) != (activeBadgeCount > 6)) Changed();
            Restyle();
        }

        private static string ThreatWordOf(int level) =>
            level == 1 ? "LOW" : level == 2 ? "MODERATE" : level == 3 ? "HIGH" : level == 4 ? "SEVERE" : "EXTREME";

        public override float Measure(float width) => activeBadgeCount > 6 ? BaseH + 22f : BaseH;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            float tw = s.W - TextX - Pad;
            AvBind.Place(rail.rectTransform, 0f, 0f, 3f, s.H);
            crest.Place(new AvSlot(Pad + 2f, 8f, LeftW - 2f, 40f));
            portrait.Place(new AvSlot(Pad + 2f, 52f, LeftW - 2f, 68f));
            AvBind.Place(symbol.rectTransform, TextX, 6f, 18f, 20f);
            AvBind.Place(wing.rectTransform, TextX + 22f, 6f, Mathf.Max(0f, tw - 22f - StatusW - 6f), 20f);
            AvBind.Place(statusFrame.rectTransform, s.W - Pad - StatusW, 6f, StatusW, 20f);
            AvBind.Place(status.rectTransform, s.W - Pad - StatusW + 4f, 6f, StatusW - 8f, 20f);
            AvBind.Place(ace.rectTransform, TextX, 29f, tw, 16f);
            AvBind.Place(skill.rectTransform, TextX, 46f, tw, 14f);
            const float rowY = 63f;
            for (int i = 0; i < pips.Length; i++) AvBind.Place(pips[i].rectTransform, TextX + i * 14f, rowY + 5f, 11f, 6f);
            AvBind.Place(threatWord.rectTransform, TextX + pips.Length * 14f + 6f, rowY, 76f, 16f);
            float memberX = TextX + pips.Length * 14f + 86f;
            AvBind.Place(members.rectTransform, memberX, rowY, 88f, 16f);
            float stripX = memberX + 92f, stripW = Mathf.Max(20f, s.W - Pad - stripX);
            AvBind.Place(aliveBar.rectTransform, stripX, rowY + 6f, stripW, 4f);
            SqdTone.SetBar(aliveBar, aliveFraction, SqdTone.Rail(state));
            PlaceTally(stripX, rowY, stripW);
            const float badgeW = 54f, badgeGap = 4f;
            int perRow = Math.Max(1, Mathf.FloorToInt((tw + badgeGap) / (badgeW + badgeGap)));
            int shown = 0;
            for (int i = 0; i < badgeText.Length; i++)
            {
                int row = shown / perRow, col = shown % perRow;
                float x = TextX + col * (badgeW + badgeGap), by = 82f + row * 22f;
                AvBind.Place(badgeFrames[i].rectTransform, x, by, badgeW, 19f); AvBind.Place(badgeText[i].rectTransform, x, by, badgeW, 19f);
                if (AceSkillCatalog.Has(mask, i)) shown++;
            }
            AvBind.Place(noSkills.rectTransform, TextX, 82f, tw, 19f);
            AvBind.Place(target.rectTransform, TextX, s.H - 20f, tw, 14f);
        }

        private void PlaceTally(float x, float y, float w)
        {
            bool marks = totalCount > 0 && totalCount <= TallyMax;
            AvBind.Active(aliveBar, !marks);
            float pitch = marks ? Mathf.Min(14f, w / totalCount) : 0f, markW = Mathf.Max(3f, pitch - 3f);
            for (int i = 0; i < tally.Length; i++)
            {
                bool shown = marks && i < totalCount;
                AvBind.Active(tally[i], shown);
                if (!shown) continue;
                bool flying = i < aliveCount;
                AvBind.Place(tally[i].rectTransform, x + i * pitch, y + (flying ? 3f : 10f), markW, flying ? 10f : 3f);
            }
        }

        public override void Restyle()
        {
            frame.PaintCard("card inert", AvTheme.SurfaceInert, AvTheme.Hairline);
            Color bc = AvStyleHost.FuiFill("card-bracket", AvTheme.Frame);
            if (frame.BracketColor != bc) { frame.BracketColor = bc; frame.SetVerticesDirty(); }
            Color tone = SqdTone.Rail(state);
            statusFrame.Paint(tone.WithAlpha(0.16f), tone.WithAlpha(0.75f));
            for (int i = 0; i < tally.Length; i++) AvBind.Color(tally[i], i < aliveCount ? tone : AvTheme.Hairline);
            AvBind.Color(rail, tone); AvBind.Color(wing, AvInk.Ink); AvBind.Color(symbol, tone); AvBind.Color(ace, AvInk.Ink);
            AvBind.Color(skill, AvInk.Dim); AvBind.Color(status, AvInk.Ink); AvBind.Color(threatWord, SqdTone.Text(state));
            for (int i = 0; i < pips.Length; i++) AvBind.Color(pips[i], i < threat && state != AvState.Inert ? tone : AvTheme.Hairline);
            AvBind.Color(members, AvInk.Ink); SqdTone.SetBar(aliveBar, aliveFraction, tone);
            AvBind.Color(target, state == AvState.Danger ? SqdTone.Text(AvState.Danger) : AvInk.Dim); AvBind.Color(noSkills, AvInk.Muted);
            for (int i = 0; i < badgeText.Length; i++)
            { AvBind.Color(badgeText[i], AvInk.Ink); badgeFrames[i].Paint(tone.WithAlpha(.14f), tone.WithAlpha(.6f)); }
            crest.Restyle(); portrait.Restyle();
        }
    }
}

internal static class PilotTitleCatalog
{
    private static readonly string[] Titles = { "ROOKIE", "SEASONED", "VETERAN", "ACE", "LEGEND" };

    public static string TitleFor(int pilotScore, int scorePerPoint, int maximumPoints)
    {
        long span = (long)scorePerPoint * maximumPoints;
        if (span <= 0 || pilotScore <= 0) return Titles[0];
        float fraction = Math.Min(1f, pilotScore / (float)span);
        int index = (int)(fraction * (Titles.Length - 1) + 0.5f);
        return Titles[Math.Max(0, Math.Min(Titles.Length - 1, index))];
    }
}
