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
    private AvSection pickSection;
    private AvRow pilotBackground;
    private AvStatRow logStats, sortieStats, pickStats;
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
        pilotBackground = p.Add(new AvRow(p.Content));
        pilotBackground.Set("SERVICE BACKGROUND", NoBackground, "", AvState.Info);
        p.Section(AvIcon.ListDetails, "FLIGHT LOG", "THIS SORTIE");
        logStats = AvStatRow.AddTo(p, "SORTIE", "MISSION", "FUEL", "DEATHS");
        sortieStats = AvStatRow.AddTo(p, "AIRFRAME", "CONDITION", "LIFE MODE", "MISSION SCORE");
        sortieStats.SetHelp(0, "This sortie: the airframe you fly, its condition, whether you respawn or have one life, and the mission score the pick ladder is built from.");
        pickSection = p.Section(AvIcon.Star, "PICK LEDGER", "MISSION SCORE TO PICKS");
        pickStats = AvStatRow.AddTo(p, "NEXT PICK", "ACE BONUS", "FREE / EARNED");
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
        sig = Mix(sig, rank); sig = Mix(sig, pilotScore); sig = Mix(sig, pilot.Generation);
        sig = Mix(sig, (profile ? 1 : 0) | (bypass ? 2 : 0) | (kia ? 4 : 0) | (playerAircraft != null ? 8 : 0) | (progOn ? 16 : 0));
        sig = Mix(sig, portraitSprite == null ? 0 : portraitSprite.GetInstanceID());
        sig = Mix(sig, emblemSprite == null ? 0 : emblemSprite.GetInstanceID());
        if (!idSigSet || sig != idSig)
        {
            idSigSet = true; idSig = sig;
            string pilotTitle = progOn && progression != null
                ? PilotTitleCatalog.TitleFor(pilotScore, progression.ScorePerPoint, progression.MaximumPoints)
                : "SQUADRON PILOT";
            if (genText == null || pilot.Generation != lastGen) { lastGen = pilot.Generation; genText = "GEN " + AvNum.Thousands(lastGen); }
            pilotIdentity.Set(profile ? "PERSONNEL JACKET · LOCAL PROFILE" : "PERSONNEL JACKET",
                string.IsNullOrEmpty(callsign) ? "RECORD PENDING" : callsign, string.IsNullOrEmpty(name) ? "—" : name,
                AvNum.Thousands(rank), pilotTitle, genText, string.IsNullOrEmpty(pilot.Status) ? "NO STATUS ON FILE" : pilot.Status,
                kia ? AvState.Danger : playerAircraft != null ? AvState.Ready : AvState.Info, portraitSprite, emblemSprite,
                string.IsNullOrEmpty(squadronName) ? "NO SQUADRON NAME" : squadronName,
                bypass ? AvState.Caution : kia ? AvState.Danger : AvState.Ready, bypass ? "DEBUG" : kia ? "KIA" : "ACTIVE");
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
        hostileSection = p.Section(AvIcon.Skull, "ACE WATCH", null);
        hostileEmpty = p.Add(new AvRow(p.Content));
        hostileEmpty.Set("NO ACE WINGS ON RECORD", "Aces are filed here as you meet them. An ace kill earns +1 skill point.", "", AvState.Inert);
        for (int i = 0; i < WingRowsPerPage; i++) wingRows.Add(p.Add(new HostileWingCard(p.Content)));
        wingsPager = p.Buttons(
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
            hostileSection.SetShown(false);
            hostileEmpty.SetShown(false);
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
        private const float CardH = 156f, StripH = 26f, PortraitW = 92f, EmblemW = 64f, Pad = 10f;
        private readonly AvFrame frame, rankFrame;
        private readonly Image strip;
        private readonly AvPortrait portrait, emblem;
        private readonly TMP_Text profileTag, callsignText, nameLine, rankCaption, rankNumber, rankTitle, generationText, statusText, squadronText, statusIcon;
        private readonly AvChip stateChip;
        private AvState status = AvState.Info;
        private AvIcon statusGlyph = AvIcon.None;

        public PilotIdCard(RectTransform parent)
        {
            Rect = AvLay.Child(parent, "PilotIdentity");
            frame = AvFrame.Add(Rect, "Frame", default); AvLay.Fill(frame.rectTransform);
            strip = AvLay.Solid(Rect, "Rule", Color.clear);
            profileTag = AvText.Make(Rect, "ProfileTag", AvTextRole.Micro); AvText.Fit(profileTag, false);
            stateChip = new AvChip(Rect);
            portrait = new AvPortrait(Rect, "Pilot");
            callsignText = AvText.Make(Rect, "Callsign", AvTextRole.Headline); AvText.Fit(callsignText, false);
            nameLine = AvText.Make(Rect, "Name", AvTextRole.Prose); AvText.Fit(nameLine, false);
            rankFrame = AvFrame.Add(Rect, "RankFrame", AvChamfer.Diagonal(5f));
            rankCaption = AvText.Make(Rect, "RankCaption", AvTextRole.Micro, "RANK", TextAlignmentOptions.Center); AvText.Fit(rankCaption, false);
            rankNumber = AvText.Make(Rect, "RankNumber", AvTextRole.Display, "", TextAlignmentOptions.Center); AvText.Fit(rankNumber, false);
            rankTitle = AvText.Make(Rect, "RankTitle", AvTextRole.Head); AvText.Fit(rankTitle, false);
            generationText = AvText.Make(Rect, "Generation", AvTextRole.DataSmall); AvText.Fit(generationText, false);
            statusIcon = AvIcons.Make(Rect, AvIcon.Circle, AvGridTokens.IconInline, Color.white);
            statusText = AvText.Make(Rect, "Status", AvTextRole.ProseSmall); AvText.Fit(statusText, false);
            emblem = new AvPortrait(Rect, "Emblem", "NO ART");
            squadronText = AvText.Make(Rect, "Squadron", AvTextRole.Micro, "", TextAlignmentOptions.Top, true); AvText.Fit(squadronText, true);
            Restyle();
        }

        public void Set(string profileTagText, string callsign, string name, string rank, string title,
            string generation, string statusLine, AvState statusState, Sprite photo, Sprite emblemSprite,
            string squadron, AvState state, string stateWord)
        {
            AvText.Set(profileTag, profileTagText); AvText.Set(callsignText, callsign); AvText.Set(nameLine, name);
            AvText.Set(rankNumber, rank); AvText.Set(rankTitle, title); AvText.Set(generationText, generation); AvText.Set(statusText, statusLine);
            if (statusState != status || statusGlyph == AvIcon.None)
            { status = statusState; statusGlyph = SqdTone.Glyph(statusState); AvIcons.Set(statusIcon, statusGlyph, AvGridTokens.IconInline); Restyle(); }
            if (photo == null && equipmentArt == null)
            {
                Texture2D texture = AvBundle.Illustration("pilot-helmet");
                if (texture != null) equipmentArt = Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height), new Vector2(0.5f, 0.5f));
            }
            portrait.Set(photo != null ? photo : equipmentArt);
            portrait.Help = photo != null ? "Pilot portrait from the local profile." : "Generic flight equipment illustration. The callsign and service record beside it identify your pilot.";
            emblem.Set(emblemSprite); AvText.Set(squadronText, squadron ?? ""); stateChip.Set(stateWord, state);
        }

        public override float Measure(float width) => CardH;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            AvLay.Place(profileTag.rectTransform, 12f, 6f, s.W - 130f, 14f);
            stateChip.Place(new AvSlot(s.W - Pad - 96f, 2f, 96f, AvGridTokens.ChipStrip));
            AvLay.Place(strip.rectTransform, Pad, StripH, s.W - 2f * Pad, 1f);
            float top = StripH + 8f;
            portrait.Place(new AvSlot(Pad, top, PortraitW, s.H - top - Pad));
            float emblemX = s.W - Pad - EmblemW;
            emblem.Place(new AvSlot(emblemX, top, EmblemW, EmblemW));
            AvLay.Place(squadronText.rectTransform, emblemX - 8f, top + EmblemW + 4f, EmblemW + 16f, Mathf.Max(0f, s.H - top - EmblemW - Pad - 4f));
            float x = Pad + PortraitW + 12f, w = emblemX - 12f - x;
            AvLay.Place(callsignText.rectTransform, x, top - 2f, w, 30f);
            AvLay.Place(nameLine.rectTransform, x, top + 30f, w, 18f);
            float rankY = Mathf.Max(top + 54f, s.H - Pad - 48f);
            AvLay.Place(rankFrame.rectTransform, x, rankY, 50f, 48f);
            AvLay.Place(rankCaption.rectTransform, x, rankY + 3f, 50f, 13f);
            AvLay.Place(rankNumber.rectTransform, x, rankY + 15f, 50f, 30f);
            float tx = x + 60f, tw = Mathf.Max(0f, w - 60f);
            AvLay.Place(rankTitle.rectTransform, tx, rankY, tw, 18f);
            AvLay.Place(generationText.rectTransform, tx, rankY + 17f, tw, 16f);
            AvLay.Place(statusIcon.rectTransform, tx, rankY + 33f, 14f, 14f);
            AvLay.Place(statusText.rectTransform, tx + 18f, rankY + 32f, Mathf.Max(0f, tw - 18f), 16f);
        }

        public override void Restyle()
        {
            frame.PaintCard("card raised", AvTheme.SurfaceRaised, AvTheme.Frame);
            rankFrame.PaintCard("card inert", AvTheme.SurfaceInert, AvTheme.Hairline);
            strip.color = AvTheme.Hairline; profileTag.color = AvInk.Muted;
            callsignText.color = AvStyleHost.FuiInk("title", AvTheme.TextPrimary); nameLine.color = AvInk.Ink;
            rankCaption.color = AvInk.Muted; rankNumber.color = AvStyleHost.FuiInk("title", AvTheme.TextPrimary);
            rankTitle.color = AvInk.Key; generationText.color = AvInk.Dim;
            statusText.color = SqdTone.Text(status);
            if (statusIcon != null) statusIcon.color = SqdTone.Rail(status);
            squadronText.color = AvInk.Muted; portrait.Restyle(); emblem.Restyle(); stateChip.Restyle();
        }
    }

    private sealed class HostileWingCard : AvPart
    {
        private const float CardH = 122f, LeftW = 54f, TextX = 72f, Pad = 10f;
        private const int ThreatPips = 5, TallyMax = 12;
        private readonly AvFrame frame;
        private readonly Image rail;
        private readonly AvPortrait crest, portrait;
        private readonly TMP_Text symbol, wing, ace, skill, status, threatWord, members, target, noSkills;
        private readonly Image[] pips = new Image[ThreatPips], tally = new Image[TallyMax];
        private readonly AvGaugeGraphic aliveBar;
        private readonly AvFrame[] badgeFrames = new AvFrame[AceSkillCatalog.MaximumSkills];
        private readonly TMP_Text[] badgeText = new TMP_Text[AceSkillCatalog.MaximumSkills];
        private AvState state = AvState.Inert;
        private int threat, mask, aliveCount, totalCount;
        private float aliveFraction;
        public string CrestKey;

        public HostileWingCard(RectTransform parent)
        {
            Rect = AvLay.Child(parent, "HostileWing");
            frame = AvFrame.Add(Rect, "Frame", AvChamfer.Diagonal(6f)); AvLay.Fill(frame.rectTransform);
            rail = AvLay.Solid(Rect, "Rail", Color.clear);
            crest = new AvPortrait(Rect, "Crest", ""); portrait = new AvPortrait(Rect, "Ace");
            symbol = AvText.Make(Rect, "Symbol", AvTextRole.Head, "", TextAlignmentOptions.Center);
            wing = AvText.Make(Rect, "Wing", AvTextRole.Head); AvText.Fit(wing, false);
            ace = AvText.Make(Rect, "Ace", AvTextRole.ProseSmall); AvText.Fit(ace, false);
            skill = AvText.Make(Rect, "Skill", AvTextRole.Micro); AvText.Fit(skill, false);
            status = AvText.Make(Rect, "Status", AvTextRole.DataSmall, "", TextAlignmentOptions.MidlineRight); AvText.Fit(status, false);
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
            bool anySkill = false;
            for (int i = 0; i < badgeText.Length; i++)
            {
                bool active = AceSkillCatalog.Has(mask, i);
                AvBind.Active(badgeText[i], active); AvBind.Active(badgeFrames[i], active);
                anySkill |= active;
            }
            AvBind.Active(noSkills, !anySkill);
            state = alive <= 0 ? AvState.Inert : !string.IsNullOrEmpty(targetName) ? AvState.Danger : AvState.Caution;
            Restyle();
        }

        private static string ThreatWordOf(int level) =>
            level == 1 ? "LOW" : level == 2 ? "MODERATE" : level == 3 ? "HIGH" : level == 4 ? "SEVERE" : "EXTREME";

        public override float Measure(float width) => CardH;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            float tw = s.W - TextX - Pad;
            AvBind.Place(rail.rectTransform, 0f, 0f, 3f, s.H);
            crest.Place(new AvSlot(Pad + 2f, 8f, LeftW - 2f, 40f));
            portrait.Place(new AvSlot(Pad + 2f, 52f, LeftW - 2f, 62f));
            AvBind.Place(symbol.rectTransform, TextX, 6f, 18f, 20f);
            AvBind.Place(wing.rectTransform, TextX + 22f, 6f, tw - 22f - 120f, 20f);
            AvBind.Place(status.rectTransform, s.W - Pad - 116f, 6f, 116f, 20f);
            AvBind.Place(ace.rectTransform, TextX, 27f, tw, 16f);
            AvBind.Place(skill.rectTransform, TextX, 44f, tw, 14f);
            const float rowY = 61f;
            for (int i = 0; i < pips.Length; i++) AvBind.Place(pips[i].rectTransform, TextX + i * 17f, rowY + 5f, 14f, 6f);
            AvBind.Place(threatWord.rectTransform, TextX + pips.Length * 17f + 6f, rowY, 84f, 16f);
            float memberX = TextX + pips.Length * 17f + 96f;
            AvBind.Place(members.rectTransform, memberX, rowY, 92f, 16f);
            float stripX = memberX + 98f, stripW = Mathf.Max(20f, s.W - Pad - stripX);
            AvBind.Place(aliveBar.rectTransform, stripX, rowY + 6f, stripW, 4f);
            SqdTone.SetBar(aliveBar, aliveFraction, SqdTone.Rail(state));
            PlaceTally(stripX, rowY, stripW);
            float badgeW = 54f; int shown = 0;
            for (int i = 0; i < badgeText.Length; i++)
            {
                float x = TextX + shown * (badgeW + 4f);
                AvBind.Place(badgeFrames[i].rectTransform, x, 80f, badgeW, 20f); AvBind.Place(badgeText[i].rectTransform, x, 80f, badgeW, 20f);
                if (AceSkillCatalog.Has(mask, i)) shown++;
            }
            AvBind.Place(noSkills.rectTransform, TextX, 80f, tw, 20f);
            AvBind.Place(target.rectTransform, TextX, 104f, tw, 14f);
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
            Color tone = SqdTone.Rail(state);
            for (int i = 0; i < tally.Length; i++) AvBind.Color(tally[i], i < aliveCount ? tone : AvTheme.Hairline);
            AvBind.Color(rail, tone); AvBind.Color(wing, AvInk.Ink); AvBind.Color(symbol, tone); AvBind.Color(ace, AvInk.Ink);
            AvBind.Color(skill, AvInk.Dim); AvBind.Color(status, SqdTone.Text(state)); AvBind.Color(threatWord, SqdTone.Text(state));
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
