using System;
using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Command.Presentation;

// Tab 1 - ARMIES:
//   1. Live Army Groups deck (multi-select via Shift, 1-click sector order bar + BAL/AGG/DEF stance)
//   2. Deploy Army Group deck (6 templates -> SelectedSectorId, zero armed map tools)
//   3. Generals roster (1-click assign to SelectedSectorId)
internal sealed partial class StrMfdPanel
{
    private static readonly WarGroupStance[] StanceOrder =
    {
        WarGroupStance.Balanced,
        WarGroupStance.Aggressive,
        WarGroupStance.Defensive,
    };

    private AvCard armiesGroupsCard;
    private AvNote armiesSummary;
    private ArmyGroupDeck armiesDeck;
    private AvButtonGrid armiesOrderBar;
    private AvSegmented armiesStanceStrip;

    private AvCard armiesDeployCard;
    private AvNote armiesDeployNote;
    private ArmyDeployDeck armiesDeployDeck;

    private AvCard armiesGeneralsCard;
    private GeneralRosterDeck armiesGeneralsDeck;

    private void ComposeArmiesTab(AvConsole console)
    {
        AvFlow page = console.Page(TabArmies);

        armiesGroupsCard = Live(TabArmies, page.Add(new AvCard(page.Content, page.Ticker, page.Inner)));
        AvFlow gf = armiesGroupsCard.Flow;
        gf.Section(AvIcon.Tank, MfdStrings.StrPanel.ArmyGroups);
        armiesSummary = gf.Add(new AvNote(gf.Content, AvTextRole.DataSmall) { MinHeight = 24f });
        armiesDeck = gf.Add(new ArmyGroupDeck(gf.Content, (id, shift) =>
        {
            if (shift) CommandOverlayState.ToggleSelectedGroup(id);
            else CommandOverlayState.SetSelectedGroup(id);
            AvUiSound.Play(AvUiCue.Press);
            Refresh();
        }));
        armiesOrderBar = gf.Add(new AvButtonGrid(gf.Content, 3, 28f));
        AddGridButton(armiesOrderBar, MfdStrings.StrPanel.SectorOrderGarrison, () => OnOrderSelectedGroupsToSector(WarSectorOrderKind.Garrison), AvButtonStyle.Primary, AvIcon.Shield, "Order selected groups to garrison selected sector.");
        AddGridButton(armiesOrderBar, MfdStrings.StrPanel.SectorOrderAttack, () => OnOrderSelectedGroupsToSector(WarSectorOrderKind.Attack), AvButtonStyle.Danger, AvIcon.ArrowUpRight, "Order selected groups to attack selected sector.");
        AddGridButton(armiesOrderBar, MfdStrings.StrPanel.SectorOrderReserve, () => OnOrderSelectedGroupsToSector(WarSectorOrderKind.Reserve), AvButtonStyle.Quiet, AvIcon.Clock, "Pull selected groups into reserve.");
        armiesStanceStrip = gf.Add(new AvSegmented(gf.Content, "STANCE", new[] { "BAL", "AGG", "DEF" }, GetSelectedStanceIndex, OnSelectedStancePicked));

        armiesDeployCard = Live(TabArmies, page.Add(new AvCard(page.Content, page.Ticker, page.Inner)));
        AvFlow df = armiesDeployCard.Flow;
        df.Section(AvIcon.BuildingFactory, MfdStrings.StrPanel.DeployArmyGroup);
        armiesDeployNote = df.Add(new AvNote(df.Content, AvTextRole.Micro) { MinHeight = 22f });
        armiesDeployDeck = df.Add(new ArmyDeployDeck(df.Content, OnDeployTemplateInSector));

        armiesGeneralsCard = Live(TabArmies, page.Add(new AvCard(page.Content, page.Ticker, page.Inner)));
        AvFlow genF = armiesGeneralsCard.Flow;
        genF.Section(AvIcon.Star, MfdStrings.StrPanel.Generals);
        armiesGeneralsDeck = genF.Add(new GeneralRosterDeck(genF.Content, OnAssignSpecificGeneral));
    }

    private void ClearArmiesParts()
    {
        armiesGroupsCard = null;
        armiesSummary = null;
        armiesDeck = null;
        armiesOrderBar = null;
        armiesStanceStrip = null;
        armiesDeployCard = null;
        armiesDeployNote = null;
        armiesDeployDeck = null;
        armiesGeneralsCard = null;
        armiesGeneralsDeck = null;
    }

    private void RenderArmiesPage(in WarSnapshotView snap, WarSeatView seat, byte side, bool canCommand)
    {
        WarGroupView[] all = snap.Groups;
        var ownGroups = new List<WarGroupView>(24);
        int veh = 0, contact = 0;
        if (all != null)
        {
            for (int i = 0; i < all.Length; i++)
            {
                WarGroupView g = all[i];
                if (g.Side != side || g.AliveCount <= 0) continue;
                ownGroups.Add(g);
                veh += g.AliveCount;
                if (g.Activity >= WarGroupActivity.Fight) contact++;
            }
        }

        armiesSummary.Set(
            ownGroups.Count.ToString(CultureInfo.InvariantCulture) + " GROUPS | " +
            veh.ToString(CultureInfo.InvariantCulture) + " VEH | " +
            contact.ToString(CultureInfo.InvariantCulture) + " IN CONTACT",
            contact > 0 ? AvState.Caution : AvState.Info);

        armiesDeck.Bind(in snap, ownGroups);

        CollectActiveSelectedGroups(in snap, side, selectedGroupScratch);
        bool showOrders = canCommand && selectedGroupScratch.Count > 0;
        armiesOrderBar.SetShown(showOrders);
        armiesStanceStrip.SetShown(showOrders);
        if (showOrders) armiesStanceStrip.Refresh();

        armiesDeployCard.SetShown(canCommand);
        if (canCommand)
        {
            string secName = SectorName(in snap, selectedSectorId);
            armiesDeployNote.Set("TARGET: " + secName, AvState.Info);
            armiesDeployDeck.Bind(WarState.ReadGroupTemplates(side));
        }

        armiesGeneralsDeck.Bind(in snap, WarState.ReadGenerals(side), canCommand && selectedSectorId > 0);

        SetFooterWithFeedback(
            canCommand ? string.Empty : ReadOnlyFooter(seat),
            canCommand ? AvState.Ready : AvState.Inert);
    }

    private int GetSelectedStanceIndex()
    {
        WarSnapshotView snap = WarState.ViewerSnapshot;
        byte side = WarState.LocalSide;
        CollectActiveSelectedGroups(in snap, side, selectedGroupScratch);
        if (selectedGroupScratch.Count == 0 || snap.Groups == null) return 0;
        for (int i = 0; i < snap.Groups.Length; i++)
        {
            if (snap.Groups[i].Id != selectedGroupScratch[0]) continue;
            int idx = Array.IndexOf(StanceOrder, snap.Groups[i].Stance);
            return idx >= 0 ? idx : 0;
        }
        return 0;
    }

    private void OnSelectedStancePicked(int index)
    {
        if (index < 0 || index >= StanceOrder.Length) return;
        byte side = WarState.LocalSide;
        WarSnapshotView snap = WarState.ViewerSnapshot;
        CollectActiveSelectedGroups(in snap, side, selectedGroupScratch);
        if (selectedGroupScratch.Count == 0) return;

        int targetSec = selectedSectorId;
        WarSectorOrderKind order = WarSectorOrderKind.Garrison;
        if (snap.Groups != null)
        {
            for (int i = 0; i < snap.Groups.Length; i++)
            {
                if (snap.Groups[i].Id != selectedGroupScratch[0]) continue;
                if (snap.Groups[i].AssignedSectorId > 0) targetSec = snap.Groups[i].AssignedSectorId;
                order = snap.Groups[i].SectorOrder;
                break;
            }
        }
        Feedback(WarState.CommandGroupsToSector(selectedGroupScratch.ToArray(), targetSec, order, StanceOrder[index]), AvUiCue.Confirm);
        Refresh();
    }

    private void OnDeployTemplateInSector(WarGroupTemplate template, bool allowEmergencyBuy)
    {
        if (selectedSectorId <= 0)
        {
            Feedback(new WarOrderResult(false, "Select a sector first"), AvUiCue.Caution);
            Refresh();
            return;
        }
        Feedback(WarState.DeployGroupInSector(template, selectedSectorId, allowEmergencyBuy), AvUiCue.Engage);
        Refresh();
    }

    private void OnAssignSpecificGeneral(int generalId)
    {
        if (generalId <= 0 || selectedSectorId <= 0) return;
        Feedback(WarState.AssignGeneral(generalId, WarGeneralAttachmentKind.Sector, selectedSectorId), AvUiCue.Confirm);
        Refresh();
    }

    private static string GroupTag(WarGroupTemplate t) => t switch
    {
        WarGroupTemplate.Armor => "ARM",
        WarGroupTemplate.Mechanized => "MECH",
        WarGroupTemplate.AirDefense => "IADS",
        WarGroupTemplate.FireSupport => "ARTY",
        WarGroupTemplate.AssaultRecon => "RCN",
        _ => "LOGI",
    };

    private static AvIcon GroupIcon(WarGroupTemplate t) => t switch
    {
        WarGroupTemplate.Armor => AvIcon.Tank,
        WarGroupTemplate.Mechanized => AvIcon.Apc,
        WarGroupTemplate.AirDefense => AvIcon.Sam,
        WarGroupTemplate.FireSupport => AvIcon.Howitzer,
        WarGroupTemplate.AssaultRecon => AvIcon.Jeep,
        _ => AvIcon.Truck,
    };

    private sealed class ArmyGroupDeck : AvPart
    {
        private const int VisibleRows = 4;
        private const float RowH = 46f;

        private sealed class Row
        {
            public RectTransform Rect;
            public AvFrame Frame;
            public TMP_Text Icon, Name, Sub, Count;
            public AvGaugeGraphic Bar;
            public int GroupId;
            public bool Selected, Hover;
        }

        private readonly List<Row> rows = new List<Row>(24);
        private readonly AvScrollView scroll;
        private readonly AvNote emptyNote;
        private readonly Action<int, bool> onSelect;
        private AvSlot slot;
        private int count;

        public ArmyGroupDeck(RectTransform parent, Action<int, bool> onSelect)
        {
            this.onSelect = onSelect;
            Rect = AvLay.Child(parent, "ArmyGroupDeck");
            scroll = new AvScrollView(Rect, true);
            scroll.Content.anchorMin = scroll.Content.anchorMax = scroll.Content.pivot = new Vector2(0f, 1f);
            emptyNote = new AvNote(Rect, AvTextRole.ProseSmall) { MinHeight = 24f };
            emptyNote.Set(MfdStrings.StrPanel.NoArmyGroupsFielded, AvState.Inert);
            Restyle();
        }

        private Row MakeRow()
        {
            RectTransform rt = AvLay.Child(scroll.Content, "GrpRow" + rows.Count.ToString(CultureInfo.InvariantCulture));
            AvFrame frame = AvFrame.Add(rt, "Frame", default);
            frame.Radius = 0f; frame.Bracket = 0f;
            AvLay.Fill(frame.rectTransform);
            TMP_Text icon = AvIcons.Make(rt, AvIcon.Tank, 18f, AvInk.Friendly);
            icon.raycastTarget = false;
            TMP_Text name = AvText.Make(rt, "Name", AvTextRole.Label, string.Empty, TextAlignmentOptions.MidlineLeft);
            TMP_Text sub = AvText.Make(rt, "Sub", AvTextRole.Micro, string.Empty, TextAlignmentOptions.MidlineLeft);
            TMP_Text cnt = AvText.Make(rt, "Cnt", AvTextRole.DataSmall, string.Empty, TextAlignmentOptions.MidlineRight);
            AvText.Fit(name, false); AvText.Fit(sub, false); AvText.Fit(cnt, false);
            name.overflowMode = TextOverflowModes.Ellipsis;
            sub.overflowMode = TextOverflowModes.Ellipsis;
            var barGo = new GameObject("Rdy", typeof(RectTransform), typeof(CanvasRenderer));
            barGo.transform.SetParent(rt, false);
            AvGaugeGraphic bar = barGo.AddComponent<AvGaugeGraphic>();
            bar.Shape = AvGaugeShape.Bar;
            bar.raycastTarget = false;

            var row = new Row { Rect = rt, Frame = frame, Icon = icon, Name = name, Sub = sub, Count = cnt, Bar = bar };
            AvHit hit = AvHit.On(frame);
            hit.Hover = h => { row.Hover = h; PaintRow(row); };
            hit.Click = e =>
            {
                if (e.button == PointerEventData.InputButton.Left && row.GroupId > 0)
                    onSelect?.Invoke(row.GroupId, Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift));
            };
            return row;
        }

        public void Bind(in WarSnapshotView snap, List<WarGroupView> groups)
        {
            int next = groups != null ? groups.Count : 0;
            while (rows.Count < next) rows.Add(MakeRow());
            emptyNote.SetShown(next == 0);
            for (int i = 0; i < rows.Count; i++)
            {
                bool active = i < next;
                AvBind.Active(rows[i].Rect, active);
                if (!active) continue;
                WarGroupView g = groups[i];
                Row r = rows[i];
                r.GroupId = g.Id;
                r.Selected = CommandOverlayState.IsGroupSelected(g.Id);
                AvIcons.Set(r.Icon, GroupIcon(g.Template), 18f);
                AvText.Set(r.Name, g.Name.ToUpperInvariant());
                string order = g.SectorOrder == WarSectorOrderKind.Attack ? "ATK TO " : g.SectorOrder == WarSectorOrderKind.Reserve ? "RES AT " : "GAR AT ";
                AvText.Set(r.Sub, order + SectorName(in snap, g.AssignedSectorId));
                AvText.Set(r.Count, g.AliveCount.ToString(CultureInfo.InvariantCulture) + "/" + g.MaxCount.ToString(CultureInfo.InvariantCulture));
                r.Bar.Value = Mathf.Clamp01(g.Readiness);
                PaintRow(r);
            }
            if (next != count)
            {
                count = next;
                if (slot.W > 0f) Place(slot);
                Changed();
            }
        }

        public override float Measure(float width) => count == 0 ? 28f : Math.Min(count, VisibleRows) * RowH;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            slot = s;
            if (count == 0) { emptyNote.Place(new AvSlot(4f, 0f, s.W - 8f, 24f)); return; }
            bool overflow = count > VisibleRows;
            scroll.Scroll.enabled = overflow;
            AvLay.Show(scroll.Bar, overflow);
            scroll.Place(s.W, s.H);
            scroll.Content.sizeDelta = new Vector2(s.W, count * RowH);
            float w = overflow ? s.W - 14f : s.W;
            for (int i = 0; i < count; i++)
            {
                Row r = rows[i];
                AvLay.Place(r.Rect, 0f, i * RowH, w, RowH);
                AvLay.Place(r.Icon.rectTransform, 8f, (RowH - 18f) * 0.5f, 18f, 18f);
                float rightW = 54f;
                float tx = 32f;
                float tw = Mathf.Max(40f, w - tx - rightW - 10f);
                AvLay.Place(r.Name.rectTransform, tx, 0f, tw, 24f);
                AvLay.Place(r.Sub.rectTransform, tx, 22f, tw, 22f);
                AvLay.Place(r.Count.rectTransform, w - rightW - 6f, 0f, rightW, 24f);
                AvLay.Place((RectTransform)r.Bar.transform, w - rightW - 6f, 30f, rightW, 5f);
            }
        }

        public override void Restyle()
        {
            scroll.Restyle();
            emptyNote.Restyle();
            for (int i = 0; i < rows.Count; i++) PaintRow(rows[i]);
        }

        private static void PaintRow(Row r)
        {
            AvRowChrome.Flat(r.Frame, r.Selected, r.Hover);
            r.Icon.color = AvInk.Friendly;
            r.Name.color = AvInk.Ink;
            r.Sub.color = AvInk.Dim;
            r.Count.color = AvInk.Ink;
            r.Bar.Track = AvStyleHost.FuiFill("metric-track", AvTheme.Hairline);
            r.Bar.FillColor = r.Bar.FillEnd = AvInk.Friendly;
            r.Bar.SetVerticesDirty();
        }
    }

    private sealed class ArmyDeployDeck : AvPart
    {
        private const int MaxCards = 6;
        private const float RowH = 44f, Gap = 2f;

        private sealed class Card
        {
            public RectTransform Rect;
            public AvFrame Frame;
            public TMP_Text Tag, Title, Sub;
            public AvControl Btn;
            public WarGroupTemplate Template;
            public bool RushBuy;
        }

        private readonly Card[] cards = new Card[MaxCards];
        private int count;

        public ArmyDeployDeck(RectTransform parent, Action<WarGroupTemplate, bool> onDeploy)
        {
            Rect = AvLay.Child(parent, "ArmyDeployDeck");
            for (int i = 0; i < MaxCards; i++)
            {
                RectTransform rt = AvLay.Child(Rect, "DepCard" + i.ToString(CultureInfo.InvariantCulture));
                AvFrame frame = AvFrame.Add(rt, "Frame", default);
                frame.Radius = 0f; frame.Stroke = 1f; frame.Bracket = 0f;
                AvLay.Fill(frame.rectTransform);
                TMP_Text tag = AvText.Make(rt, "Tag", AvTextRole.Micro, string.Empty, TextAlignmentOptions.Center);
                TMP_Text title = AvText.Make(rt, "Title", AvTextRole.Label, string.Empty, TextAlignmentOptions.MidlineLeft);
                TMP_Text sub = AvText.Make(rt, "Sub", AvTextRole.Micro, string.Empty, TextAlignmentOptions.MidlineLeft);
                AvText.Fit(tag, false); AvText.Fit(title, false); AvText.Fit(sub, false);
                title.overflowMode = TextOverflowModes.Ellipsis;
                sub.overflowMode = TextOverflowModes.Ellipsis;
                var c = new Card { Rect = rt, Frame = frame, Tag = tag, Title = title, Sub = sub };
                c.Btn = AvControl.Make(rt, new AvControl.Spec(MfdStrings.StrPanel.Deploy, () => onDeploy?.Invoke(c.Template, c.RushBuy), AvButtonStyle.Primary));
                c.Btn.SingleLine();
                c.Btn.SetLabelRole(AvTextRole.Micro);
                rt.gameObject.SetActive(false);
                cards[i] = c;
            }
            Restyle();
        }

        public void Bind(WarGroupTemplateStatusView[] templates)
        {
            int n = templates != null ? Math.Min(templates.Length, MaxCards) : 0;
            bool changed = n != count;
            count = n;
            for (int i = 0; i < MaxCards; i++)
            {
                Card c = cards[i];
                bool active = i < count;
                AvBind.Active(c.Rect, active);
                if (!active) continue;
                WarGroupTemplateStatusView t = templates[i];
                c.Template = t.Template;
                c.RushBuy = !t.CanDeployFromStock;
                AvText.Set(c.Tag, GroupTag(t.Template));
                AvText.Set(c.Title, string.IsNullOrEmpty(t.Label) ? GroupTag(t.Template) : t.Label.ToUpperInvariant());
                AvText.Set(c.Sub, string.IsNullOrEmpty(t.CompositionSummary)
                    ? t.UnitCount.ToString(CultureInfo.InvariantCulture) + " VEH"
                    : t.CompositionSummary.Replace(" \u00b7 ", " / "));
                string cost = "$" + Mathf.RoundToInt(t.EmergencyCost).ToString(CultureInfo.InvariantCulture) + "M";
                c.Btn.Label = t.CanDeployFromStock ? "DEPLOY" : "BUY " + cost;
                c.Btn.SetStyle(t.CanDeployFromStock ? AvButtonStyle.Primary : AvButtonStyle.Default);
                AvTip.Set(c.Btn.Rect, t.CanDeployFromStock ? MfdStrings.StrPanel.DeployFromStockTip : MfdStrings.StrPanel.EmergencyBuyTip(cost));
            }
            if (changed) Changed();
        }

        public override float Measure(float width) => count == 0 ? 24f : count * RowH + Math.Max(0, count - 1) * Gap;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            float y = 0f;
            float btnW = 92f;
            for (int i = 0; i < count; i++)
            {
                Card c = cards[i];
                AvLay.Place(c.Rect, 0f, y, s.W, RowH);
                AvLay.Place(c.Tag.rectTransform, 4f, 11f, 44f, 22f);
                float tx = 52f;
                float tw = Mathf.Max(40f, s.W - tx - btnW - 12f);
                AvLay.Place(c.Title.rectTransform, tx, 0f, tw, 22f);
                AvLay.Place(c.Sub.rectTransform, tx, 21f, tw, 22f);
                AvLay.Place(c.Btn.Rect, s.W - btnW - 6f, (RowH - 26f) * 0.5f, btnW, 26f);
                y += RowH + Gap;
            }
        }

        public override void Restyle()
        {
            for (int i = 0; i < MaxCards; i++)
            {
                AvRowChrome.Flat(cards[i].Frame);
                cards[i].Tag.color = AvInk.Friendly;
                cards[i].Title.color = AvInk.Ink;
                cards[i].Sub.color = AvInk.Dim;
                cards[i].Btn.Restyle();
            }
        }
    }

    private sealed class GeneralRosterDeck : AvPart
    {
        private const int MaxRows = 6;
        private const float RowH = 38f, Gap = 2f;

        private sealed class Row
        {
            public RectTransform Rect;
            public AvFrame Frame;
            public TMP_Text Name, Sub;
            public AvControl Btn;
            public int GeneralId;
        }

        private readonly Row[] rows = new Row[MaxRows];
        private readonly AvNote emptyNote;
        private int count;

        public GeneralRosterDeck(RectTransform parent, Action<int> onAssign)
        {
            Rect = AvLay.Child(parent, "GeneralRoster");
            emptyNote = new AvNote(Rect, AvTextRole.Micro) { MinHeight = 22f };
            emptyNote.Set("No generals available.", AvState.Inert);
            for (int i = 0; i < MaxRows; i++)
            {
                RectTransform rt = AvLay.Child(Rect, "Gen" + i.ToString(CultureInfo.InvariantCulture));
                AvFrame frame = AvFrame.Add(rt, "Frame", default);
                frame.Radius = 0f; frame.Stroke = 1f; frame.Bracket = 0f;
                AvLay.Fill(frame.rectTransform);
                TMP_Text name = AvText.Make(rt, "Name", AvTextRole.Label, string.Empty, TextAlignmentOptions.MidlineLeft);
                TMP_Text sub = AvText.Make(rt, "Sub", AvTextRole.Micro, string.Empty, TextAlignmentOptions.MidlineLeft);
                AvText.Fit(name, false); AvText.Fit(sub, false);
                name.overflowMode = TextOverflowModes.Ellipsis;
                sub.overflowMode = TextOverflowModes.Ellipsis;
                var row = new Row { Rect = rt, Frame = frame, Name = name, Sub = sub };
                row.Btn = AvControl.Make(rt, new AvControl.Spec(MfdStrings.StrPanel.Assign, () => onAssign?.Invoke(row.GeneralId), AvButtonStyle.Default));
                row.Btn.SingleLine();
                row.Btn.SetLabelRole(AvTextRole.Micro);
                rt.gameObject.SetActive(false);
                rows[i] = row;
            }
            Restyle();
        }

        public void Bind(in WarSnapshotView snap, WarGeneralView[] generals, bool canAssign)
        {
            int n = generals != null ? Math.Min(generals.Length, MaxRows) : 0;
            bool changed = n != count;
            count = n;
            emptyNote.SetShown(n == 0);
            for (int i = 0; i < MaxRows; i++)
            {
                Row r = rows[i];
                bool active = i < n;
                AvBind.Active(r.Rect, active);
                if (!active) continue;
                WarGeneralView g = generals[i];
                r.GeneralId = g.Id;
                AvText.Set(r.Name, g.Name.ToUpperInvariant());
                string status = !g.IsAlive ? "KIA"
                    : g.IsInTransit ? "IN TRANSIT"
                    : g.AttachmentKind == WarGeneralAttachmentKind.Sector ? SectorName(in snap, g.AttachmentTargetId)
                    : "UNASSIGNED";
                AvText.Set(r.Sub, status);
                r.Sub.color = !g.IsAlive ? AvInk.State(AvState.Danger) : AvInk.Dim;
                AvBind.Active(r.Btn, canAssign && g.IsAlive);
            }
            if (changed) Changed();
        }

        public override float Measure(float width) => count == 0 ? 24f : count * RowH + Math.Max(0, count - 1) * Gap;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            if (count == 0) { emptyNote.Place(new AvSlot(4f, 0f, s.W - 8f, 22f)); return; }
            float y = 0f, btnW = 76f;
            for (int i = 0; i < count; i++)
            {
                Row r = rows[i];
                AvLay.Place(r.Rect, 0f, y, s.W, RowH);
                float half = Mathf.Max(60f, (s.W - btnW - 18f) * 0.55f);
                AvLay.Place(r.Name.rectTransform, 8f, 7f, half, 24f);
                AvLay.Place(r.Sub.rectTransform, 8f + half + 6f, 8f, Mathf.Max(40f, s.W - btnW - half - 22f), 22f);
                AvLay.Place(r.Btn.Rect, s.W - btnW - 6f, (RowH - 24f) * 0.5f, btnW, 24f);
                y += RowH + Gap;
            }
        }

        public override void Restyle()
        {
            emptyNote.Restyle();
            for (int i = 0; i < MaxRows; i++)
            {
                AvRowChrome.Flat(rows[i].Frame);
                rows[i].Name.color = AvInk.Ink;
                rows[i].Btn.Restyle();
            }
        }
    }
}
