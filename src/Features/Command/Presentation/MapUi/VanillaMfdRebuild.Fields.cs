using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Command.Domain;
using BoscaliSummer.Features.Command.Runtime;

namespace BoscaliSummer.Features.Command.Presentation.MapUi;

internal static partial class VanillaMfdRebuild
{
    private sealed partial class MapPresenter
    {
        private sealed class FieldRow
        {
            public Airbase Base;
            public string Name, Grid, Facility;
            public int Runways, Pads, Open, Vacant;
            public AirfieldUse Use;

            public AvState Ink => Use switch
            {
                AirfieldUse.Open => AvState.Ready,
                AirfieldUse.Busy => AvState.Caution,
                AirfieldUse.OutOfAction => AvState.Danger,
                _ => AvState.Inert
            };
        }

        private readonly List<FieldRow> fieldRows = new();
        private readonly Dictionary<Airbase, FieldRow> fieldCache = new();
        private readonly List<Airbase> expiredFields = new();
        private AvSegmented fieldTabs;
        private AvTable<FieldRow> fieldTable;
        private AvNote fieldDetail;
        private AvSection fieldHeader;
        private AvControl fieldFocus, fieldPin, fieldEnter;
        private FieldFilter fieldFilter;
        private Airbase selectedField;
        private float nextFieldRefresh;
        private string fieldHint = "";

        private void BuildFields(AvFlow page)
        {
            fieldHeader = page.Section(AvIcon.Runway, "FLIGHT LINE", "FRIENDLY FIELDS");
            fieldTabs = page.Add(AvSegmented.Strip(page.Content,
                new[] { "ALL", "READY", "RUNWAY", "PAD", "DECK" }, () => (int)fieldFilter, SelectFieldFilter));
            fieldTable = page.Add(new AvTable<FieldRow>(page.Content, page.Ticker, 7, new[]
            {
                new AvColumn<FieldRow>("GRID", r => r.Grid, fixedWidth: 48f),
                new AvColumn<FieldRow>("AIRFIELD", r => r.Name),
                new AvColumn<FieldRow>("SURFACE", r => r.Facility, fixedWidth: 72f),
                new AvColumn<FieldRow>("HANGAR", r => FieldDirectory.Label(r.Use), fixedWidth: 98f,
                    align: TextAlignmentOptions.MidlineRight, state: r => r.Ink),
            }));
            fieldTable.RowClicked += PickField;
            AvTip.Set(fieldTable.Rect, "Select an airfield to ring it on the map. Ready means a hangar is free.");
            fieldDetail = page.Add(new AvNote(page.Content, AvTextRole.Prose) { CollapseEmpty = true });
            AvButtons buttons = page.Buttons(
                new AvControl.Spec("LOCATE", () => FocusField(true), AvButtonStyle.Default, AvIcon.Focus2),
                new AvControl.Spec("SET RETURN FIELD", PinReturn, AvButtonStyle.Toggle, AvIcon.Flag),
                new AvControl.Spec("OPEN HANGAR", EnterField, AvButtonStyle.Primary, AvIcon.Plane));
            fieldFocus = buttons.Controls[0];
            fieldPin = buttons.Controls[1];
            fieldEnter = buttons.Controls[2];
            AvTip.Set(fieldFocus.Rect, "Center the map on the selected airfield.");
            fieldFocus.Interactable = fieldPin.Interactable = fieldEnter.Interactable = false;
        }

        private void SelectFieldFilter(int index)
        {
            fieldFilter = (FieldFilter)index;
            fieldTabs.Refresh();
            nextFieldRefresh = 0f;
            RequestRefresh();
            fieldTable.Reveal(Math.Max(0, fieldTable.SelectedIndex));
        }

        private static bool Published(DynamicMap map, Airbase field, out AirbaseMapIcon icon)
        {
            icon = null;
            return map != null && map.HQ != null && field != null && field.CurrentHQ == map.HQ &&
                field.center != null && map.airbaseIconLookup != null &&
                map.airbaseIconLookup.TryGetValue(field, out icon) && icon != null && icon.airbase == field;
        }

        private static void CountBays(Airbase field, out int open, out int vacant)
        {
            open = vacant = 0;
            if (field.hangars != null)
                foreach (Hangar bay in field.hangars)
                {
                    if (bay == null || bay.Disabled) continue;
                    open++;
                    if (bay.Available) vacant++;
                }
        }

        private void RefreshFields(DynamicMap map)
        {
            MapAirfields.List(selectedField);
            // A bay can open while the pointer is down. Keep the row under that
            // pointer stable until release, even if its status would reorder it.
            if (Time.unscaledTime < nextFieldRefresh || (nextFieldRefresh > 0f && Input.GetMouseButton(0))) return;
            nextFieldRefresh = Time.unscaledTime + 0.5f;
            fieldRows.Clear();
            expiredFields.Clear();
            foreach (Airbase field in fieldCache.Keys)
                if (!Published(map, field, out _)) expiredFields.Add(field);
            foreach (Airbase field in expiredFields) fieldCache.Remove(field);

            int ready = 0;
            if (map != null && map.airbaseIconLookup != null)
                foreach (Airbase field in map.airbaseIconLookup.Keys)
                {
                    if (!Published(map, field, out _)) continue;
                    if (!fieldCache.TryGetValue(field, out FieldRow row))
                    {
                        row = new FieldRow { Base = field, Name = MfdAirbaseFormatter.Format(field).ToUpperInvariant() };
                        fieldCache.Add(field, row);
                    }
                    row.Runways = field.runways?.Length ?? 0;
                    row.Pads = field.verticalLandingPoints?.Length ?? 0;
                    row.Facility = field.AttachedAirbase ? "DECK" : row.Runways > 0
                        ? (row.Pads > 0 ? "RWY+PAD" : "RUNWAY") : row.Pads > 0 ? "PADS" : "STRIP";
                    CountBays(field, out row.Open, out row.Vacant);
                    row.Use = AirfieldState.Use(field, map.HQ);
                    if (row.Use == AirfieldUse.Open) ready++;
                    if (!FieldDirectory.Matches(fieldFilter, row.Use, row.Runways, row.Pads, field.AttachedAirbase)) continue;
                    row.Grid = GlassKit.FormatGridCell(map, field.center.GlobalPosition());
                    fieldRows.Add(row);
                }

            fieldRows.Sort(CompareFields);
            int selected = -1;
            for (int i = 0; i < fieldRows.Count; i++)
                if (fieldRows[i].Base == selectedField) { selected = i; break; }
            if (selected < 0) selectedField = null;
            fieldHeader.SetCaption(ready + " READY  ·  " + fieldCache.Count + " FIELDS");
            fieldTable.EmptyText = fieldCache.Count == 0 ? "Waiting for friendly airfields" : "No airfield matches. Select ALL to see every one.";
            fieldTable.SetItems(fieldRows);
            fieldTable.SelectedIndex = selected;
            ShowField(map, selected < 0 ? null : fieldRows[selected]);
        }

        private static int CompareFields(FieldRow a, FieldRow b)
        {
            int status = a.Use.CompareTo(b.Use);
            if (status != 0) return status;
            int byName = StringComparer.Ordinal.Compare(a.Name, b.Name);
            return byName != 0 ? byName : a.Base.GetInstanceID().CompareTo(b.Base.GetInstanceID());
        }

        private void PickField(int index, FieldRow row)
        {
            selectedField = row.Base;
            MapAirfields.List(selectedField);
            FocusField(false);
            nextFieldRefresh = 0f;
            RequestRefresh();
        }

        private void FocusField(bool zoom)
        {
            DynamicMap map = SceneSingleton<DynamicMap>.i;
            if (!Published(map, selectedField, out _) || MapPicker.IsBusy) return;
            GlobalPosition p = selectedField.center.GlobalPosition();
            MapFocus.To(p.x, p.z, zoom);
        }

        private static bool MayEnter(DynamicMap map, AirfieldUse use) =>
            DynamicMap.mapMaximized && !GameplayUI.GameIsPaused && map != null &&
            SceneSingleton<GameplayUI>.i != null && SceneSingleton<CombatHUD>.i is CombatHUD hud && hud != null &&
            (hud.aircraft == null || hud.aircraft.disabled) &&
            FieldDirectory.CanEnter(use, map.ShouldShowAirbase(), MapPicker.IsBusy || GameManager.gameResolution != GameResolution.Ongoing);

        // Why OPEN HANGAR is greyed out, in the order a player can do something about it.
        private static string EnterTip(DynamicMap map, FieldRow row)
        {
            if (row == null) return "Select an airfield first.";
            if (!AirfieldLook.Usable(row.Use)) return "You cannot start here: " + AirfieldLook.Why(row.Use) + ".";
            if (map == null || !map.ShouldShowAirbase()) return "You are flying. Pick a new airfield after you land or eject.";
            return "Choose an aircraft at this airfield.";
        }

        private void ShowField(DynamicMap map, FieldRow row)
        {
            MapHoldKey quick = MapHoldKey.Live;
            Airbase pinned = quick != null && map != null ? quick.ReturnField(map.HQ) : null;
            bool chosen = row != null && row.Base == pinned;
            fieldPin.Interactable = quick != null && row != null && !row.Base.disabled && (chosen || quick.ActiveOverlays);
            fieldPin.Latched = chosen;
            fieldPin.Label = chosen ? "CLEAR RETURN FIELD" : "SET RETURN FIELD";
            AvTip.Set(fieldPin.Rect, chosen ? "Use the nearest field again." :
                quick != null && !quick.ActiveOverlays ? "Enable Quick Map overlays to pin a return field." :
                "Keep this return field on Quick Map instead of the nearest one.");
            fieldFocus.Interactable = row != null && !MapPicker.IsBusy;
            fieldEnter.Interactable = row != null && MayEnter(map, row.Use);
            AvTip.Set(fieldEnter.Rect, EnterTip(map, row));
            if (row == null)
            {
                fieldDetail.Set("", AvState.Inert);
                fieldHint = pinned != null && fieldCache.TryGetValue(pinned, out FieldRow pin)
                    ? "QUICK MAP  ·  RTB " + pin.Name : "";
                return;
            }
            string fix = row.Grid;
            if (GameManager.GetLocalAircraft(out Aircraft aircraft) && aircraft != null && !aircraft.disabled)
            {
                Vector3 to = row.Base.center.position - aircraft.transform.position;
                bool imperial = PlayerSettings.unitSystem == PlayerSettings.UnitSystem.Imperial;
                fix += "  ·  " + QuickMapMath.BearingDeg(to.x, to.z).ToString("000") + "°  " +
                    QuickMapMath.FormatRange(new Vector2(to.x, to.z).magnitude, imperial);
            }
            fieldDetail.Set(row.Name + "  ·  " + fix + "\n" + (AirfieldLook.Usable(row.Use)
                ? row.Runways + (row.Runways == 1 ? " RUNWAY  ·  " : " RUNWAYS  ·  ") + row.Pads + (row.Pads == 1 ? " PAD  ·  " : " PADS  ·  ") +
                    row.Vacant + " OF " + row.Open + " HANGARS FREE"
                : "You cannot start here: " + AirfieldLook.Why(row.Use) + "."), row.Ink);
            fieldHint = chosen ? "Pinned on Quick Map" : row.Use == AirfieldUse.Busy
                ? "All hangars are busy: you wait in line for one." : "";
        }

        private void PinReturn()
        {
            DynamicMap map = SceneSingleton<DynamicMap>.i;
            MapHoldKey quick = MapHoldKey.Live;
            if (quick == null || !Published(map, selectedField, out _) || selectedField.disabled) return;
            quick.PinReturnField(quick.ReturnField(map.HQ) == selectedField ? null : selectedField);
            nextFieldRefresh = 0f;
            RequestRefresh();
        }

        private void EnterField()
        {
            DynamicMap map = SceneSingleton<DynamicMap>.i;
            if (Published(map, selectedField, out AirbaseMapIcon icon) &&
                MayEnter(map, AirfieldState.Use(selectedField, map.HQ)))
            {
                // The native icon chooses a field. Its separate aircraft button opens
                // the inventory. Never open a previous selection after a refused click.
                GameplayUI ui = SceneSingleton<GameplayUI>.i;
                icon.ClickIcon(MapIcon.ClickSource.Mouse);
                if (ui != null && ui.homeAirbase == selectedField && ui.selectAircraftButton != null &&
                    ui.selectAircraftButton.gameObject.activeSelf && ui.selectAircraftButton.IsInteractable())
                    ui.SelectAircraft();
                return;
            }
            nextFieldRefresh = 0f;
            RequestRefresh();
        }
    }
}
