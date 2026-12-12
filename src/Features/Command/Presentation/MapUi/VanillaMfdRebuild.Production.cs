using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Command.Domain;

namespace BoscaliSummer.Features.Command.Presentation.MapUi;

internal static partial class VanillaMfdRebuild
{
    internal static void OpenProduction()
    {
        AvConsole.Open("FAC", "Production");
        foreach (Binding binding in bindings.Values)
            if (binding.Presenter is FactionPresenter faction) faction.ShowOwnProduction();
    }

    private sealed partial class FactionPresenter
    {
        private const int PageProduction = 3;
        private readonly List<WarFactoryView> lines = new(32);
        private readonly List<WarProductView> catalog = new(64);
        private readonly List<OutputRow> outputs = new(32);
        private AvRow economyTheater;
        private AvButtons economyLinks, productionLinks, resourceButtons, categories;
        private readonly Image[] usage = new Image[4];
        private AvSection allocation, resources;
        private AvNote update;
        private byte productionSide;
        private int category;
        private float refreshAt, noticeUntil;
        private string productionStatus;
        private bool productionVisible;

        internal void ShowOwnProduction()
        {
            SelectFaction(0);
            Console.ShowPage("Production");
        }

        private static void OpenTheater() => AvConsole.Open(MfdSlots.Str, "COMMAND");

        private static void BindTheaterSummary(AvRow row, byte side)
        {
            WarSnapshotView snap = WarState.Snapshot;
            WarFrontView focus = default;
            int fronts = 0;
            for (int i = 0; i < snap.Fronts.Count; i++)
            {
                WarFrontView f = snap.Fronts[i];
                if (f.Side != side) continue;
                fronts++;
                if (f.Directive.Priority == WarPriority.Main ||
                    (f.Id == CommandOverlayState.SelectedFrontId && focus.Directive.Priority != WarPriority.Main)) focus = f;
            }
            string title = focus.Id == 0 ? $"{fronts} fronts" :
                (focus.Directive.Priority == WarPriority.Main ? "Main effort" : "Selected front") +
                $" · {StrGeneralSeatModel.ZoneName(in snap, focus.HqZoneId)}";
            string detail = focus.Id == 0 ? "" : focus.PlanSentence;
            string funds = WarState.TryGetPool(side, out WarPoolView pool) ? $"{Mathf.FloorToInt(pool.Balance)} POOL" : "";
            row.Set(title, detail, funds, focus.Id != 0 && !focus.HqAlive ? AvState.Caution : AvState.Info);
        }

        private void RefreshEconomyLinks()
        {
            byte side = selectedFaction == 0 ? SelectedSide() : (byte)0;
            economyTheater.SetShown(side != 0);
            economyLinks.SetShown(side != 0);
            if (side != 0) BindTheaterSummary(economyTheater, side);
        }

        private void BuildProductionPage(AvFlow page)
        {
            allocation = page.Section(AvIcon.BuildingFactory, "FACTORIES");
            productionLinks = page.Buttons(
                new AvControl.Spec("OPEN STR", OpenTheater, AvButtonStyle.Quiet, AvIcon.Territory),
                new AvControl.Spec("TAKE SEAT", ClaimCommand, AvButtonStyle.Default, AvIcon.Crown));
            resources = page.Section(AvIcon.Territory, "RESOURCES", "HELD / USED");
            AvTip.Set(productionLinks.Controls[0].Rect, "Open theater command and choose a main effort.");
            AvTip.Set(resources.Rect, "Each factory uses oil and one other material.");
            resourceButtons = page.Buttons(
                ResourceButton(WarResource.Oil), ResourceButton(WarResource.Aluminium),
                ResourceButton(WarResource.RareEarths), ResourceButton(WarResource.Steel));
            resourceButtons.MinHeight = 58f;
            for (int i = 0; i < resourceButtons.Controls.Length; i++)
            {
                AvControl control = resourceButtons.Controls[i];
                AvTip.Set(control.Rect, "Filter deposits in Logistics or on the flat map's Industry layer. Select again to clear.");
                control.SetLabelRole(AvTextRole.Head);
                control.SetLabelInsets(4f, 0f, 4f, 8f);
                // A short meter shows the share in use. Keep the control's own lower rail
                // free for the map selection so an unselected resource never looks active.
                var track = AvLay.Solid(control.Rect, "Held", WarResourceMarkers.Tint((WarResource)i).WithAlpha(.12f));
                track.raycastTarget = false;
                track.rectTransform.anchorMin = Vector2.zero;
                track.rectTransform.anchorMax = Vector2.right;
                track.rectTransform.offsetMin = new Vector2(10f, 8f);
                track.rectTransform.offsetMax = new Vector2(-10f, 11f);
                usage[i] = AvLay.Solid(track.rectTransform, "Used", WarResourceMarkers.Tint((WarResource)i));
                usage[i].raycastTarget = false;
                AvLay.Fill(usage[i].rectTransform);
            }
            update = page.Add(new AvNote(page.Content, AvTextRole.ProseSmall) { CollapseEmpty = true });
            categories = page.Buttons(
                CategoryButton("ALL", 0), CategoryButton("AIRCRAFT", 1), CategoryButton("VEHICLES", 2));
            foreach (AvControl button in categories.Controls) button.Flat = true;
            for (int i = 0; i < 24; i++) AddOutput(page);
        }

        private AvControl.Spec CategoryButton(string label, int index) => new(label, () =>
        {
            category = index;
            refreshAt = 0;
            RequestRefresh();
        }, AvButtonStyle.Quiet);

        private AvControl.Spec ResourceButton(WarResource kind) => new(WarResources.Label(kind), () =>
        {
            WarResource? filter = CommandOverlayState.ResourceFilter == kind ? null : kind;
            CommandOverlayState.ShowResources(true, filter);
            RequestRefresh();
        }, AvButtonStyle.Quiet);

        private void AddOutput(AvFlow page)
        {
            var row = page.Add(new OutputRow(page.Content, ChangeAllocation));
            row.SetShown(false);
            outputs.Add(row);
        }

        internal void LeaveProduction()
        {
            if (!productionVisible) return;
            productionVisible = CommandOverlayState.ProductionVisible = false;
            productionSide = 0;
            refreshAt = noticeUntil = 0;
            if (CommandOverlayState.ResourceFilter.HasValue) CommandOverlayState.ShowResources(true);
            lines.Clear();
            catalog.Clear();
        }

        private void ClaimCommand()
        {
            if (selectedFaction != 0 || !WarState.GetSeat(SelectedSide()).LocalCanTake) return;
            var seat = WarState.GetSeat(SelectedSide());
            Notify(seat.HasPlayerSeat ? WarState.ReleaseSeat() : WarState.TakeSeat());
        }

        private void ChangeAllocation(OutputRow row, int delta)
        {
            if (!productionVisible || productionSide == 0 || productionSide != WarState.LocalSide) return;
            Notify(WarState.AdjustProduction(row.Key, row.Assigned, delta));
        }

        private void Notify(WarOrderResult result)
        {
            refreshAt = 0;
            noticeUntil = Time.unscaledTime + 3f;
            update.Set(result.CausalSentence, result.Accepted ? AvState.Ready : AvState.Caution);
            RequestRefresh();
        }

        private void RefreshProduction(FactionHQ hq)
        {
            byte side = selectedFaction == 0 && hq != null ? SelectedSide() : (byte)0;
            if (productionSide != side) LeaveProduction();
            productionSide = side;
            productionVisible = true;
            bool available = side != 0 && WarState.FactoryOrdersEnabled;
            CommandOverlayState.ProductionVisible = available && Screen.isActive;
            productionLinks.SetShown(available);
            resources.SetShown(available);
            resourceButtons.SetShown(available);
            categories.SetShown(available);
            if (!available)
            {
                allocation.SetCaption("");
                productionStatus = "";
                update.Set(selectedFaction != 0 ? "Select your own faction to manage production."
                    : side == 0 ? "Join a faction to manage production." : "Production is disabled for this mission.");
                foreach (OutputRow row in outputs) row.SetShown(false);
                return;
            }

            WarSeatView seat = WarState.GetSeat(side);
            bool mine = seat.HasPlayerSeat && seat.LocalCanTake;
            AvControl seatButton = productionLinks.Controls[1];
            seatButton.Label = mine ? "RELEASE SEAT" : seat.HasPlayerSeat ? "SEAT HELD" : "TAKE SEAT";
            seatButton.SetStyle(seat.HasPlayerSeat ? AvButtonStyle.Quiet : AvButtonStyle.Primary);
            seatButton.Interactable = seat.LocalCanTake;
            AvTip.Set(seatButton.Rect, mine ? "Release your command seat." :
                seat.HasPlayerSeat ? "Another player controls production." : "Take command to assign factories.");

            float now = Time.unscaledTime;
            if (now >= refreshAt)
            {
                refreshAt = now + 1f;
                WarState.ReadFactories(side, lines, catalog);
            }
            int free = WarProduction.Free(lines);
            allocation.SetCaption($"{lines.Count - free} WORKING   ·   {free} FREE");
            WarSnapshotView snap = WarState.Snapshot;
            bool shortage = false;
            for (int i = 0; i < 4; i++)
            {
                WarResource kind = (WarResource)i;
                int held = WarResources.Supply(in snap, side, kind);
                int demand = WarResources.Demand(lines, kind);
                AvControl control = resourceButtons.Controls[i];
                control.Label = WarResources.Label(kind).ToUpperInvariant() + "\n" + held + " / " + demand +
                    (held < demand ? " !" : "");
                control.Latched = CommandOverlayState.ResourceFilter == kind;
                float fraction = held > 0 ? Mathf.Clamp01((float)demand / held) : demand > 0 ? 1f : 0f;
                RectTransform fill = usage[i].rectTransform;
                if (!Mathf.Approximately(fill.anchorMax.x, fraction)) fill.anchorMax = new Vector2(fraction, 1f);
                AvBind.Color(usage[i], held < demand ? AvInk.State(AvState.Caution) : WarResourceMarkers.Tint(kind));
                shortage |= held < demand;
            }
            for (int i = 0; i < 3; i++) categories.Controls[i].Latched = i == category;
            if (now >= noticeUntil)
            {
                string hint = lines.Count == 0 ? "No working factories"
                    : !mine && seat.HasPlayerSeat ? seat.HolderName + " controls production." : "";
                update.Set(hint, mine ? AvState.Info : AvState.Inert);
            }

            int count = 0;
            for (int i = 0; i < catalog.Count; i++)
            {
                WarProductView p = catalog[i];
                if (category != 0 && category != (p.Aircraft ? 1 : 2)) continue;
                if (count == outputs.Count) AddOutput(Console.Page(PageProduction));
                OutputRow row = outputs[count++];
                row.SetShown(true);
                int assigned = WarProduction.Count(lines, p.Key);
                float rate = WarResources.Rate(in snap, side, lines, p);
                bool add = mine && WarProduction.ChooseLine(lines, p.Key, 1) >= 0;
                row.Bind(p, assigned, rate, add, mine && assigned > 0);
            }
            for (int i = count; i < outputs.Count; i++) outputs[i].SetShown(false);
            productionStatus = shortage ? "Resource shortages slow production" : "";
        }

        private sealed class OutputRow : AvPart
        {
            private readonly TMP_Text title, detail, count, rate;
            private readonly Image rule, material;
            private readonly AvFrame stepper;
            private readonly AvControl minus, plus;
            private WarResource input;
            private bool slowed;
            public string Key { get; private set; }
            public int Assigned { get; private set; }

            internal OutputRow(RectTransform parent, Action<OutputRow, int> change)
            {
                Rect = AvLay.Child(parent, "Production line");
                stepper = AvFrame.Add(Rect, "Assignment", default);
                stepper.Stroke = 0f;
                title = AvText.Make(Rect, "Output", AvTextRole.Head, "");
                detail = AvText.Make(Rect, "Supply", AvTextRole.ProseSmall, "");
                rate = AvText.Make(Rect, "Per hour", AvTextRole.DataStrong, "", TextAlignmentOptions.MidlineRight);
                count = AvText.Make(Rect, "Factories", AvTextRole.DataStrong, "", TextAlignmentOptions.Center);
                AvText.Fit(title, false);
                AvText.Fit(detail, false);
                AvText.Fit(rate, false);
                rule = AvLay.Solid(Rect, "Rule", Color.clear);
                material = AvLay.Solid(Rect, "Material", Color.clear);
                minus = AvControl.Make(Rect, new AvControl.Spec("-", () => change(this, -1), AvButtonStyle.Quiet));
                plus = AvControl.Make(Rect, new AvControl.Spec("+", () => change(this, 1), AvButtonStyle.Default));
                minus.Flat = plus.Flat = true;
                AvTip.Set(minus.Rect, "Release one factory from this line.");
                AvTip.Set(plus.Rect, "Assign a factory to this line. Requires the command seat.");
                minus.SetLabelRole(AvTextRole.Title);
                plus.SetLabelRole(AvTextRole.Title);
                Restyle();
            }

            internal void Bind(WarProductView p, int assigned, float speed, bool canAdd, bool canRemove)
            {
                Key = p.Key;
                Assigned = assigned;
                input = WarResources.Needs(p.Aircraft, p.Key, p.MinInterval);
                slowed = speed < 0.999f && assigned > 0;
                AvText.Set(title, p.Label);
                AvText.Set(detail, $"{WarResources.Label(input)}  ·  {p.Stock} in reserve");
                AvText.Set(count, assigned.ToString());
                float perHour = 3600f * assigned * speed / Mathf.Max(1f, p.MinInterval);
                AvText.Set(rate, assigned == 0 ? "Idle" : $"{perHour:0.#} / h" + (slowed ? $"\n{Mathf.RoundToInt(speed * 100f)}%" : ""));
                minus.Interactable = canRemove;
                plus.Interactable = canAdd;
                Restyle();
            }

            public override float Measure(float width) => 52f;

            public override void Place(AvSlot s)
            {
                base.Place(s);
                float buttonW = s.W < 360f ? 30f : 36f;
                float left = s.W - 3f * buttonW - 4f;
                float rateW = s.W < 360f ? 60f : 82f;
                float textW = Mathf.Max(1f, left - rateW - 32f);
                AvLay.Place(title, 8f, 4f, textW + 12f, 23f);
                AvLay.Place(material.rectTransform, 8f, 32f, 8f, 8f);
                AvLay.Place(detail, 21f, 26f, textW, 20f);
                AvLay.Place(rate, left - rateW - 8f, 4f, rateW, 42f);
                AvLay.Place(stepper.rectTransform, left, 8f, buttonW * 3f, 34f);
                AvLay.Place(minus.Rect, left, 8f, buttonW, 34f);
                AvLay.Place(count, left + buttonW, 8f, buttonW, 34f);
                AvLay.Place(plus.Rect, left + buttonW * 2f, 8f, buttonW, 34f);
                AvLay.Place(rule.rectTransform, 8f, 51f, s.W - 12f, 1f);
            }

            public override void Restyle()
            {
                title.color = Assigned == 0 ? AvInk.Dim : AvInk.Ink;
                detail.color = AvInk.Dim;
                count.color = Assigned == 0 ? AvInk.Dim : AvInk.Select;
                rate.color = slowed ? AvInk.State(AvState.Caution) : Assigned == 0 ? AvInk.Dim : AvInk.Ink;
                stepper.Paint(GlassKit.Sunken(), Color.clear);
                rule.color = AvInk.Hairline.WithAlpha(.52f);
                material.color = WarResourceMarkers.Tint(input);
                minus.Restyle();
                plus.Restyle();
            }
        }
    }
}
