using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Command.Domain;
using BoscaliSummer.Features.Command.Runtime;

namespace BoscaliSummer.Features.Command.Presentation;

/// <summary>
/// The part of the stock page rebuild that holds the Targets (TGT) page: contact filters, range and sort, held targets,
/// stored target groups, and saving or renaming filter presets.
/// </summary>
internal static partial class VanillaMfdRebuild
{
    private sealed class TargetPresenter : Presenter
    {
        private enum EditMode { None, SaveAs, Rename }
        private enum SortMode { Dist = 0, Type = 1, Side = 2, Name = 3 }

        private static readonly string[] SortLabels = { MfdStrings.Chrome.TgtSortDist, MfdStrings.Chrome.TgtSortType, MfdStrings.Chrome.TgtSortSide, MfdStrings.Chrome.TgtSortName };
        private static readonly int[] RangeSteps = { 0, 10, 25, 50, 100 };
        private static readonly string[] UnitFallback = { "AIRCRAFT", "MISSILES", "GROUND", "BUILDINGS", "SHIPS" };

        private readonly TargetListSelector selector;
        private readonly List<Unit> selectedUnits = new List<Unit>();
        private readonly List<TargetPresetSnapshot> catalog = new List<TargetPresetSnapshot>();
        private readonly List<TargetCandidate> candidates = new List<TargetCandidate>(128);
        private readonly List<Unit>[] targetGroups = { new List<Unit>(16), new List<Unit>(16), new List<Unit>(16) };

        private ProfileKeyHeaderPart headerKeyBar;
        private FilterStripPart originTypeStrip, vehicleStrip;
        private ReachSortStripPart reachSortStrip;
        private TargetsScrollPart scrollList;
        private PresetsStripPart presetsStrip;
        private PresetEditor editorPart;
        private AvControl weaponReach, sortButton, laserButton, resetFilters;
        private AvControl[] rangeChoice;

        private SortMode sortMode = SortMode.Dist;
        private float nextCandidateScan, echoUntil, confirmDeleteUntil;
        private int catalogVersion = -1, catalogStamp = -1, activeStamp = -1;
        private bool storeExpanded;
        private ulong renderedHeldSig, renderedCandSig;
        private int renderedFilterSig;
        private bool hasRenderedHeld, hasRenderedCand, hasRenderedFilter;
        private string activePreset = MfdTargetPresets.Names[0], selectedPreset = "";
        private string echo, confirmDelete, activeCached = TargetPresetLibrary.CustomProfile;
        private EditMode editorMode = EditMode.None;
        private bool cachedPresetHud;

        public TargetPresenter(MFDScreen screen, TargetListSelector selector) : base(screen, VanillaMfdPanelId.Tgt)
        {
            this.selector = selector;
        }

        protected override (AvIcon Icon, string Label)[] TabItems => Array.Empty<(AvIcon, string)>();

        protected override void BuildContent()
        {
            headerKeyBar = new ProfileKeyHeaderPart(Console.Root, CurrentQuickSlot, ApplyQuickSlot);
            Console.HeaderRight(headerKeyBar, 224f);

            AvFlow page = CreatePage();

            originTypeStrip = page.Add(new FilterStripPart(page.Content,
                () => Ready ? selector.toggleFactionItems : null,
                () => Ready ? selector.toggleUnitTypesItems : null,
                (list, i, only) => Switch(list, i, only),
                ToggleLaser, ResetAllFilters));
            laserButton = originTypeStrip.LaserButton;
            resetFilters = originTypeStrip.ResetButton;

            vehicleStrip = page.Add(new FilterStripPart(page.Content,
                null,
                () => Ready ? selector.toggleVehicleTypesItems : null,
                (list, i, only) => Switch(list, i, only),
                null, null, isVehicleBar: true));

            reachSortStrip = page.Add(new ReachSortStripPart(page.Content, SetRange, ToggleWeaponReach, CycleSort));
            rangeChoice = reachSortStrip.RangeButtons;
            weaponReach = reachSortStrip.ReachButton;
            sortButton = reachSortStrip.SortButton;

            scrollList = page.Add(new TargetsScrollPart(page.Content,
                ToggleCandidate, DropHeld,
                () => { if (Ready) { selector.DeselectAll(); RequestRefresh(); } },
                RecallGroup, StoreGroup, ToggleStoreRow), 1f);

            presetsStrip = page.Add(new PresetsStripPart(page.Content,
                i => { if (i == 0) ToggleFollowHud(); else ApplyCatalog(i - 1); },
                BeginSaveAs, UpdateSelected, BeginRename, PressDelete, PressSlot));

            editorPart = page.Add(new PresetEditor(page, CommitEdit, CancelEdit));
        }

        public override void OnParked()
        {
            CloseEditor();
            confirmDelete = null;
            AvInput.Deselect();
        }

        private int CurrentQuickSlot()
        {
            if (string.IsNullOrEmpty(activePreset)) return -1;
            for (int i = 0; i < TargetPresetLibrary.SlotCount; i++)
                if (TargetPresetRuntime.QuickSlotName(i) == activePreset) return i;
            return -1;
        }

        private void ApplyQuickSlot(int slot)
        {
            if (!Ready) return;
            string name = TargetPresetRuntime.QuickSlotName(slot);
            if (string.IsNullOrEmpty(name))
            {
                Echo(MfdStrings.Targets.KeyIsUnassignedAssignOnFilterTab(slot + 1));
                RequestRefresh();
                return;
            }
            EnsureCatalog();
            int index = TargetPresetRuntime.IndexOfCatalogName(name);
            if (index >= 0 && index < catalog.Count) ApplyCatalog(index);
            else Echo(MfdStrings.Targets.SavedProfileMissing(name));
        }

        protected override void RefreshContent()
        {
            if (!Ready)
            {
                headerKeyBar.SetProfile("—");
                SetFilterInput(false);
                hasRenderedHeld = hasRenderedCand = hasRenderedFilter = false;
                return;
            }

            if (confirmDelete != null && Time.unscaledTime > confirmDeleteUntil)
            {
                confirmDelete = null;
                Echo(MfdStrings.Targets.DeleteCancelled);
            }

            activePreset = CachedActive();
            EnsureCatalog();
            TrackSelectedPreset();
            SetFilterInput(true);
            headerKeyBar.SetProfile(activePreset);

            RefreshHeld();
            RefreshContacts();
            RefreshFilterAndPresets();
        }

        protected override string AmbientStatus()
        {
            if (!string.IsNullOrEmpty(echo) && Time.unscaledTime < echoUntil) return echo;
            return Ready ? "" : MfdStrings.Targets.WaitingForTheTargetFilters;
        }

        private void Echo(string text)
        {
            echo = text;
            echoUntil = Time.unscaledTime + 2.4f;
        }

        private struct TargetCandidate
        {
            public Unit Unit;
            public float DistanceKm;
            public int BearingDeg;
            public string Side;
            public string Name;
            public string ClassKey;
            public int SideOrder;
        }

        private void ToggleStoreRow()
        {
            storeExpanded = !storeExpanded;
            scrollList.SetStoreExpanded(storeExpanded);
            Console.Page(0)?.RequestRelayout();
        }

        private void SetRange(int step)
        {
            var settings = TargetPresetRuntime.Settings;
            if (settings == null) return;
            settings.TargetRangeKm.Value = RangeSteps[step];
            nextCandidateScan = 0f;
            RequestRefresh();
        }

        private void ToggleWeaponReach()
        {
            var settings = TargetPresetRuntime.Settings;
            if (settings == null) return;
            settings.TargetWeaponOnly.Value = !settings.TargetWeaponOnly.Value;
            nextCandidateScan = 0f;
            RequestRefresh();
        }

        private void CycleSort()
        {
            sortMode = (SortMode)(((int)sortMode + 1) % SortLabels.Length);
            reachSortStrip.SetSortLabel(SortLabels[(int)sortMode]);
            nextCandidateScan = 0f;
            SortCandidates();
            hasRenderedCand = false;
            RequestRefresh();
        }

        private void ToggleLaser()
        {
            if (!Ready) return;
            CancelDeleteConfirm();
            selector.toggleLaser.Toggle();
            selector.NeedUpdateIcons();
            nextCandidateScan = 0f;
            RequestRefresh();
        }

        private void ResetAllFilters()
        {
            if (!Ready) return;
            CancelDeleteConfirm();
            selector.ResetFilters();
            selector.NeedUpdateIcons();
            Echo(MfdStrings.Targets.FilterReset);
            nextCandidateScan = 0f;
            RequestRefresh();
        }

        private void RefreshHeld()
        {
            selectedUnits.Clear();
            DynamicMap map = SceneSingleton<DynamicMap>.i;
            if (map != null && map.selectedIcons != null)
            {
                for (int i = 0; i < map.selectedIcons.Count; i++)
                {
                    UnitMapIcon icon = map.selectedIcons[i] as UnitMapIcon;
                    if (icon != null && icon.unit != null) selectedUnits.Add(icon.unit);
                }
            }

            for (int i = 0; i < targetGroups.Length; i++)
            {
                List<Unit> group = targetGroups[i];
                for (int j = group.Count - 1; j >= 0; j--)
                    if (group[j] == null || group[j].disabled) group.RemoveAt(j);
            }

            ulong heldSig = ComputeHeldSig();
            if (!hasRenderedHeld || heldSig != renderedHeldSig)
            {
                renderedHeldSig = heldSig;
                hasRenderedHeld = true;
                scrollList.BindHeld(selectedUnits, targetGroups, map);
            }
        }

        private void RefreshContacts()
        {
            var settings = TargetPresetRuntime.Settings;
            if (settings == null) return;
            int step = Mathf.Max(0, Array.IndexOf(RangeSteps, settings.TargetRangeKm.Value));
            for (int i = 0; i < rangeChoice.Length; i++) rangeChoice[i].Latched = i == step;
            weaponReach.Latched = settings.TargetWeaponOnly.Value;
            reachSortStrip.SetSortLabel(SortLabels[(int)sortMode]);

            CombatHUD hud = SceneSingleton<CombatHUD>.i;
            bool flying = hud != null && hud.aircraft != null && !hud.aircraft.disabled;
            scrollList.SetEmptyState(flying);
            if (Time.unscaledTime >= nextCandidateScan)
            {
                ScanCandidates();
                nextCandidateScan = Time.unscaledTime + 0.5f;
            }
            ulong candSig = ComputeCandSig(flying);
            if (!hasRenderedCand || candSig != renderedCandSig)
            {
                renderedCandSig = candSig;
                hasRenderedCand = true;
                scrollList.BindContacts(candidates, selectedUnits);
            }
        }

        private static ulong Mix(ulong hash, ulong value) => (hash ^ value) * 1099511628211UL;

        private ulong ComputeHeldSig()
        {
            ulong hash = Mix(14695981039346656037UL, (ulong)selectedUnits.Count);
            for (int g = 0; g < targetGroups.Length; g++)
                hash = Mix(hash, (ulong)targetGroups[g].Count);
            DynamicMap map = SceneSingleton<DynamicMap>.i;
            CombatHUD hud = SceneSingleton<CombatHUD>.i;
            bool canRange = map != null && map.HQ != null && hud != null && hud.aircraft != null;
            GlobalPosition own = canRange ? hud.aircraft.GlobalPosition() : default;
            for (int i = 0; i < selectedUnits.Count; i++)
            {
                Unit u = selectedUnits[i];
                if (u == null) { hash = Mix(hash, 0UL); continue; }
                hash = Mix(hash, (ulong)(uint)u.GetInstanceID());
                hash = Mix(hash, u.disabled ? 1UL : 0UL);
                hash = Mix(hash, (ulong)(uint)DynamicMap.GetFactionMode(u.NetworkHQ, true));
                if (canRange && map.HQ.TryGetKnownPosition(u, out GlobalPosition at))
                {
                    float km = FastMath.Distance(own, at) / 1000f;
                    int tenths = float.IsFinite(km) ? Mathf.RoundToInt(km * 10f) : -1;
                    hash = Mix(hash, (ulong)(uint)tenths);
                }
                else
                {
                    hash = Mix(hash, 0xFFFFFFFFUL);
                }
            }
            return hash;
        }

        private ulong ComputeCandSig(bool flying)
        {
            ulong hash = Mix(14695981039346656037UL, flying ? 1UL : 0UL);
            hash = Mix(hash, (ulong)sortMode);
            hash = Mix(hash, (ulong)candidates.Count);
            for (int i = 0; i < candidates.Count; i++)
            {
                TargetCandidate c = candidates[i];
                Unit u = c.Unit;
                hash = Mix(hash, u != null ? (ulong)(uint)u.GetInstanceID() : 0UL);
                hash = Mix(hash, u != null && u.disabled ? 1UL : 0UL);
                hash = Mix(hash, u != null && selectedUnits.Contains(u) ? 1UL : 0UL);
                hash = Mix(hash, (ulong)(uint)Mathf.RoundToInt(c.DistanceKm * 10f));
                hash = Mix(hash, (ulong)(uint)c.BearingDeg);
                hash = Mix(hash, (ulong)(uint)(c.Side != null ? StringComparer.Ordinal.GetHashCode(c.Side) : 0));
            }
            return hash;
        }

        private static string SideWord(Unit unit) => DynamicMap.GetFactionMode(unit.NetworkHQ, true) switch
        {
            FactionMode.Friendly => MfdStrings.Targets.Friendly,
            FactionMode.Enemy => MfdStrings.Targets.Hostile,
            _ => MfdStrings.Targets.Unknown,
        };

        private static int SideOrderValue(Unit unit) => DynamicMap.GetFactionMode(unit.NetworkHQ, true) switch
        {
            FactionMode.Enemy => 0,
            FactionMode.Friendly => 2,
            _ => 1,
        };

        private static App6Kind UnitApp6Kind(Unit unit)
        {
            if (unit == null) return App6Kind.Unknown;
            return DynamicMap.GetFactionMode(unit.NetworkHQ, true) switch
            {
                FactionMode.Friendly => App6Kind.Friendly,
                FactionMode.Enemy => App6Kind.Hostile,
                _ => App6Kind.Unknown,
            };
        }

        private static string ClassTag(Unit unit)
        {
            if (unit == null || unit.definition == null) return MfdStrings.Targets.Unit;
            return unit.definition switch
            {
                AircraftDefinition => MfdStrings.Targets.AirClass,
                MissileDefinition => MfdStrings.Targets.MissileClass,
                VehicleDefinition => MfdStrings.Targets.GroundClass,
                BuildingDefinition => MfdStrings.Targets.BuildingClass,
                ShipDefinition => MfdStrings.Targets.ShipClass,
                _ => MfdStrings.Targets.Unit,
            };
        }

        private static AvIcon UnitClassIcon(Unit unit)
        {
            if (unit == null || unit.definition == null) return AvIcon.Target;
            if (unit is Ship) return AvIcon.Ship;
            if (unit is Aircraft ac)
                return BoscaliSummer.Core.Ai.Flight.Game.ProfileReader.ClassOf(ac) == BoscaliSummer.Core.Ai.Flight.Control.AirframeClass.Rotary
                    ? AvIcon.Helicopter
                    : AvIcon.Plane;
            if (unit is Missile) return AvIcon.Rocket;
            if (unit.definition is VehicleDefinition veh)
            {
                switch (veh.vehicleType)
                {
                    case VehicleType.IR_SAM:
                    case VehicleType.R_SAM:
                    case VehicleType.AAA:
                        return AvIcon.Sam;
                    case VehicleType.RDR:
                        return AvIcon.RadarDish;
                    case VehicleType.TRUCK:
                    case VehicleType.UGV:
                        return AvIcon.Truck;
                    default:
                        return AvIcon.Tank;
                }
            }
            if (unit.definition is BuildingDefinition)
            {
                if (unit.radar is Radar && unit.definition.typeIdentity.radar > 0f)
                    return AvIcon.RadarDish;
                return AvIcon.BuildingBank;
            }
            return AvIcon.Target;
        }

        private void ScanCandidates()
        {
            candidates.Clear();
            DynamicMap map = SceneSingleton<DynamicMap>.i;
            CombatHUD hud = SceneSingleton<CombatHUD>.i;
            var settings = TargetPresetRuntime.Settings;
            if (map == null || map.HQ == null || map.mapIcons == null || hud == null ||
                hud.aircraft == null || hud.aircraft.disabled || settings == null) return;
            WeaponStation station = hud.GetWeaponStation();
            for (int i = 0; i < map.mapIcons.Count; i++)
            {
                UnitMapIcon icon = map.mapIcons[i] as UnitMapIcon;
                Unit unit = icon == null ? null : icon.unit;
                if (unit == null || unit == hud.aircraft || unit.definition == null ||
                    !icon.gameObject.activeInHierarchy || selector.CheckExclusions(unit)) continue;
                if (!map.HQ.TryGetKnownPosition(unit, out GlobalPosition known)) continue;
                GlobalPosition own = hud.aircraft.GlobalPosition();
                float distance = FastMath.Distance(own, known) / 1000f;
                if (!float.IsFinite(distance) ||
                    (settings.TargetRangeKm.Value > 0 && distance > settings.TargetRangeKm.Value)) continue;
                if (settings.TargetWeaponOnly.Value &&
                    (station == null || station.CalcOpportunityThreat(unit.definition, hud.aircraft).opportunity <= 0f))
                    continue;
                Vector3 offset = known - own;
                candidates.Add(new TargetCandidate
                {
                    Unit = unit,
                    DistanceKm = distance,
                    BearingDeg = ((Mathf.RoundToInt(Mathf.Atan2(offset.x, offset.z) * Mathf.Rad2Deg) % 360) + 360) % 360,
                    Side = SideWord(unit),
                    Name = TargetUnitLabel(unit),
                    ClassKey = ClassTag(unit),
                    SideOrder = SideOrderValue(unit),
                });
            }
            SortCandidates();
            if (candidates.Count > 128) candidates.RemoveRange(128, candidates.Count - 128);
        }

        private void SortCandidates()
        {
            candidates.Sort((a, b) =>
            {
                int cmp = sortMode switch
                {
                    SortMode.Type => StringComparer.Ordinal.Compare(a.ClassKey, b.ClassKey),
                    SortMode.Side => a.SideOrder.CompareTo(b.SideOrder),
                    SortMode.Name => StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name),
                    _ => a.DistanceKm.CompareTo(b.DistanceKm),
                };
                if (cmp != 0) return cmp;
                cmp = a.DistanceKm.CompareTo(b.DistanceKm);
                if (cmp != 0) return cmp;
                return StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name);
            });
        }

        private void ToggleCandidate(int index)
        {
            if (!Ready || index < 0 || index >= candidates.Count) return;
            Unit unit = candidates[index].Unit;
            if (unit == null) return;
            if (selectedUnits.Contains(unit))
            {
                selector.ForceDeselect(unit);
                Echo(MfdStrings.Targets.Dropped(TargetUnitLabel(unit)));
                RequestRefresh();
                return;
            }
            CombatHUD hud = SceneSingleton<CombatHUD>.i;
            DynamicMap map = SceneSingleton<DynamicMap>.i;
            if (hud == null || hud.aircraft == null || hud.aircraft.disabled || map == null || map.HQ == null ||
                !map.HQ.TryGetKnownPosition(unit, out _) || selector.CheckExclusions(unit)) return;
            hud.SelectUnit(unit);
            map.HighlightIcon(unit);
            Echo(hud.GetTargetList().Contains(unit)
                ? MfdStrings.Targets.Added(TargetUnitLabel(unit))
                : MfdStrings.Targets.ContactNotAvailableToTheTargetList);
            RequestRefresh();
        }

        private void DropHeld(int index)
        {
            if (!Ready || index < 0 || index >= selectedUnits.Count) return;
            Unit unit = selectedUnits[index];
            if (unit == null) return;
            selector.ForceDeselect(unit);
            Echo(MfdStrings.Targets.Dropped(TargetUnitLabel(unit)));
            RequestRefresh();
        }

        private void StoreGroup(int slot)
        {
            if (slot < 0 || slot >= targetGroups.Length || selectedUnits.Count == 0) return;
            List<Unit> group = targetGroups[slot];
            group.Clear();
            for (int i = 0; i < selectedUnits.Count && group.Count < 32; i++)
                if (selectedUnits[i] != null && !group.Contains(selectedUnits[i])) group.Add(selectedUnits[i]);
            Echo(MfdStrings.Targets.StoredTargetsInGroup(group.Count, slot + 1));
            RequestRefresh();
        }

        private void RecallGroup(int slot)
        {
            if (!Ready || slot < 0 || slot >= targetGroups.Length) return;
            List<Unit> group = targetGroups[slot];
            DynamicMap map = SceneSingleton<DynamicMap>.i;
            CombatHUD hud = SceneSingleton<CombatHUD>.i;
            if (group.Count == 0 || map == null || map.HQ == null || hud == null || hud.aircraft == null || hud.aircraft.disabled) return;
            var eligible = new List<Unit>(group.Count);
            for (int i = 0; i < group.Count; i++)
            {
                Unit unit = group[i];
                if (unit != null && !unit.disabled && !selector.CheckExclusions(unit) &&
                    map.HQ.TryGetKnownPosition(unit, out _)) eligible.Add(unit);
            }
            if (eligible.Count == 0) { Echo(MfdStrings.Targets.GroupTheFilterAllowsNoneOfIts(slot + 1)); return; }
            selector.DeselectAll();
            for (int i = 0; i < eligible.Count; i++) hud.SelectUnit(eligible[i]);
            int recalled = 0;
            for (int i = 0; i < eligible.Count; i++)
                if (hud.GetTargetList().Contains(eligible[i])) recalled++;
            Echo(MfdStrings.Targets.RecalledTargetsFromGroup(recalled, slot + 1));
            RequestRefresh();
        }

        private void RefreshFilterAndPresets()
        {
            bool hud = cachedPresetHud = selector.toggleFollowHUD.status;
            int filterSig = activeStamp;
            filterSig = filterSig * 31 + catalogVersion;
            filterSig = filterSig * 31 + catalogStamp;
            filterSig = filterSig * 31 + catalog.Count;
            filterSig = filterSig * 31 + (activePreset != null ? StringComparer.Ordinal.GetHashCode(activePreset) : 0);
            filterSig = filterSig * 31 + (selectedPreset != null ? StringComparer.Ordinal.GetHashCode(selectedPreset) : 0);
            if (hasRenderedFilter && filterSig == renderedFilterSig) return;
            renderedFilterSig = filterSig;
            hasRenderedFilter = true;

            originTypeStrip.Sync(selector.toggleLaser.status);
            bool ground = GroundOpen();
            vehicleStrip.SetShown(ground);
            if (ground) vehicleStrip.Sync(false);

            presetsStrip.Sync(catalog, cachedPresetHud, activePreset, selectedPreset,
                SelectedCustom() != null, SavedNote());
        }

        private void ToggleFollowHud()
        {
            if (!Ready) return;
            CancelDeleteConfirm();
            selector.toggleFollowHUD.Toggle();
            selector.NeedUpdateIcons();
            nextCandidateScan = 0f;
            RequestRefresh();
        }

        private bool GroundOpen()
        {
            List<TargetListSelector_ToggleButton> types = selector.toggleUnitTypesItems;
            if (types == null) return true;
            for (int i = 0; i < types.Count; i++)
                if (NativeTargetLabel(types[i]) == "GROUND") return types[i].status;
            return true;
        }

        private static AvIcon FilterGlyph(List<TargetListSelector_ToggleButton> entries, int index, string fallback = "") =>
            CategoryGlyph(entries != null && index >= 0 && index < entries.Count ? NativeTargetLabel(entries[index]) : fallback, AvIcon.Circle);

        private string SavedNote() => MfdStrings.Targets.Saved(TargetPresetRuntime.Library.Count, TargetPresetLibrary.MaxCustomPresets);
        private static string KeyLabel(KeyCode key) => key == KeyCode.None ? MfdStrings.Targets.NoKey : key.ToString().ToUpperInvariant();

        private sealed class PresetEditor : AvPart
        {
            private readonly AvFlow page;
            private readonly TMP_Text label;
            private readonly AvField field;
            private readonly AvControl confirm, cancel;
            private bool visible;

            public PresetEditor(AvFlow flow, Action commit, Action cancelAction)
            {
                page = flow;
                Rect = AvLay.Child(flow.Content, "Editor");
                label = AvText.Make(Rect, "Label", AvTextRole.Micro, "");
                field = new AvField(Rect, MfdStrings.Targets.AZ0914Characters, TargetPresetLibrary.MaxNameLength, _ => commit());
                confirm = AvControl.Make(Rect, new AvControl.Spec(MfdStrings.Targets.Confirm, commit, AvButtonStyle.Primary));
                cancel = AvControl.Make(Rect, new AvControl.Spec(MfdStrings.Targets.Cancel, cancelAction, AvButtonStyle.Toggle));
                AvLay.Show(Rect, false);
            }

            public string Text { get => field.Text; set => field.Text = value; }

            public void Show(string labelText)
            {
                AvText.Set(label, labelText);
                visible = true;
                AvLay.Show(Rect, true);
                page.RequestRelayout();
            }

            public void Hide()
            {
                if (!visible) return;
                visible = false;
                AvInput.Deselect();
                AvLay.Show(Rect, false);
                page.RequestRelayout();
            }

            public override float Measure(float width) => visible ? 18f + AvGridTokens.Row : 0f;

            public override void Place(AvSlot s)
            {
                base.Place(s);
                if (!visible) return;
                AvLay.Place(label, 0f, 0f, s.W, 16f);
                float gap = AvGridTokens.Gap;
                float okW = Mathf.Clamp(confirm.PreferredWidth + 12f, 90f, 124f);
                float cancelW = Mathf.Clamp(cancel.PreferredWidth + 12f, 90f, 124f);
                float fieldW = Mathf.Max(80f, s.W - okW - cancelW - gap * 2f);
                field.Place(new AvSlot(0f, 18f, fieldW, AvGridTokens.Row));
                AvLay.Place(confirm.Rect, fieldW + gap, 18f, okW, AvGridTokens.Row);
                AvLay.Place(cancel.Rect, fieldW + gap * 2f + okW, 18f, cancelW, AvGridTokens.Row);
            }

            public override void Restyle()
            {
                label.color = AvInk.Dim;
                field.Restyle();
                confirm.Restyle();
                cancel.Restyle();
            }
        }

        private void PressSlot(int slot)
        {
            if (!Ready) return;
            CancelDeleteConfirm();
            string key = KeyLabel(TargetPresetRuntime.Key(slot));
            if (selectedPreset.Length > 0 && TargetPresetRuntime.QuickSlotName(slot) == selectedPreset)
            {
                TargetPresetRuntime.ClearQuickSlot(slot);
                Echo(MfdStrings.Targets.KeyFreed(key));
            }
            else if (TargetPresetRuntime.AssignQuickSlot(selectedPreset, slot)) Echo(MfdStrings.Targets.OnKey(selectedPreset, key));
            else Echo(MfdStrings.Targets.ApplyAProfileFirstThenPickIts);
            RequestRefresh();
        }

        private void ApplyCatalog(int index)
        {
            if (!Ready || index < 0 || index >= catalog.Count) return;
            CancelDeleteConfirm();
            TargetPresetSnapshot preset = catalog[index];
            if (preset == null) return;
            TargetPresetRuntime.Apply(selector, preset);
            selectedPreset = preset.Name;
            Echo(MfdStrings.Targets.Applied(preset.Name));
            nextCandidateScan = 0f;
            RequestRefresh();
        }

        private void EnsureCatalog()
        {
            int stamp = selector.toggleFactionItems.Count * 31 +
                        selector.toggleUnitTypesItems.Count * 7 +
                        selector.toggleVehicleTypesItems.Count;
            if (catalogVersion == TargetPresetRuntime.Version && catalogStamp == stamp) return;

            catalog.Clear();
            int count = TargetPresetRuntime.CatalogCount;
            for (int i = 0; i < count; i++) catalog.Add(TargetPresetRuntime.CatalogAt(selector, i));
            catalogVersion = TargetPresetRuntime.Version;
            catalogStamp = stamp;
        }

        private string CachedActive()
        {
            int stamp = TargetPresetRuntime.Version;
            stamp = stamp * 31 + (selector.toggleFollowHUD.status ? 1 : 0);
            stamp = stamp * 31 + (selector.toggleLaser.status ? 1 : 0);
            stamp = HashEntries(stamp, selector.toggleFactionItems);
            stamp = HashEntries(stamp, selector.toggleUnitTypesItems);
            stamp = HashEntries(stamp, selector.toggleVehicleTypesItems);

            if (stamp == activeStamp) return activeCached;
            activeStamp = stamp;
            activeCached = TargetPresetRuntime.ActiveName(selector);
            return activeCached;
        }

        private static int HashEntries(int stamp, List<TargetListSelector_ToggleButton> entries)
        {
            stamp = stamp * 31 + entries.Count;
            for (int i = 0; i < entries.Count; i++)
                stamp = stamp * 31 + (entries[i] == null ? 0 : (entries[i].status ? 1 : 2));
            return stamp;
        }

        private void TrackSelectedPreset()
        {
            if (TargetPresetRuntime.IndexOfCatalogName(activePreset) >= 0 ||
                TargetPresetRuntime.IndexOfCatalogName(selectedPreset) < 0)
                selectedPreset = activePreset ?? "";
        }

        private TargetPresetSnapshot SelectedCustom()
        {
            int index = TargetPresetRuntime.IndexOfCatalogName(selectedPreset);
            return index >= TargetPresetRuntime.BuiltInCount ? TargetPresetRuntime.Library.At(
                index - TargetPresetRuntime.BuiltInCount) : null;
        }

        private void BeginSaveAs()
        {
            if (!Ready) return;
            CancelDeleteConfirm();
            editorPart.Text = TargetPresetRuntime.SuggestName();
            OpenEditor(EditMode.SaveAs, MfdStrings.Targets.SaveTheFilterAs);
        }

        private void BeginRename()
        {
            if (!Ready) return;
            TargetPresetSnapshot preset = SelectedCustom();
            if (preset == null) return;
            CancelDeleteConfirm();
            editorPart.Text = preset.Name;
            OpenEditor(EditMode.Rename, MfdStrings.Targets.RenameFormat(preset.Name));
        }

        private void OpenEditor(EditMode mode, string label)
        {
            editorMode = mode;
            editorPart.Show(label);
            RequestRefresh();
        }

        private void CloseEditor()
        {
            editorMode = EditMode.None;
            editorPart?.Hide();
        }

        private void CancelEdit()
        {
            CloseEditor();
            Echo(MfdStrings.Targets.EditCancelled);
            RequestRefresh();
        }

        private void CommitEdit()
        {
            if (editorMode == EditMode.None) return;
            string name = TargetPresetRules.SanitiseName(editorPart.Text);
            if (name.Length == 0)
            {
                Echo(MfdStrings.Targets.NameRequiredAZ0914);
                RequestRefresh();
                return;
            }

            if (editorMode == EditMode.SaveAs)
            {
                TargetPresetSaveResult result = TargetPresetRuntime.SaveCurrent(selector, name, false);
                if (result == TargetPresetSaveResult.Ok)
                {
                    selectedPreset = name;
                    Echo(MfdStrings.Targets.SavedFormat(name));
                }
                else
                {
                    Echo(SaveMessage(result, name));
                    RequestRefresh();
                    return;
                }
            }
            else
            {
                if (name == selectedPreset)
                {
                    CloseEditor();
                    Echo(MfdStrings.Targets.NoChange);
                    RequestRefresh();
                    return;
                }
                if (!TargetPresetRuntime.Rename(selectedPreset, name))
                {
                    Echo(MfdStrings.Targets.RenameRejectedNameInUseOrReserved);
                    RequestRefresh();
                    return;
                }
                Echo(MfdStrings.Targets.RenamedTo(name));
                selectedPreset = name;
            }

            CloseEditor();
            RequestRefresh();
        }

        private static string SaveMessage(TargetPresetSaveResult result, string name) => result switch
        {
            TargetPresetSaveResult.NameInUse => MfdStrings.Targets.ExistsUseOverwriteToReplaceIt(name),
            TargetPresetSaveResult.LibraryFull => MfdStrings.Targets.LibraryFullMaxDeleteOneFirst(TargetPresetLibrary.MaxCustomPresets),
            TargetPresetSaveResult.ReservedName => MfdStrings.Targets.IsABuiltInProfileName(name),
            TargetPresetSaveResult.NotReady => MfdStrings.Targets.WaitingForTargetFilters,
            _ => MfdStrings.Targets.NameRequiredAZ0914,
        };

        private void UpdateSelected()
        {
            if (!Ready) return;
            CancelDeleteConfirm();
            TargetPresetSnapshot preset = SelectedCustom();
            if (preset == null) return;
            TargetPresetSaveResult result = TargetPresetRuntime.SaveCurrent(selector, preset.Name, true);
            Echo(result == TargetPresetSaveResult.Ok ? MfdStrings.Targets.Overwrote(preset.Name) : SaveMessage(result, preset.Name));
            RequestRefresh();
        }

        private void PressDelete()
        {
            if (!Ready) return;
            TargetPresetSnapshot preset = SelectedCustom();
            if (preset == null) return;

            if (confirmDelete != preset.Name || Time.unscaledTime > confirmDeleteUntil)
            {
                confirmDelete = preset.Name;
                confirmDeleteUntil = Time.unscaledTime + 4f;
                Echo(MfdStrings.Targets.DeletePressDeleteAgain(preset.Name));
                RequestRefresh();
                return;
            }

            TargetPresetRuntime.Delete(preset.Name);
            confirmDelete = null;
            selectedPreset = "";
            Echo(MfdStrings.Targets.Deleted(preset.Name));
            RequestRefresh();
        }

        private void CancelDeleteConfirm()
        {
            if (confirmDelete == null) return;
            confirmDelete = null;
            Echo(MfdStrings.Targets.DeleteCancelledUpper);
        }

        private void Switch(List<TargetListSelector_ToggleButton> entries, int index, bool only)
        {
            if (!Ready || entries == null || index < 0 || index >= entries.Count || entries[index] == null) return;
            CancelDeleteConfirm();
            if (only) selector.SetOnlyItem(entries[index]);
            else entries[index].Toggle();
            selector.NeedUpdateIcons();
            nextCandidateScan = 0f;
            RequestRefresh();
        }

        private bool Ready => TargetPresetRuntime.Ready(selector);

        private void SetFilterInput(bool enabled)
        {
            originTypeStrip.SetInteractable(enabled);
            vehicleStrip.SetInteractable(enabled);
            for (int i = 0; i < rangeChoice.Length; i++) rangeChoice[i].Interactable = enabled;
            weaponReach.Interactable = sortButton.Interactable = enabled;
            if (laserButton != null) laserButton.Interactable = enabled;
            if (resetFilters != null) resetFilters.Interactable = enabled;
            presetsStrip.SetInteractable(enabled);
            if (!enabled)
            {
                editorMode = EditMode.None;
                editorPart.Hide();
                confirmDelete = null;
            }
        }

        private sealed class ProfileKeyHeaderPart : AvPart
        {
            private const float SegW = 114f, Gap = 12f, SegH = 32f;
            private readonly TMP_Text label, profile;
            private readonly Image divider;
            private readonly AvSegmented seg;

            public ProfileKeyHeaderPart(RectTransform parent, Func<int> getter, Action<int> set)
            {
                Rect = AvLay.Child(parent, "ProfileKeyHeader");
                label = AvText.Make(Rect, "Label", AvTextRole.Micro, MfdStrings.Targets.Profile, TextAlignmentOptions.MidlineRight);
                AvText.Fit(label, false);
                profile = AvText.Make(Rect, "Current profile", AvTextRole.DataStrong, "—", TextAlignmentOptions.MidlineRight);
                AvText.Fit(profile, false);
                profile.overflowMode = TextOverflowModes.Ellipsis;
                divider = AvLay.Solid(Rect, "Divider", Color.clear);
                divider.raycastTarget = false;
                seg = AvSegmented.Strip(Rect, new[] { "1", "2", "3" }, getter, set);
                Restyle();
            }

            public void SetProfile(string name)
            {
                AvText.Set(profile, name);
                seg.Refresh();
            }

            public override float Measure(float width) => SegH;

            public override void Place(AvSlot s)
            {
                base.Place(s);
                float lw = Mathf.Max(48f, s.W - SegW - Gap);
                AvLay.Place(label.rectTransform, 0f, 1f, lw, 13f);
                AvLay.Place(profile.rectTransform, 0f, 15f, lw, s.H - 16f);
                AvLay.Place(divider.rectTransform, s.W - SegW - Gap * 0.5f, 5f, 1f, s.H - 10f);
                seg.Place(new AvSlot(s.W - SegW, (s.H - SegH) * 0.5f, SegW, SegH));
            }

            public override void Restyle()
            {
                label.color = AvInk.Muted;
                profile.color = AvInk.Ink;
                divider.color = AvInk.Hairline.WithAlpha(0.65f);
                seg.Restyle();
            }
        }

        private sealed class FilterStripPart : AvPart
        {
            private const float ChipH = 24f, Gap = 4f;
            private readonly Func<List<TargetListSelector_ToggleButton>> getFirst, getSecond;
            private readonly Action<List<TargetListSelector_ToggleButton>, int, bool> onToggle;
            private readonly bool isVehicleBar;
            private readonly List<FilterChip> chips = new List<FilterChip>(16);
            private readonly AvControl laserBtn, resetBtn;
            private bool interactable = true;
            private float lastW = 480f;

            public AvControl LaserButton => laserBtn;
            public AvControl ResetButton => resetBtn;

            private sealed class FilterChip
            {
                public RectTransform Rect;
                public AvFrame Frame;
                public TMP_Text Icon, Label;
                public AvHit Hit;
                public List<TargetListSelector_ToggleButton> Source;
                public int Index;
                public bool Lit, Hovered, Active;
            }

            public FilterStripPart(
                RectTransform parent,
                Func<List<TargetListSelector_ToggleButton>> getFirst,
                Func<List<TargetListSelector_ToggleButton>> getSecond,
                Action<List<TargetListSelector_ToggleButton>, int, bool> onToggle,
                Action onLaser,
                Action onReset,
                bool isVehicleBar = false)
            {
                this.getFirst = getFirst;
                this.getSecond = getSecond;
                this.onToggle = onToggle;
                this.isVehicleBar = isVehicleBar;
                Rect = AvLay.Child(parent, isVehicleBar ? "VehicleFilterStrip" : "FilterStrip");
                if (onLaser != null)
                {
                    laserBtn = AvControl.Make(Rect, new AvControl.Spec(MfdStrings.Chrome.TgtLaser, onLaser, AvButtonStyle.Toggle, AvIcon.Bolt), "pill");
                    laserBtn.SingleLine();
                    laserBtn.SetRadius(0f);
                    laserBtn.SetGlyphSize(13f);
                    AvTip.Set(laserBtn.Rect, MfdStrings.Chrome.TgtTipLaser);
                }
                if (onReset != null)
                {
                    resetBtn = AvControl.Make(Rect, new AvControl.Spec(MfdStrings.Chrome.TgtAll, onReset, AvButtonStyle.Default, AvIcon.Refresh), "pill");
                    resetBtn.SingleLine();
                    resetBtn.SetRadius(0f);
                    resetBtn.SetGlyphSize(13f);
                    AvTip.Set(resetBtn.Rect, MfdStrings.Chrome.TgtTipReset);
                }
            }

            public void SetInteractable(bool value)
            {
                if (interactable == value) return;
                interactable = value;
                for (int i = 0; i < chips.Count; i++)
                {
                    chips[i].Hit.Interactable = value;
                    PaintChip(chips[i]);
                }
            }

            public void Sync(bool laserOn)
            {
                if (laserBtn != null) laserBtn.Latched = laserOn;
                List<TargetListSelector_ToggleButton> a = getFirst != null ? getFirst() : null;
                List<TargetListSelector_ToggleButton> b = getSecond != null ? getSecond() : null;
                int countA = a != null ? a.Count : 0;
                int countB = b != null ? b.Count : 0;
                int total = countA + countB;
                EnsurePool(total);

                int idx = 0;
                for (int i = 0; i < countA; i++) BindChip(chips[idx++], a, i, isFirst: true);
                for (int i = 0; i < countB; i++) BindChip(chips[idx++], b, i, isFirst: false);
                for (int i = idx; i < chips.Count; i++)
                {
                    chips[i].Active = false;
                    AvLay.Show(chips[i].Rect, false);
                }
                Changed();
            }

            private void BindChip(FilterChip chip, List<TargetListSelector_ToggleButton> src, int index, bool isFirst)
            {
                chip.Active = true;
                chip.Source = src;
                chip.Index = index;
                chip.Lit = src != null && index >= 0 && index < src.Count && src[index] != null && src[index].status;
                AvLay.Show(chip.Rect, true);
                string raw = NativeTargetLabel(src[index]);
                string shortLabel = ShortFilterWord(raw, isVehicleBar);
                AvText.Set(chip.Label, shortLabel);
                AvIcon icon = isVehicleBar
                    ? VehicleGlyph(raw, index)
                    : FilterGlyph(src, index, !isFirst && index < UnitFallback.Length ? UnitFallback[index] : "");
                AvIcons.Set(chip.Icon, icon, 12.5f);
                AvTip.Set(chip.Rect, MfdStrings.Chrome.TgtChipTip(FilterWords(raw)));
                PaintChip(chip);
            }

            // The chip has room for a code only; the tooltip says what it stands for.
            private static string FilterWords(string raw) => raw switch
            {
                "TRUCK" => MfdStrings.Chrome.TgtFilterTruck,
                "UGV" => MfdStrings.Chrome.TgtFilterUgv,
                "LCV" => MfdStrings.Chrome.TgtFilterLcv,
                "AFV" => MfdStrings.Chrome.TgtFilterAfv,
                "MBT" => MfdStrings.Chrome.TgtFilterMbt,
                "ART" => MfdStrings.Chrome.TgtFilterArt,
                "AAA" => MfdStrings.Chrome.TgtFilterAaa,
                "IR SAM" => MfdStrings.Chrome.TgtFilterIrSam,
                "R SAM" => MfdStrings.Chrome.TgtFilterRSam,
                "RADAR" or "RDR" => MfdStrings.Chrome.TgtFilterRadar,
                _ => raw,
            };

            private static string ShortFilterWord(string raw, bool vehicle) => raw switch
            {
                "FRIENDLY" => MfdStrings.Chrome.TgtShortFrd,
                "ENEMY" => MfdStrings.Chrome.TgtShortHost,
                "NEUTRAL" => MfdStrings.Chrome.TgtShortNeut,
                "AIRCRAFT" => MfdStrings.Chrome.TgtShortAir,
                "MISSILES" => MfdStrings.Chrome.TgtShortMsl,
                "GROUND" => MfdStrings.Chrome.TgtShortGnd,
                "BUILDINGS" => MfdStrings.Chrome.TgtShortBld,
                "SHIPS" => MfdStrings.Chrome.TgtShortShp,
                _ => vehicle && raw != null && raw.Length > 6 ? raw.Substring(0, 6) : (raw ?? ""),
            };

            private void EnsurePool(int count)
            {
                while (chips.Count < count)
                {
                    RectTransform rt = AvLay.Child(Rect, "Chip " + chips.Count);
                    AvFrame fr = AvFrame.Add(rt, "Frame", default);
                    fr.Radius = 0f; fr.Stroke = 1f; fr.Bracket = 0f;
                    AvLay.Fill(fr.rectTransform);
                    TMP_Text icon = AvIcons.Make(rt, AvIcon.Circle, 12.5f, Color.white);
                    icon.raycastTarget = false;
                    TMP_Text lbl = AvText.Make(rt, "Label", AvTextRole.Label, "", TextAlignmentOptions.MidlineLeft);
                    AvText.Size(lbl, AvTypeScale.Floor);
                    AvText.Fit(lbl, false);
                    lbl.raycastTarget = false;

                    var chip = new FilterChip { Rect = rt, Frame = fr, Icon = icon, Label = lbl };
                    AvHit hit = AvHit.On(fr);
                    hit.Hover = h => { chip.Hovered = h; PaintChip(chip); };
                    hit.Click = e =>
                    {
                        if (!interactable || chip.Source == null) return;
                        if (e.button == PointerEventData.InputButton.Left) onToggle?.Invoke(chip.Source, chip.Index, false);
                        else if (e.button == PointerEventData.InputButton.Right) onToggle?.Invoke(chip.Source, chip.Index, true);
                    };
                    chip.Hit = hit;
                    chips.Add(chip);
                }
            }

            public override float Measure(float width)
            {
                float w = width > 1f ? width : lastW;
                return ComputeLayout(w, apply: false);
            }

            public override void Place(AvSlot s)
            {
                base.Place(s);
                lastW = s.W;
                ComputeLayout(s.W, apply: true);
            }

            private float ComputeLayout(float width, bool apply)
            {
                float x = 0f, y = 0f;
                int active = 0;
                for (int i = 0; i < chips.Count; i++) if (chips[i].Active) active++;
                if (active == 0 && laserBtn == null && resetBtn == null) return 0f;

                for (int i = 0; i < chips.Count; i++)
                {
                    FilterChip c = chips[i];
                    if (!c.Active) continue;
                    float w = Mathf.Clamp(22f + AvText.Width(c.Label) + (isVehicleBar ? 8f : 6f), 44f, 88f); // 6: LASER and ALL still fit the first row
                    if (x > 0f && x + w > width) { x = 0f; y += ChipH + Gap; }
                    if (apply)
                    {
                        AvLay.Place(c.Rect, x, y, w, ChipH);
                        AvLay.Place(c.Icon.rectTransform, 5f, (ChipH - 12.5f) * 0.5f, 12.5f, 12.5f);
                        AvLay.Place(c.Label.rectTransform, 20f, 0f, Mathf.Max(1f, w - 24f), ChipH);
                    }
                    x += w + Gap;
                }

                if (laserBtn != null)
                {
                    float lw = Mathf.Clamp(laserBtn.PreferredWidth, 56f, 76f);
                    if (x > 0f && x + lw > width) { x = 0f; y += ChipH + Gap; }
                    if (apply) AvLay.Place(laserBtn.Rect, x, y, lw, ChipH);
                    x += lw + Gap;
                }
                if (resetBtn != null)
                {
                    float rw = Mathf.Clamp(resetBtn.PreferredWidth, 48f, 68f);
                    if (x > 0f && x + rw > width) { x = 0f; y += ChipH + Gap; }
                    if (apply) AvLay.Place(resetBtn.Rect, x, y, rw, ChipH);
                }

                return y + ChipH;
            }

            private void PaintChip(FilterChip c) =>
                GlassKit.Toggle(c.Frame, c.Label, c.Icon, c.Lit, c.Hovered, interactable, rail: false);

            public override void Restyle()
            {
                for (int i = 0; i < chips.Count; i++) PaintChip(chips[i]);
                if (laserBtn != null) laserBtn.Restyle();
                if (resetBtn != null) resetBtn.Restyle();
            }
        }

        private sealed class ReachSortStripPart : AvPart
        {
            private const float RowH = 26f, Gap = 4f;
            private readonly AvControl[] rangeButtons = new AvControl[5];
            private readonly AvControl reachButton, sortButton;
            private readonly Image sep1, sep2;

            public AvControl[] RangeButtons => rangeButtons;
            public AvControl ReachButton => reachButton;
            public AvControl SortButton => sortButton;

            public ReachSortStripPart(RectTransform parent, Action<int> setRange, Action toggleReach, Action cycleSort)
            {
                Rect = AvLay.Child(parent, "ReachSortStrip");
                reachButton = AvControl.Make(Rect, new AvControl.Spec(MfdStrings.Targets.InReach, toggleReach, AvButtonStyle.Toggle, AvIcon.Target), "pill");
                reachButton.SingleLine();
                reachButton.SetRadius(0f);
                reachButton.SetGlyphSize(13.5f);
                AvTip.Set(reachButton.Rect, MfdStrings.Chrome.TgtTipInReach);

                sep1 = AvLay.Solid(Rect, "Sep1", GlassKit.Hairline());
                string[] labels = { MfdStrings.Targets.All, MfdStrings.Targets.Value10Km, MfdStrings.Targets.Value25Km, MfdStrings.Targets.Value50Km, MfdStrings.Targets.Value100Km };
                for (int i = 0; i < labels.Length; i++)
                {
                    int idx = i;
                    rangeButtons[i] = AvControl.Make(Rect, new AvControl.Spec(labels[i], () => setRange(idx), AvButtonStyle.Tab), "pill");
                    rangeButtons[i].SingleLine();
                    rangeButtons[i].SetRadius(0f);
                }

                sep2 = AvLay.Solid(Rect, "Sep2", GlassKit.Hairline());
                sortButton = AvControl.Make(Rect, new AvControl.Spec(MfdStrings.Chrome.TgtSortDist, cycleSort, AvButtonStyle.Default, AvIcon.ChartArrows), "pill");
                sortButton.SingleLine();
                sortButton.SetRadius(0f);
                sortButton.SetGlyphSize(13.5f);
                AvTip.Set(sortButton.Rect, MfdStrings.Chrome.TgtTipSort);
            }

            public void SetSortLabel(string label) => sortButton.Label = label;

            public override float Measure(float width) => RowH;

            public override void Place(AvSlot s)
            {
                base.Place(s);
                float reachW = Mathf.Clamp(reachButton.PreferredWidth, 62f, s.W * 0.22f);
                float sortW = Mathf.Clamp(sortButton.PreferredWidth, 58f, 76f);
                AvLay.Place(reachButton.Rect, 0f, 0f, reachW, RowH);
                float sep1X = reachW + 4f;
                AvLay.Place(sep1.rectTransform, sep1X, 5f, 1f, RowH - 10f);

                float x = sep1X + 5f;
                float sep2X = s.W - sortW - 5f;
                AvLay.Place(sep2.rectTransform, sep2X, 5f, 1f, RowH - 10f);
                AvLay.Place(sortButton.Rect, s.W - sortW, 0f, sortW, RowH);

                float rangeAvail = Mathf.Max(1f, sep2X - 4f - x - Gap * (rangeButtons.Length - 1));
                float cell = rangeAvail / rangeButtons.Length;
                for (int i = 0; i < rangeButtons.Length; i++)
                {
                    AvLay.Place(rangeButtons[i].Rect, x, 0f, cell, RowH);
                    x += cell + Gap;
                }
            }

            public override void Restyle()
            {
                reachButton.Restyle();
                sortButton.Restyle();
                sep1.color = sep2.color = GlassKit.Hairline();
                for (int i = 0; i < rangeButtons.Length; i++) rangeButtons[i].Restyle();
            }
        }

        private abstract class ContactEntry : MonoBehaviour, IPointerClickHandler, IPointerEnterHandler, IPointerExitHandler
        {
            public AvFrame Frame;
            public Image Rule;
            public App6Graphic Shape;
            public TMP_Text ClassIcon, Name, Tag, Range, Bearing, Action;
            public int Index;
            public Action<int> OnClick;
            private bool hovered, selected;

            public void OnPointerClick(PointerEventData _) => OnClick?.Invoke(Index);
            public void OnPointerEnter(PointerEventData _) { hovered = true; Highlight(selected); }
            public void OnPointerExit(PointerEventData _) => ClearHover();
            protected void OnDisable() => ClearHover();

            private void ClearHover()
            {
                if (!hovered) return;
                hovered = false;
                if (Frame != null) Highlight(selected);
            }

            public void Highlight(bool picked)
            {
                selected = picked;
                Color fill = picked ? GlassKit.Raised() : Color.clear;
                if (hovered) fill = Color.Lerp(GlassKit.Raised(), picked ? GlassKit.Picked() : GlassKit.Select(), .10f);
                Frame.Paint(fill, Color.clear);
                Frame.SetLeftBar(picked ? 3f : 0f, GlassKit.Picked());
            }
        }

        private sealed class TargetsScrollPart : AvPart
        {
            private const float HeaderH = 26f, RowH = 30f, EmptyH = 36f, Gap = 4f;
            private readonly AvFrame frame;
            private readonly AvScrollView scroll;
            private readonly RectTransform content;
            private readonly AvFrame heldHeaderBg, candHeaderBg, emptyCandCard;
            private readonly MfdPlateArt emptyArt;
            private readonly TMP_Text heldHeaderTitle, candHeaderTitle, emptyHeldText, emptyCandText;
            private readonly AvControl dropAllBtn, storeToggleBtn;
            private readonly AvControl[] recallBtns = new AvControl[3], storeBtns = new AvControl[3];
            private readonly List<ContactRow> heldPool = new List<ContactRow>(16);
            private readonly List<ContactRow> candPool = new List<ContactRow>(32);

            private readonly Action<int> onPickCand, onDropHeld, onRecallGroup, onStoreGroup;
            private readonly Action onDropAll, onToggleStore;
            private int heldCount, candCount;
            private bool storeOpen, emptyFlying = true;
            private float lastPlacedW = 480f;

            private sealed class ContactRow : ContactEntry
            {
                public bool Picked;
            }

            public TargetsScrollPart(
                RectTransform parent,
                Action<int> onPickCand,
                Action<int> onDropHeld,
                Action onDropAll,
                Action<int> onRecallGroup,
                Action<int> onStoreGroup,
                Action onToggleStore)
            {
                this.onPickCand = onPickCand;
                this.onDropHeld = onDropHeld;
                this.onDropAll = onDropAll;
                this.onRecallGroup = onRecallGroup;
                this.onStoreGroup = onStoreGroup;
                this.onToggleStore = onToggleStore;

                Rect = AvLay.Child(parent, "TargetsScroll");
                frame = AvFrame.Add(Rect, "Frame", default);
                frame.Radius = 0f; frame.Stroke = 1f; frame.Bracket = 0f;
                AvLay.Fill(frame.rectTransform);

                scroll = new AvScrollView(Rect, withContent: true);
                content = scroll.Content;

                heldHeaderBg = AvFrame.Add(content, "HeldHeaderBg", default);
                heldHeaderBg.Radius = 0f; heldHeaderBg.Stroke = 0f; heldHeaderBg.Bracket = 0f;
                heldHeaderTitle = AvText.Make(heldHeaderBg.rectTransform, "HeldTitle", AvTextRole.Micro, MfdStrings.Chrome.TgtHeld, TextAlignmentOptions.MidlineLeft);
                dropAllBtn = MakeMiniBtn(heldHeaderBg.rectTransform, MfdStrings.Chrome.TgtDrop, () => this.onDropAll?.Invoke(), AvButtonStyle.Quiet);
                AvTip.Set(dropAllBtn.Rect, MfdStrings.Chrome.TgtTipDropAll);
                storeToggleBtn = MakeMiniBtn(heldHeaderBg.rectTransform, MfdStrings.Chrome.TgtSave, () => this.onToggleStore?.Invoke(), AvButtonStyle.Toggle);
                AvTip.Set(storeToggleBtn.Rect, MfdStrings.Chrome.TgtTipStoreToggle);
                for (int i = 0; i < 3; i++)
                {
                    int slot = i;
                    recallBtns[i] = MakeMiniBtn(heldHeaderBg.rectTransform, MfdStrings.Chrome.TgtGroupPrefix + (i + 1), () => this.onRecallGroup?.Invoke(slot), AvButtonStyle.Quiet);
                    AvTip.Set(recallBtns[i].Rect, MfdStrings.Chrome.TgtTipRecallGroup(i + 1, 0));
                    storeBtns[i] = MakeMiniBtn(heldHeaderBg.rectTransform, MfdStrings.Chrome.TgtStorePrefix + (i + 1), () => this.onStoreGroup?.Invoke(slot), AvButtonStyle.Default);
                    AvTip.Set(storeBtns[i].Rect, MfdStrings.Chrome.TgtTipStoreGroup(i + 1));
                }

                emptyHeldText = AvText.Make(content, "EmptyHeld", AvTextRole.ProseSmall, MfdStrings.Targets.NoTargetsHeld + "  ·  " + MfdStrings.Chrome.TgtHeldEmptyHint, TextAlignmentOptions.MidlineLeft);
                AvText.Fit(emptyHeldText, false);

                candHeaderBg = AvFrame.Add(content, "CandHeaderBg", default);
                candHeaderBg.Radius = 0f; candHeaderBg.Stroke = 0f; candHeaderBg.Bracket = 0f;
                candHeaderTitle = AvText.Make(candHeaderBg.rectTransform, "CandTitle", AvTextRole.Micro, MfdStrings.Chrome.TgtContacts, TextAlignmentOptions.MidlineLeft);

                emptyCandCard = AvFrame.Add(content, "EmptyCandCard", default);
                emptyCandCard.Radius = 0f; emptyCandCard.Stroke = 1f; emptyCandCard.Bracket = 0f; emptyCandCard.Recessed = true;
                emptyCandCard.raycastTarget = false;
                emptyCandText = AvText.Make(content, "EmptyCand", AvTextRole.ProseSmall, MfdStrings.Targets.NoDatalinkContacts, TextAlignmentOptions.MidlineLeft);
                AvText.Fit(emptyCandText, false);
                emptyArt = AvLay.Child(content, "EmptySignalsArt").gameObject.AddComponent<MfdPlateArt>();
                MfdPlates.Apply(emptyArt, MfdPlate.Signals);

                Restyle();
            }

            private static AvControl MakeMiniBtn(RectTransform parent, string label, Action click, AvButtonStyle style)
            {
                AvControl c = AvControl.Make(parent, new AvControl.Spec(label, click, style), "pill");
                c.SingleLine();
                c.SetRadius(0f);
                return c;
            }

            public void SetStoreExpanded(bool open)
            {
                storeOpen = open;
                storeToggleBtn.Latched = open;
                LayoutInner(lastPlacedW);
            }

            public void SetEmptyState(bool flying)
            {
                emptyFlying = flying;
                emptyCandText.color = flying ? AvInk.Dim : AvInk.Muted;
            }

            public void BindHeld(List<Unit> held, List<Unit>[] groups, DynamicMap map)
            {
                heldCount = held.Count;
                EnsurePool(heldPool, heldCount, "Held");

                CombatHUD hud = SceneSingleton<CombatHUD>.i;
                bool canRange = map != null && map.HQ != null && hud != null && hud.aircraft != null;
                GlobalPosition own = canRange ? hud.aircraft.GlobalPosition() : default;
                Color picked = GlassKit.Picked();
                Color sub = AvStyleHost.FuiInk("row-sub", AvInk.Dim);
                Color ink = AvStyleHost.FuiInk("ink", AvInk.Ink);

                for (int i = 0; i < heldPool.Count; i++)
                {
                    ContactRow row = heldPool[i];
                    bool active = i < heldCount;
                    AvLay.Show((RectTransform)row.transform, active);
                    if (!active) continue;
                    Unit u = held[i];
                    row.Index = i;
                    row.Picked = true;
                    row.OnClick = onDropHeld;
                    row.Highlight(true);
                    App6Kind kind = UnitApp6Kind(u);
                    Color kindCol = App6Graphic.ColorFor(kind);
                    row.Shape.Kind = kind;
                    row.Shape.color = kindCol;
                    AvIcons.Set(row.ClassIcon, UnitClassIcon(u), 13f);
                    row.ClassIcon.color = picked;
                    row.Name.text = TargetUnitLabel(u);
                    row.Name.color = picked;
                    AvText.Set(row.Tag, ClassTag(u));
                    row.Tag.color = sub;
                    if (canRange && map.HQ.TryGetKnownPosition(u, out GlobalPosition at))
                    {
                        float km = FastMath.Distance(own, at) / 1000f;
                        row.Range.text = float.IsFinite(km) ? MfdStrings.Targets.Km(AvNum.Fixed(km, 1)) : "—";
                    }
                    else row.Range.text = "—";
                    row.Range.color = ink;
                    row.Bearing.text = "";
                    row.Action.text = "×";
                    row.Action.color = sub;
                }

                AvText.Set(heldHeaderTitle, MfdStrings.Chrome.TgtHeldCount(heldCount));
                dropAllBtn.Interactable = heldCount > 0;
                storeToggleBtn.Interactable = heldCount > 0;
                for (int g = 0; g < 3; g++)
                {
                    int cnt = groups[g].Count;
                    recallBtns[g].Label = cnt > 0
                        ? MfdStrings.Chrome.TgtGroupPrefix + (g + 1) + "\u00b7" + cnt
                        : MfdStrings.Chrome.TgtGroupPrefix + (g + 1);
                    recallBtns[g].Interactable = cnt > 0;
                    AvTip.Set(recallBtns[g].Rect, MfdStrings.Chrome.TgtTipRecallGroup(g + 1, cnt));
                    storeBtns[g].Interactable = heldCount > 0;
                }

                LayoutInner(lastPlacedW);
            }

            public void BindContacts(List<TargetCandidate> cands, List<Unit> held)
            {
                candCount = cands.Count;
                EnsurePool(candPool, candCount, "Cand");

                Color picked = GlassKit.Picked();
                Color ink = AvStyleHost.FuiInk("ink", AvInk.Ink);
                Color sub = AvStyleHost.FuiInk("row-sub", AvInk.Dim);
                Color select = GlassKit.Select();

                for (int i = 0; i < candPool.Count; i++)
                {
                    ContactRow row = candPool[i];
                    bool active = i < candCount;
                    AvLay.Show((RectTransform)row.transform, active);
                    if (!active) continue;
                    TargetCandidate c = cands[i];
                    bool isPicked = c.Unit != null && held.Contains(c.Unit);
                    row.Index = i;
                    row.Picked = isPicked;
                    row.OnClick = onPickCand;
                    row.Highlight(isPicked);
                    App6Kind kind = UnitApp6Kind(c.Unit);
                    Color kindCol = App6Graphic.ColorFor(kind);
                    row.Shape.Kind = kind;
                    row.Shape.color = kindCol;
                    AvIcons.Set(row.ClassIcon, UnitClassIcon(c.Unit), 13f);
                    row.ClassIcon.color = isPicked ? picked : kindCol;
                    row.Name.text = c.Name;
                    row.Name.color = isPicked ? picked : ink;
                    AvText.Set(row.Tag, c.ClassKey);
                    row.Tag.color = sub;
                    row.Range.text = MfdStrings.Targets.Km(AvNum.Fixed(c.DistanceKm, 1));
                    row.Range.color = ink;
                    row.Bearing.text = c.BearingDeg.ToString("000") + "°";
                    row.Bearing.color = sub;
                    row.Action.text = isPicked ? "✓" : "+";
                    row.Action.color = isPicked ? picked : select;
                }

                AvText.Set(candHeaderTitle, MfdStrings.Chrome.TgtContactsCount(candCount));
                LayoutInner(lastPlacedW);
            }

            private void EnsurePool(List<ContactRow> pool, int needed, string prefix)
            {
                Color hair = GlassKit.Hairline().WithAlpha(.55f);
                while (pool.Count < needed)
                {
                    RectTransform rowRect = AvLay.Child(content, prefix + pool.Count);
                    AvFrame rowFrame = AvFrame.Add(rowRect, "Back", default);
                    rowFrame.Radius = 0f; rowFrame.Stroke = 0f; rowFrame.Bracket = 0f;
                    AvLay.Fill(rowFrame.rectTransform);

                    ContactRow row = rowRect.gameObject.AddComponent<ContactRow>();
                    rowFrame.raycastTarget = true;
                    row.Frame = rowFrame;
                    row.Rule = AvLay.Solid(rowRect, "Rule", hair);
                    row.Shape = App6Graphic.Make(rowRect, "Shape", App6Kind.Hostile);
                    row.ClassIcon = AvIcons.Make(rowRect, AvIcon.Plane, 13f, Color.white);
                    row.Name = AvText.Make(rowRect, "Name", AvTextRole.Head, "", TextAlignmentOptions.MidlineLeft);
                    row.Tag = AvText.Make(rowRect, "Tag", AvTextRole.Label, "", TextAlignmentOptions.Center);
                    row.Range = AvText.Make(rowRect, "Range", AvTextRole.DataSmall, "", TextAlignmentOptions.MidlineRight);
                    row.Bearing = AvText.Make(rowRect, "Bearing", AvTextRole.DataSmall, "", TextAlignmentOptions.MidlineRight);
                    row.Action = AvText.Make(rowRect, "Action", AvTextRole.Title, "+", TextAlignmentOptions.Center);
                    AvText.Fit(row.Name, true);
                    AvText.Fit(row.Tag, false);
                    AvText.Fit(row.Range, false);
                    AvText.Fit(row.Bearing, false);
                    AvLay.Show(rowRect, false);
                    pool.Add(row);
                }
            }

            public override float Measure(float width) => 170f;

            public override void Place(AvSlot s)
            {
                base.Place(s);
                lastPlacedW = s.W;
                scroll.Place(s.W, s.H);
                LayoutInner(s.W);
            }

            private void LayoutInner(float width)
            {
                float w = Mathf.Max(120f, width - 12f);
                float y = 0f;

                AvLay.Place(heldHeaderBg.rectTransform, 0f, y, w, HeaderH);
                AvLay.Place(heldHeaderTitle.rectTransform, 8f, 0f, 108f, HeaderH);

                float bx = w - 6f;
                for (int i = 2; i >= 0; i--)
                {
                    bool showStore = storeOpen && heldCount > 0;
                    AvLay.Show(storeBtns[i].Rect, showStore);
                    if (showStore)
                    {
                        bx -= 30f;
                        AvLay.Place(storeBtns[i].Rect, bx, 3f, 28f, HeaderH - 6f);
                        bx -= 2f;
                    }
                }
                float storeW = Mathf.Clamp(storeToggleBtn.PreferredWidth + 6f, 44f, 64f);
                bx -= storeW;
                AvLay.Place(storeToggleBtn.Rect, bx, 3f, storeW, HeaderH - 6f);
                float dropW = Mathf.Clamp(dropAllBtn.PreferredWidth + 6f, 44f, 64f);
                bx -= dropW + 2f;
                AvLay.Place(dropAllBtn.Rect, bx, 3f, dropW, HeaderH - 6f);
                for (int i = 2; i >= 0; i--)
                {
                    bx -= 38f;
                    AvLay.Place(recallBtns[i].Rect, bx, 3f, 36f, HeaderH - 6f);
                }
                y += HeaderH;

                bool noHeld = heldCount == 0;
                AvLay.Show(emptyHeldText, noHeld);
                if (noHeld)
                {
                    AvLay.Place(emptyHeldText.rectTransform, 12f, y, w - 24f, 34f);
                    y += 34f;
                }
                else
                {
                    for (int i = 0; i < heldCount; i++)
                    {
                        PlaceRow(heldPool[i], y, w, i < heldCount - 1, hasBearing: false);
                        y += RowH;
                    }
                }

                y += Gap;
                AvLay.Place(candHeaderBg.rectTransform, 0f, y, w, HeaderH);
                AvLay.Place(candHeaderTitle.rectTransform, 8f, 0f, w - 16f, HeaderH);
                y += HeaderH;

                bool noCand = candCount == 0;
                AvLay.Show(emptyCandCard.rectTransform, noCand);
                AvLay.Show(emptyCandText, noCand);
                bool showArt = noCand && AvConsoleLook.Art && emptyArt.texture != null;
                emptyArt.enabled = showArt;
                if (noCand)
                {
                    const float cardH = 68f;
                    AvLay.Place(emptyCandCard.rectTransform, 8f, y + 6f, Mathf.Max(40f, w - 16f), cardH);
                    if (showArt) AvLay.Place(emptyArt.rectTransform, w - 98f, y + 8f, 84f, 64f);
                    AvLay.Place(emptyCandText.rectTransform, 22f, y + 6f, Mathf.Max(40f, w - (showArt ? 124f : 44f)), cardH);
                    y += cardH + 12f;
                }
                else
                {
                    for (int i = 0; i < candCount; i++)
                    {
                        PlaceRow(candPool[i], y, w, i < candCount - 1, hasBearing: true);
                        y += RowH;
                    }
                }

                content.sizeDelta = new Vector2(width, Mathf.Max(y, 1f));
            }

            private static void PlaceRow(ContactRow row, float y, float w, bool showRule, bool hasBearing)
            {
                AvLay.Place((RectTransform)row.transform, 0f, y, w, RowH);
                AvLay.Place(row.Rule.rectTransform, 8f, RowH - 1f, w - 16f, 1f);
                row.Rule.gameObject.SetActive(showRule);
                AvLay.Place(row.Shape.rectTransform, 8f, (RowH - 13f) * 0.5f, 15f, 13f);
                AvLay.Place(row.ClassIcon.rectTransform, 27f, (RowH - 13f) * 0.5f, 13f, 13f);
                bool compact = w < 350f;
                AvBind.Active(row.Tag, !compact);
                float rightReserved = hasBearing ? (compact ? 142f : 186f) : (compact ? 104f : 148f);
                AvLay.Place(row.Name, 44f, 0f, Mathf.Max(1f, w - 44f - rightReserved), RowH);
                float rx = w - rightReserved;
                if (!compact) { AvLay.Place(row.Tag, rx, 0f, 40f, RowH); rx += 42f; }
                AvLay.Place(row.Range, rx, 0f, 58f, RowH); rx += 60f;
                if (hasBearing) { AvLay.Place(row.Bearing, rx, 0f, 38f, RowH); rx += 40f; }
                AvLay.Place(row.Action, w - 28f, 0f, 24f, RowH);
            }

            public override void Restyle()
            {
                frame.Paint(GlassKit.Card(), GlassKit.Hairline().WithAlpha(0.55f));
                scroll.Restyle();
                Color hdrFill = GlassKit.Sunken();
                heldHeaderBg.Paint(hdrFill, Color.clear);
                candHeaderBg.Paint(hdrFill, Color.clear);
                heldHeaderTitle.color = candHeaderTitle.color = AvInk.Dim;
                emptyHeldText.color = AvInk.Dim;
                emptyCandCard.Paint(GlassKit.Sunken(), GlassKit.Hairline().WithAlpha(0.48f));
                emptyCandCard.SetLeftBar(2f, AvInk.Muted.WithAlpha(0.65f));
                emptyCandText.color = emptyFlying ? AvInk.Dim : AvInk.Muted;
                emptyArt.color = MfdPlates.Tint(background: true).WithAlpha(0.32f);
                dropAllBtn.Restyle();
                storeToggleBtn.Restyle();
                for (int i = 0; i < 3; i++) { recallBtns[i].Restyle(); storeBtns[i].Restyle(); }
            }
        }

        private sealed class PresetsStripPart : AvPart
        {
            private const float HeadH = 20f, ChipH = 24f, BtnH = 24f, Gap = 4f;
            private readonly AvFrame frame;
            private readonly TMP_Text title, countLabel;
            private readonly AvControl[] slotKeys = new AvControl[3];
            private readonly AvControl saveAsBtn, overwriteBtn, renameBtn, deleteBtn;
            private readonly List<AvControl> presetChips = new List<AvControl>(12);
            private readonly Action<int> onPickPreset, onPressSlot;
            private int activePresetCount;
            private bool interactable = true;
            private float lastW = 480f;

            public PresetsStripPart(
                RectTransform parent,
                Action<int> onPickPreset,
                Action onSaveAs,
                Action onOverwrite,
                Action onRename,
                Action onDelete,
                Action<int> onPressSlot)
            {
                this.onPickPreset = onPickPreset;
                this.onPressSlot = onPressSlot;
                Rect = AvLay.Child(parent, "PresetsStrip");
                frame = AvFrame.Add(Rect, "Frame", default);
                frame.Radius = 0f; frame.Stroke = 1f; frame.Bracket = 0f;
                AvLay.Fill(frame.rectTransform);

                title = AvText.Make(Rect, "Title", AvTextRole.Micro, MfdStrings.Chrome.TgtPresets, TextAlignmentOptions.MidlineLeft);
                countLabel = AvText.Make(Rect, "Count", AvTextRole.Micro, "", TextAlignmentOptions.MidlineRight);

                for (int i = 0; i < 3; i++)
                {
                    int slot = i;
                    slotKeys[i] = AvControl.Make(Rect, new AvControl.Spec((i + 1).ToString(), () => this.onPressSlot?.Invoke(slot), AvButtonStyle.Toggle), "pill");
                    slotKeys[i].SingleLine();
                    slotKeys[i].SetRadius(0f);
                }

                saveAsBtn = MakeBtn(MfdStrings.Chrome.TgtSave, onSaveAs, AvButtonStyle.Default, AvIcon.Plus, MfdStrings.Chrome.TgtTipSavePreset);
                overwriteBtn = MakeBtn(MfdStrings.Chrome.TgtOverwrite, onOverwrite, AvButtonStyle.Default, AvIcon.Refresh, MfdStrings.Chrome.TgtTipOverwritePreset);
                renameBtn = MakeBtn(MfdStrings.Chrome.TgtRename, onRename, AvButtonStyle.Default, AvIcon.Pencil, MfdStrings.Chrome.TgtTipRenamePreset);
                deleteBtn = MakeBtn(MfdStrings.Chrome.TgtDel, onDelete, AvButtonStyle.Danger, AvIcon.X, MfdStrings.Chrome.TgtTipDeletePreset);
                Restyle();
            }

            private AvControl MakeBtn(string label, Action click, AvButtonStyle style, AvIcon icon, string tip)
            {
                AvControl c = AvControl.Make(Rect, new AvControl.Spec(label, click, style, icon), "pill");
                c.SingleLine();
                c.SetRadius(0f);
                c.SetGlyphSize(12.5f);
                AvTip.Set(c.Rect, tip);
                return c;
            }

            public void SetInteractable(bool value)
            {
                interactable = value;
                for (int i = 0; i < presetChips.Count; i++) presetChips[i].Interactable = value;
                for (int i = 0; i < 3; i++) slotKeys[i].Interactable = value;
                saveAsBtn.Interactable = value;
                if (!value) overwriteBtn.Interactable = renameBtn.Interactable = deleteBtn.Interactable = false;
            }

            public void Sync(List<TargetPresetSnapshot> catalog, bool followHud, string activeName, string selectedName,
                bool canEditCustom, string savedText)
            {
                AvText.Set(countLabel, savedText);
                int needed = 1 + catalog.Count;
                while (presetChips.Count < needed)
                {
                    int idx = presetChips.Count;
                    AvControl chip = AvControl.Make(Rect, new AvControl.Spec("", () => onPickPreset?.Invoke(idx), AvButtonStyle.Toggle), "pill");
                    chip.SingleLine();
                    chip.SetRadius(0f);
                    presetChips.Add(chip);
                }

                activePresetCount = needed;
                for (int i = 0; i < presetChips.Count; i++)
                {
                    AvControl chip = presetChips[i];
                    bool show = i < needed;
                    AvLay.Show(chip.Rect, show);
                    if (!show) continue;
                    if (i == 0)
                    {
                        chip.Label = MfdStrings.Chrome.TgtHud;
                        chip.Latched = followHud;
                        AvTip.Set(chip.Rect, MfdStrings.Chrome.TgtTipFollowHud);
                    }
                    else
                    {
                        TargetPresetSnapshot snap = catalog[i - 1];
                        string name = snap != null ? snap.Name : "";
                        string badge = "";
                        for (int s = 0; s < TargetPresetLibrary.SlotCount; s++)
                            if (TargetPresetRuntime.QuickSlotName(s) == name) { badge = "[" + (s + 1) + "] "; break; }
                        chip.Label = badge + name;
                        chip.Latched = !followHud && name == activeName;
                        AvTip.Set(chip.Rect, MfdStrings.Chrome.TgtTipApplyPreset(name));
                    }
                    chip.Interactable = interactable;
                }

                for (int s = 0; s < 3; s++)
                {
                    string qName = TargetPresetRuntime.QuickSlotName(s);
                    string k = KeyLabel(TargetPresetRuntime.Key(s));
                    slotKeys[s].Label = k;
                    slotKeys[s].Latched = !string.IsNullOrEmpty(qName) && qName == selectedName;
                    AvTip.Set(slotKeys[s].Rect, string.IsNullOrEmpty(qName)
                        ? MfdStrings.Chrome.TgtTipBindSlot(k)
                        : MfdStrings.Chrome.TgtTipBoundSlot(k, qName));
                }

                overwriteBtn.Interactable = interactable && canEditCustom;
                renameBtn.Interactable = interactable && canEditCustom;
                deleteBtn.Interactable = interactable && canEditCustom;
                Changed();
            }

            public override float Measure(float width)
            {
                float w = width > 1f ? width : lastW;
                return ComputeLayout(w, apply: false);
            }

            public override void Place(AvSlot s)
            {
                base.Place(s);
                lastW = s.W;
                ComputeLayout(s.W, apply: true);
            }

            private float ComputeLayout(float width, bool apply)
            {
                const float pad = 6f;
                float inner = Mathf.Max(60f, width - pad * 2f);
                float y = pad;

                if (apply)
                {
                    AvLay.Place(title.rectTransform, pad, y, inner * 0.5f, HeadH);
                    AvLay.Place(countLabel.rectTransform, pad + inner * 0.5f, y, inner * 0.5f, HeadH);
                }
                y += HeadH + 2f;

                if (activePresetCount > 0)
                {
                    // Balance preset chips across equal-count rows to avoid lone trailing orphans like "LASER".
                    int cols = Mathf.Max(1, Mathf.Min(activePresetCount, Mathf.FloorToInt((inner + Gap) / 76f)));
                    int rows = (activePresetCount + cols - 1) / cols;
                    int perRow = (activePresetCount + rows - 1) / rows;
                    float cw = AvFlowMath.ColumnWidth(inner, perRow, Gap);
                    for (int i = 0; i < activePresetCount && i < presetChips.Count; i++)
                    {
                        int r = i / perRow;
                        int col = i % perRow;
                        if (apply) AvLay.Place(presetChips[i].Rect, pad + col * (cw + Gap), y + r * (ChipH + Gap), cw, ChipH);
                    }
                    y += rows * (ChipH + Gap);
                }

                if (apply)
                {
                    float keyW = 36f;
                    float kx = pad;
                    for (int i = 0; i < 3; i++)
                    {
                        AvLay.Place(slotKeys[i].Rect, kx, y, keyW, BtnH);
                        kx += keyW + Gap;
                    }
                    float rem = Mathf.Max(1f, pad + inner - kx - Gap * 3f);
                    float bw = rem / 4f;
                    AvLay.Place(saveAsBtn.Rect, kx, y, bw, BtnH); kx += bw + Gap;
                    AvLay.Place(overwriteBtn.Rect, kx, y, bw, BtnH); kx += bw + Gap;
                    AvLay.Place(renameBtn.Rect, kx, y, bw, BtnH); kx += bw + Gap;
                    AvLay.Place(deleteBtn.Rect, kx, y, bw, BtnH);
                }
                return y + BtnH + pad;
            }

            public override void Restyle()
            {
                frame.Paint(GlassKit.Card(), GlassKit.Hairline().WithAlpha(0.55f));
                title.color = countLabel.color = AvInk.Dim;
                for (int i = 0; i < presetChips.Count; i++) presetChips[i].Restyle();
                for (int i = 0; i < 3; i++) slotKeys[i].Restyle();
                saveAsBtn.Restyle(); overwriteBtn.Restyle(); renameBtn.Restyle(); deleteBtn.Restyle();
            }
        }

        private static string NativeTargetLabel(TargetListSelector_ToggleButton entry)
        {
            if (entry != null && entry.label != null && !string.IsNullOrEmpty(entry.label.text))
            {
                return entry.label.text.Replace("\n", " ").ToUpperInvariant() switch
                {
                    "AIR" => "AIRCRAFT",
                    "MSL" => "MISSILES",
                    "GND" => "GROUND",
                    "BLD" => "BUILDINGS",
                    "SHP" => "SHIPS",
                    var s => s,
                };
            }
            return NativeLabel(entry, MfdStrings.Chrome.TgtFilterFallback);
        }

        private static string TargetUnitLabel(Unit unit)
        {
            if (unit == null) return MfdStrings.Targets.UnknownTarget;
            string code = unit.definition == null ? MfdStrings.Chrome.TgtUnitFallback : unit.definition.code;
            string name = string.IsNullOrEmpty(unit.unitName) ? code : unit.unitName;
            return (string.IsNullOrEmpty(name) ? MfdStrings.Targets.Unit : name).ToUpperInvariant();
        }
    }
}
