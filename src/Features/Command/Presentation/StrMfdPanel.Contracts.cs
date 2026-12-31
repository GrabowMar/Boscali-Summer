using System;
using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Command.Presentation;

// Tab 2 - CONTRACTS:
//   Pilot Sortie Contracts tied directly to Strategic Sectors (always usable even unseated).
internal sealed partial class StrMfdPanel
{
    private AvCard activeContractCard;
    private AvNote activeContractTitle;
    private AvNote activeContractDetail;
    private AvButtonGrid activeContractActions;
    private int activeContractId;
    private float activeContractX, activeContractZ;

    private AvCard offeredContractsCard;
    private ContractDeck offeredContractDeck;

    private void ComposeContractsTab(AvConsole console)
    {
        AvFlow page = console.Page(TabContracts);

        activeContractCard = Live(TabContracts, page.Add(new AvCard(page.Content, page.Ticker, page.Inner)));
        AvFlow af = activeContractCard.Flow;
        af.Section(AvIcon.Star, MfdStrings.StrPanel.ActiveContracts);
        activeContractTitle = af.Add(new AvNote(af.Content, AvTextRole.DataStrong) { MinHeight = 24f });
        activeContractDetail = af.Add(new AvNote(af.Content, AvTextRole.ProseSmall) { MinHeight = 44f });
        activeContractActions = af.Add(new AvButtonGrid(af.Content, 2, 28f));
        AddGridButton(activeContractActions, "FOCUS MAP", () =>
        {
            CommandOverlayState.MapProjection.Focus(activeContractX, activeContractZ);
            AvUiSound.Play(AvUiCue.Press);
        }, AvButtonStyle.Default, AvIcon.Focus2, "Center map on contract target.");
        AddGridButton(activeContractActions, MfdStrings.StrPanel.CancelContract, () =>
        {
            if (activeContractId <= 0) return;
            Feedback(WarState.CancelContract(activeContractId), AvUiCue.Release);
            Refresh();
        }, AvButtonStyle.Quiet, AvIcon.X, "Abandon active contract.");

        offeredContractsCard = Live(TabContracts, page.Add(new AvCard(page.Content, page.Ticker, page.Inner)));
        AvFlow of = offeredContractsCard.Flow;
        of.Section(AvIcon.Clipboard, MfdStrings.StrPanel.OfferedContracts);
        offeredContractDeck = of.Add(new ContractDeck(of.Content, id =>
        {
            Feedback(WarState.AcceptContract(id), AvUiCue.Engage);
            Refresh();
        }));
    }

    private void ClearContractsParts()
    {
        activeContractCard = null;
        activeContractTitle = null;
        activeContractDetail = null;
        activeContractActions = null;
        activeContractId = 0;
        offeredContractsCard = null;
        offeredContractDeck = null;
    }

    private void RenderContractsPage(in WarSnapshotView snap, byte side)
    {
        IReadOnlyList<WarContractView> all = snap.Contracts;
        var offered = new List<WarContractView>(8);
        bool hasActive = false;
        WarContractView active = default;

        if (all != null)
        {
            for (int i = 0; i < all.Count; i++)
            {
                WarContractView c = all[i];
                if (c.Side != side) continue;
                if (!hasActive && c.Status == WarContractStatus.Active)
                {
                    hasActive = true;
                    active = c;
                }
                else if (c.Status == WarContractStatus.Offered)
                {
                    offered.Add(c);
                }
            }
        }

        activeContractCard.SetShown(hasActive);
        if (hasActive)
        {
            activeContractId = active.Id;
            activeContractX = active.X;
            activeContractZ = active.Z;
            string sec = SectorName(in snap, active.SectorId);
            activeContractTitle.Set(ContractKindTag(active.Kind) + " - " + sec + " ($" + active.Money.ToString(CultureInfo.InvariantCulture) + "M)", AvState.Ready);
            string detail = string.IsNullOrEmpty(active.Title) ? active.TargetName : active.Title;
            activeContractDetail.Set(detail.ToUpperInvariant(), AvState.Info);
        }
        else
        {
            activeContractId = 0;
        }

        offeredContractDeck.Bind(in snap, offered);
        SetFooterWithFeedback(hasActive ? "CONTRACT ACTIVE" : "ACCEPT A SORTIE CONTRACT", hasActive ? AvState.Ready : AvState.Info);
    }

    private static AvIcon ContractIcon(WarContractKind kind) => kind switch
    {
        WarContractKind.Sead => AvIcon.Radar2,
        WarContractKind.Cas => AvIcon.Target,
        WarContractKind.ConvoyEscort => AvIcon.Shield,
        WarContractKind.ConvoyInterdict => AvIcon.Truck,
        WarContractKind.PlantStrike => AvIcon.BuildingFactory,
        WarContractKind.SiegeSupport => AvIcon.Building,
        WarContractKind.VipStrike => AvIcon.Crosshair,
        _ => AvIcon.Clipboard,
    };

    private static string ContractKindTag(WarContractKind kind) => kind switch
    {
        WarContractKind.Sead => "SEAD",
        WarContractKind.Cas => "CAS",
        WarContractKind.ConvoyEscort => "ESCORT",
        WarContractKind.ConvoyInterdict => "INTERDICT",
        WarContractKind.PlantStrike => "PLANT STRIKE",
        WarContractKind.SiegeSupport => "SIEGE",
        WarContractKind.HuntOps => "HUNT OPS",
        WarContractKind.InterceptAsatSof => "INTERCEPT",
        WarContractKind.VipStrike => "VIP STRIKE",
        _ => "CONTRACT",
    };

    private sealed class ContractDeck : AvPart
    {
        private const int VisibleRows = 6;
        private const float RowH = 52f, Gap = 3f;

        private sealed class Row
        {
            public RectTransform Rect;
            public AvFrame Frame;
            public TMP_Text Icon, Title, Sub;
            public AvControl AcceptBtn;
            public int ContractId;
        }

        private readonly List<Row> rows = new List<Row>(8);
        private readonly AvScrollView scroll;
        private readonly AvNote emptyNote;
        private readonly Action<int> onAccept;
        private AvSlot slot;
        private int count;

        public ContractDeck(RectTransform parent, Action<int> onAccept)
        {
            this.onAccept = onAccept;
            Rect = AvLay.Child(parent, "ContractDeck");
            scroll = new AvScrollView(Rect, true);
            scroll.Content.anchorMin = scroll.Content.anchorMax = scroll.Content.pivot = new Vector2(0f, 1f);
            emptyNote = new AvNote(Rect, AvTextRole.ProseSmall) { MinHeight = 24f };
            emptyNote.Set(MfdStrings.StrPanel.NoContracts, AvState.Inert);
            Restyle();
        }

        private Row MakeRow()
        {
            RectTransform rt = AvLay.Child(scroll.Content, "ConRow" + rows.Count.ToString(CultureInfo.InvariantCulture));
            AvFrame frame = AvFrame.Add(rt, "Frame", default);
            frame.Radius = 0f; frame.Stroke = 1f; frame.Bracket = 0f;
            AvLay.Fill(frame.rectTransform);
            TMP_Text icon = AvIcons.Make(rt, AvIcon.Clipboard, 18f, AvInk.Select);
            TMP_Text title = AvText.Make(rt, "Title", AvTextRole.Label, string.Empty, TextAlignmentOptions.MidlineLeft);
            TMP_Text sub = AvText.Make(rt, "Sub", AvTextRole.Micro, string.Empty, TextAlignmentOptions.MidlineLeft);
            AvText.Fit(title, false); AvText.Fit(sub, false);
            title.overflowMode = TextOverflowModes.Ellipsis;
            sub.overflowMode = TextOverflowModes.Ellipsis;

            var row = new Row { Rect = rt, Frame = frame, Icon = icon, Title = title, Sub = sub };
            row.AcceptBtn = AvControl.Make(rt, new AvControl.Spec(MfdStrings.StrPanel.AcceptContract, () => onAccept?.Invoke(row.ContractId), AvButtonStyle.Primary));
            row.AcceptBtn.SingleLine();
            row.AcceptBtn.SetLabelRole(AvTextRole.Micro);
            return row;
        }

        public void Bind(in WarSnapshotView snap, List<WarContractView> contracts)
        {
            int next = contracts != null ? contracts.Count : 0;
            while (rows.Count < next) rows.Add(MakeRow());
            emptyNote.SetShown(next == 0);
            for (int i = 0; i < rows.Count; i++)
            {
                bool active = i < next;
                AvBind.Active(rows[i].Rect, active);
                if (!active) continue;
                WarContractView c = contracts[i];
                Row r = rows[i];
                r.ContractId = c.Id;
                AvIcons.Set(r.Icon, ContractIcon(c.Kind), 18f);
                AvText.Set(r.Title, ContractKindTag(c.Kind) + " - " + SectorName(in snap, c.SectorId));
                string reward = "$" + c.Money.ToString(CultureInfo.InvariantCulture) + "M | " + c.Xp.ToString(CultureInfo.InvariantCulture) + " XP";
                AvText.Set(r.Sub, reward);
                AvRowChrome.Flat(r.Frame);
            }
            if (next != count)
            {
                count = next;
                if (slot.W > 0f) Place(slot);
                Changed();
            }
        }

        public override float Measure(float width) => count == 0 ? 28f : Math.Min(count, VisibleRows) * (RowH + Gap);

        public override void Place(AvSlot s)
        {
            base.Place(s);
            slot = s;
            if (count == 0) { emptyNote.Place(new AvSlot(4f, 0f, s.W - 8f, 24f)); return; }
            bool overflow = count > VisibleRows;
            scroll.Scroll.enabled = overflow;
            AvLay.Show(scroll.Bar, overflow);
            scroll.Place(s.W, s.H);
            scroll.Content.sizeDelta = new Vector2(s.W, count * (RowH + Gap));
            float w = overflow ? s.W - 14f : s.W;
            float btnW = 84f;
            for (int i = 0; i < count; i++)
            {
                Row r = rows[i];
                AvLay.Place(r.Rect, 0f, i * (RowH + Gap), w, RowH);
                AvLay.Place(r.Icon.rectTransform, 8f, (RowH - 18f) * 0.5f, 18f, 18f);
                float tx = 32f;
                float tw = Mathf.Max(40f, w - tx - btnW - 12f);
                AvLay.Place(r.Title.rectTransform, tx, 3f, tw, 24f);
                AvLay.Place(r.Sub.rectTransform, tx, 26f, tw, 22f);
                AvLay.Place(r.AcceptBtn.Rect, w - btnW - 6f, (RowH - 26f) * 0.5f, btnW, 26f);
            }
        }

        public override void Restyle()
        {
            scroll.Restyle();
            emptyNote.Restyle();
            for (int i = 0; i < rows.Count; i++)
            {
                AvRowChrome.Flat(rows[i].Frame);
                rows[i].Icon.color = AvInk.Select;
                rows[i].Title.color = AvInk.Ink;
                rows[i].Sub.color = AvInk.Dim;
                rows[i].AcceptBtn.Restyle();
            }
        }
    }
}
