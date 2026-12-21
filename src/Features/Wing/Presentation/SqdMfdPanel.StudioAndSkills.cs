using System;
using System.Collections.Generic;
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
using BoscaliSummer.Features.Wing.Visuals;

namespace BoscaliSummer.Features.Wing.Presentation;

internal sealed partial class SqdMfdPanel
{
    private const float StudioEmblemHeight = 136f, StudioKneeboardHeight = 96f;
    private const int ProofCount = 4;
    private const string SkillIdleTitle = MfdStrings.Squadron.NoGradeSelected, SkillHint = "Each pick is permanent.";

    private static readonly string[] LayerLabels = { MfdStrings.Squadron.Shape, MfdStrings.Squadron.Split, MfdStrings.Squadron.Mark, MfdStrings.Squadron.Trim, MfdStrings.Squadron.Field, MfdStrings.Squadron.Second, MfdStrings.Squadron.Ink, MfdStrings.Squadron.Number };
    private static readonly string[] PaintNames = { MfdStrings.Squadron.Off, MfdStrings.Squadron.Colour, MfdStrings.Squadron.LowVis };

    private enum StudioTone : byte { Info, Ok, Warn, Bad }

    private bool studioArtDirty = true, studioPageBuilt, studioInsigniaPrimed, blazonSet, skillSigSet;
    private AvFlow studioPageFlow;
    private string studioMessage = string.Empty, skillIdleTitle = SkillIdleTitle, skillIdleDetail = SkillHint;
    private StudioTone studioMessageTone = StudioTone.Info;
    private float studioMessageUntil;
    private AvNote studioBlazon, studioContrast, skillStripTitle, skillStripEffect, skillStripDetail;
    private SqdStudioStepper[] studioLayers;
    private SqdStudioStepper studioArt, studioPaint, studioFlyAs, studioKneeboard;
    private AvPortrait studioEmblem, studioKneeboardArt;
    private AvField studioSquadronField;
    private SqdProofStrip studioProofs;
    private readonly EmblemDesign[] proofDesigns = new EmblemDesign[ProofCount], proofDrawn = new EmblemDesign[ProofCount];
    private readonly EmblemCanvas[] proofCanvases = new EmblemCanvas[ProofCount];
    private readonly bool[] proofDrawnSet = new bool[ProofCount];
    private EmblemDesign blazonFor;

    private SkillBoard skillBoard;
    private AvCard skillDetailCard;
    private AvControl skillConfirmButton;
    private readonly List<SkillRow> skillRows = new List<SkillRow>(AuthorizationCatalog.All.Length);
    private readonly List<SkillBranchRow> skillBranches = new List<SkillBranchRow>(8);
    private byte? skillAwaitingConfirmation;
    private int skillSig;

    private void ResetStudioPage()
    {
        studioArtDirty = true; studioPageFlow = null; studioPageBuilt = false; studioInsigniaPrimed = false;
        studioMessage = string.Empty; studioMessageTone = StudioTone.Info; studioMessageUntil = 0f;
        studioBlazon = studioContrast = null; studioLayers = null;
        studioArt = studioPaint = studioFlyAs = studioKneeboard = null;
        studioEmblem = studioKneeboardArt = null; studioSquadronField = null; studioProofs = null;
        blazonSet = false; Array.Clear(proofDrawnSet, 0, proofDrawnSet.Length);
    }

    private void BuildStudioPage(AvFlow p)
    {
        if (WingRosterState.SquadAvailable && MissionProfile.AllowsModule("wing"))
        {
            WingRosterState.BuildSquadron(TabStudio, p, Console, BuildInsigniaSubPage);
            return;
        }

        p.Add(new AvNote(p.Content, AvTextRole.Micro)).Set(MfdStrings.Squadron.SquadronTheWingModuleIsOff);
        BuildInsigniaSubPage(p);
        p.Section(AvIcon.UsersGroup, MfdStrings.Squadron.YourPilot, null);
        studioFlyAs = p.Add(new SqdStudioStepper(p.Content, AvIcon.Pilot, MfdStrings.Squadron.FlyAs,
            () => string.IsNullOrEmpty(settings.PilotProfile.Value) ? MfdStrings.Squadron.SquadronRecord : settings.PilotProfile.Value.ToUpperInvariant(),
            () => StepFlyAs(-1), () => StepFlyAs(1), valueMax: 160f));
    }

    private void BuildInsigniaSubPage(AvFlow p)
    {
        float half = AvFlowMath.ColumnWidth(p.Inner, 2, AvGridTokens.Gap);
        p.Section(AvIcon.Shield, MfdStrings.Squadron.SquadronInsignia, null);
        studioEmblem = new AvPortrait(p.Content, "Emblem", MfdStrings.Squadron.NoArt, StudioEmblemHeight, 0f)
        {
            Reticle = true,
            Cover = false
        };
        AvCard squadronCard = new AvCard(p.Content, Console.Ticker, half, null, true);
        studioSquadronField = squadronCard.Flow.Add(new AvField(squadronCard.Flow.Content, MfdStrings.Squadron.SquadronName, 24,
            value => settings.SquadronName.Value = value ?? string.Empty));
        studioSquadronField.Text = squadronName;
        studioBlazon = squadronCard.Flow.Add(new AvNote(squadronCard.Flow.Content, AvTextRole.ProseSmall));
        studioContrast = squadronCard.Flow.Add(new AvNote(squadronCard.Flow.Content, AvTextRole.Micro));
        squadronCard.Flow.Buttons(
            new AvControl.Spec(MfdStrings.Squadron.Roll, RollProofs, AvButtonStyle.Quiet, AvIcon.Refresh),
            new AvControl.Spec(MfdStrings.Squadron.NoArt, ClearArtFile, AvButtonStyle.Quiet, AvIcon.Eraser));
        p.Row(studioEmblem, squadronCard);

        p.Section(AvIcon.Sticker, MfdStrings.Squadron.ProofSheet);
        studioProofs = p.Add(new SqdProofStrip(p.Content, ProofCount, AdoptProof,
            "Swap this design with your current insignia. Select it again to undo."));
        int seed = NextSeed();
        for (int i = 0; i < ProofCount; i++)
        {
            if (proofCanvases[i] == null) proofCanvases[i] = new EmblemCanvas();
            proofDesigns[i] = EmblemDesign.Random(seed + i * 7919);
        }

        p.Section(AvIcon.Stack2, MfdStrings.Squadron.Layers, null);
        studioLayers = new SqdStudioStepper[EmblemDesign.LayerCount];
        for (int i = 0; i < studioLayers.Length; i++)
        {
            var layer = (EmblemLayer)i;
            studioLayers[i] = new SqdStudioStepper(p.Content, LayerIcon(i), LayerLabels[i], () => emblem.Name(layer),
                () => StepLayer(layer, -1), () => StepLayer(layer, 1));
            if ((i & 1) == 1) p.Row(studioLayers[i - 1], studioLayers[i]);
        }

        studioArt = new SqdStudioStepper(p.Content, AvIcon.Sticker, MfdStrings.Squadron.Art,
            () => emblemFileIndex >= 0 && emblemFileIndex < emblemFiles.Length
                ? System.IO.Path.GetFileNameWithoutExtension(emblemFiles[emblemFileIndex]) : MfdStrings.Squadron.Generated,
            () => CycleArtFile(-1), () => CycleArtFile(1));
        studioPaint = new SqdStudioStepper(p.Content, AvIcon.Plane, MfdStrings.Squadron.Paint, () => PaintNames[(int)settings.EmblemPaint.Value],
            () => CyclePaint(-1), () => CyclePaint(1));
        p.Row(studioArt, studioPaint);

        if (CockpitState.Kneeboard.Available)
        {
            p.Section(AvIcon.Pencil, MfdStrings.Squadron.Kneeboard, null);
            studioKneeboardArt = new AvPortrait(p.Content, "Kneeboard", MfdStrings.Squadron.Written, StudioKneeboardHeight, 0f)
            {
                Reticle = true,
                Cover = false
            };
            studioKneeboard = new SqdStudioStepper(p.Content, AvIcon.Clipboard, MfdStrings.Squadron.Card,
                () => CockpitState.Kneeboard.Name(CockpitState.Kneeboard.Selected),
                () => CockpitState.Kneeboard.Selected--, () => CockpitState.Kneeboard.Selected++, valueMax: 120f);
            p.Row(studioKneeboardArt, studioKneeboard);
        }
    }

    private static AvIcon LayerIcon(int index) => index switch
    {
        0 => AvIcon.Shield,
        1 => AvIcon.LayersSubtract,
        2 => AvIcon.Star,
        3 => AvIcon.Target,
        4 => AvIcon.Square,
        5 => AvIcon.Stack2,
        6 => AvIcon.Pencil,
        _ => AvIcon.Typography,
    };


    private void RefreshStudioPage()
    {
        if (settings == null || studioEmblem == null || studioEmblem.Rect == null) return;
        bool insigniaVisible = studioEmblem.Rect.gameObject.activeInHierarchy;
        if (studioInsigniaPrimed && !insigniaVisible) return;
        studioInsigniaPrimed = true;
        if (studioArtDirty && insigniaVisible) { studioArtDirty = false; emblemFiles = EmblemRenderer.ScanFiles(); }
        studioEmblem.Set(emblemSprite);
        if (!blazonSet || emblem != blazonFor)
        {
            blazonSet = true; blazonFor = emblem;
            studioBlazon.Set(emblem.Blazon());
            studioContrast.Set(emblem.Legible ? MfdStrings.Squadron.ContrastOkReadsAtDistance : MfdStrings.Squadron.ContrastLowMarkMayNotRead,
                emblem.Legible ? AvState.Ready : AvState.Caution);
        }
        for (int i = 0; i < studioLayers.Length; i++) studioLayers[i].Refresh();
        studioArt.Refresh(); studioPaint.Refresh(); studioFlyAs?.Refresh();
        for (int i = 0; i < ProofCount; i++)
        {
            if (proofDrawnSet[i] && proofDrawn[i] == proofDesigns[i]) continue;
            proofDrawnSet[i] = true; proofDrawn[i] = proofDesigns[i];
            studioProofs.Set(i, proofCanvases[i].Draw(proofDesigns[i]));
        }
        if (studioKneeboard != null && CockpitState.Kneeboard.Available)
        {
            studioKneeboard.Refresh();
            studioKneeboardArt.Set(CockpitState.Kneeboard.Preview(CockpitState.Kneeboard.Selected));
        }
    }

    private void StepFlyAs(int direction)
    {
        string[] pilots = WingRosterState.SavedPilotCallsigns();
        if (pilots.Length == 0) { NextMessage(MfdStrings.Squadron.NoSavedPilotsYetOpenStudioIn, StudioTone.Warn); return; }
        int at = Array.FindIndex(pilots, c => string.Equals(c, settings.PilotProfile.Value, StringComparison.OrdinalIgnoreCase)) + 1;
        int count = pilots.Length + 1;
        at = ((at + direction) % count + count) % count;
        settings.PilotProfile.Value = at == 0 ? string.Empty : pilots[at - 1];
        NextMessage(at == 0 ? MfdStrings.Squadron.YouFlyAsTheSquadronRecord : MfdStrings.Squadron.YouFlyAs(pilots[at - 1]), StudioTone.Ok);
        RefreshSoon();
    }

    private void StepLayer(EmblemLayer layer, int delta)
    {
        SetEmblem(emblem.With(layer, delta));
        string set = LayerLabels[(int)layer] + ": " + emblem.Name(layer) + ".";
        NextMessage(emblem.Legible ? set : MfdStrings.Squadron.TheMarkIsCloseInToneTo(set),
            emblem.Legible ? StudioTone.Ok : StudioTone.Warn);
    }

    private void SetEmblem(EmblemDesign design) { emblem = design; settings.Emblem.Value = emblem.Encode(); RefreshSoon(); }

    private void RollProofs()
    {
        int seed = NextSeed();
        for (int i = 0; i < ProofCount; i++) proofDesigns[i] = EmblemDesign.Random(seed + i * 7919);
        NextMessage(MfdStrings.Squadron.FourFreshProofsPrintedTapOneTo, StudioTone.Ok); RefreshSoon();
    }

    private void AdoptProof(int index)
    {
        if (index < 0 || index >= ProofCount) return;
        EmblemDesign previous = emblem;
        SetEmblem(proofDesigns[index]); proofDesigns[index] = previous;
        settings.EmblemFile.Value = string.Empty;
        NextMessage(MfdStrings.Squadron.AdoptedTheInsigniaYouHadIsOn, StudioTone.Ok);
    }

    private void CyclePaint(int direction)
    {
        int count = PaintNames.Length;
        var next = (EmblemPaint)((((int)settings.EmblemPaint.Value + direction) % count + count) % count);
        settings.EmblemPaint.Value = next;
        NextMessage(next == EmblemPaint.Off ? MfdStrings.Squadron.TailFinPaintOff
            : MfdStrings.Squadron.TailFinPaintOnlyYouSeeIt(PaintNames[(int)next]), StudioTone.Ok);
        RefreshSoon();
    }

    private void CycleArtFile(int direction)
    {
        if (emblemFiles.Length == 0) { NextMessage(MfdStrings.Squadron.NoPngFilesInTheBoscalisummerEmblems, StudioTone.Warn); return; }
        int index = emblemFileIndex;
        if (index < 0) index = direction > 0 ? 0 : emblemFiles.Length - 1;
        else index = ((index + direction) % emblemFiles.Length + emblemFiles.Length) % emblemFiles.Length;
        settings.EmblemFile.Value = emblemFiles[index];
        NextMessage(MfdStrings.Squadron.CustomEmblemArt(System.IO.Path.GetFileName(emblemFiles[index])), StudioTone.Ok);
        RefreshSoon();
    }

    private void ClearArtFile() { settings.EmblemFile.Value = string.Empty; NextMessage(MfdStrings.Squadron.UsingTheGeneratedInsignia, StudioTone.Ok); RefreshSoon(); }
    private void NextMessage(string message, StudioTone tone) { studioMessage = message ?? string.Empty; studioMessageTone = tone; studioMessageUntil = Time.unscaledTime + 8f; }
    private bool StudioMessageLive => !string.IsNullOrEmpty(studioMessage) && Time.unscaledTime < studioMessageUntil;

    private string StudioStatusLine()
    {
        if (StudioMessageLive) return studioMessage;
        bool onInsignia = studioEmblem != null && studioEmblem.Rect != null && studioEmblem.Rect.gameObject.activeInHierarchy;
        if (onInsignia && settings != null && settings.EmblemPaint.Value != EmblemPaint.Off && TailPaint.Status.Length > 0)
            return MfdStrings.Squadron.OnlyYouSeeIt(TailPaint.Status);
        return MissionProfile.AllowsModule("wing") ? WingRosterState.SquadronLine ?? string.Empty : string.Empty;
    }

    private static int NextSeed() => unchecked(Environment.TickCount ^ (Time.frameCount * 7919) ^ (int)Time.unscaledTime);

    private void ResetSkillRows()
    {
        skillSigSet = false; skillRows.Clear(); skillBranches.Clear(); skillBoard = null; skillDetailCard = null;
        skillStripTitle = skillStripEffect = skillStripDetail = null; skillConfirmButton = null;
        skillIdleTitle = SkillIdleTitle; skillIdleDetail = SkillHint; skillAwaitingConfirmation = null;
    }

    private void CancelSkillConfirmation() => skillAwaitingConfirmation = null;

    private sealed class SkillLane { public string Name; public readonly List<AuthorizationView> Nodes = new List<AuthorizationView>(AuthorizationCatalog.MaximumDepth); }
    private sealed class SkillRow { public byte Id; public SkillNode Node; }

    private void BuildSkillsPage(AvFlow p)
    {
        AuthorizationView[] perks = progression != null ? progression.GetAuthorizations() : Array.Empty<AuthorizationView>();
        if (perks.Length == 0)
        {
            AvRow empty = p.Add(new AvRow(p.Content));
            empty.Set(MfdStrings.Squadron.NoAuthorizations, MfdStrings.Squadron.ThisHostHasNotConfiguredOpsAuthorizations, "", AvState.Inert);
            return;
        }
        var lanes = new List<SkillLane>(4);
        for (int i = 0; i < perks.Length; i++) LaneOf(lanes, perks[i].Branch).Nodes.Add(perks[i]);
        skillBoard = p.Add(new SkillBoard(p.Content, Console.Ticker, lanes, SelectSkill), 1f);
        skillRows.AddRange(skillBoard.Rows); skillBranches.AddRange(skillBoard.Branches);

        skillDetailCard = new AvCard(p.Content, Console.Ticker, p.Inner, null, true);
        skillStripTitle = skillDetailCard.Flow.Add(new AvNote(skillDetailCard.Flow.Content, AvTextRole.Head) { MinHeight = 14f, StretchText = true });
        skillStripEffect = skillDetailCard.Flow.Add(new AvNote(skillDetailCard.Flow.Content, AvTextRole.DataStrong) { MinHeight = 14f, StretchText = true });
        skillStripDetail = skillDetailCard.Flow.Add(new AvNote(skillDetailCard.Flow.Content, AvTextRole.ProseSmall) { MinHeight = 18f, StretchText = true });
        AvButtons buttons = skillDetailCard.Flow.Buttons(new AvControl.Spec(MfdStrings.Squadron.CommitGrade, CommitSelected, AvButtonStyle.Primary, AvIcon.CircleCheck));
        skillConfirmButton = buttons.Controls[0];
        skillConfirmButton.Interactable = false;
        p.Add(skillDetailCard);
    }

    private static SkillLane LaneOf(List<SkillLane> lanes, string name)
    {
        for (int i = 0; i < lanes.Count; i++) if (string.Equals(lanes[i].Name, name, StringComparison.Ordinal)) return lanes[i];
        var lane = new SkillLane { Name = name }; lanes.Add(lane); return lane;
    }

    private static string CellName(AuthorizationView view) => view.Name.ToUpperInvariant();
    private void CommitSelected() { if (skillAwaitingConfirmation.HasValue) CommitSkill(skillAwaitingConfirmation.Value); }
    private static bool IsUnlocked(AuthorizationView[] perks, byte id) => TryFind(perks, id, out AuthorizationView view) && view.Unlocked;

    private static AuthorizationDef AuthorizationOf(AuthorizationView view)
    {
        for (int i = 0; i < AuthorizationCatalog.All.Length; i++) if (AuthorizationCatalog.All[i].Id == view.Id) return AuthorizationCatalog.All[i];
        return default;
    }

    private void SelectSkill(byte id)
    {
        if (!ProgressionActive || progression == null || progression.UnlockPending || !TryFind(progression.GetAuthorizations(), id, out _)) return;
        skillAwaitingConfirmation = id; RefreshSoon();
    }

    private void CommitSkill(byte id)
    {
        if (!ProgressionActive || progression == null || progression.UnlockPending || skillAwaitingConfirmation != id ||
            !TryFind(progression.GetAuthorizations(), id, out AuthorizationView view) || view.Unlocked || !view.Affordable) return;
        skillAwaitingConfirmation = null; skillIdleTitle = SkillIdleTitle; skillIdleDetail = SkillHint;
        progression.RequestUnlock(id); RefreshSoon();
    }

    private static string BlockReason(AuthorizationView view) =>
        view.Block == AuthorizationView.BlockGrade ? MfdStrings.Squadron.TheGradeBeforeItIsNotCommitted
        : MfdStrings.Squadron.NoUnspentPickFlyCaptureOrRescue;

    private static bool TryFind(AuthorizationView[] perks, byte id, out AuthorizationView view)
    {
        for (int i = 0; i < perks.Length; i++) if (perks[i].Id == id) { view = perks[i]; return true; }
        view = default; return false;
    }

    private void RefreshSkillsPage()
    {
        if (skillStripTitle == null || progression == null || !ProgressionActive) return;
        bool requestPending = progression.UnlockPending;
        if (requestPending) skillAwaitingConfirmation = null;
        AuthorizationView[] perks = progression.GetAuthorizations();
        int sig = Mix(Mix(Mix(17, progression.AvailablePoints), skillAwaitingConfirmation ?? -1), (requestPending ? 1 : 0) | (progression.BypassRequirements ? 2 : 0));
        for (int i = 0; i < perks.Length; i++) sig = Mix(sig, (perks[i].Unlocked ? 1 : 0) | (perks[i].Affordable ? 2 : 0) | (perks[i].Block << 2));
        if (skillSigSet && sig == skillSig) return;
        skillSigSet = true; skillSig = sig;
        for (int i = 0; i < skillRows.Count; i++) PaintSkill(skillRows[i], perks);
        for (int i = 0; i < skillBranches.Count; i++) PaintLane(skillBranches[i], perks);
        AuthorizationView selected = default;
        bool hasSelection = skillAwaitingConfirmation.HasValue && TryFind(perks, skillAwaitingConfirmation.Value, out selected);
        bool canConfirm = hasSelection && !requestPending && !selected.Unlocked && selected.Affordable;
        if (skillConfirmButton != null) { skillConfirmButton.Interactable = canConfirm; skillConfirmButton.Latched = canConfirm; }
        AvTip.Set(skillConfirmButton.Rect, requestPending ? MfdStrings.Squadron.WaitingForTheHost
            : canConfirm ? "Spend one pick permanently." : hasSelection ? BlockReason(selected) : "Select an open grade first.");
        if (requestPending)
        {
            skillDetailCard?.SetHighlight(Color.clear, AvTheme.RailCaution);
            skillStripTitle.Set(MfdStrings.Squadron.WaitingForTheHost); skillStripTitle.Color = AvTheme.RailCaution;
            skillStripEffect.Set(MfdStrings.Squadron.PickSent); skillStripEffect.Color = AvTheme.RailCaution;
            skillStripDetail.Set(MfdStrings.Squadron.TheBoardUpdatesWhenTheHostConfirms);
        }
        else if (hasSelection)
        {
            AuthorizationDef definition = AuthorizationOf(selected);
            string grade = MfdStrings.Squadron.AuthorizationGrade(definition.Lane, AvNum.Thousands(definition.Grade), definition.Tag);
            if (selected.Unlocked)
            {
                Color ready = AvInk.State(AvState.Ready);
                skillDetailCard?.SetHighlight(Color.clear, ready);
                skillStripTitle.Set(MfdStrings.Squadron.G(definition.Lane, AvNum.Thousands(definition.Grade), selected.Name.ToUpperInvariant()));
                skillStripTitle.Color = ready;
                skillStripEffect.Set("HELD · " + grade);
                skillStripEffect.Color = SqdTone.Text(AvState.Ready);
            }
            else if (!selected.Affordable)
            {
                skillDetailCard?.SetHighlight(Color.clear, AvInk.Frame);
                skillStripTitle.Set(MfdStrings.Squadron.G(definition.Lane, AvNum.Thousands(definition.Grade), selected.Name.ToUpperInvariant()));
                skillStripTitle.Color = AvInk.Ink;
                skillStripEffect.Set("LOCKED · " + BlockReason(selected));
                skillStripEffect.Color = AvTheme.RailCaution;
            }
            else
            {
                Color picked = AvInk.Select;
                skillDetailCard?.SetHighlight(Color.clear, picked);
                skillStripTitle.Set(MfdStrings.Squadron.G(definition.Lane, AvNum.Thousands(definition.Grade), selected.Name.ToUpperInvariant()));
                skillStripTitle.Color = picked;
                skillStripEffect.Set(grade);
                skillStripEffect.Color = SqdTone.Text(AvState.Ready);
            }
            skillStripDetail.Set(selected.Description);
        }
        else
        {
            skillDetailCard?.SetHighlight(null, null);
            int free = progression.AvailablePoints;
            skillStripTitle.Set(skillIdleTitle); skillStripTitle.Color = AvTheme.TextPrimary;
            skillStripEffect.Set(progression.BypassRequirements ? MfdStrings.Squadron.DebugBypassEveryGradeOpen
                : free > 0 ? AvNum.Thousands(free) + (free == 1 ? " PICK IN HAND" : " PICKS IN HAND") : MfdStrings.Squadron.NoPickInHand);
            skillStripEffect.Color = free > 0 || progression.BypassRequirements ? SqdTone.Text(AvState.Ready) : AvTheme.Disabled;
            skillStripDetail.Set(skillIdleDetail);
        }
    }

    private void PaintSkill(SkillRow row, AuthorizationView[] perks)
    {
        if (!TryFind(perks, row.Id, out AuthorizationView perk)) return;
        bool armed = skillAwaitingConfirmation == row.Id && !perk.Unlocked && perk.Affordable;
        SkillNodeState state = perk.Unlocked ? SkillNodeState.Held
            : armed ? SkillNodeState.Selected : perk.Affordable ? SkillNodeState.Open : SkillNodeState.Locked;
        AuthorizationDef definition = AuthorizationOf(perk);
        string help = perk.Unlocked ? perk.Name + ". Held. " + perk.Description
            : perk.Affordable || armed ? perk.Name + ". " + perk.Description : perk.Name + ". " + BlockReason(perk);
        row.Node.Paint(CellName(perk), state, help);
        row.Node.SetEffect(SkillStatTag(definition));
    }

    private static string SkillStatTag(in AuthorizationDef d)
    {
        if (d.IsClearance) return d.Tag;
        int pct = Mathf.RoundToInt(d.Effect.Amount * 100f);
        switch (d.Effect.Kind)
        {
            case AuthEffectKind.Cost: return "-" + AvNum.Thousands(pct) + "% OP";
            case AuthEffectKind.Cooldown: return "-" + AvNum.Thousands(pct) + "% CD";
            case AuthEffectKind.Duration: return "+" + AvNum.Thousands(pct) + "% DUR";
            case AuthEffectKind.Range: return "+" + AvNum.Thousands(pct) + "% RNG";
            case AuthEffectKind.Slot: return "+" + AvNum.Thousands((int)d.Effect.Amount) + " SLOT";
            default: return d.Tag;
        }
    }

    private static void PaintLane(SkillBranchRow lane, AuthorizationView[] perks)
    {
        int taken = 0;
        for (int n = 0; n < lane.Ids.Count; n++) if (IsUnlocked(perks, lane.Ids[n])) taken++;
        bool full = taken >= lane.Ids.Count;
        lane.Paint(taken, lane.Ids.Count, full ? "MAXED" : "OPEN", full ? AvState.Ready : AvState.Info);
    }

    internal enum SkillNodeState : byte { Locked, Open, Held, Selected }

    private sealed class SkillBranchRow
    {
        private const float HeaderName = 18f, BarY = 21f, StatusY = 27f;
        private readonly TMP_Text name, count, status;
        private readonly AvGaugeGraphic bar;
        private AvState state = AvState.Info;
        private float fraction;
        public readonly List<byte> Ids = new List<byte>(AuthorizationCatalog.MaximumDepth);

        public SkillBranchRow(RectTransform parent, string laneName)
        {
            name = AvText.Make(parent, "Lane " + laneName, AvTextRole.Head, laneName); AvText.Fit(name, false);
            count = AvText.Make(parent, "LaneCount " + laneName, AvTextRole.DataSmall, "", TextAlignmentOptions.MidlineRight); AvText.Fit(count, false);
            status = AvText.Make(parent, "LaneState " + laneName, AvTextRole.Label, ""); AvText.Fit(status, false);
            bar = SqdTone.MakeSegments(parent, "Lane " + laneName, 6, 1.5f);
        }

        public void Place(float x, float y, float width)
        {
            AvBind.Place(name.rectTransform, x, y, width, HeaderName); AvBind.Place(bar.rectTransform, x, y + BarY, width, 4f);
            AvBind.Place(status.rectTransform, x, y + StatusY, Mathf.Max(0f, width - 34f), 14f);
            AvBind.Place(count.rectTransform, x + width - 34f, y + StatusY, 34f, 14f);
        }

        public void Paint(int taken, int total, string word, AvState next)
        {
            AvBind.Text(count, AvNum.Thousands(taken) + "/" + AvNum.Thousands(total));
            AvBind.Text(status, word); state = next; fraction = total <= 0 ? 0f : taken / (float)total; Restyle();
        }

        public void Restyle()
        {
            bool closed = state == AvState.Inert;
            AvBind.Color(name, closed ? AvTheme.Disabled : AvInk.Ink); AvBind.Color(count, closed ? AvTheme.Disabled : AvInk.Ink);
            AvBind.Color(status, closed ? AvTheme.Disabled : SqdTone.Text(state));
            SqdTone.SetBar(bar, fraction, closed ? AvTheme.RailInert : SqdTone.Rail(state));
        }
    }

    internal sealed class SkillNode : AvPart
    {
        private readonly AvFrame frame;
        private readonly Image rail;
        private readonly TMP_Text icon, glyph, label, effect;
        private readonly Action<byte> onSelect;
        private readonly byte id;
        private SkillNodeState state = SkillNodeState.Locked;
        private bool hover;
        public Image Connector;
        public const float EffectHeight = 70f;

        public SkillNode(RectTransform parent, byte authorizationId, Action<byte> select)
        {
            id = authorizationId; onSelect = select;
            Rect = AvLay.Child(parent, "Node " + authorizationId);
            frame = AvFrame.Add(Rect, "Frame", default(AvChamfer)); frame.Radius = 0f; frame.Stroke = 1f; frame.Bracket = 0f; AvLay.Fill(frame.rectTransform);
            rail = AvLay.Solid(Rect, "Rail", Color.clear);
            icon = AvIcons.Make(Rect, IconOf(authorizationId), AvGridTokens.IconHead, Color.white);
            glyph = AvIcons.Make(Rect, AvIcon.Lock, AvGridTokens.IconInline, Color.white);
            label = AvText.Make(Rect, "Name", AvTextRole.Label, "", TextAlignmentOptions.TopLeft, true);
            AvText.Fit(label, true);
            effect = AvText.Make(Rect, "Effect", AvTextRole.Micro, "", TextAlignmentOptions.BottomLeft); AvText.Fit(effect, false);
            AvHit hit = AvHit.On(frame);
            hit.Hover = h => { hover = h; Restyle(); };
            hit.Click = e => onSelect?.Invoke(id);
            Restyle();
        }

        public void SetEffect(string text)
        {
            if (AvText.Set(effect, text) && Rect.rect.width > 0f)
                PlaceLabel(Rect.rect.width, Rect.rect.height);
        }

        public void Paint(string name, SkillNodeState next, string help)
        {
            AvTip.Set(Rect, help);
            if (next == state && glyph.text.Length > 0 && string.Equals(label.text, name ?? "", StringComparison.Ordinal)) return;
            AvBind.Text(label, name);
            if (next == state && glyph.text.Length > 0) { Restyle(); return; }
            state = next; AvIcons.Set(glyph, GlyphFor(next), AvGridTokens.IconInline); Restyle();
        }

        private static AvIcon IconOf(byte authorizationId) =>
            AuthorizationCatalog.IsDefined(authorizationId) && Enum.TryParse(AuthorizationCatalog.Get(authorizationId).Icon, out AvIcon named) ? named : AvIcon.Star;

        private static AvIcon GlyphFor(SkillNodeState s) =>
            s == SkillNodeState.Held ? AvIcon.CircleCheck : s == SkillNodeState.Selected ? AvIcon.Target : s == SkillNodeState.Open ? AvIcon.Circle : AvIcon.Lock;

        public override float Measure(float width) => SkillBoardLayout.NodeHeight;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            AvBind.Place(rail.rectTransform, 0f, 0f, 3f, s.H);
            AvBind.Place(icon.rectTransform, 8f, 4f, 16f, 16f);
            AvBind.Place(glyph.rectTransform, s.W - 19f, 5f, 14f, 14f);
            PlaceLabel(s.W, s.H);
        }

        private void PlaceLabel(float width, float height)
        {
            bool hasEffect = effect.text.Length > 0;
            bool tall = height >= EffectHeight && hasEffect && AvText.Width(effect) <= width - 14f;
            AvBind.Place(label.rectTransform, 8f, 21f, width - 14f, tall ? 32f : height - 24f);
            AvBind.Active(effect, hasEffect);
            if (!hasEffect) return;
            if (tall)
            {
                effect.alignment = TextAlignmentOptions.BottomLeft;
                AvBind.Place(effect.rectTransform, 8f, height - 17f, width - 14f, 14f);
            }
            else
            {
                effect.alignment = TextAlignmentOptions.MidlineLeft;
                AvBind.Place(effect.rectTransform, 28f, 4f, Mathf.Max(1f, width - 50f), 16f);
            }
        }

        public override void Restyle()
        {
            Color s0 = AvStyleHost.FuiColor("surface-sunken", AvTheme.Ground), s2 = AvStyleHost.FuiColor("surface", AvTheme.Surface), s3 = AvStyleHost.FuiColor("surface-raised", AvTheme.SurfaceRaised);
            Color picked = AvInk.Select;
            Color fill = state == SkillNodeState.Locked ? s0 : state == SkillNodeState.Selected ? s3 : (state == SkillNodeState.Open && hover) ? s3 : s2;
            Color accent = state switch
            {
                SkillNodeState.Held => AvInk.State(AvState.Ready),
                SkillNodeState.Open => AvTheme.RailInfo,
                SkillNodeState.Selected => picked,
                _ => AvInk.Muted,
            };
            Color ink = state == SkillNodeState.Locked ? AvInk.Dim : AvInk.Ink;
            bool stroked = state != SkillNodeState.Locked || hover;
            frame.Stroke = stroked ? 1f : 0f;
            Color border = state == SkillNodeState.Selected ? picked
                : state == SkillNodeState.Held ? accent.WithAlpha(0.6f)
                : state == SkillNodeState.Open ? (hover ? picked : AvInk.Frame)
                : hover ? AvInk.Hairline : Color.clear;
            frame.Paint(fill, border);
            rail.color = state == SkillNodeState.Selected ? picked
                : state == SkillNodeState.Held ? accent.WithAlpha(.5f)
                : (state == SkillNodeState.Open && hover) ? accent.WithAlpha(0.75f)
                : Color.clear;
            glyph.color = icon.color = state == SkillNodeState.Locked ? AvInk.Muted : accent;
            label.color = ink;
            effect.color = state == SkillNodeState.Locked ? AvInk.Muted : state == SkillNodeState.Held || state == SkillNodeState.Selected ? accent : AvInk.Dim;
            if (Connector != null) Connector.color = state == SkillNodeState.Held ? AvInk.State(AvState.Ready).WithAlpha(.8f) : AvInk.Hairline;
        }
    }

    private sealed class SkillBoard : AvPart
    {
        private readonly List<SkillLane> lanes;
        private readonly int grades;
        private readonly TMP_Text[] legendIcons = new TMP_Text[4], legendWords = new TMP_Text[4], tierLabels;
        public readonly List<SkillRow> Rows = new List<SkillRow>(24);
        public readonly List<SkillBranchRow> Branches = new List<SkillBranchRow>(4);
        private const float MaxNodeGrowth = 24f;

        public SkillBoard(RectTransform parent, AvTicker ticker, List<SkillLane> lanes, Action<byte> onSelect)
        {
            this.lanes = lanes;
            for (int i = 0; i < lanes.Count; i++) grades = Math.Max(grades, lanes[i].Nodes.Count);
            Rect = AvLay.Child(parent, "SkillBoard");
            AvIcon[] icons = { AvIcon.CircleCheck, AvIcon.Circle, AvIcon.Target, AvIcon.Lock };
            string[] words = { "HELD", "OPEN", "SELECTED", "LOCKED" };
            for (int i = 0; i < words.Length; i++)
            {
                legendIcons[i] = AvIcons.Make(Rect, icons[i], AvGridTokens.IconInline, Color.white);
                legendWords[i] = AvText.Make(Rect, "Legend" + i, AvTextRole.Label, words[i]); AvText.Fit(legendWords[i], false);
            }
            tierLabels = new TMP_Text[grades];
            for (int g = 0; g < grades; g++) tierLabels[g] = AvText.Make(Rect, "Tier" + (g + 1), AvTextRole.DataSmall, (g + 1).ToString(), TextAlignmentOptions.Center);
            for (int l = 0; l < lanes.Count; l++)
            {
                var branch = new SkillBranchRow(Rect, lanes[l].Name);
                for (int n = 0; n < lanes[l].Nodes.Count; n++) branch.Ids.Add(lanes[l].Nodes[n].Id);
                Branches.Add(branch);
                for (int g = 0; g < lanes[l].Nodes.Count; g++)
                {
                    byte id = lanes[l].Nodes[g].Id;
                    var node = new SkillNode(Rect, id, onSelect);
                    if (g < lanes[l].Nodes.Count - 1) node.Connector = AvLay.Solid(Rect, "Connector " + id, AvTheme.Hairline);
                    if (ticker != null) ticker.Register(node);
                    Rows.Add(new SkillRow { Id = id, Node = node });
                }
            }
            Restyle();
        }

        public override float Measure(float width) => SkillBoardLayout.ContentHeight(grades);

        public override void Place(AvSlot s)
        {
            base.Place(s);
            float growth = grades > 0 ? Mathf.Clamp((s.H - SkillBoardLayout.ContentHeight(grades)) / grades, 0f, MaxNodeGrowth) : 0f;
            float nodeHeight = SkillBoardLayout.NodeHeight + growth, cellWidth = SkillBoardLayout.CellWidth(s.W, lanes.Count);
            float pitch = s.W / legendWords.Length;
            for (int i = 0; i < legendWords.Length; i++)
            {
                AvLay.Place(legendIcons[i].rectTransform, i * pitch + 2f, 3f, 14f, 14f);
                AvLay.Place(legendWords[i].rectTransform, i * pitch + 22f, 0f, Math.Max(0f, pitch - 26f), SkillBoardLayout.LegendHeight);
            }
            for (int l = 0; l < lanes.Count; l++) Branches[l].Place(SkillBoardLayout.CellX(0f, cellWidth, l), SkillBoardLayout.HeaderTop, cellWidth);
            for (int g = 0; g < grades; g++) AvLay.Place(tierLabels[g].rectTransform, 0f, SkillBoardLayout.NodeTop(g) + g * growth, SkillBoardLayout.Gutter, nodeHeight);
            int index = 0;
            for (int l = 0; l < lanes.Count; l++)
            {
                float laneX = SkillBoardLayout.CellX(0f, cellWidth, l);
                for (int g = 0; g < lanes[l].Nodes.Count; g++)
                {
                    float y = SkillBoardLayout.NodeTop(g) + g * growth;
                    SkillNode node = Rows[index].Node;
                    node.Place(new AvSlot(laneX, y, cellWidth, nodeHeight));
                    if (node.Connector != null) AvLay.Place(node.Connector.rectTransform, laneX + cellWidth * .5f - 1f, y + nodeHeight, 2f, SkillBoardLayout.NodeGap);
                    index++;
                }
            }
        }

        private static Color LegendTone(int index) =>
            index == 0 ? AvInk.State(AvState.Ready)
            : index == 1 ? AvTheme.RailInfo
            : index == 2 ? AvInk.Select
            : AvTheme.Disabled;

        public override void Restyle()
        {
            for (int i = 0; i < legendWords.Length; i++) { legendIcons[i].color = LegendTone(i); legendWords[i].color = AvInk.Dim; }
            foreach (TMP_Text tier in tierLabels) tier.color = AvInk.Muted;
            foreach (SkillBranchRow branch in Branches) branch.Restyle();
        }
    }
}
