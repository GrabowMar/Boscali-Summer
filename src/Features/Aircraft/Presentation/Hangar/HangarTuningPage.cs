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

        public Row(RectTransform parent, TuningPart part) : base(parent, part.Id)
        {
            name = AvText.Make(Rect, "Name", AvTextRole.Head, SentenceCase(part.Name));
            AvText.Fit(name, false);
            gain = AvText.Make(Rect, "Gain", AvTextRole.ProseSmall);
            cost = AvText.Make(Rect, "Cost", AvTextRole.ProseSmall);
            price = AvText.Make(Rect, "Price", AvTextRole.Label, "", TextAlignmentOptions.MidlineRight);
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
            PlaceEffects();
            Restyle();
        }

        public override void Place(AvSlot slot)
        {
            base.Place(slot);
            AvLay.Place(name, 14f, 1f, slot.W - 130f, 22f);
            AvLay.Place(price, slot.W - 122f, 0f, 110f, slot.H);
            PlaceEffects();
        }

        private void PlaceEffects()
        {
            float width = AvText.Width(gain);
            AvLay.Place(gain, 14f, 20f, width + 2f, 18f);
            AvLay.Place(cost, 14f + (width > 0f ? width + 14f : 0f), 20f, 170f, 18f);
        }

        protected override void Ink(Color ink, Color dim)
        {
            name.color = ink;
            gain.color = Available ? AvInk.State(AvState.Ready) : dim;
            cost.color = Available ? AvInk.State(AvState.Caution) : dim;
            price.color = fitted ? AvInk.Select : dim;
        }
    }

    // ---- points, and the part under the pointer ----

    private sealed class Inspector : AvPart
    {
        private readonly TMP_Text points, left, title, body;
        private readonly Image[] blocks = new Image[TuningCatalog.Budget];
        private int used, next;
        private bool blocked;

        public Inspector(RectTransform parent)
        {
            Rect = AvLay.Child(parent, "Inspector");
            points = AvText.Make(Rect, "Points", AvTextRole.Title);
            left = AvText.Make(Rect, "Left", AvTextRole.Label, "", TextAlignmentOptions.MidlineRight);
            for (int i = 0; i < blocks.Length; i++) blocks[i] = AvLay.Solid(Rect, "Point", Color.clear);
            title = AvText.Make(Rect, "Part", AvTextRole.Head);
            body = AvText.Make(Rect, "Text", AvTextRole.ProseSmall, "", TextAlignmentOptions.TopLeft, true);
            Restyle();
        }

        public override float Measure(float width) => 112f;

        public override void Place(AvSlot slot)
        {
            base.Place(slot);
            AvLay.Place(points, 0f, 0f, slot.W * .6f, 24f);
            AvLay.Place(left, slot.W * .5f, 0f, slot.W * .5f, 24f);
            const float gap = 4f;
            float width = AvFlowMath.ColumnWidth(slot.W, blocks.Length, gap);
            for (int i = 0; i < blocks.Length; i++) AvLay.Place(blocks[i].rectTransform, i * (width + gap), 28f, width, 8f);
            AvLay.Place(title, 0f, 46f, slot.W, 22f);
            AvLay.Place(body, 0f, 69f, slot.W, 40f);
        }

        // after is what would be used with the pointed part fitted or taken off.
        public void Bind(int cost, int after, bool tooMuch, string part, string text)
        {
            used = cost;
            next = after;
            blocked = tooMuch;
            AvText.Set(points, used + " of " + TuningCatalog.Budget + " points used");
            AvText.Set(left, tooMuch ? "Needs " + (after - TuningCatalog.Budget) + " more" :
                after != cost ? after + " with this change" : TuningCatalog.Budget - used + " free");
            AvText.Set(title, part);
            AvText.Set(body, text);
            Restyle();
        }

        public override void Restyle()
        {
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
        private const float Pitch = 20f;
        private readonly TMP_Text[] names = new TMP_Text[TuningCatalog.ChannelCount], values = new TMP_Text[TuningCatalog.ChannelCount],
            changes = new TMP_Text[TuningCatalog.ChannelCount];
        private readonly int[] better = new int[TuningCatalog.ChannelCount];
        private int count;

        public Figures(RectTransform parent)
        {
            Rect = AvLay.Child(parent, "Figures");
            for (int i = 0; i < names.Length; i++)
            {
                names[i] = AvText.Make(Rect, "Name", AvTextRole.ProseSmall);
                values[i] = AvText.Make(Rect, "Value", AvTextRole.DataStrong, "", TextAlignmentOptions.MidlineRight);
                changes[i] = AvText.Make(Rect, "Change", AvTextRole.DataSmall, "", TextAlignmentOptions.MidlineRight);
            }
        }

        public override float Measure(float width) => (count + 1) / 2 * Pitch;

        public override void Place(AvSlot slot)
        {
            base.Place(slot);
            float column = (slot.W - 24f) * .5f;
            for (int i = 0; i < count; i++)
            {
                float x = i % 2 * (column + 24f), y = i / 2 * Pitch;
                AvLay.Place(names[i], x, y, 100f, Pitch);
                AvLay.Place(values[i], x + 84f, y, column - 84f - 44f, Pitch);
                AvLay.Place(changes[i], x + column - 42f, y, 42f, Pitch);
            }
        }

        public void Bind(in TuningReadout r)
        {
            int before = count;
            count = 0;
            CultureInfo plain = CultureInfo.InvariantCulture;
            string engine = r.Thrust0 > 0f ? Kilonewtons(r.Thrust1) : UnitConverter.PowerReading(r.Power1);
            Add(r, TuningChannel.Thrust, engine, r.Thrust0 > 0f ? r.Thrust1 / r.Thrust0 : r.Power1 / r.Power0);
            Add(r, TuningChannel.Reheat, Kilonewtons(r.Reheat1), r.Reheat1 / r.Reheat0);
            Add(r, TuningChannel.FuelBurn, HangarConsole.Percent(r.Burn), r.Burn);
            Add(r, TuningChannel.SpoolRate, HangarConsole.Percent(r.Spool1 / r.Spool0), r.Spool1 / r.Spool0);
            Add(r, TuningChannel.GLimit, r.G1.ToString("0.0", plain) + " g", r.G1 / r.G0);
            Add(r, TuningChannel.GTolerance, r.GTolerance1.ToString("0.0", plain) + " g", r.GTolerance1 / r.GTolerance0);
            Add(r, TuningChannel.RollRate, r.Roll1.ToString("0", plain) + "°/s", r.Roll1 / r.Roll0);
            Add(r, TuningChannel.AoaLimiter, r.Aoa1.ToString("0", plain) + "°", r.Aoa1 / r.Aoa0);
            Add(r, TuningChannel.FuelCapacity, UnitConverter.WeightReading(r.Fuel1), r.Fuel1 / r.Fuel0);
            Add(r, TuningChannel.Rcs, r.Rcs1.ToString("0.###", plain) + " m2", r.Rcs1 / r.Rcs0);
            Add(r, TuningChannel.PowerCap, r.PowerCap1.ToString("0.#", plain), r.PowerCap1 / r.PowerCap0);
            for (int i = 0; i < names.Length; i++)
            {
                AvLay.Show(names[i], i < count);
                AvLay.Show(values[i], i < count);
                AvLay.Show(changes[i], i < count);
            }
            if (count != before) Changed();
            Restyle();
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

        private static string Kilonewtons(float newtons) =>
            (newtons * .001f).ToString(newtons >= 20000f ? "0" : "0.0", CultureInfo.InvariantCulture) + " kN";

        public override void Restyle()
        {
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
        Console.HeaderBand(inspector);
        var names = new string[TuningKits.All.Length + 1];
        names[0] = "Stock";
        for (int i = 0; i < TuningKits.All.Length; i++) names[i + 1] = TuningKits.All[i].Name;
        kits = Flow.Add(AvSegmented.Strip(Flow.Content, names, FittedKit,
            pick => Model.Act(() => Model.FitKit(pick == 0 ? TuningKits.All.Length : pick - 1))));

        AddGroup(TuningSlot.Engine, AvIcon.Flame, "Engine");
        AddGroup(TuningSlot.FlightControl, AvIcon.AdjustmentsHorizontal, "Flight control");
        AddGroup(TuningSlot.Airframe, AvIcon.Plane, "Airframe");
        Flow.Section(AvIcon.Activity, "With these parts");
        figures = Flow.Add(new Figures(Flow.Content));
        Console.Footer.Set("Click a part to fit it, click it again to take it off.");
    }

    private void AddGroup(TuningSlot slot, AvIcon icon, string title)
    {
        Flow.Section(icon, title);
        HangarCards grid = Flow.Add(new HangarCards(Flow.Content, 1, 39f));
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
            string points = part.Cost + (part.Cost == 1 ? " point" : " points");
            rows[i].Bind(applies ? gains : "No effect on this aircraft", costs, fitted ? "Fitted, " + points : points,
                fitted, allowed && (fitted || applies && fits));
        }
        kits.Refresh();
        for (int i = 0; i < kits.Options.Length; i++)
            kits.Options[i].Interactable = allowed && (i == 0 || TuningKits.For(i - 1, readout.Affects).Count > 0);
        figures.Bind(readout);
        Inspect();
    }

    private void Inspect()
    {
        IReadOnlyList<string> ids = AircraftTuning.Equipped(Model.Definition);
        int cost = TuningRules.Cost(ids);
        if (!Model.TuningAllowed)
        {
            inspector.Bind(cost, cost, false, "Tuning is off", "The host has turned tuning off for this session. Your parts are kept for the next one.");
            return;
        }
        if (pointed < 0)
        {
            inspector.Bind(cost, cost, false, "Tuning parts", "Every part costs points and works on this aircraft type only. Point at one to see what it does.");
            return;
        }
        TuningPart part = TuningCatalog.Parts[pointed];
        bool fitted = TuningRules.Contains(ids, part.Id), applies = Model.Readout.Affects(part);
        int after = fitted ? cost - part.Cost : applies ? cost + part.Cost : cost;
        inspector.Bind(cost, after, after > TuningCatalog.Budget, SentenceCase(part.Name), Describe(part, applies));
    }

    private static string Describe(TuningPart part, bool applies)
    {
        if (!applies || part.Id != TuningCatalog.AoaPartId) return part.Description;
        CultureInfo plain = CultureInfo.InvariantCulture;
        float stock = Model.Readout.Aoa0;
        return "Safe up to " + AoaLimiterDomain.CarefreeLimiterDeg(stock).ToString("0", plain) + "° instead of " + stock.ToString("0", plain) +
            "°. Hold " + AircraftTuning.AoaOverrideKeyLabel + " in flight to go past that, up to " + AoaLimiterDomain.OverrideCeilingDeg.ToString("0", plain) + "°.";
    }

    private static string NameOf(TuningChannel channel) => channel switch
    {
        TuningChannel.Thrust => "Thrust",
        TuningChannel.Reheat => "Reheat",
        TuningChannel.FuelBurn => "Fuel burn",
        TuningChannel.GLimit => "G limit",
        TuningChannel.RollRate => "Roll rate",
        TuningChannel.AoaLimiter => "Max AoA",
        TuningChannel.SpoolRate => "Spool-up",
        TuningChannel.GTolerance => "G tolerance",
        TuningChannel.Rcs => "Radar return",
        TuningChannel.PowerCap => "Capacitor",
        _ => "Fuel",
    };

    private static string SentenceCase(string text) => (text[0] + text.Substring(1).ToLowerInvariant())
        .Replace("g-limiter", "G-limiter").Replace("Anti-g ", "Anti-G ").Replace("Aoa ", "AoA ").Replace("fadec", "FADEC").Replace("Ram ", "RAM ");
}
