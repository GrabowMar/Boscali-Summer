using System;
using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Command.Domain;
using BoscaliSummer.Features.Command.Presentation.Str;

namespace BoscaliSummer.Features.Command.Presentation;

// Tab 2 — COMMAND:
// Theater Doctrine selector (TotalWar / Fortress / ShadowWar, strictly seat-gated with clear bonus lines)
// and Fixed Officer Chain of Command roster (NO recruitment / NO XP UI; live READY / ROAD TRANSIT / AIR TRANSIT / KIA
// status badges and HQ / Front / Factory / City / Map-Pick attachment controls).
internal sealed partial class StrMfdPanel
{
    private static readonly WarDoctrine[] CommandDoctrineOrder =
    {
        WarDoctrine.TotalWar,
        WarDoctrine.Fortress,
        WarDoctrine.ShadowWar,
    };

    private static readonly string[] GeneralAttachKindLabels =
    {
        "THEATER HQ",
        "FRONT",
        "FACTORY",
        "CITY",
        "UNASSIGN",
    };

    private AvCard cmdDoctrineCard;
    private AvNote cmdDoctrineNote;
    private StrDoctrineDeck cmdDoctrineDeck;

    private AvCard cmdRosterCard;
    private AvNote cmdRosterNote;
    private StrGeneralRosterDeck cmdGeneralDeck;

    private AvCard cmdAttachCard;
    private AvNote cmdAttachHeader;
    private AvSegmented cmdAttachKindStrip;
    private AvStepper cmdAttachTargetStepper;
    private AvButtons cmdAttachActionBar;

    private int selectedGeneralId;
    private WarGeneralAttachmentKind attachKind = WarGeneralAttachmentKind.Front;
    private int attachTargetId;

    private void ComposeCommandTab(AvConsole console)
    {
        AvFlow page = console.Page(TabCommand);

        // 1. Theater Doctrine Selector Card (seat-gated, clear bonus lines).
        cmdDoctrineCard = Live(TabCommand, page.Add(new AvCard(page.Content, page.Ticker, page.Inner, "THEATER DOCTRINE", brackets: false)));
        AvFlow df = cmdDoctrineCard.Flow;
        cmdDoctrineNote = df.Add(new AvNote(df.Content, AvTextRole.ProseSmall) { CollapseEmpty = true });
        cmdDoctrineDeck = df.Add(new StrDoctrineDeck(df.Content, OnDoctrineClicked));

        // 2. Fixed Officer Roster — Chain of Command Card.
        cmdRosterCard = Live(TabCommand, page.Add(new AvCard(page.Content, page.Ticker, page.Inner, "CHAIN OF COMMAND", brackets: false)));
        AvFlow rf = cmdRosterCard.Flow;
        cmdRosterNote = rf.Add(new AvNote(rf.Content, AvTextRole.ProseSmall) { CollapseEmpty = true });
        cmdGeneralDeck = rf.Add(new StrGeneralRosterDeck(
            rf.Content,
            OnSelectGeneralCard,
            OnQuickAssignGeneralHq,
            OnArmAssignGeneralMapTool));

        // 3. Compact Attachment Selector Card for the selected living General.
        cmdAttachCard = Live(TabCommand, page.Add(new AvCard(page.Content, page.Ticker, page.Inner, "ASSIGN OFFICER", brackets: false)));
        AvFlow af = cmdAttachCard.Flow;
        cmdAttachHeader = af.Add(new AvNote(af.Content, AvTextRole.DataSmall, emphasize: true) { CollapseEmpty = true });

        cmdAttachKindStrip = af.Add(new AvSegmented(
            af.Content,
            "POST",
            GeneralAttachKindLabels,
            GetAttachKindIndex,
            OnAttachKindSelected));

        cmdAttachTargetStepper = af.Add(new AvStepper(
            af.Content,
            "TARGET",
            GetAttachTargetLabel,
            () => CycleAttachTarget(-1),
            () => CycleAttachTarget(1)));
        cmdAttachTargetStepper.ValueMax = 210f;

        cmdAttachActionBar = af.Buttons(
            new AvControl.Spec("ASSIGN POST", OnConfirmAssignGeneralClicked, AvButtonStyle.Primary, AvIcon.Check),
            new AvControl.Spec("PICK ON MAP", OnArmSelectedGeneralMapTool, AvButtonStyle.Toggle, AvIcon.MapPin));
        cmdAttachActionBar.Controls[0].SingleLine();
        cmdAttachActionBar.Controls[1].SingleLine();
        AvTip.Set(cmdAttachActionBar.Controls[0].Rect, "Dispatch this general to the selected post (command truck/helo will transit physically).");
        AvTip.Set(cmdAttachActionBar.Controls[1].Rect, "Click a friendly Front, Factory, or City directly on the map to assign this general.");
    }

    private void ClearCommandParts()
    {
        cmdDoctrineCard = null;
        cmdDoctrineNote = null;
        cmdDoctrineDeck = null;
        cmdRosterCard = null;
        cmdRosterNote = null;
        cmdGeneralDeck = null;
        cmdAttachCard = null;
        cmdAttachHeader = null;
        cmdAttachKindStrip = null;
        cmdAttachTargetStepper = null;
        cmdAttachActionBar = null;
        selectedGeneralId = 0;
        attachKind = WarGeneralAttachmentKind.Front;
        attachTargetId = 0;
    }

    private void RenderCommandPage(in WarSnapshotView snap, WarSeatView seat, byte side, bool seated)
    {
        // 1. Doctrines (strictly seat-gated).
        WarDoctrine activeDoc = WarState.GetDoctrine(side);
        cmdDoctrineNote.Set(
            seated
                ? (activeDoc == WarDoctrine.None ? "Select a theater doctrine to enact faction-wide bonuses." : "Active doctrine: " + StrUiKit.MixedTitle(StrGeneralSeatModel.DoctrineLabel(activeDoc)) + " — " + StrGeneralSeatModel.DoctrineEffect(activeDoc))
                : "Take Commander Seat above to enact or switch theater doctrine.",
            seated ? AvState.Info : AvState.Inert);
        cmdDoctrineDeck.Bind(activeDoc, seated);

        // 2. Fixed Officer Roster.
        StrGeneralSeatModel.CollectFriendlyZonesByKind(in snap, side, WarZoneKind.Factory, scratch.FriendlyFactories);
        StrGeneralSeatModel.CollectFriendlyZonesByKind(in snap, side, WarZoneKind.Town, scratch.FriendlyCities);

        bool mapAssignArmed = CommandOverlayState.ActiveStrTool == StrMapTool.AssignGeneral;
        int pendingGenId = CommandOverlayState.PendingGeneralId;

        int aliveCount = 0;
        int kiaCount = 0;
        for (int i = 0; i < scratch.Generals.Count; i++)
        {
            if (scratch.Generals[i].IsAlive) aliveCount++;
            else kiaCount++;
        }

        if (mapAssignArmed)
        {
            WarGeneralView pending = FindGeneral(pendingGenId);
            string who = pending.Id != 0 ? pending.RankTitle + " " + pending.Name : "selected general";
            cmdRosterNote.Set("MAP ASSIGN ARMED — Click a friendly Front, Factory, or City on the map for " + who + ". RMB / Esc cancels.", AvState.Caution);
        }
        else
        {
            string rosterFallback = scratch.Generals.Count == 0
                ? "Officer roster unavailable."
                : aliveCount.ToString(CultureInfo.InvariantCulture) + " active officers" +
                  (kiaCount > 0 ? " · " + kiaCount.ToString(CultureInfo.InvariantCulture) + " KIA (permanent)" : string.Empty) +
                  (seated ? " — assign to HQ, Front, Factory, or City." : " — read-only until Commander Seat is taken.");
            BindCausalOrFallback(cmdRosterNote, rosterFallback, kiaCount > 0 ? AvState.Caution : seated ? AvState.Info : AvState.Inert);
        }

        // Keep selected general valid; default to first living general if none picked.
        WarGeneralView selectedGen = FindGeneral(selectedGeneralId);
        if (selectedGen.Id == 0 && scratch.Generals.Count > 0)
        {
            for (int i = 0; i < scratch.Generals.Count; i++)
            {
                if (scratch.Generals[i].IsAlive)
                {
                    selectedGen = scratch.Generals[i];
                    selectedGeneralId = selectedGen.Id;
                    SyncAttachSelectionFromGeneral(in selectedGen);
                    break;
                }
            }
        }

        cmdGeneralDeck.Bind(in snap, scratch.Generals, selectedGeneralId, mapAssignArmed ? pendingGenId : 0, seated);

        // 3. Compact Attachment Target Card.
        bool showAttach = selectedGen.Id != 0;
        cmdAttachCard.SetShown(showAttach);
        if (showAttach)
        {
            bool canAssign = seated && selectedGen.IsAlive;
            string currentPost = StrGeneralSeatModel.GeneralAttachmentLabel(in snap, in selectedGen);
            string statusTag = StrGeneralSeatModel.GeneralStatusLabel(in selectedGen);
            cmdAttachHeader.Set(
                (string.IsNullOrWhiteSpace(selectedGen.RankTitle) ? selectedGen.Name : selectedGen.RankTitle + " " + selectedGen.Name) +
                " · " + statusTag + " · Current: " + currentPost,
                !selectedGen.IsAlive ? AvState.Danger : selectedGen.IsInTransit ? AvState.Caution : AvState.Ready);

            cmdAttachKindStrip.Refresh();
            for (int i = 0; i < cmdAttachKindStrip.Options.Length; i++)
                cmdAttachKindStrip.Options[i].Interactable = canAssign;

            bool needsTarget = attachKind == WarGeneralAttachmentKind.Front ||
                               attachKind == WarGeneralAttachmentKind.Factory ||
                               attachKind == WarGeneralAttachmentKind.City;
            EnsureValidAttachTarget();
            cmdAttachTargetStepper.SetShown(needsTarget);
            if (needsTarget)
            {
                int targetCount = AttachTargetCount();
                cmdAttachTargetStepper.Refresh();
                cmdAttachTargetStepper.Minus.Interactable = canAssign && targetCount > 1;
                cmdAttachTargetStepper.Plus.Interactable = canAssign && targetCount > 1;
            }

            bool targetReady = !needsTarget || attachTargetId > 0;
            cmdAttachActionBar.Controls[0].Interactable = canAssign && targetReady;
            cmdAttachActionBar.Controls[1].Interactable = canAssign;
            cmdAttachActionBar.Controls[1].Latched = mapAssignArmed && pendingGenId == selectedGen.Id;
        }

        string footer = mapAssignArmed
            ? "Click a friendly Front, Factory, or City on the map to assign officer."
            : !seated
                ? "Doctrine and officer assignments require the Commander Seat."
                : "Reassigned officers physically transit by command truck or helo and can be intercepted.";
        Console.Footer.Set(footer, mapAssignArmed ? AvState.Caution : seated ? AvState.Ready : AvState.Inert);
    }

    private WarGeneralView FindGeneral(int generalId)
    {
        if (generalId == 0) return default;
        for (int i = 0; i < scratch.Generals.Count; i++)
            if (scratch.Generals[i].Id == generalId) return scratch.Generals[i];
        return default;
    }

    private void SyncAttachSelectionFromGeneral(in WarGeneralView g)
    {
        attachKind = g.AttachmentKind == WarGeneralAttachmentKind.Unassigned
            ? WarGeneralAttachmentKind.Front
            : g.AttachmentKind;
        attachTargetId = g.AttachmentTargetId;
    }

    private void OnDoctrineClicked(WarDoctrine doctrine)
    {
        byte side = WarState.LocalSide;
        if (!WarState.Available || side == 0) return;
        Feedback(WarState.SetDoctrine(side, doctrine), AvUiCue.Confirm);
        Refresh();
    }

    private void OnSelectGeneralCard(int generalId)
    {
        WarGeneralView g = FindGeneral(generalId);
        if (g.Id == 0) return;
        selectedGeneralId = g.Id;
        SyncAttachSelectionFromGeneral(in g);
        if (g.IsAlive && (Mathf.Abs(g.X) > 0.1f || Mathf.Abs(g.Z) > 0.1f))
            CommandOverlayState.MapProjection.Focus(g.X, g.Z);
        AvUiSound.Play(AvUiCue.Press);
        Refresh();
    }

    private void OnQuickAssignGeneralHq(int generalId)
    {
        WarGeneralView g = FindGeneral(generalId);
        if (g.Id == 0 || !g.IsAlive) return;
        WarOrderResult res = WarState.AssignGeneral(g.Id, WarGeneralAttachmentKind.TheaterHq, 0);
        Feedback(res, AvUiCue.Confirm);
        Refresh();
    }

    private void OnArmAssignGeneralMapTool(int generalId)
    {
        WarGeneralView g = FindGeneral(generalId);
        if (g.Id == 0 || !g.IsAlive) return;
        selectedGeneralId = g.Id;
        if (CommandOverlayState.ActiveStrTool == StrMapTool.AssignGeneral &&
            CommandOverlayState.PendingGeneralId == g.Id)
        {
            CommandOverlayState.SetActiveStrTool(StrMapTool.None);
            CommandOverlayState.SetPendingGeneralId(0);
            AvUiSound.Play(AvUiCue.Release);
        }
        else
        {
            CommandOverlayState.SetCommanderMode(true);
            CommandOverlayState.SetPendingGeneralId(g.Id);
            CommandOverlayState.SetActiveStrTool(StrMapTool.AssignGeneral);
            AvUiSound.Play(AvUiCue.Engage);
        }
        Refresh();
    }

    private void OnArmSelectedGeneralMapTool()
    {
        if (selectedGeneralId > 0) OnArmAssignGeneralMapTool(selectedGeneralId);
    }

    private int GetAttachKindIndex() => attachKind switch
    {
        WarGeneralAttachmentKind.TheaterHq => 0,
        WarGeneralAttachmentKind.Front => 1,
        WarGeneralAttachmentKind.Factory => 2,
        WarGeneralAttachmentKind.City => 3,
        _ => 4,
    };

    private void OnAttachKindSelected(int index)
    {
        attachKind = index switch
        {
            0 => WarGeneralAttachmentKind.TheaterHq,
            1 => WarGeneralAttachmentKind.Front,
            2 => WarGeneralAttachmentKind.Factory,
            3 => WarGeneralAttachmentKind.City,
            _ => WarGeneralAttachmentKind.Unassigned,
        };
        attachTargetId = 0;
        EnsureValidAttachTarget();
        AvUiSound.Play(AvUiCue.Press);
        Refresh();
    }

    private int AttachTargetCount() => attachKind switch
    {
        WarGeneralAttachmentKind.Front => scratch.Fronts.Count,
        WarGeneralAttachmentKind.Factory => scratch.FriendlyFactories.Count,
        WarGeneralAttachmentKind.City => scratch.FriendlyCities.Count,
        _ => 0,
    };

    private void EnsureValidAttachTarget()
    {
        if (attachKind == WarGeneralAttachmentKind.Front)
        {
            if (FindFront(attachTargetId).Id == 0)
                attachTargetId = scratch.Fronts.Count > 0 ? scratch.Fronts[0].Id : 0;
        }
        else if (attachKind == WarGeneralAttachmentKind.Factory)
        {
            bool ok = false;
            for (int i = 0; i < scratch.FriendlyFactories.Count; i++)
                if (scratch.FriendlyFactories[i].Id == attachTargetId) { ok = true; break; }
            if (!ok) attachTargetId = scratch.FriendlyFactories.Count > 0 ? scratch.FriendlyFactories[0].Id : 0;
        }
        else if (attachKind == WarGeneralAttachmentKind.City)
        {
            bool ok = false;
            for (int i = 0; i < scratch.FriendlyCities.Count; i++)
                if (scratch.FriendlyCities[i].Id == attachTargetId) { ok = true; break; }
            if (!ok) attachTargetId = scratch.FriendlyCities.Count > 0 ? scratch.FriendlyCities[0].Id : 0;
        }
        else
        {
            attachTargetId = 0;
        }
    }

    private string GetAttachTargetLabel()
    {
        if (attachKind == WarGeneralAttachmentKind.Front)
        {
            WarFrontView f = FindFront(attachTargetId);
            if (f.Id == 0) return "No Fronts";
            WarSnapshotView snap = WarState.Snapshot;
            return StrGeneralSeatModel.FrontLabel(in snap, f);
        }
        if (attachKind == WarGeneralAttachmentKind.Factory)
        {
            for (int i = 0; i < scratch.FriendlyFactories.Count; i++)
                if (scratch.FriendlyFactories[i].Id == attachTargetId)
                    return StrUiKit.MixedTitle(scratch.FriendlyFactories[i].Name);
            return "No Friendly Factories";
        }
        if (attachKind == WarGeneralAttachmentKind.City)
        {
            for (int i = 0; i < scratch.FriendlyCities.Count; i++)
                if (scratch.FriendlyCities[i].Id == attachTargetId)
                    return StrUiKit.MixedTitle(scratch.FriendlyCities[i].Name);
            return "No Friendly Cities";
        }
        return "—";
    }

    private void CycleAttachTarget(int delta)
    {
        if (attachKind == WarGeneralAttachmentKind.Front && scratch.Fronts.Count > 0)
        {
            int cur = 0;
            for (int i = 0; i < scratch.Fronts.Count; i++)
                if (scratch.Fronts[i].Id == attachTargetId) { cur = i; break; }
            attachTargetId = scratch.Fronts[(cur + delta + scratch.Fronts.Count) % scratch.Fronts.Count].Id;
        }
        else if (attachKind == WarGeneralAttachmentKind.Factory && scratch.FriendlyFactories.Count > 0)
        {
            int cur = 0;
            for (int i = 0; i < scratch.FriendlyFactories.Count; i++)
                if (scratch.FriendlyFactories[i].Id == attachTargetId) { cur = i; break; }
            attachTargetId = scratch.FriendlyFactories[(cur + delta + scratch.FriendlyFactories.Count) % scratch.FriendlyFactories.Count].Id;
        }
        else if (attachKind == WarGeneralAttachmentKind.City && scratch.FriendlyCities.Count > 0)
        {
            int cur = 0;
            for (int i = 0; i < scratch.FriendlyCities.Count; i++)
                if (scratch.FriendlyCities[i].Id == attachTargetId) { cur = i; break; }
            attachTargetId = scratch.FriendlyCities[(cur + delta + scratch.FriendlyCities.Count) % scratch.FriendlyCities.Count].Id;
        }
        AvUiSound.Play(AvUiCue.Press);
        Refresh();
    }

    private void OnConfirmAssignGeneralClicked()
    {
        WarGeneralView g = FindGeneral(selectedGeneralId);
        if (g.Id == 0 || !g.IsAlive) return;
        int targetId = attachKind == WarGeneralAttachmentKind.TheaterHq || attachKind == WarGeneralAttachmentKind.Unassigned
            ? 0
            : attachTargetId;
        WarOrderResult res = WarState.AssignGeneral(g.Id, attachKind, targetId);
        Feedback(res, AvUiCue.Confirm);
        Refresh();
    }

    private static AvIcon DoctrineIcon(WarDoctrine d) => d switch
    {
        WarDoctrine.TotalWar => AvIcon.Swords,
        WarDoctrine.Fortress => AvIcon.ShieldLock,
        WarDoctrine.ShadowWar => AvIcon.Eye,
        _ => AvIcon.Crest,
    };

    private static AvIcon TraitEmblemIcon(WarCommanderTrait t) => t switch
    {
        WarCommanderTrait.Spearhead => AvIcon.Swords,
        WarCommanderTrait.Engineer => AvIcon.ShieldLock,
        WarCommanderTrait.Signal => AvIcon.Radio,
        WarCommanderTrait.Quartermaster => AvIcon.Truck,
        _ => AvIcon.Star,
    };

    // 3 Doctrine rows with explicit bonus line and strictly seat-gated ENACT/ACTIVE action.
    private sealed class StrDoctrineDeck : AvPart
    {
        private const float RowH = 44f, Gap = 4f;

        private sealed class DocSlot
        {
            public RectTransform Rect;
            public AvFrame Back;
            public Image LeftBar;
            public TMP_Text Icon, Name, Bonus;
            public AvControl ActionBtn;
            public WarDoctrine Doctrine;
            public bool Active;
        }

        private readonly DocSlot[] slots = new DocSlot[CommandDoctrineOrder.Length];

        public StrDoctrineDeck(RectTransform parent, Action<WarDoctrine> onEnact)
        {
            Rect = AvLay.Child(parent, "DoctrineDeck");
            for (int i = 0; i < CommandDoctrineOrder.Length; i++)
            {
                WarDoctrine d = CommandDoctrineOrder[i];
                var slot = new DocSlot
                {
                    Doctrine = d,
                    Rect = AvLay.Child(Rect, "Doc_" + d),
                };
                slot.Back = AvFrame.Add(slot.Rect, "Back", default);
                slot.Back.Radius = 0f;
                slot.Back.Stroke = 1f;
                slot.Back.Bracket = 0f;
                AvLay.Fill(slot.Back.rectTransform);
                slot.LeftBar = AvLay.Solid(slot.Rect, "Bar", Color.clear);

                slot.Icon = AvIcons.Make(slot.Rect, DoctrineIcon(d), 16f, Color.white);
                slot.Name = AvText.Make(slot.Rect, "Name", AvTextRole.Head, StrUiKit.MixedTitle(StrGeneralSeatModel.DoctrineLabel(d)));
                slot.Bonus = AvText.Make(slot.Rect, "Bonus", AvTextRole.ProseSmall, StrGeneralSeatModel.DoctrineEffect(d));
                AvText.Fit(slot.Name, false);
                AvText.Fit(slot.Bonus, false);
                slot.Bonus.overflowMode = TextOverflowModes.Ellipsis;

                slot.ActionBtn = AvControl.Make(slot.Rect, new AvControl.Spec(MfdStrings.Theater.Enact, () => onEnact?.Invoke(d), AvButtonStyle.Default));
                slot.ActionBtn.SingleLine();
                slots[i] = slot;
            }
            Restyle();
        }

        public void Bind(WarDoctrine active, bool seated)
        {
            for (int i = 0; i < slots.Length; i++)
            {
                DocSlot s = slots[i];
                s.Active = s.Doctrine == active;
                s.ActionBtn.Label = s.Active ? MfdStrings.Theater.Active : MfdStrings.Theater.Enact;
                s.ActionBtn.SetStyle(s.Active ? AvButtonStyle.Primary : AvButtonStyle.Default);
                s.ActionBtn.Latched = s.Active;
                s.ActionBtn.Interactable = seated && !s.Active;
                string label = StrUiKit.MixedTitle(StrGeneralSeatModel.DoctrineLabel(s.Doctrine));
                string bonus = StrGeneralSeatModel.DoctrineEffect(s.Doctrine);
                AvTip.Set(s.ActionBtn.Rect, s.Active
                    ? label + " is active."
                    : seated ? "Enact " + label + " — " + bonus
                    : "Commander seat required to enact " + label + ".");
                PaintSlot(s);
            }
        }

        public override float Measure(float width) => slots.Length * RowH + (slots.Length - 1) * Gap;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            const float pad = 8f, btnW = 78f;
            float textX = pad + 22f;
            float textW = Mathf.Max(60f, s.W - textX - btnW - pad - 8f);
            for (int i = 0; i < slots.Length; i++)
            {
                DocSlot slot = slots[i];
                AvLay.Place(slot.Rect, 0f, i * (RowH + Gap), s.W, RowH);
                AvLay.Place(slot.LeftBar.rectTransform, 0f, 3f, 3f, RowH - 6f);
                AvLay.Place(slot.Icon.rectTransform, pad, (RowH - 16f) * 0.5f, 16f, 16f);
                AvLay.Place(slot.Name.rectTransform, textX, 4f, textW, 18f);
                AvLay.Place(slot.Bonus.rectTransform, textX, 22f, textW, 17f);
                AvLay.Place(slot.ActionBtn.Rect, s.W - pad - btnW, (RowH - 26f) * 0.5f, btnW, 26f);
            }
        }

        public override void Restyle()
        {
            for (int i = 0; i < slots.Length; i++) PaintSlot(slots[i]);
        }

        private static void PaintSlot(DocSlot s)
        {
            s.Back.Paint(s.Active ? AvInk.Raised : AvInk.Surface, s.Active ? AvInk.Select.WithAlpha(0.75f) : AvInk.Hairline.WithAlpha(0.45f));
            s.LeftBar.color = s.Active ? AvInk.Select : Color.clear;
            s.Icon.color = s.Active ? AvInk.Select : AvInk.Dim;
            s.Name.color = s.Active ? AvInk.Select : AvInk.Ink;
            s.Bonus.color = AvInk.Dim;
            s.ActionBtn.Restyle();
        }
    }

    // Fixed Officer Roster Cards: Rank, Name, fixed Bonus, current Attachment, live Status badge, and HQ/Map/Assign controls.
    private sealed class StrGeneralRosterDeck : AvPart
    {
        private const int MaxOfficers = 10;
        private const float CardH = 74f, Gap = 5f;

        private readonly Action<int> onSelect;
        private readonly Action<int> onQuickHq;
        private readonly Action<int> onMapPick;
        private readonly OfficerSlot[] slots = new OfficerSlot[MaxOfficers];
        private readonly AvNote emptyNote;
        private int count;
        private AvSlot lastSlot;
        private bool placed;

        private sealed class OfficerSlot
        {
            public RectTransform Rect;
            public AvFrame Back;
            public Image LeftBar;
            public StrAvatar Avatar;
            public TMP_Text NameText, BonusText, AttachText;
            public StrPill StatusPill;
            public AvControl HqBtn, MapBtn, SelectBtn;
            public AvHit Hit;
            public int GeneralId;
            public bool Selected, Hover, Kia, InTransit, MapArmed;
        }

        public StrGeneralRosterDeck(
            RectTransform parent,
            Action<int> selectGeneral,
            Action<int> quickAssignHq,
            Action<int> armMapAssign)
        {
            onSelect = selectGeneral;
            onQuickHq = quickAssignHq;
            onMapPick = armMapAssign;
            Rect = AvLay.Child(parent, "GeneralRosterDeck");

            for (int i = 0; i < MaxOfficers; i++)
            {
                var o = new OfficerSlot { Rect = AvLay.Child(Rect, "OfficerCard" + i) };
                o.Back = AvFrame.Add(o.Rect, "Back", default);
                o.Back.Radius = 0f;
                o.Back.Stroke = 1f;
                o.Back.Bracket = 0f;
                AvLay.Fill(o.Back.rectTransform);
                o.LeftBar = AvLay.Solid(o.Rect, "Bar", Color.clear);

                o.Avatar = new StrAvatar(o.Rect, "Badge", tacticalBadge: true);
                o.NameText = AvText.Make(o.Rect, "Name", AvTextRole.Head, string.Empty);
                o.BonusText = AvText.Make(o.Rect, "Bonus", AvTextRole.ProseSmall, string.Empty);
                o.AttachText = AvText.Make(o.Rect, "Attach", AvTextRole.DataSmall, string.Empty);
                AvText.Fit(o.NameText, false);
                AvText.Fit(o.BonusText, false);
                AvText.Fit(o.AttachText, false);
                o.NameText.overflowMode = TextOverflowModes.Ellipsis;
                o.BonusText.overflowMode = TextOverflowModes.Ellipsis;
                o.AttachText.overflowMode = TextOverflowModes.Ellipsis;

                o.StatusPill = new StrPill(o.Rect, "StatusPill");

                o.HqBtn = AvControl.Make(o.Rect, new AvControl.Spec("HQ", () =>
                {
                    if (o.GeneralId != 0) onQuickHq?.Invoke(o.GeneralId);
                }, AvButtonStyle.Quiet, AvIcon.Crown));
                o.HqBtn.SingleLine();

                o.MapBtn = AvControl.Make(o.Rect, new AvControl.Spec("MAP", () =>
                {
                    if (o.GeneralId != 0) onMapPick?.Invoke(o.GeneralId);
                }, AvButtonStyle.Toggle, AvIcon.MapPin));
                o.MapBtn.SingleLine();

                o.SelectBtn = AvControl.Make(o.Rect, new AvControl.Spec("POST", () =>
                {
                    if (o.GeneralId != 0) onSelect?.Invoke(o.GeneralId);
                }, AvButtonStyle.Default));
                o.SelectBtn.SingleLine();

                o.Hit = AvHit.On(o.Back);
                o.Hit.Hover = h => { o.Hover = h; PaintSlot(o); };
                o.Hit.Click = e => { if (e.button == PointerEventData.InputButton.Left && o.GeneralId != 0) onSelect?.Invoke(o.GeneralId); };

                o.Rect.gameObject.SetActive(false);
                slots[i] = o;
            }

            emptyNote = new AvNote(Rect, AvTextRole.ProseSmall) { MinHeight = 24f };
            emptyNote.Set("No officers listed in faction chain of command.");
            Restyle();
        }

        public void Bind(
            in WarSnapshotView snap,
            List<WarGeneralView> generals,
            int selectedGeneralId,
            int mapArmedGeneralId,
            bool seated)
        {
            int next = generals != null ? Mathf.Min(generals.Count, MaxOfficers) : 0;
            bool changed = next != count;
            count = next;
            emptyNote.SetShown(count == 0);

            for (int i = 0; i < MaxOfficers; i++)
            {
                OfficerSlot o = slots[i];
                bool show = i < count;
                AvBind.Active(o.Rect, show);
                if (!show) { o.GeneralId = 0; continue; }

                WarGeneralView g = generals[i];
                o.GeneralId = g.Id;
                o.Selected = g.Id == selectedGeneralId;
                o.Kia = g.Status == WarGeneralStatus.Kia;
                o.InTransit = g.IsInTransit;
                o.MapArmed = mapArmedGeneralId == g.Id;

                string fullName = string.IsNullOrWhiteSpace(g.RankTitle) ? g.Name : g.RankTitle.Trim() + " " + g.Name;
                AvText.Set(o.NameText, fullName);

                string bonus = string.IsNullOrWhiteSpace(g.BonusSummary)
                    ? StrGeneralSeatModel.CommanderTraitText(g.Trait)
                    : g.BonusSummary;
                AvText.Set(o.BonusText, bonus);

                string attach = o.Kia
                    ? "Lost in action"
                    : "Post: " + StrGeneralSeatModel.GeneralAttachmentLabel(in snap, in g);
                AvText.Set(o.AttachText, attach);

                AvState statusState = g.Status switch
                {
                    WarGeneralStatus.Ready => AvState.Ready,
                    WarGeneralStatus.InTransitRoad => AvState.Caution,
                    WarGeneralStatus.InTransitAir => AvState.Info,
                    WarGeneralStatus.Kia => AvState.Danger,
                    _ => AvState.Info,
                };
                o.StatusPill.Set(StrGeneralSeatModel.GeneralStatusLabel(in g), statusState);

                Color rim = o.Kia ? AvInk.State(AvState.Danger) : o.InTransit ? AvInk.State(AvState.Caution) : AvInk.Select;
                o.Avatar.SetBadge(StrUiKit.InitialsOf(g.Name), o.Kia ? AvIcon.Skull : TraitEmblemIcon(g.Trait), rim, rim);

                bool canOrder = seated && !o.Kia;
                o.HqBtn.Interactable = canOrder && g.AttachmentKind != WarGeneralAttachmentKind.TheaterHq;
                o.HqBtn.Latched = !o.Kia && g.AttachmentKind == WarGeneralAttachmentKind.TheaterHq;
                o.MapBtn.Interactable = canOrder;
                o.MapBtn.Latched = o.MapArmed;
                o.SelectBtn.Interactable = !o.Kia;
                o.SelectBtn.Latched = o.Selected && !o.Kia;

                string disableReason = o.Kia ? "Officer killed in action — permanently lost." : "Commander seat required.";
                AvTip.Set(o.HqBtn.Rect, canOrder ? "Attach this general to Theater HQ." : disableReason);
                AvTip.Set(o.MapBtn.Rect, canOrder ? "Click a friendly Front, Factory, or City on the map to assign this general." : disableReason);
                AvTip.Set(o.SelectBtn.Rect, !o.Kia ? "Select officer to assign via the post selector below." : disableReason);

                PaintSlot(o);
            }
            if (changed) Changed();
            else if (placed) Place(lastSlot);
        }

        public override float Measure(float width) =>
            count == 0 ? 26f : count * CardH + Mathf.Max(0, count - 1) * Gap;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            lastSlot = s;
            placed = true;
            if (count == 0)
            {
                emptyNote.Place(new AvSlot(6f, 2f, Mathf.Max(40f, s.W - 12f), 22f));
                return;
            }
            const float pad = 8f, avSize = 36f, btnH = 22f;
            float wHq = 54f, wMap = 62f, wSel = 54f, btnGap = 4f;
            float btnsW = wHq + wMap + wSel + 2f * btnGap;

            for (int i = 0; i < count; i++)
            {
                OfficerSlot o = slots[i];
                AvLay.Place(o.Rect, 0f, i * (CardH + Gap), s.W, CardH);
                AvLay.Place(o.LeftBar.rectTransform, 0f, 3f, 3f, CardH - 6f);
                o.Avatar.Place(pad, 8f, avSize);

                float pillW = Mathf.Clamp(o.StatusPill.PreferredWidth, 62f, 152f);
                float textX = pad + avSize + 8f;
                float nameW = Mathf.Max(60f, s.W - textX - pillW - pad - 6f);

                AvLay.Place(o.NameText.rectTransform, textX, 5f, nameW, 18f);
                o.StatusPill.Place(s.W - pad - pillW, 5f, pillW, 20f);
                AvLay.Place(o.BonusText.rectTransform, textX, 24f, Mathf.Max(60f, s.W - textX - pad), 17f);

                float bottomY = CardH - btnH - 6f;
                float attachW = Mathf.Max(60f, s.W - pad - btnsW - pad - 8f);
                AvLay.Place(o.AttachText.rectTransform, pad, bottomY, attachW, btnH);

                float bx = s.W - pad - btnsW;
                AvLay.Place(o.HqBtn.Rect, bx, bottomY, wHq, btnH);
                AvLay.Place(o.MapBtn.Rect, bx + wHq + btnGap, bottomY, wMap, btnH);
                AvLay.Place(o.SelectBtn.Rect, bx + wHq + wMap + 2f * btnGap, bottomY, wSel, btnH);
            }
        }

        public override void Restyle()
        {
            emptyNote.Restyle();
            for (int i = 0; i < MaxOfficers; i++) PaintSlot(slots[i]);
        }

        private static void PaintSlot(OfficerSlot o)
        {
            Color bg = o.Kia ? StrUiKit.SunkenSurface()
                : o.Selected ? AvInk.Raised
                : o.Hover ? AvInk.Surface : AvInk.Surface;
            Color edge = o.Kia ? AvInk.State(AvState.Danger).WithAlpha(0.55f)
                : o.Selected ? AvInk.Select.WithAlpha(0.7f)
                : AvInk.Hairline.WithAlpha(0.45f);
            o.Back.Paint(bg, edge);
            o.LeftBar.color = o.Kia ? AvInk.State(AvState.Danger)
                : o.Selected ? StrUiKit.PickedColor()
                : o.InTransit ? AvInk.State(AvState.Caution) : Color.clear;
            o.NameText.color = o.Kia ? AvInk.Muted : AvInk.Ink;
            o.BonusText.color = o.Kia ? AvInk.Muted : AvInk.Dim;
            o.AttachText.color = o.Kia ? AvInk.State(AvState.Danger) : AvInk.State(AvState.Info);
            o.Avatar.Restyle();
            o.StatusPill.Restyle();
            o.HqBtn.Restyle();
            o.MapBtn.Restyle();
            o.SelectBtn.Restyle();
        }
    }
}
