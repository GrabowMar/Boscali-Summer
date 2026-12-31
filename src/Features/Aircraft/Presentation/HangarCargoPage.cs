using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Features.Airframes.Presentation;

/// <summary>
/// The cargo page of the hangar screen: the hold from above with every load in its place and its number in the drop order,
/// and below it a list to search of the vehicles and supplies that fit. Only aircraft that can fit a hold have it.
/// </summary>
internal sealed class HangarCargoPage : HangarPage
{
    private readonly List<Row> rows = new();
    private readonly List<HangarCard> list = new();
    private readonly HangarSearch search = new();
    private Plan plan;
    private HangarWeaponsPage.StationPager pager;
    private AvField query;
    private AvSegmented shelves;
    private AvButtons actions;
    private HangarCards grid;
    private AvNote nothing;
    private UnitCargo hold;
    private int used, shelf = -1, picked = -1;

    // ---- something to load ----

    // Also the row of the ground and naval pages.
    internal sealed class Row : HangarCard
    {
        private readonly Image picture;
        private readonly TMP_Text glyph, name, detail, right;
        private string rawName = "", rawDetail = "";
        private bool problem;
        private float width;

        public Row(RectTransform parent) : base(parent, "Load")
        {
            picture = AvLay.Solid(Rect, "Picture", Color.white);
            picture.preserveAspect = true;
            glyph = AvIcons.Make(Rect, AvIcon.Truck, 18f, Color.white);
            name = AvText.Make(Rect, "Name", AvTextRole.Head);
            AvText.Fit(name, false);
            detail = AvText.Make(Rect, "Detail", AvTextRole.ProseSmall);
            AvText.Fit(detail, false);
            right = AvText.Make(Rect, "Left", AvTextRole.Label, "", TextAlignmentOptions.MidlineRight);
            AvText.Fit(right, false);
            Restyle();
        }

        // why says what keeps it out of the hold, or is null.
        public void Bind(Sprite icon, string title, string about, string count, string why, string help)
        {
            HangarIcons.Show(picture, icon);
            AvLay.Show(glyph, !picture.enabled);
            rawName = title;
            rawDetail = why ?? about;
            AvText.Set(right, why == null ? count : "");
            AvTip.Set(Rect, string.IsNullOrEmpty(help) ? title : title + "\n" + help);
            problem = why != null;
            Available = !problem;
            Fill();
            Restyle();
        }

        public override void Place(AvSlot slot)
        {
            base.Place(slot);
            width = slot.W;
            Fill();
        }

        private void Fill()
        {
            if (width <= 0f) return;
            float rightW = right.text.Length > 0 ? Mathf.Min(width * .3f, AvText.Width(right) + 4f) : 0f;
            float nameW = Mathf.Max(40f, width - 62f), textW = Mathf.Max(40f, nameW - rightW);
            AvLay.Place(picture.rectTransform, 10f, 6f, 34f, 34f);
            AvLay.Place(glyph, 10f, 6f, 34f, 34f);
            AvLay.Place(name, 52f, 3f, nameW, 22f);
            AvLay.Place(detail, 52f, 24f, textW, 18f);
            AvLay.Place(right, width - rightW - 10f, 24f, rightW, 18f);
            FitClip(name, rawName, nameW);
            FitClip(detail, rawDetail, textW);
        }

        protected override void Ink(Color ink, Color dim)
        {
            name.color = ink;
            detail.color = problem ? AvInk.State(AvState.Caution) : dim;
            right.color = picture.color = glyph.color = dim;
        }
    }

    // ---- the hold from above ----

    private sealed class Box : HangarCard
    {
        private readonly TMP_Text code, drop;
        private string rawCode = "";

        public Box(RectTransform parent) : base(parent, "Box")
        {
            drop = AvText.Make(Rect, "Drop", AvTextRole.DataStrong, "", TextAlignmentOptions.Center);
            drop.raycastTarget = false;
            AvText.Fit(drop, false);
            code = AvText.Make(Rect, "Code", AvTextRole.Micro, "", TextAlignmentOptions.Center);
            code.raycastTarget = false;
            AvText.Fit(code, false);
            Restyle();
        }

        public void Bind(string name, int place)
        {
            rawCode = name ?? "";
            AvText.Set(drop, place < 0 ? "" : (place + 1).ToString());
        }

        public override void Place(AvSlot slot)
        {
            base.Place(slot);
            bool both = slot.H >= 36f && slot.W >= 40f && rawCode.Length > 0;
            AvLay.Show(code, both);
            AvLay.Place(drop, 0f, both ? slot.H * .5f - 18f : 0f, slot.W, both ? 20f : slot.H);
            if (!both) return;
            AvLay.Place(code, 2f, slot.H * .5f + 1f, slot.W - 4f, 15f);
            FitClip(code, rawCode, slot.W - 4f);
        }

        protected override void Ink(Color ink, Color dim)
        {
            drop.color = Selected ? AvInk.Select : ink;
            code.color = dim;
        }
    }

    private sealed class Plan : AvPart
    {
        private const float Pad = 8f, FloorTop = 40f, FloorH = 128f, EndW = 64f;
        public Action<int> Picked, Removed;
        private readonly AvFrame backdrop, floor;
        private readonly TMP_Text weight, count, ramp, nose, hint;
        private readonly Image track, bar;
        private readonly List<Box> boxes = new();
        private readonly AvTicker ticker;
        private UnitCargo hold;
        private int[] drops = Array.Empty<int>();
        private int picked = -1, pointed = -1;
        private float width;

        public Plan(RectTransform parent, AvTicker ticker)
        {
            this.ticker = ticker;
            Rect = AvLay.Child(parent, "Hold");
            backdrop = AvFrame.Add(Rect, "Backdrop", default);
            backdrop.Radius = 0f;
            backdrop.Stroke = 1f;
            backdrop.Shade = .05f;
            backdrop.raycastTarget = false;
            AvLay.Fill(backdrop.rectTransform);
            weight = Text("Weight", AvTextRole.Head, TextAlignmentOptions.MidlineLeft);
            count = Text("Count", AvTextRole.Label, TextAlignmentOptions.MidlineRight);
            track = AvLay.Solid(Rect, "Track", Color.clear);
            bar = AvLay.Solid(Rect, "Bar", Color.clear);
            track.raycastTarget = bar.raycastTarget = false;
            floor = AvFrame.Add(Rect, "Floor", default);
            floor.Radius = 0f;
            floor.Stroke = 1f;
            floor.Recessed = true;
            floor.raycastTarget = false;
            ramp = Text("Ramp", AvTextRole.ProseSmall, TextAlignmentOptions.MidlineLeft);
            nose = Text("Nose", AvTextRole.ProseSmall, TextAlignmentOptions.MidlineRight);
            hint = Text("Hint", AvTextRole.ProseSmall, TextAlignmentOptions.Center);
            AvText.Set(ramp, MfdStrings.Hangar.CargoRamp);
            AvText.Set(nose, MfdStrings.Hangar.CargoNose);
            Restyle();
        }

        private TMP_Text Text(string name, AvTextRole role, TextAlignmentOptions align)
        {
            TMP_Text made = AvText.Make(Rect, name, role, "", align);
            made.raycastTarget = false;
            AvText.Fit(made, false);
            return made;
        }

        public override float Measure(float width) => FloorTop + FloorH + 24f;

        public override void Place(AvSlot slot)
        {
            base.Place(slot);
            width = slot.W;
            Arrange();
        }

        public void Bind(UnitCargo hold, int picked)
        {
            this.hold = hold;
            this.picked = picked;
            pointed = -1;
            drops = hold != null ? HangarConsole.DropPlaces(hold) : Array.Empty<int>();
            while (boxes.Count < drops.Length)
            {
                int index = boxes.Count;
                var box = new Box(Rect)
                {
                    Clicked = () => Picked(index),
                    RightClicked = () => Removed(index),
                };
                box.Pointed = on => { pointed = on ? index : pointed == index ? -1 : pointed; Hint(); };
                ticker.Register(box);
                boxes.Add(box);
            }
            for (int i = 0; i < boxes.Count; i++)
            {
                boxes[i].SetShown(i < drops.Length);
                if (i >= drops.Length) continue;
                boxes[i].Bind(hold.GetCargoDefinitions()[i].code, drops[i]);
                boxes[i].Selected = i == picked;
            }
            AvText.Set(weight, hold == null ? "" : MfdStrings.Hangar.CargoWeight(
                UnitConverter.WeightReading(hold.currentMass), UnitConverter.WeightReading(hold.CargoLimits.massLimit)));
            AvText.Set(count, hold == null ? "" : MfdStrings.Hangar.CargoAboard(drops.Length));
            Arrange();
            Restyle();
        }

        private void Arrange()
        {
            if (width <= 0f) return;
            float inner = Mathf.Max(40f, width - 2f * Pad);
            AvLay.Place(weight, Pad, 6f, inner * .65f, 22f);
            AvLay.Place(count, Pad + inner * .65f, 6f, inner * .35f, 22f);
            AvLay.Place(track.rectTransform, Pad, 31f, inner, 4f);
            float full = hold != null && hold.CargoLimits.massLimit > 0f ? Mathf.Clamp01(hold.currentMass / hold.CargoLimits.massLimit) : 0f;
            AvLay.Place(bar.rectTransform, Pad, 31f, inner * full, 4f);
            float under = FloorTop + FloorH + 2f;
            AvLay.Place(ramp, Pad, under, EndW, 18f);
            AvLay.Place(nose, Pad + inner - EndW, under, EndW, 18f);
            AvLay.Place(hint, Pad + EndW, under, inner - 2f * EndW, 18f);
            Hint();
            AvLay.Show(floor, hold != null);
            if (hold == null) return;

            // From above with the nose to the right, so the aircraft's right side is at the bottom.
            Vector3 size = hold.CargoLimits.dimensions;
            float scale = Mathf.Min(inner / size.z, FloorH / size.x);
            float left = Pad + (inner - size.z * scale) * .5f, top = FloorTop + (FloorH - size.x * scale) * .5f;
            AvLay.Place(floor.rectTransform, left, top, size.z * scale, size.x * scale);
            if (!hold.TryGetCargoRects(out _, out IReadOnlyList<Rect> places)) return;
            for (int i = 0; i < drops.Length && i < places.Count; i++)
            {
                Rect at = places[i];
                boxes[i].Place(new AvSlot(left + (at.yMin + hold.centeringOffset.y) * scale + 1f, top + (at.xMin + hold.centeringOffset.x) * scale + 1f,
                    Mathf.Max(4f, at.height * scale - 2f), Mathf.Max(4f, at.width * scale - 2f)));
            }
        }

        private void Hint()
        {
            int shown = pointed >= 0 ? pointed : picked;
            string text = hold == null ? MfdStrings.Hangar.CargoFitHold : drops.Length == 0 ? MfdStrings.Hangar.CargoPlanEmpty : MfdStrings.Hangar.CargoPlanHint;
            if ((uint)shown < (uint)drops.Length)
            {
                int dropping = 0;
                foreach (int place in drops) if (place >= 0) dropping++;
                string name = hold.GetCargoDefinitions()[shown].unitName;
                text = drops[shown] < 0 ? MfdStrings.Hangar.CargoStays(name) : MfdStrings.Hangar.CargoDrops(name, drops[shown] + 1, dropping);
            }
            HangarCard.FitClip(hint, text, width - 2f * (Pad + EndW));
        }

        public override void Restyle()
        {
            backdrop.Paint(AvInk.Surface.WithAlpha(.75f), AvInk.Hairline.WithAlpha(.65f));
            backdrop.SetBracket(6f, AvInk.Select.WithAlpha(.50f));
            floor.Paint(AvInk.Ground.WithAlpha(.5f), AvInk.Frame.WithAlpha(.8f));
            weight.color = AvInk.Ink;
            count.color = hint.color = AvInk.Dim;
            ramp.color = nose.color = AvInk.Muted;
            track.color = AvInk.Hairline;
            bar.color = AvInk.Select;
        }
    }

    // ---- the page ----

    protected override void Create()
    {
        plan = new Plan(Console.Root, Console.Ticker) { Picked = Pick, Removed = Remove };
        Console.HeaderBand(plan);
        pager = new HangarWeaponsPage.StationPager(Console.Root, StepHold);
        Console.HeaderRight(pager, 102f);

        actions = Flow.Buttons(
            new AvControl.Spec(MfdStrings.Hangar.CargoSooner, () => Shift(-1)),
            new AvControl.Spec(MfdStrings.Hangar.CargoLater, () => Shift(1)),
            new AvControl.Spec(MfdStrings.Hangar.CargoRemove, () => Remove(picked)),
            new AvControl.Spec(MfdStrings.Hangar.CargoEmptyHold, () => Model.Act(() =>
            {
                picked = -1;
                if (hold != null) Model.EmptyHold(hold);
            })));
        for (int i = 0; i < 2; i++) AvTip.Set(actions.Controls[i].Rect, MfdStrings.Hangar.CargoOrderTip);

        query = Flow.Add(new AvField(Flow.Content, MfdStrings.Hangar.SearchCargoPlaceholder, 24, _ => { }, text => { search.Set(text); Refresh(); }, AvIcon.Search, true));
        HangarAircraftPage.SetupTextField(query);
        shelves = Flow.Add(AvSegmented.Strip(Flow.Content, MfdStrings.Hangar.CargoShelfLabels, () => shelf + 1, next => { shelf = next - 1; Refresh(); }));
        foreach (AvControl option in shelves.Options) option.SetLabelInsets(3f, 0f, 3f, 0f);
        grid = Flow.Add(new HangarCards(Flow.Content, Flow.Inner >= 400f ? 2 : 1, 46f));
        nothing = Flow.Add(new AvNote(Flow.Content, AvTextRole.Prose));
        nothing.Set(MfdStrings.Hangar.CargoNothingMatches);
    }

    public override void Close() => HangarStage.LookInside(null);

    public override bool HandleEscape()
    {
        if (string.IsNullOrEmpty(query.Text) && shelf < 0 && picked < 0) return false;
        query.Text = "";
        search.Set("");
        shelf = picked = -1;
        Refresh();
        return true;
    }

    public override void Refresh()
    {
        List<WeaponSelector> holds = Model.Holds();
        if (holds.Count > 0 && !holds.Contains(Model.Station)) Model.Station = holds[0];
        WeaponSelector station = holds.Count > 0 ? Model.Station : null;
        UnitCargo now = HangarConsole.HoldOf(station);
        if (now != hold) picked = -1;
        hold = now;
        if (hold == null || picked >= hold.GetCargoDefinitions().Count) picked = -1;
        HangarStage.LookInside(station);
        Console.SetTitle(station != null ? station.hardpointName.text : MfdStrings.Hangar.PageCargo);
        pager.Bind(holds.IndexOf(station) + 1, holds.Count);
        plan.Bind(hold, picked);

        bool fitted = hold != null;
        actions.SetShown(fitted);
        query.SetShown(fitted);
        shelves.SetShown(fitted);
        shelves.Refresh();
        if (fitted)
        {
            int[] drops = HangarConsole.DropPlaces(hold);
            for (int i = 0; i < 2; i++) actions.Controls[i].Interactable = picked >= 0 && drops[picked] >= 0 && drops.Length > 1;
            actions.Controls[2].Interactable = picked >= 0;
            actions.Controls[3].Interactable = drops.Length > 0;
        }

        used = 0;
        list.Clear();
        if (fitted) ListCargo();
        else ListHolds();
        for (int i = used; i < rows.Count; i++) rows[i].SetShown(false);
        grid.Set(list);
        nothing.SetShown(list.Count == 0);
    }

    private void ListCargo()
    {
        foreach (UnitDefinition unit in HangarConsole.CargoFor(hold))
        {
            if (shelf >= 0 && CargoHoldDomain.ShelfOf(unit is VehicleDefinition vehicle ? (int)vehicle.vehicleType : -1) != shelf) continue;
            if (!search.Matches(unit.code, unit.unitName)) continue;
            string why = Model.CargoProblem(hold, unit, out int left);
            string about = UnitConverter.WeightReading(unit.mass);
            if (unit.IsAirdroppable) about += "  " + MfdStrings.Hangar.CargoAirdrop;
            Row row = Take();
            row.Bind(unit.mapIcon != null ? unit.mapIcon : unit.friendlyIcon, unit.unitName, about, left < 0 ? "" : MfdStrings.Hangar.CargoLeft(left), why, unit.description);
            row.Clicked = () => Model.Act(() => { if (hold != null) Model.LoadUnit(hold, unit); });
        }
    }

    // No hold yet: the stations that can have one.
    private void ListHolds()
    {
        foreach (WeaponSelector station in Model.Stations())
            for (int i = 0; i < station.dropdownOptions.Count; i++)
            {
                WeaponMount mount = station.dropdownOptions[i].Item2;
                if (mount == null || !HangarConsole.IsHold(mount)) continue;
                int option = i;
                WeaponSelector at = station;
                Take().Bind(null, HangarConsole.LongName(mount), station.hardpointSet.name, "",
                    station.dropdown.interactable ? null : MfdStrings.Hangar.StationBlockedByOther, null);
                rows[used - 1].Clicked = () => Model.Act(() => { Model.Station = at; Model.Fit(at, option); });
            }
    }

    private Row Take()
    {
        if (used == rows.Count)
        {
            var made = new Row(grid.Rect);
            Console.Ticker.Register(made);
            rows.Add(made);
        }
        Row row = rows[used++];
        list.Add(row);
        return row;
    }

    private void Pick(int index)
    {
        picked = picked == index ? -1 : index;
        Refresh();
    }

    private void Remove(int index) => Model.Act(() =>
    {
        if (hold == null || index < 0) return;
        picked = -1;
        Model.UnloadUnit(hold, index);
    });

    private void Shift(int step) => Model.Act(() =>
    {
        if (hold != null && picked >= 0) picked = Model.MoveDrop(hold, picked, step);
    });

    private void StepHold(int step)
    {
        List<WeaponSelector> holds = Model.Holds();
        if (holds.Count == 0) return;
        Model.Station = holds[(holds.IndexOf(Model.Station) + step + holds.Count) % holds.Count];
        Model.Refresh();
    }
}
