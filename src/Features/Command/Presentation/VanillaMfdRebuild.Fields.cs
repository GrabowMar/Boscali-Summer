using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Command.Domain;
using BoscaliSummer.Features.Command.Runtime;

namespace BoscaliSummer.Features.Command.Presentation;

/// <summary>
/// The part of the stock page rebuild that holds the Map page's Airfields tab: runways, pads and free hangars per base,
/// open its hangar, or pin it as return field for Quick Map.
/// </summary>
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
            fieldHeader = page.Section(AvIcon.Runway, MfdStrings.Chrome.FlightLine, MfdStrings.Chrome.FriendlyAirfields);
            fieldTabs = page.Add(AvSegmented.Strip(page.Content,
                new[] { MfdStrings.Chrome.FilterAll, MfdStrings.Chrome.FilterReady, MfdStrings.Chrome.FilterRunway, MfdStrings.Chrome.FilterPad, MfdStrings.Chrome.FilterDeck },
                () => (int)fieldFilter, SelectFieldFilter));
            fieldTable = page.Add(new AvTable<FieldRow>(page.Content, page.Ticker, 7, new[]
            {
                new AvColumn<FieldRow>(MfdStrings.Chrome.ColGrid, r => r.Grid, fixedWidth: 54f),
                new AvColumn<FieldRow>(MfdStrings.Chrome.ColAirfield, r => r.Name),
                new AvColumn<FieldRow>(MfdStrings.Chrome.ColSurface, r => r.Facility, fixedWidth: 86f),
                new AvColumn<FieldRow>(MfdStrings.Chrome.ColHangar, r => FieldDirectory.Label(r.Use), fixedWidth: 112f,
                    align: TextAlignmentOptions.MidlineRight, state: r => r.Ink),
            }));
            fieldTable.RowClicked += PickField;
            string[] filterTips = { MfdStrings.Tips.FieldAll, MfdStrings.Tips.FieldReady, MfdStrings.Tips.FieldRunway, MfdStrings.Tips.FieldPad, MfdStrings.Tips.FieldDeck };
            for (int i = 0; i < filterTips.Length; i++) AvTip.Set(fieldTabs.Options[i].Rect, filterTips[i]);
            AvTip.Set(fieldTable.Rect, MfdStrings.Tips.FieldRow);
            fieldDetail = page.Add(new AvNote(page.Content, AvTextRole.Prose) { CollapseEmpty = true });
            AvButtons buttons = page.Buttons(
                new AvControl.Spec(MfdStrings.Chrome.BtnLocate, () => FocusField(true), AvButtonStyle.Default, AvIcon.Focus2),
                new AvControl.Spec(MfdStrings.Chrome.BtnSetReturnField, PinReturn, AvButtonStyle.Toggle, AvIcon.Flag),
                new AvControl.Spec(MfdStrings.Chrome.BtnOpenHangar, EnterField, AvButtonStyle.Primary, AvIcon.Plane));
            fieldFocus = buttons.Controls[0];
            fieldPin = buttons.Controls[1];
            fieldEnter = buttons.Controls[2];
            AvTip.Set(fieldFocus.Rect, MfdStrings.Tips.FieldLocate);
            AvTip.Set(fieldEnter.Rect, MfdStrings.Tips.FieldHangar);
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
                        row = new FieldRow { Base = field, Name = MfdAirbaseFormatter.Format(field) };
                        fieldCache.Add(field, row);
                    }
                    row.Runways = field.runways?.Length ?? 0;
                    row.Pads = field.verticalLandingPoints?.Length ?? 0;
                    row.Facility = field.AttachedAirbase ? MfdStrings.Chrome.FacilityDeck : row.Runways > 0
                        ? (row.Pads > 0 ? MfdStrings.Chrome.FacilityRwyPad : MfdStrings.Chrome.FacilityRunway)
                        : row.Pads > 0 ? MfdStrings.Chrome.FacilityPads : MfdStrings.Chrome.FacilityStrip;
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
            fieldHeader.SetCaption(MfdStrings.Chrome.FieldsSummary(ready, fieldCache.Count));
            fieldTable.EmptyText = fieldCache.Count == 0 ? MfdStrings.Chrome.WaitingFriendlyAirfields : MfdStrings.Chrome.NoAirfieldMatches;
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

        // Why OPEN HANGAR is greyed out, when the page does not already show it.
        private static string EnterTip(DynamicMap map, FieldRow row) =>
            row != null && AirfieldLook.Usable(row.Use) && !AirfieldState.Picking(map) ? MfdStrings.Chrome.NotWhileFlying : MfdStrings.Tips.FieldHangar;

        private void ShowField(DynamicMap map, FieldRow row)
        {
            MapHoldKey quick = MapHoldKey.Live;
            Airbase pinned = quick != null && map != null ? quick.ReturnField(map.HQ) : null;
            bool chosen = row != null && row.Base == pinned;
            fieldPin.Interactable = quick != null && row != null && !row.Base.disabled && (chosen || quick.ActiveOverlays);
            fieldPin.Latched = chosen;
            fieldPin.Label = chosen ? MfdStrings.Chrome.BtnClearReturnField : MfdStrings.Chrome.BtnSetReturnField;
            AvTip.Set(fieldPin.Rect, chosen ? MfdStrings.Chrome.TipUseNearestField :
                quick != null && !quick.ActiveOverlays ? MfdStrings.Chrome.TipEnableQuickMapOverlays :
                MfdStrings.Chrome.TipPinReturnField);
            fieldFocus.Interactable = row != null && !MapPicker.IsBusy;
            fieldEnter.Interactable = row != null && MayEnter(map, row.Use);
            AvTip.Set(fieldEnter.Rect, EnterTip(map, row));
            if (row == null)
            {
                fieldDetail.Set("", AvState.Inert);
                fieldHint = pinned != null && fieldCache.TryGetValue(pinned, out FieldRow pin)
                    ? MfdStrings.Chrome.QuickMapRtb(pin.Name) : "";
                return;
            }
            string fix = row.Grid;
            if (GameManager.GetLocalAircraft(out Aircraft aircraft) && aircraft != null && !aircraft.disabled)
            {
                Vector3 to = row.Base.center.position - aircraft.transform.position;
                bool imperial = PlayerSettings.unitSystem == PlayerSettings.UnitSystem.Imperial;
                fix += "  \u00b7  " + QuickMapMath.BearingDeg(to.x, to.z).ToString("000") + "\u00b0  " +
                    QuickMapMath.FormatRange(new Vector2(to.x, to.z).magnitude, imperial);
            }
            fieldDetail.Set(MfdStrings.Chrome.FieldSummaryDetail(row.Name, fix) + (AirfieldLook.Usable(row.Use)
                ? MfdStrings.Chrome.FieldFacilitiesDetail(row.Runways, row.Pads, row.Vacant, row.Open)
                : ""), row.Ink);
            fieldHint = chosen ? MfdStrings.Chrome.PinnedOnQuickMap : "";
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
