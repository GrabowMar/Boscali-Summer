using System;
using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;

namespace BoscaliSummer.Features.Airframes.Presentation;

// Tuning parts for the aircraft on the apron. The card on top holds the points and explains the part under the
// pointer, the figures at the bottom show what the fitted parts add up to.
internal sealed class HangarTuningPage : HangarPage
{
    private readonly Row[] rows = new Row[TuningCatalog.Parts.Length];
    private Inspector inspector;
    private Figures figures;
    private AvSegmented kits;
    private int pointed = -1;

    // ---- one part ----

    private sealed class Row : HangarCard
    {
        private readonly TMP_Text name, gain, cost, price;
        private bool fitted;
        private float rowWidth, priceWidth;

        public Row(RectTransform parent, TuningPart part) : base(parent, part.Id)
        {
            name = AvText.Make(Rect, "Name", AvTextRole.Head, MfdStrings.Hangar.TuningPartName(part.Id, part.Name));
            AvText.Fit(name, false);
            name.overflowMode = TextOverflowModes.Ellipsis;
            gain = AvText.Make(Rect, "Gain", AvTextRole.ProseSmall);
            AvText.Fit(gain, false);
            cost = AvText.Make(Rect, "Cost", AvTextRole.ProseSmall);
            AvText.Fit(cost, false);
            price = AvText.Make(Rect, "Price", AvTextRole.Label, "", TextAlignmentOptions.MidlineRight);
            AvText.Fit(price, false);
            Restyle();
        }

        public void Bind(string gains, string costs, string right, bool on, bool usable)
        {
            AvText.Set(gain, gains);
            AvText.Set(cost, costs);
            AvText.Set(price, right);
            fitted = on;
            Selected = on;
            Available = usable;
            if (rowWidth > 0f) PlaceEffects();
            Restyle();
        }

        public override void Place(AvSlot slot)
        {
            base.Place(slot);
            rowWidth = slot.W;
            PlaceEffects();
        }

        private void PlaceEffects()
        {
            priceWidth = Mathf.Clamp(AvText.Width(price) + 8f, 74f, Mathf.Min(156f, rowWidth * 0.36f));
            float bodyW = Mathf.Max(40f, rowWidth - priceWidth - 22f);
            AvLay.Place(name, 10f, 3f, bodyW, 22f);
            AvLay.Place(price, rowWidth - priceWidth - 10f, 0f, priceWidth, Rect.rect.height > 0f ? Rect.rect.height : 46f);
            float gainW = Mathf.Min(bodyW, AvText.Width(gain) + 2f);
            AvLay.Place(gain, 10f, 24f, gainW, 18f);
            float costX = 10f + (gainW > 2f ? gainW + 14f : 0f);
            AvLay.Place(cost, costX, 24f, Mathf.Max(0f, 10f + bodyW - costX), 18f);
        }

        protected override void Ink(Color ink, Color dim)
        {
            name.color = ink;
            gain.color = Available ? AvInk.State(AvState.Ready) : dim;
            cost.color = Available ? AvInk.State(AvState.Caution) : dim;
            price.color = fitted ? ink : dim;
        }
    }

    // ---- points, and the part under the pointer ----

    private sealed class Inspector : AvPart
    {
        private const float Pad = 0f;
        private readonly AvFrame backdrop;
        private readonly TMP_Text points, left, title, body;
        private readonly Image[] blocks = new Image[TuningCatalog.Budget];
        private int used, next;
        private bool blocked;
        private float width;

        public Inspector(RectTransform parent)
        {
            Rect = AvLay.Child(parent, "Inspector");
            backdrop = AvFrame.Add(Rect, "Backdrop", default);
            AvLay.Fill(backdrop.rectTransform);
            points = AvText.Make(Rect, "Points", AvTextRole.Title);
            AvText.Fit(points, false);
            left = AvText.Make(Rect, "Left", AvTextRole.Label, "", TextAlignmentOptions.MidlineRight);
            AvText.Fit(left, false);
            for (int i = 0; i < blocks.Length; i++) blocks[i] = AvLay.Solid(Rect, "Point", Color.clear);
            title = AvText.Make(Rect, "Part", AvTextRole.Head);
            AvText.Fit(title, false);
            body = AvText.Make(Rect, "Text", AvTextRole.ProseSmall, "", TextAlignmentOptions.TopLeft, true);
            Restyle();
        }

        public override float Measure(float width) => 124f;

        public override void Place(AvSlot slot)
        {
            base.Place(slot);
            width = slot.W;
            float inner = Mathf.Max(40f, width - 2f * Pad);
            PlaceHeader();
            PlaceBlocks();
            AvLay.Place(title, Pad, Pad + 44f, inner, 22f);
            AvLay.Place(body, Pad, Pad + 67f, inner, 40f);
        }

        private void PlaceHeader()
        {
            if (width <= 0f) return;
            float inner = Mathf.Max(40f, width - 2f * Pad);
            float leftW = Mathf.Min(inner * 0.48f, AvText.Width(left) + 8f);
            AvLay.Place(points, Pad, Pad, Mathf.Max(40f, inner - leftW - 8f), 22f);
            AvLay.Place(left, Pad + inner - leftW, Pad, leftW, 22f);
        }

        private void PlaceBlocks()
        {
            if (width <= 0f) return;
            const float gap = 4f;
            float inner = Mathf.Max(40f, width - 2f * Pad);
            float pipW = AvFlowMath.ColumnWidth(inner, blocks.Length, gap);
            for (int i = 0; i < blocks.Length; i++)
            {
                bool active = i < used || i < next;
                float pipH = active ? 10f : 8f;
                AvLay.Place(blocks[i].rectTransform, Pad + i * (pipW + gap), Pad + 32f - pipH * 0.5f, pipW, pipH);
            }
        }

        // after is what would be used with the pointed part fitted or taken off.
        public void Bind(int cost, int after, bool tooMuch, string part, string text)
        {
            used = cost;
            next = after;
            blocked = tooMuch;
            AvText.Set(points, MfdStrings.Hangar.PointsUsed(used, TuningCatalog.Budget));
            AvText.Set(left, tooMuch ? MfdStrings.Hangar.PointsNeedMore(after - TuningCatalog.Budget) :
                after != cost ? MfdStrings.Hangar.PointsWithChange(after) : MfdStrings.Hangar.PointsFree(TuningCatalog.Budget - used));
            AvText.Set(title, part);
            AvText.Set(body, text);
            PlaceHeader();
            PlaceBlocks();
            Restyle();
        }

        public override void Restyle()
        {
            AvRowChrome.Flat(backdrop);
            points.color = title.color = AvInk.Ink;
            body.color = AvInk.Dim;
            left.color = blocked ? AvInk.State(AvState.Caution) : AvInk.Dim;
            for (int i = 0; i < blocks.Length; i++)
            {
                bool now = i < used, then = i < next;
                blocks[i].color = blocked && !now ? AvInk.State(AvState.Caution).WithAlpha(.55f)
                    : now && then ? AvInk.Select : now || then ? AvInk.Select.WithAlpha(.45f) : AvInk.Hairline;
            }
        }
    }

    // ---- what it all adds up to ----

    private sealed class Figures : AvPart
    {
        private const float Pitch = 22f, Top = 30f;
        private readonly TMP_Text title;
        private readonly TMP_Text[] names = new TMP_Text[TuningCatalog.ChannelCount], values = new TMP_Text[TuningCatalog.ChannelCount],
            changes = new TMP_Text[TuningCatalog.ChannelCount];
        private readonly int[] better = new int[TuningCatalog.ChannelCount];
        private int count;

        public Figures(RectTransform parent)
        {
            Rect = AvLay.Child(parent, "Figures");
            title = AvText.Make(Rect, "Title", AvTextRole.Head, MfdStrings.Hangar.TuningWithParts);
            for (int i = 0; i < names.Length; i++)
            {
                names[i] = AvText.Make(Rect, "Name", AvTextRole.ProseSmall);
                AvText.Fit(names[i], false);
                values[i] = AvText.Make(Rect, "Value", AvTextRole.DataStrong, "", TextAlignmentOptions.MidlineRight);
                AvText.Fit(values[i], false);
                changes[i] = AvText.Make(Rect, "Change", AvTextRole.DataSmall, "", TextAlignmentOptions.MidlineRight);
                AvText.Fit(changes[i], false);
            }
        }

        public override float Measure(float width) => Top + (count + 1) / 2 * Pitch + 6f;

        public override void Place(AvSlot slot)
        {
            base.Place(slot);
            AvLay.Place(title, 0f, 2f, slot.W, 24f);
            float column = (slot.W - 28f) * .5f;
            float keyW = Mathf.Clamp(column * 0.42f, 64f, 102f);
            float chgW = 40f;
            float valW = Mathf.Max(28f, column - keyW - chgW - 4f);
            for (int i = 0; i < count; i++)
            {
                float x = i % 2 * (column + 28f), y = Top + i / 2 * Pitch;
                AvLay.Place(names[i], x, y, keyW, Pitch);
                AvLay.Place(values[i], x + keyW + 2f, y, valW, Pitch);
                AvLay.Place(changes[i], x + column - chgW, y, chgW, Pitch);
            }
        }

        // True when it needs another height.
        public bool Bind(in TuningReadout r)
        {
            int before = count;
            count = 0;
            CultureInfo plain = CultureInfo.InvariantCulture;
            string engine = r.Thrust0 > 0f ? MfdStrings.Hangar.Kilonewtons(r.Thrust1) : UnitConverter.PowerReading(r.Power1);
            Add(r, TuningChannel.Thrust, engine, r.Thrust0 > 0f ? r.Thrust1 / r.Thrust0 : r.Power1 / r.Power0);
            Add(r, TuningChannel.Reheat, MfdStrings.Hangar.Kilonewtons(r.Reheat1), r.Reheat1 / r.Reheat0);
            Add(r, TuningChannel.FuelBurn, HangarConsole.Percent(r.Burn), r.Burn);
            Add(r, TuningChannel.SpoolRate, HangarConsole.Percent(r.Spool1 / r.Spool0), r.Spool1 / r.Spool0);
            Add(r, TuningChannel.GLimit, MfdStrings.Hangar.AgilityFixed(r.G1), r.G1 / r.G0);
            Add(r, TuningChannel.GTolerance, MfdStrings.Hangar.AgilityFixed(r.GTolerance1), r.GTolerance1 / r.GTolerance0);
            Add(r, TuningChannel.RollRate, MfdStrings.Hangar.DegreesPerSecond(r.Roll1), r.Roll1 / r.Roll0);
            Add(r, TuningChannel.AoaLimiter, MfdStrings.Hangar.Degrees(r.Aoa1), r.Aoa1 / r.Aoa0);
            Add(r, TuningChannel.FuelCapacity, UnitConverter.WeightReading(r.Fuel1), r.Fuel1 / r.Fuel0);
            Add(r, TuningChannel.Rcs, MfdStrings.Hangar.RcsCompact(r.Rcs1), r.Rcs1 / r.Rcs0);
            Add(r, TuningChannel.PowerCap, r.PowerCap1.ToString("0.#", plain), r.PowerCap1 / r.PowerCap0);
            for (int i = 0; i < names.Length; i++)
            {
                AvLay.Show(names[i], i < count);
                AvLay.Show(values[i], i < count);
                AvLay.Show(changes[i], i < count);
            }
            Restyle();
            return count != before;
        }

        private void Add(in TuningReadout r, TuningChannel channel, string value, float ratio)
        {
            if (!r.Has(channel)) return;
            bool changed = Mathf.RoundToInt((ratio - 1f) * 100f) != 0;
            AvText.Set(names[count], NameOf(channel));
            AvText.Set(values[count], value);
            AvText.Set(changes[count], changed ? TuningCatalog.Percent(ratio) : "");
            better[count++] = !changed ? 0 : TuningCatalog.IsTradeoff(channel, ratio) ? -1 : 1;
        }

        public override void Restyle()
        {
            title.color = AvInk.Ink;
            for (int i = 0; i < count; i++)
            {
                names[i].color = AvInk.Dim;
                values[i].color = AvInk.Ink;
                changes[i].color = better[i] < 0 ? AvInk.State(AvState.Caution) : AvInk.State(AvState.Ready);
            }
        }
    }

    // ---- the page ----

    protected override void Create()
    {
        inspector = new Inspector(Console.Root);
        figures = new Figures(Console.Root);
        // What the parts change stays in view while they are picked.
        new HangarHead(Console, new AvPart[] { inspector }, new AvPart[] { figures });
        var names = new string[TuningKits.All.Length + 1];
        names[0] = MfdStrings.Hangar.Stock;
        for (int i = 0; i < TuningKits.All.Length; i++) names[i + 1] = MfdStrings.Hangar.TuningKitName(i, TuningKits.All[i].Name);
        kits = Flow.Add(AvSegmented.Strip(Flow.Content, names, FittedKit,
            pick => Model.Act(() => Model.FitKit(pick == 0 ? TuningKits.All.Length : pick - 1))));

        AddGroup(TuningSlot.Engine, AvIcon.Flame, MfdStrings.Hangar.TuningGroupEngine);
        AddGroup(TuningSlot.FlightControl, AvIcon.AdjustmentsHorizontal, MfdStrings.Hangar.TuningGroupFlightControl);
        AddGroup(TuningSlot.Airframe, AvIcon.Plane, MfdStrings.Hangar.TuningGroupAirframe);
    }

    private void AddGroup(TuningSlot slot, AvIcon icon, string title)
    {
        Flow.Section(icon, title);
        HangarCards grid = Flow.Add(new HangarCards(Flow.Content, 1, 46f));
        var group = new List<HangarCard>();
        for (int i = 0; i < rows.Length; i++)
        {
            if (TuningCatalog.Parts[i].Slot != slot) continue;
            int index = i;
            rows[i] = new Row(grid.Rect, TuningCatalog.Parts[i])
            {
                Clicked = () => Model.Act(() => Model.TogglePart(index)),
                Pointed = on => { pointed = on ? index : pointed == index ? -1 : pointed; Inspect(); }
            };
            Console.Ticker.Register(rows[i]);
            group.Add(rows[i]);
        }
        grid.Set(group);
    }

    private int FittedKit()
    {
        IReadOnlyList<string> ids = AircraftTuning.Equipped(Model.Definition);
        if (ids.Count == 0) return 0;
        for (int i = 0; i < TuningKits.All.Length; i++)
            if (TuningKits.Same(ids, TuningKits.For(i, Model.Readout.Affects))) return i + 1;
        return -1;
    }

    public override void Refresh()
    {
        IReadOnlyList<string> ids = AircraftTuning.Equipped(Model.Definition);
        TuningReadout readout = Model.Readout;
        bool allowed = Model.TuningAllowed;
        for (int i = 0; i < rows.Length; i++)
        {
            TuningPart part = TuningCatalog.Parts[i];
            bool fitted = TuningRules.Contains(ids, part.Id), applies = readout.Affects(part), fits = TuningRules.CanEquip(ids, part.Id);
            string gains = "", costs = "";
            for (int n = 0; applies && n < part.Channels.Length; n++)
            {
                if (!readout.Has(part.Channels[n])) continue;
                string effect = NameOf(part.Channels[n]) + " " + TuningCatalog.Percent(part.Factors[n]);
                if (TuningCatalog.IsTradeoff(part.Channels[n], part.Factors[n])) costs += (costs.Length > 0 ? "  " : "") + effect;
                else gains += (gains.Length > 0 ? "  " : "") + effect;
            }
            string points = MfdStrings.Hangar.PointCost(part.Cost);
            rows[i].Bind(applies ? gains : MfdStrings.Hangar.NoEffectOnAircraft, costs, fitted ? MfdStrings.Hangar.FittedWithCost(points) : points,
                fitted, allowed && (fitted || applies && fits));
        }
        kits.Refresh();
        for (int i = 0; i < kits.Options.Length; i++)
            kits.Options[i].Interactable = allowed && (i == 0 || TuningKits.For(i - 1, readout.Affects).Count > 0);
        if (figures.Bind(readout)) Console.Relayout();
        Inspect();
    }

    private void Inspect()
    {
        IReadOnlyList<string> ids = AircraftTuning.Equipped(Model.Definition);
        int cost = TuningRules.Cost(ids);
        if (!Model.TuningAllowed)
        {
            inspector.Bind(cost, cost, false, MfdStrings.Hangar.TuningOffTitle, MfdStrings.Hangar.TuningOffBody);
            return;
        }
        if (pointed < 0)
        {
            inspector.Bind(cost, cost, false, MfdStrings.Hangar.TuningIdleTitle, MfdStrings.Hangar.TuningIdleBody);
            return;
        }
        TuningPart part = TuningCatalog.Parts[pointed];
        bool fitted = TuningRules.Contains(ids, part.Id), applies = Model.Readout.Affects(part);
        int after = fitted ? cost - part.Cost : applies ? cost + part.Cost : cost;
        inspector.Bind(cost, after, after > TuningCatalog.Budget, MfdStrings.Hangar.TuningPartName(part.Id, part.Name), Describe(part, applies));
    }

    private static string Describe(TuningPart part, bool applies)
    {
        if (!applies || part.Id != TuningCatalog.AoaPartId) return MfdStrings.Hangar.TuningPartDescription(part.Id, part.Description);
        float stock = Model.Readout.Aoa0;
        return MfdStrings.Hangar.AoaPartDescription(
            AoaLimiterDomain.CarefreeLimiterDeg(stock), stock, AircraftTuning.AoaOverrideKeyLabel, AoaLimiterDomain.OverrideCeilingDeg);
    }

    private static string NameOf(TuningChannel channel) => MfdStrings.Hangar.TuningChannelName((int)channel);
}
