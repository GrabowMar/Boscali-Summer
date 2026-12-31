using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using NuclearOption.Networking;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Features.Airframes.Presentation;

/// <summary>
/// The Ground and the Naval page of the hangar screen: vehicles or ships to buy at this airfield, and the friendly ones
/// already on the map. Either way the player leaves the hangar in control of the unit.
/// </summary>
internal sealed class HangarSurfacePage : HangarPage
{
    private const int Buy = 0, OnMap = 1;

    private readonly bool naval;
    private readonly List<HangarCargoPage.Row> rows = new();
    private readonly List<HangarCard> list = new();
    private readonly List<UnitDefinition> stock = new();
    private readonly List<(UnitDefinition Type, Unit Unit, float Metres, string Why)> entries = new();
    private readonly HangarSearch search = new();
    private Head head;
    private AvField query;
    private AvSegmented modes;
    private HangarCards grid;
    private AvNote nothing;
    private int mode;
    // Picked by what it is and not by its row, because the list moves under it.
    private UnitDefinition pickedType;
    private Unit pickedUnit;
    private int pointed = -1;

    public HangarSurfacePage(bool naval) => this.naval = naval;

    // ---- the picked unit ----

    private sealed class Head : AvPart
    {
        private const float Pad = 8f;
        private readonly AvFrame backdrop;
        private readonly Image picture;
        private readonly TMP_Text name, facts, line;
        private AvState state;
        private string rawName = "", rawFacts = "", rawLine = "";
        private float width;
        public readonly AvControl Go;

        public Head(RectTransform parent, Action go)
        {
            Rect = AvLay.Child(parent, "Unit");
            backdrop = AvFrame.Add(Rect, "Backdrop", default);
            backdrop.Radius = 0f;
            backdrop.Stroke = 1f;
            backdrop.Shade = .05f;
            backdrop.raycastTarget = false;
            AvLay.Fill(backdrop.rectTransform);
            picture = AvLay.Solid(Rect, "Picture", Color.white);
            picture.raycastTarget = false;
            picture.preserveAspect = true;
            name = Text("Name", AvTextRole.Headline);
            facts = Text("Facts", AvTextRole.Prose);
            line = Text("Line", AvTextRole.ProseSmall);
            Go = AvControl.Make(Rect, new AvControl.Spec(MfdStrings.Hangar.UnitTakeOver, go, AvButtonStyle.Primary));
            Restyle();
        }

        private TMP_Text Text(string id, AvTextRole role)
        {
            TMP_Text made = AvText.Make(Rect, id, role);
            made.raycastTarget = false;
            AvText.Fit(made, false);
            return made;
        }

        public override float Measure(float width) => 126f;

        public override void Place(AvSlot slot)
        {
            base.Place(slot);
            width = slot.W;
            AvLay.Place(picture.rectTransform, Pad + 2f, Pad, 62f, 62f);
            AvLay.Place(name, Pad + 74f, Pad - 2f, width - 2f * Pad - 74f, 28f);
            AvLay.Place(facts, Pad + 74f, Pad + 26f, width - 2f * Pad - 74f, 20f);
            AvLay.Place(line, Pad + 74f, Pad + 47f, width - 2f * Pad - 74f, 18f);
            AvLay.Place(Go.Rect, Pad, 88f, width - 2f * Pad, 30f);
            Fill();
        }

        public void Bind(Sprite icon, string title, string about, string note, AvState tone, string action, bool ready)
        {
            HangarIcons.Show(picture, icon);
            (rawName, rawFacts, rawLine, state) = (title, about, note, tone);
            Go.Label = action;
            Go.Interactable = ready;
            Fill();
            Restyle();
        }

        private void Fill()
        {
            if (width <= 0f) return;
            float room = width - 2f * Pad - 74f;
            HangarCard.FitClip(name, rawName, room);
            HangarCard.FitClip(facts, rawFacts, room);
            HangarCard.FitClip(line, rawLine, room);
        }

        public override void Restyle()
        {
            backdrop.Paint(AvInk.Surface.WithAlpha(.75f), AvInk.Hairline.WithAlpha(.65f));
            backdrop.SetBracket(6f, AvInk.Select.WithAlpha(.50f));
            picture.color = name.color = AvInk.Ink;
            facts.color = AvInk.Dim;
            line.color = state == AvState.Inert ? AvInk.Dim : AvInk.State(state);
            Go.Restyle();
        }
    }

    // ---- the page ----

    protected override void Create()
    {
        head = new Head(Console.Root, Go);
        Console.HeaderBand(head);
        modes = Flow.Add(AvSegmented.Strip(Flow.Content, MfdStrings.Hangar.UnitModeLabels, () => mode, next =>
        {
            mode = next;
            pointed = -1;
            Refresh();
        }));
        query = Flow.Add(new AvField(Flow.Content, MfdStrings.Hangar.SearchUnitsPlaceholder, 24, _ => { }, text => { search.Set(text); Refresh(); }, AvIcon.Search, true));
        HangarAircraftPage.SetupTextField(query);
        grid = Flow.Add(new HangarCards(Flow.Content, Flow.Inner >= 400f ? 2 : 1, 46f));
        nothing = Flow.Add(new AvNote(Flow.Content, AvTextRole.Prose));

        if (naval) stock.AddRange(Encyclopedia.i.ships);
        else stock.AddRange(Encyclopedia.i.vehicles);
        // What can never be bought here is no use in the list. Money, a depot or a setting may still change.
        stock.RemoveAll(type => type == null || UnitControlState.OrderProblem(type, Menu.airbase) == UnitOrderProblem.NotHere);
        stock.Sort((a, b) => a.value != b.value ? a.value.CompareTo(b.value) : string.CompareOrdinal(a.unitName, b.unitName));
        // Follows money, distance and who has taken what while the page is open.
        Console.Ticker.Add(0, AvTickRate.Slow, Refresh);
    }

    public override void Close() => pointed = -1;

    public override bool HandleEscape()
    {
        if (string.IsNullOrEmpty(query.Text) && pickedType == null) return false;
        query.Text = "";
        search.Set("");
        pickedType = null;
        pickedUnit = null;
        Refresh();
        return true;
    }

    public override void Refresh()
    {
        if (Menu == null || Menu.airbase == null) return;
        entries.Clear();
        if (mode == Buy) ListStock();
        else ListUnits();
        list.Clear();
        for (int i = 0; i < entries.Count; i++)
        {
            (UnitDefinition type, Unit unit, float metres, string why) = entries[i];
            HangarCargoPage.Row row = RowAt(i);
            string about = mode == Buy ? Speed(type) : MfdStrings.Hangar.UnitAway(UnitConverter.DistanceReading(metres));
            row.Bind(Icon(type), type.unitName, about, mode == Buy ? UnitConverter.ValueReading(type.value) : "", why, type.description);
            row.Available = true;   // it can always be looked at; the button on top knows whether it can be had
            row.Selected = type == pickedType && unit == pickedUnit;
            list.Add(row);
        }
        for (int i = entries.Count; i < rows.Count; i++) rows[i].SetShown(false);
        grid.Set(list);
        nothing.Set(mode == Buy ? MfdStrings.Hangar.UnitNoneToBuy : MfdStrings.Hangar.UnitNoneOnMap);
        nothing.SetShown(entries.Count == 0);
        modes.Refresh();
        ShowHead();
    }

    private void ListStock()
    {
        foreach (UnitDefinition type in stock)
        {
            if (!search.Matches(type.code, type.unitName)) continue;
            UnitOrderProblem problem = UnitControlState.OrderProblem(type, Menu.airbase);
            entries.Add((type, null, 0f, problem == UnitOrderProblem.None ? null : MfdStrings.Hangar.UnitProblem(problem)));
        }
    }

    private void ListUnits()
    {
        Vector3 here = Menu.airbase.center.position;
        foreach (Unit unit in UnitRegistry.allUnits)
        {
            if (unit == null || unit.disabled || unit.definition == null || unit.NetworkHQ != Menu.airbase.CurrentHQ) continue;
            if (naval ? unit is not Ship : unit is not GroundVehicle) continue;
            if (!search.Matches(unit.definition.code, unit.definition.unitName)) continue;
            string why = UnitControlState.TryGetMapAction(unit, out UnitControlAction action) && action.Available ? null : action.Reason;
            entries.Add((unit.definition, unit, Vector3.Distance(unit.transform.position, here), why));
        }
        entries.Sort((a, b) => a.Metres.CompareTo(b.Metres));
    }

    private HangarCargoPage.Row RowAt(int index)
    {
        if (index < rows.Count) return rows[index];
        var made = new HangarCargoPage.Row(grid.Rect) { Clicked = () => Pick(index) };
        made.Pointed = on =>
        {
            pointed = on ? index : pointed == index ? -1 : pointed;
            ShowHead();
        };
        Console.Ticker.Register(made);
        rows.Add(made);
        return made;
    }

    private void Pick(int index)
    {
        if ((uint)index >= (uint)entries.Count) return;
        (pickedType, pickedUnit, _, _) = entries[index];
        Refresh();
    }

    // The unit under the pointer, or else the picked one. The button always means the picked one.
    private void ShowHead()
    {
        int picked = entries.FindIndex(entry => entry.Type == pickedType && entry.Unit == pickedUnit);
        int shown = (uint)pointed < (uint)entries.Count ? pointed : picked;
        bool ready = picked >= 0 && entries[picked].Why == null;
        string action = mode == OnMap ? MfdStrings.Hangar.UnitTakeOver
            : picked >= 0 ? MfdStrings.Hangar.UnitBuyFor(UnitConverter.ValueReading(entries[picked].Type.value)) : MfdStrings.Hangar.UnitBuy;
        if (shown < 0)
        {
            Player player = Menu.localPlayer;
            head.Bind(null, naval ? MfdStrings.Hangar.PageNaval : MfdStrings.Hangar.PageGround,
                player != null ? MfdStrings.Hangar.UnitFunds(UnitConverter.ValueReading(player.Allocation)) : "",
                MfdStrings.Hangar.UnitPickOne, AvState.Inert, action, false);
            return;
        }
        (UnitDefinition type, Unit unit, float metres, string why) = entries[shown];
        string facts = UnitConverter.ValueReading(type.value) + "   " + Speed(type) + "   " + UnitConverter.DimensionReading(type.length);
        string line = why ?? (unit != null ? MfdStrings.Hangar.UnitAway(UnitConverter.DistanceReading(metres))
            : naval ? MfdStrings.Hangar.UnitArrivesAtSea
            : type.length > UnitOrders.DepotLength ? MfdStrings.Hangar.UnitArrivesInField : MfdStrings.Hangar.UnitArrivesOnLand);
        head.Bind(Icon(type), type.unitName, facts, line, why != null ? AvState.Caution : AvState.Inert, action, ready);
    }

    private void Go()
    {
        int picked = entries.FindIndex(entry => entry.Type == pickedType && entry.Unit == pickedUnit);
        if (picked < 0 || entries[picked].Why != null) return;
        try
        {
            if (mode == OnMap)
            {
                Unit unit = pickedUnit;
                Menu.ReturnToMap();
                UnitControlState.RequestPossess(unit);
                return;
            }
            UnitOrderProblem problem = UnitControlState.OrderUnit(pickedType, Menu.airbase);
            if (problem == UnitOrderProblem.None) Menu.ReturnToMap();
            else Model.Message(MfdStrings.Hangar.UnitProblem(problem), true);
        }
        catch (Exception e) { ModLog.WarnOnce("Hangar.SurfaceUnit", e); }
    }

    private static Sprite Icon(UnitDefinition type) => type.mapIcon != null ? type.mapIcon : type.friendlyIcon;

    // The game keeps a ship's speed in metres a second and a vehicle's in kilometres an hour.
    private static string Speed(UnitDefinition type)
    {
        if (type is ShipDefinition ship) return ship.shipInfo != null ? UnitConverter.SpeedReading(ship.shipInfo.topSpeed) : "";
        return type.unitPrefab != null && type.unitPrefab.TryGetComponent(out GroundVehicle vehicle)
            ? UnitConverter.SpeedReadingGround(vehicle.GetTopSpeed() / 3.6f) : "";
    }
}
