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
    private const string StudioQuietLine = "Insignia, squadron name and fin paint are local cosmetics; nothing is uploaded.";
    private const string SkillIdleTitle = "NO GRADE SELECTED", SkillHint = "Tap an open grade to read what it buys. One pick, no undo.";

    private static readonly string[] LayerLabels = { "SHAPE", "SPLIT", "MARK", "TRIM", "FIELD", "SECOND", "INK", "NUMBER" };
    private static readonly string[] LayerHelp =
    {
        "outer shape", "field split", "centre mark", "trim around the mark", "field colour",
        "second field colour (used by a split field)", "mark and rim colour", "squadron number (NONE leaves it off)",
    };
    private static readonly string[] PaintNames = { "OFF", "COLOUR", "LOW-VIS" };

    private enum StudioTone : byte { Info, Ok, Warn, Bad }

    private bool studioArtDirty = true, studioPageBuilt, blazonSet, skillSigSet;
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
    private readonly List<SkillRow> skillRows = new List<SkillRow>(PerkCatalog.All.Length);
    private readonly List<SkillBranchRow> skillBranches = new List<SkillBranchRow>(8);
    private byte? skillAwaitingConfirmation;
    private int skillSig;

    private void ResetStudioPage()
    {
        studioArtDirty = true; studioPageFlow = null; studioPageBuilt = false;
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
            p.Section(AvIcon.UsersGroup, "Squadron", null);
            WingRosterState.BuildSquadron(TabStudio, p, Console);
        }
        else p.Add(new AvNote(p.Content, AvTextRole.Micro)).Set("SQUADRON · THE WING MODULE IS OFF");

        float half = AvFlowMath.ColumnWidth(p.Inner, 2, AvGridTokens.Gap);
        p.Section(AvIcon.Shield, "Squadron insignia", null);
        studioEmblem = new AvPortrait(p.Content, "Emblem", "NO ART", StudioEmblemHeight, 0f)
        {
            Reticle = true,
            Help = "Your squadron insignia, shown on the pilot card. Local cosmetic only; nothing is uploaded.",
        };
        AvCard squadronCard = new AvCard(p.Content, Console.Ticker, half, null, true);
        squadronCard.SetHighlight(AvInk.Frame.WithAlpha(0.35f), AvStyleHost.FuiColor("picked", AvTheme.Picked));
        studioSquadronField = squadronCard.Flow.Add(new AvField(squadronCard.Flow.Content, "SQUADRON NAME", 24,
            value => settings.SquadronName.Value = value ?? string.Empty));
        studioSquadronField.Text = squadronName;
        FieldHelp(studioSquadronField, "Local squadron name shown on the pilot status page.");
        studioBlazon = squadronCard.Flow.Add(new AvNote(squadronCard.Flow.Content, AvTextRole.ProseSmall));
        studioContrast = squadronCard.Flow.Add(new AvNote(squadronCard.Flow.Content, AvTextRole.Micro));
        AvButtons emblemButtons = squadronCard.Flow.Buttons(
            new AvControl.Spec("ROLL", RollProofs, AvButtonStyle.Quiet, AvIcon.Refresh),
            new AvControl.Spec("NO ART", ClearArtFile, AvButtonStyle.Quiet, AvIcon.Eraser));
        emblemButtons.Controls[0].Help = "Print four fresh proofs below. Your insignia stays as it is until you tap one.";
        emblemButtons.Controls[1].Help = "Use the generated insignia instead of a PNG.";
        p.Row(studioEmblem, squadronCard);

        p.Section(AvIcon.Sticker, "Proof sheet", "Tap a proof to adopt it");
        studioProofs = p.Add(new SqdProofStrip(p.Content, ProofCount, AdoptProof,
            "Tap to adopt this proof. The insignia you had takes its place on the sheet, so a swap can always be undone."));
        int seed = NextSeed();
        for (int i = 0; i < ProofCount; i++)
        {
            if (proofCanvases[i] == null) proofCanvases[i] = new EmblemCanvas();
            proofDesigns[i] = EmblemDesign.Random(seed + i * 7919);
        }

        p.Section(AvIcon.Stack2, "Layers", null);
        studioLayers = new SqdStudioStepper[EmblemDesign.LayerCount];
        for (int i = 0; i < studioLayers.Length; i++)
        {
            var layer = (EmblemLayer)i;
            studioLayers[i] = new SqdStudioStepper(p.Content, LayerIcon(i), LayerLabels[i], () => emblem.Name(layer),
                () => StepLayer(layer, -1), () => StepLayer(layer, 1));
            StepperHelp(studioLayers[i], LayerHelp[i]);
            if ((i & 1) == 1) p.Row(studioLayers[i - 1], studioLayers[i]);
        }

        studioArt = new SqdStudioStepper(p.Content, AvIcon.Sticker, "ART",
            () => emblemFileIndex >= 0 && emblemFileIndex < emblemFiles.Length
                ? System.IO.Path.GetFileNameWithoutExtension(emblemFiles[emblemFileIndex]) : "GENERATED",
            () => CycleArtFile(-1), () => CycleArtFile(1));
        studioPaint = new SqdStudioStepper(p.Content, AvIcon.Plane, "PAINT", () => PaintNames[(int)settings.EmblemPaint.Value],
            () => CyclePaint(-1), () => CyclePaint(1));
        StepperHelp(studioArt, "PNG in the emblem folder (GENERATED keeps the insignia above)");
        StepperHelp(studioPaint, "tail-fin paint: OFF, full COLOUR, or two-grey LOW-VIS. Only you see it, on your own aircraft");
        p.Row(studioArt, studioPaint);

        if (CockpitState.Kneeboard.Available)
        {
            p.Section(AvIcon.Pencil, "Kneeboard", null);
            studioKneeboardArt = new AvPortrait(p.Content, "Kneeboard", "WRITTEN", StudioKneeboardHeight, 0f)
            {
                Reticle = true,
                Help = "The card on your cockpit kneeboard (look down at your free-hand thigh). Local cosmetic.",
            };
            studioKneeboard = new SqdStudioStepper(p.Content, AvIcon.Clipboard, "CARD",
                () => CockpitState.Kneeboard.Name(CockpitState.Kneeboard.Selected),
                () => CockpitState.Kneeboard.Selected--, () => CockpitState.Kneeboard.Selected++, valueMax: 120f);
            StepperHelp(studioKneeboard, "kneeboard card. MISSION CARD writes your sortie; the others are pictures strapped to your thigh");
            p.Row(studioKneeboardArt, studioKneeboard);
        }

        p.Section(AvIcon.UsersGroup, "Your pilot", null);
        studioFlyAs = p.Add(new SqdStudioStepper(p.Content, AvIcon.Pilot, "FLY AS",
            () => string.IsNullOrEmpty(settings.PilotProfile.Value) ? "SQUADRON RECORD" : settings.PilotProfile.Value.ToUpperInvariant(),
            () => StepFlyAs(-1), () => StepFlyAs(1), valueMax: 160f));
        StepperHelp(studioFlyAs, "saved pilot to fly as (SQUADRON RECORD shows the host's generated pilot)");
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

    private static void StepperHelp(SqdStudioStepper stepper, string what) { stepper.Minus.Help = "Previous " + what + "."; stepper.Plus.Help = "Next " + what + "."; }
    private static void FieldHelp(AvField field, string text) => AvHelpTip.Attach(field.Rect.gameObject, text);

    private void RefreshStudioPage()
    {
        if (settings == null || studioEmblem == null) return;
        if (studioArtDirty) { studioArtDirty = false; emblemFiles = EmblemRenderer.ScanFiles(); }
        studioEmblem.Set(emblemSprite);
        if (!blazonSet || emblem != blazonFor)
        {
            blazonSet = true; blazonFor = emblem;
            studioBlazon.Set(emblem.Blazon());
            studioContrast.Set(emblem.Legible ? "CONTRAST OK · READS AT DISTANCE" : "CONTRAST LOW · MARK MAY NOT READ",
                emblem.Legible ? AvState.Ready : AvState.Caution);
        }
        for (int i = 0; i < studioLayers.Length; i++) studioLayers[i].Refresh();
        studioArt.Refresh(); studioPaint.Refresh(); studioFlyAs.Refresh();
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
        if (pilots.Length == 0) { NextMessage("No saved pilots yet: open STUDIO in SQUADRON above and write one.", StudioTone.Warn); return; }
        int at = Array.FindIndex(pilots, c => string.Equals(c, settings.PilotProfile.Value, StringComparison.OrdinalIgnoreCase)) + 1;
        int count = pilots.Length + 1;
        at = ((at + direction) % count + count) % count;
        settings.PilotProfile.Value = at == 0 ? string.Empty : pilots[at - 1];
        NextMessage(at == 0 ? "You fly as the squadron record." : "You fly as " + pilots[at - 1] + ".", StudioTone.Ok);
        RefreshSoon();
    }

    private void StepLayer(EmblemLayer layer, int delta)
    {
        SetEmblem(emblem.With(layer, delta));
        string set = LayerLabels[(int)layer] + ": " + emblem.Name(layer) + ".";
        NextMessage(emblem.Legible ? set : set + " The mark is close in tone to its field and may not read at distance.",
            emblem.Legible ? StudioTone.Ok : StudioTone.Warn);
    }

    private void SetEmblem(EmblemDesign design) { emblem = design; settings.Emblem.Value = emblem.Encode(); RefreshSoon(); }

    private void RollProofs()
    {
        int seed = NextSeed();
        for (int i = 0; i < ProofCount; i++) proofDesigns[i] = EmblemDesign.Random(seed + i * 7919);
        NextMessage("Four fresh proofs printed. Tap one to adopt it.", StudioTone.Ok); RefreshSoon();
    }

    private void AdoptProof(int index)
    {
        if (index < 0 || index >= ProofCount) return;
        EmblemDesign previous = emblem;
        SetEmblem(proofDesigns[index]); proofDesigns[index] = previous;
        settings.EmblemFile.Value = string.Empty;
        NextMessage("Adopted. The insignia you had is on the sheet in its place.", StudioTone.Ok);
    }

    private void CyclePaint(int direction)
    {
        int count = PaintNames.Length;
        var next = (EmblemPaint)((((int)settings.EmblemPaint.Value + direction) % count + count) % count);
        settings.EmblemPaint.Value = next;
        NextMessage(next == EmblemPaint.Off ? "Tail-fin paint off."
            : "Tail-fin paint: " + PaintNames[(int)next] + ". Only you see it, on your own aircraft.", StudioTone.Ok);
        RefreshSoon();
    }

    private void CycleArtFile(int direction)
    {
        if (emblemFiles.Length == 0) { NextMessage("No PNG files in the BoscaliSummer\\Emblems config folder.", StudioTone.Warn); return; }
        int index = emblemFileIndex;
        if (index < 0) index = direction > 0 ? 0 : emblemFiles.Length - 1;
        else index = ((index + direction) % emblemFiles.Length + emblemFiles.Length) % emblemFiles.Length;
        settings.EmblemFile.Value = emblemFiles[index];
        NextMessage("Custom emblem art: " + System.IO.Path.GetFileName(emblemFiles[index]), StudioTone.Ok);
        RefreshSoon();
    }

    private void ClearArtFile() { settings.EmblemFile.Value = string.Empty; NextMessage("Using the generated insignia.", StudioTone.Ok); RefreshSoon(); }
    private void NextMessage(string message, StudioTone tone) { studioMessage = message ?? string.Empty; studioMessageTone = tone; studioMessageUntil = Time.unscaledTime + 8f; }
    private bool StudioMessageLive => !string.IsNullOrEmpty(studioMessage) && Time.unscaledTime < studioMessageUntil;

    private string StudioStatusLine()
    {
        if (StudioMessageLive) return studioMessage;
        if (settings != null && settings.EmblemPaint.Value != EmblemPaint.Off && TailPaint.Status.Length > 0)
            return TailPaint.Status + ". Only you see it.";
        string line = MissionProfile.AllowsModule("wing") ? WingRosterState.SquadronLine : string.Empty;
        return !string.IsNullOrEmpty(line) ? line : StudioQuietLine;
    }

    private static int NextSeed() => unchecked(Environment.TickCount ^ (Time.frameCount * 7919) ^ (int)Time.unscaledTime);

    private void ResetSkillRows()
    {
        skillSigSet = false; skillRows.Clear(); skillBranches.Clear(); skillBoard = null; skillDetailCard = null;
        skillStripTitle = skillStripEffect = skillStripDetail = null; skillConfirmButton = null;
        skillIdleTitle = SkillIdleTitle; skillIdleDetail = SkillHint; skillAwaitingConfirmation = null;
    }

    private void CancelSkillConfirmation() => skillAwaitingConfirmation = null;

    private sealed class SkillLane { public string Name; public readonly List<PerkView> Nodes = new List<PerkView>(PerkCatalog.MaximumDepth); }
    private sealed class SkillRow { public byte Id; public SkillNode Node; }

    private void BuildSkillsPage(AvFlow p)
    {
        PerkView[] perks = progression != null ? progression.GetPerks() : Array.Empty<PerkView>();
        if (perks.Length == 0)
        {
            AvRow empty = p.Add(new AvRow(p.Content));
            empty.Set("NO SKILL CATALOG", "This host has not configured an OPS skill catalog, so there is nothing to unlock.", "", AvState.Inert);
            return;
        }
        var lanes = new List<SkillLane>(4);
        for (int i = 0; i < perks.Length; i++) LaneOf(lanes, perks[i].Branch).Nodes.Add(perks[i]);
        skillBoard = p.Add(new SkillBoard(p.Content, Console.Ticker, lanes, SelectSkill), 1f);
        skillRows.AddRange(skillBoard.Rows); skillBranches.AddRange(skillBoard.Branches);

        skillDetailCard = new AvCard(p.Content, Console.Ticker, p.Inner, null, true);
        skillStripTitle = skillDetailCard.Flow.Add(new AvNote(skillDetailCard.Flow.Content, AvTextRole.Head) { MinHeight = 14f, StretchText = true });
        skillStripEffect = skillDetailCard.Flow.Add(new AvNote(skillDetailCard.Flow.Content, AvTextRole.DataStrong) { MinHeight = 14f, StretchText = true });
        skillStripDetail = skillDetailCard.Flow.Add(new AvNote(skillDetailCard.Flow.Content, AvTextRole.Prose) { MinHeight = 38f, StretchText = true });
        AvButtons buttons = skillDetailCard.Flow.Buttons(new AvControl.Spec("COMMIT GRADE", CommitSelected, AvButtonStyle.Primary, AvIcon.CircleCheck));
        skillConfirmButton = buttons.Controls[0];
        skillConfirmButton.Interactable = false;
        skillConfirmButton.Help = "Commit the selected grade. One pick, no undo.";
        p.Add(skillDetailCard);
    }

    private static SkillLane LaneOf(List<SkillLane> lanes, string name)
    {
        for (int i = 0; i < lanes.Count; i++) if (string.Equals(lanes[i].Name, name, StringComparison.Ordinal)) return lanes[i];
        var lane = new SkillLane { Name = name }; lanes.Add(lane); return lane;
    }

    private static string CellName(PerkView view) => view.Name.ToUpperInvariant();
    private void CommitSelected() { if (skillAwaitingConfirmation.HasValue) CommitSkill(skillAwaitingConfirmation.Value); }
    private static bool IsUnlocked(PerkView[] perks, byte id) => TryFind(perks, id, out PerkView view) && view.Unlocked;

    private static PerkDefinition PerkDefinitionOf(PerkView view)
    {
        for (int i = 0; i < PerkCatalog.All.Length; i++) if (PerkCatalog.All[i].Id == view.Id) return PerkCatalog.All[i];
        return default;
    }

    private void SelectSkill(byte id)
    {
        if (!ProgressionActive || progression == null || progression.UnlockPending || !TryFind(progression.GetPerks(), id, out PerkView view) ||
            view.Unlocked || !view.Affordable) return;
        skillAwaitingConfirmation = id; RefreshSoon();
    }

    private void CommitSkill(byte id)
    {
        if (!ProgressionActive || progression == null || progression.UnlockPending || skillAwaitingConfirmation != id ||
            !TryFind(progression.GetPerks(), id, out PerkView view) || view.Unlocked || !view.Affordable) return;
        skillAwaitingConfirmation = null; skillIdleTitle = SkillIdleTitle; skillIdleDetail = SkillHint;
        progression.RequestUnlock(id); RefreshSoon();
    }

    private static string BlockReason(PerkView view) =>
        view.Block == PerkView.BlockGrade ? "The grade before it is not committed yet."
        : "No unspent pick: fly, capture or rescue to earn the next grade.";

    private static bool TryFind(PerkView[] perks, byte id, out PerkView view)
    {
        for (int i = 0; i < perks.Length; i++) if (perks[i].Id == id) { view = perks[i]; return true; }
        view = default; return false;
    }

    private void RefreshSkillsPage()
    {
        if (skillStripTitle == null || progression == null || !ProgressionActive) return;
        bool requestPending = progression.UnlockPending;
        if (requestPending) skillAwaitingConfirmation = null;
        PerkView[] perks = progression.GetPerks();
        int sig = Mix(Mix(Mix(17, progression.AvailablePoints), skillAwaitingConfirmation ?? -1), (requestPending ? 1 : 0) | (progression.BypassRequirements ? 2 : 0));
        for (int i = 0; i < perks.Length; i++) sig = Mix(sig, (perks[i].Unlocked ? 1 : 0) | (perks[i].Affordable ? 2 : 0) | (perks[i].Block << 2));
        if (skillSigSet && sig == skillSig) return;
        skillSigSet = true; skillSig = sig;
        for (int i = 0; i < skillRows.Count; i++) PaintSkill(skillRows[i], perks);
        for (int i = 0; i < skillBranches.Count; i++) PaintLane(skillBranches[i], perks);
        PerkView selected = default;
        bool hasSelection = skillAwaitingConfirmation.HasValue && TryFind(perks, skillAwaitingConfirmation.Value, out selected);
        bool canConfirm = hasSelection && !requestPending && !selected.Unlocked && selected.Affordable;
        if (skillConfirmButton != null) { skillConfirmButton.Interactable = canConfirm; skillConfirmButton.Latched = canConfirm; }
        if (requestPending)
        {
            skillDetailCard?.SetHighlight(AvTheme.RailCaution.WithAlpha(0.45f), AvTheme.RailCaution);
            skillStripTitle.Set("WAITING FOR THE HOST"); skillStripTitle.Color = AvTheme.RailCaution;
            skillStripEffect.Set("PICK SENT"); skillStripEffect.Color = AvTheme.RailCaution;
            skillStripDetail.Set("The board updates when the host confirms it.");
        }
        else if (hasSelection)
        {
            Color picked = AvStyleHost.FuiColor("picked", AvTheme.Picked);
            skillDetailCard?.SetHighlight(picked.WithAlpha(0.55f), picked);
            PerkDefinition definition = PerkDefinitionOf(selected);
            skillStripTitle.Set(definition.Lane + " · G" + AvNum.Thousands(definition.Grade) + " · " + selected.Name.ToUpperInvariant());
            skillStripTitle.Color = picked;
            skillStripEffect.Set(definition.Lane + " SKILL · GRADE " + AvNum.Thousands(definition.Grade));
            skillStripEffect.Color = SqdTone.Text(AvState.Ready);
            skillStripDetail.Set(selected.Description);
        }
        else
        {
            skillDetailCard?.SetHighlight(null, null);
            int free = progression.AvailablePoints;
            skillStripTitle.Set(skillIdleTitle); skillStripTitle.Color = AvTheme.TextPrimary;
            skillStripEffect.Set(progression.BypassRequirements ? "DEBUG BYPASS · EVERY GRADE OPEN"
                : free > 0 ? AvNum.Thousands(free) + (free == 1 ? " PICK IN HAND" : " PICKS IN HAND") : "NO PICK IN HAND");
            skillStripEffect.Color = free > 0 || progression.BypassRequirements ? SqdTone.Text(AvState.Ready) : AvTheme.Disabled;
            skillStripDetail.Set(skillIdleDetail);
        }
    }

    private void PaintSkill(SkillRow row, PerkView[] perks)
    {
        if (!TryFind(perks, row.Id, out PerkView perk)) return;
        bool armed = skillAwaitingConfirmation == row.Id && !perk.Unlocked && perk.Affordable;
        SkillNodeState state = perk.Unlocked ? SkillNodeState.Held
            : armed ? SkillNodeState.Selected : perk.Affordable ? SkillNodeState.Open : SkillNodeState.Locked;
        PerkDefinition definition = PerkDefinitionOf(perk);
        string help = perk.Unlocked ? perk.Name + " — held. " + perk.Description
            : perk.Affordable || armed ? perk.Name + " — " + perk.Description : perk.Name + " — " + BlockReason(perk);
        row.Node.Paint(CellName(perk), state, help);
        row.Node.SetEffect("GRADE " + AvNum.Thousands(definition.Grade));
    }

    private static void PaintLane(SkillBranchRow lane, PerkView[] perks)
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
        public readonly List<byte> Ids = new List<byte>(PerkCatalog.MaximumDepth);

        public SkillBranchRow(RectTransform parent, string laneName)
        {
            name = AvText.Make(parent, "Lane " + laneName, AvTextRole.Head, laneName); AvText.Fit(name, false);
            count = AvText.Make(parent, "LaneCount " + laneName, AvTextRole.DataSmall, "", TextAlignmentOptions.MidlineRight); AvText.Fit(count, false);
            status = AvText.Make(parent, "LaneState " + laneName, AvTextRole.Micro, ""); AvText.Fit(status, false);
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
        private string lastHelp;
        public Image Connector;
        public const float EffectHeight = 70f;

        public SkillNode(RectTransform parent, byte perkId, Action<byte> select)
        {
            id = perkId; onSelect = select;
            Rect = AvLay.Child(parent, "Node " + perkId);
            frame = AvFrame.Add(Rect, "Frame", default(AvChamfer)); frame.Radius = 0f; frame.Bracket = 0f; AvLay.Fill(frame.rectTransform);
            rail = AvLay.Solid(Rect, "Rail", Color.clear);
            icon = AvIcons.Make(Rect, IconOf(perkId), AvGridTokens.IconHead, Color.white);
            glyph = AvIcons.Make(Rect, AvIcon.Lock, AvGridTokens.IconInline, Color.white);
            label = AvText.Make(Rect, "Name", AvTextRole.Label, "", TextAlignmentOptions.TopLeft, true);
            label.characterSpacing = 1f; AvText.Fit(label, true);
            effect = AvText.Make(Rect, "Effect", AvTextRole.Micro, "", TextAlignmentOptions.BottomLeft); AvText.Fit(effect, false);
            AvHit hit = AvHit.On(frame);
            hit.Hover = h => { hover = h; Restyle(); };
            hit.Click = e => { if (state == SkillNodeState.Open || state == SkillNodeState.Selected) onSelect?.Invoke(id); };
            Restyle();
        }

        public void SetEffect(string text) => AvBind.Text(effect, text);

        public void Paint(string name, SkillNodeState next, string help)
        {
            if (next == state && glyph.text.Length > 0 && string.Equals(label.text, name ?? "", StringComparison.Ordinal) && string.Equals(help, lastHelp, StringComparison.Ordinal)) return;
            AvBind.Text(label, name);
            if (!string.Equals(help, lastHelp, StringComparison.Ordinal)) { lastHelp = help; AvHelpTip.Attach(frame.gameObject, help); }
            if (next == state && glyph.text.Length > 0) { Restyle(); return; }
            state = next; AvIcons.Set(glyph, GlyphFor(next), AvGridTokens.IconInline); Restyle();
        }

        private static AvIcon IconOf(byte perkId) =>
            PerkCatalog.IsDefined(perkId) && Enum.TryParse(PerkCatalog.Get(perkId).Icon, out AvIcon named) ? named : AvIcon.Star;

        private static AvIcon GlyphFor(SkillNodeState s) =>
            s == SkillNodeState.Held ? AvIcon.CircleCheck : s == SkillNodeState.Selected ? AvIcon.Target : s == SkillNodeState.Open ? AvIcon.Circle : AvIcon.Lock;

        public override float Measure(float width) => SkillBoardLayout.NodeHeight;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            AvBind.Place(rail.rectTransform, 0f, 0f, 3f, s.H);
            AvBind.Place(icon.rectTransform, 8f, 4f, 16f, 16f);
            AvBind.Place(glyph.rectTransform, s.W - 19f, 5f, 14f, 14f);
            bool tall = s.H >= EffectHeight && effect.text.Length > 0 && AvText.Width(effect) <= s.W - 11f;
            AvBind.Place(label.rectTransform, 8f, 21f, s.W - 11f, tall ? 32f : s.H - 24f);
            AvBind.Active(effect, tall);
            AvBind.Place(effect.rectTransform, 8f, s.H - 17f, s.W - 11f, 14f);
        }

        public override void Restyle()
        {
            Color s0 = AvStyleHost.FuiColor("surface-sunken", AvTheme.Ground), s2 = AvStyleHost.FuiColor("surface", AvTheme.Surface), s3 = AvStyleHost.FuiColor("surface-raised", AvTheme.SurfaceRaised);
            Color picked = AvStyleHost.FuiColor("picked", AvTheme.Picked);
            Color fill = state == SkillNodeState.Locked ? s0 : state == SkillNodeState.Selected ? s3 : (state == SkillNodeState.Open && hover) ? s3 : s2;
            Color stroke = Color.clear, accent = AvInk.Muted, ink = AvInk.Ink;
            switch (state)
            {
                case SkillNodeState.Held:
                    accent = AvInk.State(AvState.Ready);
                    stroke = accent.WithAlpha(.45f);
                    frame.SetBracket(3.5f, accent.WithAlpha(0.55f));
                    break;
                case SkillNodeState.Open:
                    accent = AvInk.Select;
                    frame.SetBracket(3.5f, accent.WithAlpha(hover ? 0.70f : 0.30f));
                    break;
                case SkillNodeState.Selected:
                    accent = picked;
                    stroke = picked;
                    frame.SetBracket(4f, picked.WithAlpha(0.85f));
                    break;
                default:
                    ink = AvInk.Muted;
                    frame.SetBracket(0f, Color.clear);
                    break;
            }
            frame.Stroke = stroke.a > 0f ? 1f : 0f;
            frame.Paint(fill, stroke);
            rail.color = state == SkillNodeState.Selected ? picked
                : state == SkillNodeState.Held ? accent
                : (state == SkillNodeState.Open && hover) ? accent.WithAlpha(0.75f)
                : Color.clear;
            glyph.color = icon.color = state == SkillNodeState.Locked ? AvInk.Muted : accent;
            label.color = ink; effect.color = state == SkillNodeState.Locked ? AvInk.Muted : AvInk.Dim;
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
                legendWords[i] = AvText.Make(Rect, "Legend" + i, AvTextRole.Micro, words[i]); AvText.Fit(legendWords[i], false);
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
            : index == 2 ? AvStyleHost.FuiColor("picked", AvTheme.Picked)
            : AvTheme.Disabled;

        public override void Restyle()
        {
            for (int i = 0; i < legendWords.Length; i++) { legendIcons[i].color = LegendTone(i); legendWords[i].color = AvInk.Dim; }
            foreach (TMP_Text tier in tierLabels) tier.color = AvInk.Muted;
            foreach (SkillBranchRow branch in Branches) branch.Restyle();
        }
    }
}
