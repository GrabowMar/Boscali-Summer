using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Command.Domain;
using BoscaliSummer.Features.Command.Runtime;

namespace BoscaliSummer.Features.Command.Presentation.MapUi;

internal static partial class VanillaMfdRebuild
{
    private sealed class TargetPresenter : Presenter
    {
        private enum EditMode { None, SaveAs, Rename }

        private readonly TargetListSelector selector;
        private readonly List<Unit> selectedUnits = new List<Unit>();
        private readonly List<TargetPresetSnapshot> catalog = new List<TargetPresetSnapshot>();
        private readonly List<TargetCandidate> candidates = new List<TargetCandidate>(128);
        private readonly List<Unit>[] targetGroups = { new List<Unit>(16), new List<Unit>(16), new List<Unit>(16) };
        private static readonly int[] RangeSteps = { 0, 10, 25, 50, 100 };
        private static readonly string[] UnitFallback = { "AIRCRAFT", "MISSILES", "GROUND", "BUILDINGS", "SHIPS" };
        private static readonly (AvIcon Icon, string Label)[] Pages = { (AvIcon.Target, "Targets"), (AvIcon.Filter, "Filter") };

        private AvSection selectedSection, contactsSection, presetSection, sideSection, typeSection, vehicleSection, cameraSection;
        private HeldTargetTable heldTable;
        private KnownContactsTable contactsTable;
        private ReachStripPart reachStrip;
        private CameraReadoutPart cameraReadout;
        private ProfileKeyHeaderPart headerKeyBar;
        private AvSegmented filterModeBar;
        private MfdPagingGrid presetGrid, factionGrid, unitGrid, vehicleGrid;
        private MfdPagingGrid[] filterGrids;
        private AvPart[] targetFilterParts;
        private AvControl dropAll, storeToggle, weaponReach, saveAs, updatePreset, renamePreset, deletePreset, laser, resetFilters;
        private AvControl cameraCapture, cameraCall, cameraClear;
        private AvButtons storeBar;
        private AvControl[] storeGroup, recallGroup, rangeChoice, slotKeys;
        private PresetEditor editorPart;
        private AvNote filterNote;
        private HudPriority hudPriority;
        private AvMetric[] tiles;

        private float nextCandidateScan, echoUntil, confirmDeleteUntil;
        private int cameraStamp = -1, catalogVersion = -1, catalogStamp = -1, activeStamp = -1, sentenceStamp = int.MinValue;
        private int filterSubTab;
        private bool storeExpanded;
        private ulong renderedHeldSig, renderedCandSig;
        private int renderedFilterSig;
        private bool hasRenderedHeld, hasRenderedCand, hasRenderedFilter;
        private string cameraArmed, activePreset = MfdTargetPresets.Names[0], selectedPreset = "";
        private string echo, confirmDelete, activeCached = TargetPresetLibrary.CustomProfile, sentence = "";
        private EditMode editorMode = EditMode.None;
        private readonly Func<int, string> presetLabelFn, presetSubFn, presetDetailFn, factionLabelFn, factionDetailFn, unitLabelFn, unitDetailFn, vehicleLabelFn, vehicleDetailFn;
        private readonly Func<int, bool> presetSelectedFn, factionSelectedFn, unitSelectedFn, vehicleSelectedFn;
        private readonly Func<int, Sprite> vehicleIconFn;
        private readonly Action<int> presetClickFn, factionClickFn, unitClickFn, vehicleClickFn;
        private bool cachedPresetHud;

        private const int HeldVisible = 6, ContactsVisible = 8;

        public TargetPresenter(MFDScreen screen, TargetListSelector selector) : base(screen, VanillaMfdPanelId.Tgt)
        {
            this.selector = selector;
            presetLabelFn = i => i == 0 ? "Follow HUD" : LibraryLabel(i - 1);
            presetSelectedFn = i => i == 0 ? cachedPresetHud : !cachedPresetHud && catalog[i - 1] != null && catalog[i - 1].Name == activePreset;
            presetClickFn = i => { if (i == 0) ToggleFollowHud(); else ApplyCatalog(i - 1); };
            presetSubFn = i => i == 0 ? "" : LibrarySub(i - 1);
            presetDetailFn = i =>
            {
                if (i == 0) return "Follow HUD: the target list lists whatever the HUD mode shows. Click again to set the filter yourself.";
                TargetPresetSnapshot preset = catalog[i - 1];
                if (preset == null) return null;
                return preset.Name + " — " + (TargetPresetRuntime.IsBuiltIn(i - 1)
                    ? MfdTargetPresets.Descriptions[i - 1] : TargetPresetRules.Summary(preset)) + " · Click to apply.";
            };
            factionLabelFn = i => NativeTargetLabel(this.selector.toggleFactionItems[i]);
            factionSelectedFn = i => EntryStatus(this.selector.toggleFactionItems, i);
            factionClickFn = i => Switch(this.selector.toggleFactionItems, i, false);
            factionDetailFn = i => EntryDetail(this.selector.toggleFactionItems, i);
            unitLabelFn = i => NativeTargetLabel(this.selector.toggleUnitTypesItems[i]);
            unitSelectedFn = i => EntryStatus(this.selector.toggleUnitTypesItems, i);
            unitClickFn = i => Switch(this.selector.toggleUnitTypesItems, i, false);
            unitDetailFn = i => EntryDetail(this.selector.toggleUnitTypesItems, i);
            vehicleLabelFn = i => NativeTargetLabel(this.selector.toggleVehicleTypesItems[i]);
            vehicleSelectedFn = i => EntryStatus(this.selector.toggleVehicleTypesItems, i);
            vehicleClickFn = i => Switch(this.selector.toggleVehicleTypesItems, i, false);
            vehicleIconFn = i => EntryIcon(this.selector.toggleVehicleTypesItems, i);
            vehicleDetailFn = i => EntryDetail(this.selector.toggleVehicleTypesItems, i);
        }

        private static bool EntryStatus(List<TargetListSelector_ToggleButton> entries, int i) =>
            entries != null && i >= 0 && i < entries.Count && entries[i] != null && entries[i].status;

        private static Sprite EntryIcon(List<TargetListSelector_ToggleButton> entries, int i) =>
            entries != null && i >= 0 && i < entries.Count && entries[i] != null && entries[i].image != null ? entries[i].image.sprite : null;

        private static string EntryDetail(List<TargetListSelector_ToggleButton> entries, int i)
        {
            string label = entries != null && i >= 0 && i < entries.Count ? NativeTargetLabel(entries[i]) : "FILTER";
            return (FilterNote(label) ?? label) + ". Click to list or unlist it; right click lists only this one.";
        }

        protected override (AvIcon Icon, string Label)[] TabItems => Pages;

        protected override string[] TabTips { get; } =
        {
            "Targets: the targets you hold, the contacts your side knows, and the camera mark you can call an operation onto.",
            "Filter: what is allowed onto the target list, and which contact types the HUD marks in full in each HUD mode.",
        };

        protected override void BuildContent()
        {
            headerKeyBar = new ProfileKeyHeaderPart(Console.Root, CurrentQuickSlot, ApplyQuickSlot);
            Console.HeaderRight(headerKeyBar, 224f);

            tiles = Console.Metrics("Held", "Contacts", "Profile", "Mark");
            foreach (AvMetric t in tiles) t.Set("—", "", 0f, AvState.Inert);
            BuildTargetsPage(CreatePage());
            BuildFilterPage(CreatePage());
            SyncFilterVisibility();
            Console.Orders(0, "Click a known contact to add it to your targets; click a held target to drop it.");
            Console.Orders(1, "A contact is listed only when its side and its type are both lit.");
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
                Echo("Key " + (slot + 1) + " is unassigned — assign on Filter tab");
                RequestRefresh();
                return;
            }
            EnsureCatalog();
            int index = TargetPresetRuntime.IndexOfCatalogName(name);
            if (index >= 0 && index < catalog.Count) ApplyCatalog(index);
            else Echo("Saved profile " + name + " missing");
        }

        protected override void OnPageChanged(int index)
        {
            CancelDeleteConfirm();
            CloseEditor();
            hasRenderedHeld = hasRenderedCand = hasRenderedFilter = false;
            RequestRefresh();
        }

        protected override void RefreshContent()
        {
            headerKeyBar?.Refresh();
            RefreshMark();
            if (Console.CurrentPage == 1 && filterSubTab == 1) hudPriority.Refresh();

            if (!Ready)
            {
                SetFilterInput(false);
                sentenceStamp = int.MinValue;
                hasRenderedHeld = hasRenderedCand = hasRenderedFilter = false;
                filterNote.Set("Waiting for the target filters.");
                return;
            }

            if (confirmDelete != null && Time.unscaledTime > confirmDeleteUntil)
            {
                confirmDelete = null;
                Echo("Delete cancelled");
            }

            activePreset = CachedActive();
            EnsureCatalog();
            TrackSelectedPreset();
            SetFilterInput(true);
            headerKeyBar?.Refresh();

            RefreshHeld();
            RefreshContacts();
            if (Console.CurrentPage == 1)
            {
                filterModeBar?.Refresh();
                if (filterSubTab == 0)
                {
                    RefreshFilter();
                    filterNote.Set(FilterSentence());
                }
            }

            tiles[0].Set(selectedUnits.Count.ToString(), "", 0f, selectedUnits.Count > 0 ? AvState.Ready : AvState.Inert);
            tiles[1].Set(candidates.Count.ToString(), "", 0f, AvState.Info);
            tiles[2].Set(activePreset, "", 0f, AvState.Ready);
        }

        protected override string AmbientStatus()
        {
            if (!string.IsNullOrEmpty(echo) && Time.unscaledTime < echoUntil) return echo;
            if (Console.CurrentPage == 0) return "Click a contact to add · a held target to drop";
            return filterSubTab == 0
                ? "Lit = listed · right click keeps only that one"
                : "Choose a HUD mode, open gates, then tap types";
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
        }

        private void BuildTargetsPage(AvFlow page)
        {
            selectedSection = page.Section(AvIcon.Target, "Held targets", "none held");
            heldTable = page.Add(new HeldTargetTable(page.Content, DropHeld, page.RequestRelayout));

            AvControl[] grp = MakeButtons(page,
                new ButtonSpec("Drop all", () => { if (Ready) { selector.DeselectAll(); RequestRefresh(); } }, AvButtonStyle.Default, AvIcon.Eraser,
                    "Drop every held target."),
                new ButtonSpec("Group 1", () => RecallGroup(0), AvButtonStyle.Default, AvIcon.UsersGroup, GroupRecallHelp(1)),
                new ButtonSpec("Group 2", () => RecallGroup(1), AvButtonStyle.Default, AvIcon.UsersGroup, GroupRecallHelp(2)),
                new ButtonSpec("Group 3", () => RecallGroup(2), AvButtonStyle.Default, AvIcon.UsersGroup, GroupRecallHelp(3)),
                new ButtonSpec("Store", ToggleStoreRow, AvButtonStyle.Toggle, AvIcon.Plus,
                    "Store the currently held targets into Group 1, 2 or 3."));
            dropAll = grp[0];
            recallGroup = new[] { grp[1], grp[2], grp[3] };
            storeToggle = grp[4];

            storeBar = MakeButtonBar(page,
                new ButtonSpec("Store 1", () => StoreGroup(0), AvButtonStyle.Default, AvIcon.Plus, GroupStoreHelp(1)),
                new ButtonSpec("Store 2", () => StoreGroup(1), AvButtonStyle.Default, AvIcon.Plus, GroupStoreHelp(2)),
                new ButtonSpec("Store 3", () => StoreGroup(2), AvButtonStyle.Default, AvIcon.Plus, GroupStoreHelp(3)));
            storeGroup = storeBar.Controls;
            storeBar.SetShown(false);

            contactsSection = page.Section(AvIcon.Eye, "Known contacts", "nearest first");
            reachStrip = page.Add(new ReachStripPart(page.Content, SetRange, ToggleWeaponReach));
            rangeChoice = reachStrip.RangeButtons;
            weaponReach = reachStrip.ReachButton;

            contactsTable = page.Add(new KnownContactsTable(page.Content, ToggleCandidate, page.RequestRelayout));

            cameraSection = page.Section(AvIcon.Camera, "Camera mark", "only you");
            var camCard = page.Add(new AvCard(page.Content, page.Ticker, page.Inner, brackets: true));
            AvFlow cf = camCard.Flow;
            cameraReadout = cf.Add(new CameraReadoutPart(cf.Content));
            AvControl[] actions = MakeButtons(cf,
                new ButtonSpec("Mark", () => { SupportFrontState.CameraTarget.Capture(); RequestRefresh(); }, AvButtonStyle.Default, AvIcon.Camera),
                new ButtonSpec("Clear", () => { SupportFrontState.CameraTarget.Clear(); RequestRefresh(); }, AvButtonStyle.Default, AvIcon.Eraser),
                new ButtonSpec("Call at mark", () => { SupportFrontState.CameraTarget.CallAtMark(); RequestRefresh(); }, AvButtonStyle.Primary, AvIcon.CurrentLocation));
            cameraCapture = actions[0];
            cameraClear = actions[1];
            cameraCall = actions[2];
        }

        private void ToggleStoreRow()
        {
            storeExpanded = !storeExpanded;
            storeToggle.Latched = storeExpanded;
            storeBar.SetShown(storeExpanded);
            Console.Page(0)?.RequestRelayout();
        }

        private static string GroupStoreHelp(int n) => "Store: keep the held targets (up to 32) as group " + n + ", replacing what it held.";
        private static string GroupRecallHelp(int n) => "Group " + n + ": replace the held targets with the ones stored in this group.";
        private static string RangeHelp(int km) => "List only contacts within " + km + " km of your aircraft.";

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

            if (Console.CurrentPage == 0)
            {
                ulong heldSig = ComputeHeldSig();
                if (!hasRenderedHeld || heldSig != renderedHeldSig)
                {
                    renderedHeldSig = heldSig;
                    hasRenderedHeld = true;
                    heldTable.Bind(selectedUnits, map);
                }
            }
            selectedSection.SetCaption(selectedUnits.Count > 0 ? selectedUnits.Count + " held · click to drop" : "none held");

            bool any = selectedUnits.Count > 0;
            dropAll.Interactable = any;
            dropAll.Help = any ? "Drop every held target." : "No held targets to drop.";
            storeToggle.Interactable = any;
            for (int i = 0; i < targetGroups.Length; i++)
            {
                List<Unit> group = targetGroups[i];
                for (int j = group.Count - 1; j >= 0; j--)
                    if (group[j] == null || group[j].disabled) group.RemoveAt(j);
                storeGroup[i].Interactable = any;
                recallGroup[i].Interactable = group.Count > 0;
                recallGroup[i].Label = "Group " + (i + 1) + (group.Count > 0 ? " · " + group.Count : "");
            }
        }

        private void RefreshContacts()
        {
            var settings = TargetPresetRuntime.Settings;
            if (settings == null) return;
            int step = Mathf.Max(0, Array.IndexOf(RangeSteps, settings.TargetRangeKm.Value));
            for (int i = 0; i < rangeChoice.Length; i++) rangeChoice[i].Latched = i == step;
            weaponReach.Latched = settings.TargetWeaponOnly.Value;
            if (Console.CurrentPage != 0) return;

            CombatHUD hud = SceneSingleton<CombatHUD>.i;
            bool flying = hud != null && hud.aircraft != null && !hud.aircraft.disabled;
            contactsTable.SetEmptyState(flying);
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
                contactsTable.Bind(candidates, selectedUnits);
                contactsSection.SetCaption(flying ? candidates.Count + " · nearest first · click to add" : "no aircraft");
            }
        }

        private static ulong Mix(ulong hash, ulong value) => (hash ^ value) * 1099511628211UL;

        private ulong ComputeHeldSig()
        {
            ulong hash = Mix(14695981039346656037UL, (ulong)selectedUnits.Count);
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
            FactionMode.Friendly => "FRIENDLY",
            FactionMode.Enemy => "HOSTILE",
            _ => "UNKNOWN",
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
            if (unit == null || unit.definition == null) return "UNIT";
            return DefinitionClassWord(unit.definition, plural: false, fallback: "UNIT") switch
            {
                "AIRCRAFT" => "AIR",
                "GROUND" => "GND",
                "BUILDING" => "BLD",
                "SHIP" => "SHP",
                "MISSILE" => "MSL",
                var s => s,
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

        private static string ClassWord(Unit unit) =>
            DefinitionClassWord(unit.definition, plural: false, fallback: "UNIT");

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
                int insert = candidates.Count;
                for (int j = 0; j < candidates.Count; j++)
                    if (candidates[j].DistanceKm > distance) { insert = j; break; }
                if (insert >= 128) continue;
                Vector3 offset = known - own;
                candidates.Insert(insert, new TargetCandidate
                {
                    Unit = unit,
                    DistanceKm = distance,
                    BearingDeg = ((Mathf.RoundToInt(Mathf.Atan2(offset.x, offset.z) * Mathf.Rad2Deg) % 360) + 360) % 360,
                    Side = SideWord(unit),
                });
                if (candidates.Count > 128) candidates.RemoveAt(128);
            }
        }

        private void ToggleCandidate(int index)
        {
            if (!Ready || index < 0 || index >= candidates.Count) return;
            Unit unit = candidates[index].Unit;
            if (unit == null) return;
            if (selectedUnits.Contains(unit))
            {
                selector.ForceDeselect(unit);
                Echo("DROPPED " + TargetUnitLabel(unit));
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
                ? "ADDED " + TargetUnitLabel(unit)
                : "CONTACT NOT AVAILABLE TO THE TARGET LIST");
            RequestRefresh();
        }

        private void DropHeld(int index)
        {
            if (!Ready || index < 0 || index >= selectedUnits.Count) return;
            Unit unit = selectedUnits[index];
            if (unit == null) return;
            selector.ForceDeselect(unit);
            Echo("DROPPED " + TargetUnitLabel(unit));
            RequestRefresh();
        }

        private void StoreGroup(int slot)
        {
            if (slot < 0 || slot >= targetGroups.Length || selectedUnits.Count == 0) return;
            List<Unit> group = targetGroups[slot];
            group.Clear();
            for (int i = 0; i < selectedUnits.Count && group.Count < 32; i++)
                if (selectedUnits[i] != null && !group.Contains(selectedUnits[i])) group.Add(selectedUnits[i]);
            Echo("STORED " + group.Count + " TARGETS IN GROUP " + (slot + 1));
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
            if (eligible.Count == 0) { Echo("GROUP " + (slot + 1) + ": THE FILTER ALLOWS NONE OF ITS TARGETS"); return; }
            selector.DeselectAll();
            for (int i = 0; i < eligible.Count; i++) hud.SelectUnit(eligible[i]);
            int recalled = 0;
            for (int i = 0; i < eligible.Count; i++)
                if (hud.GetTargetList().Contains(eligible[i])) recalled++;
            Echo("RECALLED " + recalled + " TARGETS FROM GROUP " + (slot + 1));
            RequestRefresh();
        }

        private void BuildFilterPage(AvFlow page)
        {
            var filterParts = new List<AvPart>(16);
            filterModeBar = page.Add(AvSegmented.Strip(page.Content, new[] { "Target filter", "HUD markers" },
                () => filterSubTab, SetFilterSubTab));
            filterModeBar.Options[0].Help = "Target Filter: saved profiles, side/type/vehicle scope and quick keys.";
            filterModeBar.Options[1].Help = "HUD Markers: HUD priority modes, category gates and full-marker types.";

            presetSection = page.Section(AvIcon.Bookmark, "Profiles", SavedNote());
            presetGrid = AddGrid(page, 3, 3, rowHeight: 40f, words: false);
            filterParts.Add(presetSection);
            filterParts.Add(presetGrid);

            AvButtons actionBar = MakeButtonBar(page,
                new ButtonSpec("Save as", BeginSaveAs, AvButtonStyle.Default, AvIcon.Plus,
                    "Save as: store the switches below as a new named profile. Names are A-Z, 0-9, up to 14 characters."),
                new ButtonSpec("Overwrite", UpdateSelected, AvButtonStyle.Default, AvIcon.Refresh),
                new ButtonSpec("Rename", BeginRename, AvButtonStyle.Default, AvIcon.Pencil),
                new ButtonSpec("Delete", PressDelete, AvButtonStyle.Danger, AvIcon.X));
            saveAs = actionBar.Controls[0];
            updatePreset = actionBar.Controls[1];
            renamePreset = actionBar.Controls[2];
            deletePreset = actionBar.Controls[3];
            filterParts.Add(actionBar);

            AvButtons keyBar = MakeButtonBar(page,
                new ButtonSpec("Key 1", () => PressSlot(0), AvButtonStyle.Toggle, AvIcon.Bookmark),
                new ButtonSpec("Key 2", () => PressSlot(1), AvButtonStyle.Toggle, AvIcon.Bookmark),
                new ButtonSpec("Key 3", () => PressSlot(2), AvButtonStyle.Toggle, AvIcon.Bookmark));
            slotKeys = keyBar.Controls;
            filterParts.Add(keyBar);

            editorPart = page.Add(new PresetEditor(page, CommitEdit, CancelEdit));
            filterParts.Add(editorPart);

            sideSection = page.Section(AvIcon.Shield, "Side", "lit = listed");
            factionGrid = AddGrid(page, 2, 1, pager: false, rowHeight: 56f, tile: true, words: false,
                glyphs: i => FilterGlyph(selector == null ? null : selector.toggleFactionItems, i, i == 0 ? "FRIENDLY" : i == 1 ? "ENEMY" : ""),
                onRightClick: i => Switch(selector.toggleFactionItems, i, only: true));
            filterParts.Add(sideSection);
            filterParts.Add(factionGrid);

            typeSection = page.Section(AvIcon.LayersSubtract, "Type", "lit = listed");
            unitGrid = AddGrid(page, 5, 1, pager: false, rowHeight: 56f, tile: true, words: false,
                glyphs: i => FilterGlyph(selector == null ? null : selector.toggleUnitTypesItems, i, i >= 0 && i < UnitFallback.Length ? UnitFallback[i] : ""),
                onRightClick: i => Switch(selector.toggleUnitTypesItems, i, only: true));
            filterParts.Add(typeSection);
            filterParts.Add(unitGrid);

            vehicleSection = page.Section(AvIcon.Stack2, "Ground vehicles", "narrows ground");
            vehicleGrid = AddGrid(page, 5, 2, pager: false, rowHeight: 56f, tile: true, words: false,
                glyphs: i => VehicleGlyph(selector != null && selector.toggleVehicleTypesItems != null && i >= 0 && i < selector.toggleVehicleTypesItems.Count
                    ? NativeTargetLabel(selector.toggleVehicleTypesItems[i]) : "", i),
                onRightClick: i => Switch(selector.toggleVehicleTypesItems, i, only: true));

            AvButtons extraBar = MakeButtonBar(page,
                new ButtonSpec("Lased only", () =>
                {
                    if (!Ready) return;
                    CancelDeleteConfirm();
                    selector.toggleLaser.Toggle();
                    selector.NeedUpdateIcons();
                    RequestRefresh();
                }, AvButtonStyle.Toggle, AvIcon.Bolt, "Lased only: list only targets that are being lased right now."),
                new ButtonSpec("List everything", () =>
                {
                    if (!Ready) return;
                    CancelDeleteConfirm();
                    selector.ResetFilters();
                    selector.NeedUpdateIcons();
                    Echo("Filter reset");
                    RequestRefresh();
                }, AvButtonStyle.Default, AvIcon.Refresh, "List everything: light every side, type and vehicle and turn Lased only off."));
            laser = extraBar.Controls[0];
            resetFilters = extraBar.Controls[1];
            filterParts.Add(extraBar);

            filterNote = page.Add(new AvNote(page.Content, "Waiting for the target filters."));
            filterParts.Add(filterNote);
            targetFilterParts = filterParts.ToArray();

            hudPriority = new HudPriority(page, RequestRefresh);
        }

        private void SetFilterSubTab(int index)
        {
            int next = index == 1 ? 1 : 0;
            if (filterSubTab == next) return;
            filterSubTab = next;
            CancelDeleteConfirm();
            CloseEditor();
            SyncFilterVisibility();
            Console.Orders(1, filterSubTab == 0
                ? "A contact is listed only when its side and its type are both lit."
                : "Choose a HUD mode, open gates, then tap vehicle or structure pills.");
            RequestRefresh();
        }

        private void SyncFilterVisibility()
        {
            bool targetTab = filterSubTab == 0;
            for (int i = 0; targetFilterParts != null && i < targetFilterParts.Length; i++)
                targetFilterParts[i]?.SetShown(targetTab);
            bool ground = targetTab && (!Ready || GroundOpen());
            vehicleSection?.SetShown(ground);
            vehicleGrid?.SetShown(ground);
            hudPriority?.SetShown(!targetTab);
            Console.Page(1)?.RequestRelayout();
        }

        private void RefreshFilter()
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

            presetSection.SetCaption(SavedNote());

            presetGrid.SetData(catalog.Count + 1,
                presetLabelFn, presetSelectedFn, presetClickFn,
                subs: presetSubFn, details: presetDetailFn);
            DecorateGridCells(presetGrid, catalog.Count + 1, presetSelectedFn, setGlyph: true);

            bool inCatalog = TargetPresetRuntime.IndexOfCatalogName(selectedPreset) >= 0;
            for (int slot = 0; slot < slotKeys.Length; slot++)
            {
                string name = TargetPresetRuntime.QuickSlotName(slot);
                string key = KeyLabel(TargetPresetRuntime.Key(slot));
                bool mine = name.Length > 0 && name == selectedPreset;
                slotKeys[slot].Label = key + " · " + (name.Length == 0 ? "EMPTY" : name);
                slotKeys[slot].Latched = mine;
                slotKeys[slot].Help = mine ? "Quick key " + key + " applies " + name + " while flying. Click to free the key."
                    : inCatalog ? "Put " + selectedPreset + " on quick key " + key + (name.Length == 0 ? "." : ", replacing " + name + ".")
                    : "Apply a profile first, then pick its quick key.";
            }

            int facCount = selector.toggleFactionItems == null ? 0 : selector.toggleFactionItems.Count;
            factionGrid.SetData(facCount,
                factionLabelFn, factionSelectedFn, factionClickFn, details: factionDetailFn);
            DecorateGridCells(factionGrid, facCount, factionSelectedFn, setGlyph: false);

            int unitCount = selector.toggleUnitTypesItems == null ? 0 : selector.toggleUnitTypesItems.Count;
            unitGrid.SetData(unitCount,
                unitLabelFn, unitSelectedFn, unitClickFn, details: unitDetailFn);
            DecorateGridCells(unitGrid, unitCount, unitSelectedFn, setGlyph: false);

            int vehCount = selector.toggleVehicleTypesItems == null ? 0 : selector.toggleVehicleTypesItems.Count;
            vehicleGrid.SetData(vehCount,
                vehicleLabelFn, vehicleSelectedFn, vehicleClickFn, icons: vehicleIconFn, details: vehicleDetailFn);
            DecorateGridCells(vehicleGrid, vehCount, vehicleSelectedFn, setGlyph: false);
            bool ground = filterSubTab == 0 && GroundOpen();
            vehicleSection.SetShown(ground);
            vehicleGrid.SetShown(ground);
            laser.Latched = selector.toggleLaser.status;
        }

        private static void DecorateGridCells(MfdPagingGrid grid, int total, Func<int, bool> isSelected, bool setGlyph)
        {
            if (grid == null) return;
            Color select = GlassKit.Select();
            for (int slot = 0; ; slot++)
            {
                AvCell cell = grid.CellAt(slot);
                if (cell == null) break;
                int idx = grid.CurrentIndex(slot);
                if (idx < 0 || idx >= total) continue;
                bool lit = isSelected != null && isSelected(idx);
                if (setGlyph) cell.SetGlyph(idx == 0 ? AvIcon.Focus2 : AvIcon.Bookmark);
                Transform frameTf = cell.Rect != null ? cell.Rect.Find("Frame") : null;
                if (frameTf != null && frameTf.TryGetComponent<AvFrame>(out var frame))
                    frame.SetBracket(lit ? 3.5f : 0f, lit ? select.WithAlpha(0.70f) : Color.clear);
            }
        }

        private void ToggleFollowHud()
        {
            if (!Ready) return;
            CancelDeleteConfirm();
            selector.toggleFollowHUD.Toggle();
            selector.NeedUpdateIcons();
            RequestRefresh();
        }

        private bool GroundOpen()
        {
            List<TargetListSelector_ToggleButton> types = selector.toggleUnitTypesItems;
            for (int i = 0; i < types.Count; i++)
                if (NativeTargetLabel(types[i]) == "GROUND") return types[i].status;
            return true;
        }

        private string FilterSentence()
        {
            if (sentenceStamp == activeStamp) return sentence;
            sentenceStamp = activeStamp;
            string sides = OpenWords(selector.toggleFactionItems, out int sideOpen, "BOTH SIDES");
            string types = OpenWords(selector.toggleUnitTypesItems, out int typeOpen, "EVERY TYPE");
            if (sideOpen == 0 || typeOpen == 0)
                return sentence = "NOTHING IS LISTED. Light at least one side and one type.";
            var text = new System.Text.StringBuilder(selector.toggleFollowHUD.status ? "FOLLOWING THE HUD: " : "LISTING: ");
            text.Append(sides).Append(" · ").Append(types);
            if (GroundOpen())
            {
                string vehicles = OpenWords(selector.toggleVehicleTypesItems, out _, null);
                if (vehicles != null) text.Append(" · VEHICLES: ").Append(vehicles);
            }
            if (selector.toggleLaser.status) text.Append(" · LASED ONLY");
            return sentence = text.Append('.').ToString();
        }

        private static string OpenWords(List<TargetListSelector_ToggleButton> entries, out int open, string allOpen)
        {
            int total = entries.Count;
            open = CountEnabled(entries, static e => e.status);
            if (open == total) return allOpen;
            if (open == 0) return "NONE";
            bool listOpen = open * 2 <= total;
            var text = new System.Text.StringBuilder(listOpen ? "" : "ALL BUT ");
            bool first = true;
            for (int i = 0; i < total; i++)
            {
                if ((entries[i] != null && entries[i].status) != listOpen) continue;
                if (!first) text.Append(", ");
                text.Append(NativeTargetLabel(entries[i]));
                first = false;
            }
            return text.ToString();
        }

        private static AvIcon FilterGlyph(List<TargetListSelector_ToggleButton> entries, int index, string fallback = "") =>
            CategoryGlyph(entries != null && index >= 0 && index < entries.Count ? NativeTargetLabel(entries[index]) : fallback, AvIcon.Circle);

        private string SavedNote() => TargetPresetRuntime.Library.Count + " / " + TargetPresetLibrary.MaxCustomPresets + " SAVED";
        private static string KeyLabel(KeyCode key) => key == KeyCode.None ? "NO KEY" : key.ToString().ToUpperInvariant();

        private sealed class PresetEditor : AvPart
        {
            private readonly AvFlow page;
            private readonly TMPro.TMP_Text label;
            private readonly AvField field;
            private readonly AvControl confirm, cancel;
            private bool visible;

            public PresetEditor(AvFlow flow, Action commit, Action cancelAction)
            {
                page = flow;
                Rect = AvLay.Child(flow.Content, "Editor");
                label = AvText.Make(Rect, "Label", AvTextRole.Micro, "");
                field = new AvField(Rect, "A-Z 0-9, 14 characters", TargetPresetLibrary.MaxNameLength, _ => commit());
                confirm = AvControl.Make(Rect, new AvControl.Spec("CONFIRM", commit, AvButtonStyle.Primary));
                cancel = AvControl.Make(Rect, new AvControl.Spec("CANCEL", cancelAction, AvButtonStyle.Toggle));
                AvLay.Show(Rect, false);
            }

            public string Text { get => field.Text; set => field.Text = value; }

            public void Show(string labelText)
            {
                label.text = labelText ?? "";
                visible = true;
                AvLay.Show(Rect, true);
                page.RequestRelayout();
            }

            public void Hide()
            {
                if (!visible) return;
                visible = false;
                AvLay.Show(Rect, false);
                page.RequestRelayout();
            }

            public override float Measure(float width) => visible ? 18f + AvGridTokens.Row : 0f;

            public override void Place(AvSlot s)
            {
                base.Place(s);
                if (!visible) return;
                AvLay.Place(label, 0f, 0f, s.W, 16f);
                float okW = 90f, cancelW = 90f, gap = AvGridTokens.Gap;
                float fieldW = Mathf.Max(80f, s.W - okW - cancelW - gap * 2f);
                field.Place(new AvSlot(0f, 18f, fieldW, AvGridTokens.Row));
                AvLay.Place(confirm.Rect, fieldW + gap, 18f, okW, AvGridTokens.Row);
                AvLay.Place(cancel.Rect, fieldW + gap * 2f + okW, 18f, cancelW, AvGridTokens.Row);
            }

            public override void Restyle()
            {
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
                Echo("KEY " + key + " FREED");
            }
            else if (TargetPresetRuntime.AssignQuickSlot(selectedPreset, slot)) Echo(selectedPreset + " ON KEY " + key);
            else Echo("APPLY A PROFILE FIRST, THEN PICK ITS KEY");
            RequestRefresh();
        }

        private string LibraryLabel(int index)
        {
            TargetPresetSnapshot preset = catalog[index];
            if (preset == null) return "";
            for (int slot = 0; slot < TargetPresetLibrary.SlotCount; slot++)
                if (TargetPresetRuntime.QuickSlotName(slot) == preset.Name)
                    return preset.Name + "  [" + KeyLabel(TargetPresetRuntime.Key(slot)) + "]";
            return preset.Name;
        }

        private string LibrarySub(int index)
        {
            TargetPresetSnapshot preset = catalog[index];
            if (preset == null) return "";
            if (preset.Name == selectedPreset && preset.Name != activePreset) return "CHANGED";
            return TargetPresetRuntime.IsBuiltIn(index) ? "" : "SAVED";
        }

        private void ApplyCatalog(int index)
        {
            if (!Ready || index < 0 || index >= catalog.Count) return;
            CancelDeleteConfirm();
            TargetPresetSnapshot preset = catalog[index];
            if (preset == null) return;
            TargetPresetRuntime.Apply(selector, preset);
            selectedPreset = preset.Name;
            Echo("APPLIED " + preset.Name);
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
            OpenEditor(EditMode.SaveAs, "SAVE THE FILTER AS");
        }

        private void BeginRename()
        {
            if (!Ready) return;
            TargetPresetSnapshot preset = SelectedCustom();
            if (preset == null) return;
            CancelDeleteConfirm();
            editorPart.Text = preset.Name;
            OpenEditor(EditMode.Rename, "RENAME " + preset.Name);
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
            Echo("EDIT CANCELLED");
            RequestRefresh();
        }

        private void CommitEdit()
        {
            if (editorMode == EditMode.None) return;
            string name = TargetPresetRules.SanitiseName(editorPart.Text);
            if (name.Length == 0)
            {
                Echo("NAME REQUIRED — A-Z, 0-9, 14 CHARACTERS");
                RequestRefresh();
                return;
            }

            if (editorMode == EditMode.SaveAs)
            {
                TargetPresetSaveResult result = TargetPresetRuntime.SaveCurrent(selector, name, false);
                if (result == TargetPresetSaveResult.Ok)
                {
                    selectedPreset = name;
                    Echo("SAVED " + name);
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
                    Echo("NO CHANGE");
                    RequestRefresh();
                    return;
                }
                if (!TargetPresetRuntime.Rename(selectedPreset, name))
                {
                    Echo("RENAME REJECTED — NAME IN USE OR RESERVED");
                    RequestRefresh();
                    return;
                }
                Echo("RENAMED TO " + name);
                selectedPreset = name;
            }

            CloseEditor();
            RequestRefresh();
        }

        private static string SaveMessage(TargetPresetSaveResult result, string name) => result switch
        {
            TargetPresetSaveResult.NameInUse => name + " EXISTS — USE OVERWRITE TO REPLACE IT",
            TargetPresetSaveResult.LibraryFull => "LIBRARY FULL (" + TargetPresetLibrary.MaxCustomPresets + " MAX) — DELETE ONE FIRST",
            TargetPresetSaveResult.ReservedName => name + " IS A BUILT-IN PROFILE NAME",
            TargetPresetSaveResult.NotReady => "WAITING FOR TARGET FILTERS",
            _ => "NAME REQUIRED — A-Z, 0-9, 14 CHARACTERS",
        };

        private void UpdateSelected()
        {
            if (!Ready) return;
            CancelDeleteConfirm();
            TargetPresetSnapshot preset = SelectedCustom();
            if (preset == null) return;
            TargetPresetSaveResult result = TargetPresetRuntime.SaveCurrent(selector, preset.Name, true);
            Echo(result == TargetPresetSaveResult.Ok ? "OVERWROTE " + preset.Name : SaveMessage(result, preset.Name));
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
                Echo("DELETE " + preset.Name + "? PRESS DELETE AGAIN");
                RequestRefresh();
                return;
            }

            TargetPresetRuntime.Delete(preset.Name);
            confirmDelete = null;
            selectedPreset = "";
            Echo("DELETED " + preset.Name);
            RequestRefresh();
        }

        private void CancelDeleteConfirm()
        {
            if (confirmDelete == null) return;
            confirmDelete = null;
            Echo("DELETE CANCELLED");
        }

        private void RefreshMark()
        {
            if (cameraCapture == null) return;
            if (!SupportFrontState.CameraTarget.Available)
            {
                if (cameraStamp == -2) return;
                cameraStamp = -2;
                const string offline = "Camera marking is unavailable: the support module or its observation source is not installed.";
                cameraCapture.Interactable = cameraCall.Interactable = cameraClear.Interactable = false;
                cameraCapture.Help = cameraCall.Help = cameraClear.Help = offline;
                cameraSection.SetCaption("offline");
                cameraReadout.Sync(false, false, false, default, 0, "None");
                tiles[3].Set("—", "OFF", 0f, AvState.Inert);
                return;
            }

            bool view = SupportFrontState.CameraTarget.CanCapture, marked = SupportFrontState.CameraTarget.HasMark;
            string armedName = SupportFrontState.CameraTarget.ArmedActionName;
            bool armed = !string.IsNullOrEmpty(armedName);
            int left = marked ? Mathf.RoundToInt(Mathf.Max(0f, 120f - Mathf.Max(0f, SupportFrontState.CameraTarget.AgeSeconds))) : 0;
            ObservationPoint pt = marked ? SupportFrontState.CameraTarget.Mark : default;
            int stamp = (view ? 1 : 0) | (marked ? 2 : 0) | (armed ? 4 : 0) | (SupportFrontState.CameraTarget.CanCallAtMark ? 8 : 0) | (left << 4);
            if (stamp == cameraStamp && armedName == cameraArmed) return;
            cameraStamp = stamp;
            cameraArmed = armedName;

            tiles[3].Set(marked ? AvNum.Fixed(left, 0) + " s" : "None", "",
                marked ? Mathf.Clamp01(1f - SupportFrontState.CameraTarget.AgeSeconds / 120f) : 0f, marked ? AvState.Ready : AvState.Inert);
            cameraSection.SetCaption(view ? "camera live" : "no camera view");
            cameraReadout.Sync(true, view, marked, pt, left, armed ? armedName : "None");

            cameraCapture.Interactable = view;
            cameraCall.Interactable = SupportFrontState.CameraTarget.CanCallAtMark;
            cameraClear.Interactable = marked;
            cameraCapture.Help = view ? "Record the surface point under the targeting camera. A mark lapses after 120 seconds."
                : "Needs a live targeting camera view on your aircraft.";
            cameraCall.Help = !marked ? "Take a mark first."
                : !armed ? "Arm an operation on Ops first."
                : "Deliver the armed operation onto this mark.";
            cameraClear.Help = marked ? "Clear the mark." : "No mark to clear.";
        }

        private void Switch(List<TargetListSelector_ToggleButton> entries, int index, bool only)
        {
            if (!Ready || entries == null || index < 0 || index >= entries.Count || entries[index] == null) return;
            CancelDeleteConfirm();
            if (only) selector.SetOnlyItem(entries[index]);
            else entries[index].Toggle();
            selector.NeedUpdateIcons();
            RequestRefresh();
        }

        private bool Ready => TargetPresetRuntime.Ready(selector);

        private void SetFilterInput(bool enabled)
        {
            filterGrids ??= new[] { presetGrid, factionGrid, unitGrid, vehicleGrid };
            for (int i = 0; i < filterGrids.Length; i++) filterGrids[i].SetInteractable(enabled);
            foreach (AvControl control in rangeChoice) control.Interactable = enabled;
            foreach (AvControl control in slotKeys) control.Interactable = enabled;
            weaponReach.Interactable = laser.Interactable = resetFilters.Interactable = saveAs.Interactable = enabled;
            if (!enabled)
            {
                editorMode = EditMode.None;
                editorPart.Hide();
                confirmDelete = null;
                dropAll.Interactable = false;
                storeToggle.Interactable = false;
                foreach (AvControl control in storeGroup) control.Interactable = false;
                foreach (AvControl control in recallGroup) control.Interactable = false;
            }

            bool custom = enabled && SelectedCustom() != null;
            updatePreset.Interactable = renamePreset.Interactable = deletePreset.Interactable = custom;
            string wait = enabled ? "Apply one of your saved profiles first. Built-in profiles are fixed." : "Waiting for the target filters.";
            updatePreset.Help = custom ? "Overwrite " + selectedPreset + " with the switches as they stand." : wait;
            renamePreset.Help = custom ? "Rename " + selectedPreset + "." : wait;
            deletePreset.Help = custom ? "Delete " + selectedPreset + ". Asks for a second press." : wait;
        }

        private sealed class ProfileKeyHeaderPart : AvPart
        {
            private const float SegW = 114f, Gap = 8f, SegH = 32f;
            private readonly TMP_Text label;
            private readonly AvSegmented seg;

            public ProfileKeyHeaderPart(RectTransform parent, Func<int> getter, Action<int> set)
            {
                Rect = AvLay.Child(parent, "ProfileKeyHeader");
                label = AvText.Make(Rect, "Label", AvTextRole.Micro, "PROFILE KEY", TextAlignmentOptions.MidlineRight);
                AvText.Fit(label, false);
                seg = AvSegmented.Strip(Rect, new[] { "1", "2", "3" }, getter, set);
                Restyle();
            }

            public void Refresh() => seg.Refresh();

            public override float Measure(float width) => SegH;

            public override void Place(AvSlot s)
            {
                base.Place(s);
                float lw = Mathf.Max(40f, s.W - SegW - Gap);
                AvLay.Place(label.rectTransform, 0f, 0f, lw, s.H);
                seg.Place(new AvSlot(s.W - SegW, (s.H - SegH) * 0.5f, SegW, SegH));
            }

            public override void Restyle()
            {
                label.color = AvStyleHost.FuiInk("row-sub", AvInk.Dim);
                seg.Restyle();
            }
        }

        private sealed class ReachStripPart : AvPart
        {
            private const float RowH = 28f, Gap = 4f;
            private readonly AvControl[] rangeButtons = new AvControl[5];
            private readonly AvControl reachButton;
            private readonly Image divider;

            public AvControl[] RangeButtons => rangeButtons;
            public AvControl ReachButton => reachButton;

            public ReachStripPart(RectTransform parent, Action<int> setRange, Action toggleReach)
            {
                Rect = AvLay.Child(parent, "ReachStrip");
                reachButton = AvControl.Make(Rect, new AvControl.Spec("Reach", toggleReach, AvButtonStyle.Toggle, AvIcon.Target), "pill");
                reachButton.SingleLine();
                reachButton.SetRadius(14f);
                reachButton.Help = "Reach: list only contacts the selected weapon can engage right now.";
                divider = AvLay.Solid(Rect, "Divider", GlassKit.Hairline());
                string[] labels = { "All", "10 km", "25 km", "50 km", "100 km" };
                for (int i = 0; i < labels.Length; i++)
                {
                    int idx = i;
                    rangeButtons[i] = AvControl.Make(Rect, new AvControl.Spec(labels[i], () => setRange(idx), AvButtonStyle.Tab), "pill");
                    rangeButtons[i].SingleLine();
                    rangeButtons[i].SetRadius(14f);
                    rangeButtons[i].Help = i == 0 ? "Any range: list every known contact, however far." : RangeHelp(RangeSteps[i]);
                }
            }

            public override float Measure(float width) => RowH;

            public override void Place(AvSlot s)
            {
                base.Place(s);
                float reachW = Mathf.Clamp(reachButton.PreferredWidth, 68f, 88f);
                AvLay.Place(reachButton.Rect, 0f, 0f, reachW, RowH);
                float sepX = reachW + 6f;
                AvLay.Place(divider.rectTransform, sepX, 6f, 1f, RowH - 12f);
                float x = sepX + 7f;
                float avail = Mathf.Max(100f, s.W - x - Gap * (rangeButtons.Length - 1));
                for (int i = 0; i < rangeButtons.Length; i++)
                {
                    float w = Mathf.Min(Mathf.Max(42f, rangeButtons[i].PreferredWidth), avail / (rangeButtons.Length - i));
                    AvLay.Place(rangeButtons[i].Rect, x, 0f, w, RowH);
                    x += w + Gap;
                    avail -= w;
                }
            }

            public override void Restyle()
            {
                reachButton.Restyle();
                divider.color = GlassKit.Hairline();
                for (int i = 0; i < rangeButtons.Length; i++) rangeButtons[i].Restyle();
            }
        }

        private sealed class HeldTargetTable : AvPart
        {
            private const float RowH = 32f, PagerH = 28f, EmptyH = 54f;
            private readonly AvFrame frame;
            private readonly HeldRow[] rows = new HeldRow[HeldVisible];
            private readonly TMP_Text emptyIcon, emptyTitle, emptySub, pageLabel;
            private readonly AvControl prevBtn, nextBtn;
            private readonly Action<int> onDrop;
            private readonly Action relayout;
            private readonly List<Unit> units = new List<Unit>(HeldVisible);
            private int pageIndex, totalCount;

            private sealed class HeldRow : MonoBehaviour, IPointerClickHandler
            {
                public AvFrame Frame;
                public Image Rule;
                public App6Graphic Shape;
                public TMP_Text Name, Tag, Range, Drop;
                public int Index;
                public Action<int> OnClick;

                public void OnPointerClick(PointerEventData _) => OnClick?.Invoke(Index);
            }

            public HeldTargetTable(RectTransform parent, Action<int> onDrop, Action relayout)
            {
                this.onDrop = onDrop;
                this.relayout = relayout;
                Rect = AvLay.Child(parent, "HeldTable");
                frame = AvFrame.Add(Rect, "Frame", default);
                frame.Radius = 4f; frame.Stroke = 0f; frame.Bracket = 0f;
                AvLay.Fill(frame.rectTransform);
                emptyIcon = AvIcons.Make(Rect, AvIcon.Target, 16f, Color.white);
                emptyTitle = AvText.Make(Rect, "EmptyTitle", AvTextRole.Head, "No targets held", TextAlignmentOptions.MidlineLeft);
                AvText.Fit(emptyTitle, false);
                emptySub = AvText.Make(Rect, "EmptySub", AvTextRole.ProseSmall, "Pick a contact below or lock on the map", TextAlignmentOptions.MidlineLeft);
                AvText.Fit(emptySub, false);

                for (int i = 0; i < HeldVisible; i++)
                {
                    RectTransform rowRect = AvLay.Child(Rect, "Row " + i);
                    AvFrame rowFrame = AvFrame.Add(rowRect, "Back", default);
                    rowFrame.Radius = 0f; rowFrame.Stroke = 0f; rowFrame.Bracket = 0f;
                    AvLay.Fill(rowFrame.rectTransform);
                    rowFrame.Paint(Color.clear, Color.clear);

                    HeldRow row = rowRect.gameObject.AddComponent<HeldRow>();
                    rowFrame.raycastTarget = true;
                    row.Frame = rowFrame;
                    row.Rule = AvLay.Solid(rowRect, "Rule", GlassKit.Hairline());
                    row.Shape = App6Graphic.Make(rowRect, "Shape", App6Kind.Hostile);
                    row.Name = AvText.Make(rowRect, "Name", AvTextRole.Prose, "", TextAlignmentOptions.MidlineLeft);
                    row.Tag = AvText.Make(rowRect, "Tag", AvTextRole.Micro, "", TextAlignmentOptions.Center);
                    row.Range = AvText.Make(rowRect, "Range", AvTextRole.DataSmall, "", TextAlignmentOptions.MidlineRight);
                    row.Drop = AvText.Make(rowRect, "Drop", AvTextRole.DataStrong, "×", TextAlignmentOptions.Center);
                    AvText.Fit(row.Name, false);
                    rows[i] = row;
                    AvLay.Show(rowRect, false);
                }

                prevBtn = AvControl.Make(Rect, new AvControl.Spec("‹ Prev", () => Step(-1), AvButtonStyle.Default), "sm");
                pageLabel = AvText.Make(Rect, "Page", AvTextRole.Micro, "", TextAlignmentOptions.Center);
                nextBtn = AvControl.Make(Rect, new AvControl.Spec("Next ›", () => Step(1), AvButtonStyle.Default), "sm");
                AvLay.Show(prevBtn.Rect, false);
                AvLay.Show(pageLabel.rectTransform, false);
                AvLay.Show(nextBtn.Rect, false);
                Restyle();
            }

            private void Step(int delta)
            {
                int pages = Mathf.Max(1, Mathf.CeilToInt(totalCount / (float)HeldVisible));
                int next = Mathf.Clamp(pageIndex + delta, 0, pages - 1);
                if (next == pageIndex) return;
                pageIndex = next;
                relayout?.Invoke();
            }

            public void Bind(List<Unit> selected, DynamicMap map)
            {
                int oldRows = VisibleRowCount();
                totalCount = selected.Count;
                int pages = Mathf.Max(1, Mathf.CeilToInt(totalCount / (float)HeldVisible));
                if (pageIndex >= pages) pageIndex = pages - 1;
                units.Clear();
                int start = pageIndex * HeldVisible;
                for (int i = 0; i < HeldVisible && start + i < totalCount; i++) units.Add(selected[start + i]);

                bool empty = totalCount == 0;
                AvLay.Show(emptyIcon, empty);
                AvLay.Show(emptyTitle, empty);
                AvLay.Show(emptySub, empty);
                CombatHUD hud = SceneSingleton<CombatHUD>.i;
                bool canRange = map != null && map.HQ != null && hud != null && hud.aircraft != null;
                GlobalPosition own = canRange ? hud.aircraft.GlobalPosition() : default;

                for (int i = 0; i < HeldVisible; i++)
                {
                    HeldRow row = rows[i];
                    bool active = i < units.Count;
                    AvLay.Show((RectTransform)row.transform, active);
                    if (!active) continue;
                    Unit u = units[i];
                    row.Index = start + i;
                    row.OnClick = onDrop;
                    App6Kind kind = UnitApp6Kind(u);
                    row.Shape.Kind = kind;
                    row.Shape.color = App6Graphic.ColorFor(kind);
                    row.Name.text = TargetUnitLabel(u);
                    row.Tag.text = ClassTag(u);
                    if (canRange && map.HQ.TryGetKnownPosition(u, out GlobalPosition at))
                    {
                        float km = FastMath.Distance(own, at) / 1000f;
                        row.Range.text = float.IsFinite(km) ? AvNum.Fixed(km, 1) + " km" : "—";
                    }
                    else row.Range.text = "—";
                }

                bool paged = totalCount > HeldVisible;
                AvLay.Show(prevBtn.Rect, paged);
                AvLay.Show(pageLabel.rectTransform, paged);
                AvLay.Show(nextBtn.Rect, paged);
                if (paged)
                {
                    pageLabel.text = (pageIndex + 1) + " / " + pages;
                    prevBtn.Interactable = pageIndex > 0;
                    nextBtn.Interactable = pageIndex < pages - 1;
                }
                if (VisibleRowCount() != oldRows) relayout?.Invoke();
            }

            private int VisibleRowCount() => totalCount == 0 ? 1 : units.Count;

            public override float Measure(float width) =>
                (totalCount == 0 ? EmptyH : units.Count * RowH) + (totalCount > HeldVisible ? PagerH + 6f : 0f);

            public override void Place(AvSlot s)
            {
                base.Place(s);
                float bodyH = totalCount == 0 ? EmptyH : units.Count * RowH;
                AvLay.Place(frame.rectTransform, 0f, 0f, s.W, bodyH);
                AvLay.Place(emptyIcon, 12f, (EmptyH - 16f) * 0.5f, 16f, 16f);
                float emptyTextW = Mathf.Max(80f, s.W - 48f);
                AvLay.Place(emptyTitle, 36f, 9f, emptyTextW, 18f);
                AvLay.Place(emptySub, 36f, 28f, emptyTextW, 16f);
                for (int i = 0; i < units.Count; i++)
                {
                    float y = i * RowH;
                    HeldRow row = rows[i];
                    AvLay.Place((RectTransform)row.transform, 0f, y, s.W, RowH);
                    AvLay.Place(row.Rule.rectTransform, 10f, RowH - 1f, s.W - 20f, 1f);
                    row.Rule.gameObject.SetActive(i < units.Count - 1);
                    AvLay.Place(row.Shape.rectTransform, 10f, (RowH - 14f) * 0.5f, 16f, 14f);
                    AvLay.Place(row.Name, 32f, 0f, Mathf.Max(60f, s.W - 156f), RowH);
                    AvLay.Place(row.Tag, s.W - 120f, 0f, 34f, RowH);
                    AvLay.Place(row.Range, s.W - 84f, 0f, 54f, RowH);
                    AvLay.Place(row.Drop, s.W - 26f, 0f, 22f, RowH);
                }
                if (totalCount > HeldVisible)
                {
                    float py = bodyH + 6f;
                    AvLay.Place(prevBtn.Rect, 0f, py, 68f, PagerH);
                    AvLay.Place(pageLabel, 72f, py, s.W - 144f, PagerH);
                    AvLay.Place(nextBtn.Rect, s.W - 68f, py, 68f, PagerH);
                }
            }

            public override void Restyle()
            {
                frame.Paint(GlassKit.Card(), Color.clear);
                Color ink = AvStyleHost.FuiInk("ink", AvInk.Ink);
                Color sub = AvStyleHost.FuiInk("row-sub", AvInk.Dim);
                emptyIcon.color = AvInk.Muted;
                emptyTitle.color = ink;
                emptySub.color = sub;
                Color picked = GlassKit.Picked();
                Color hair = GlassKit.Hairline();
                for (int i = 0; i < HeldVisible; i++)
                {
                    rows[i].Name.color = picked;
                    rows[i].Tag.color = sub;
                    rows[i].Range.color = ink;
                    rows[i].Drop.color = sub;
                    rows[i].Rule.color = hair;
                }
                pageLabel.color = sub;
                prevBtn.Restyle();
                nextBtn.Restyle();
            }
        }

        private sealed class KnownContactsTable : AvPart
        {
            private const float RowH = 32f, PagerH = 28f, EmptyH = 92f;
            private readonly AvFrame frame;
            private readonly AvVector emptyScope;
            private readonly ContactRow[] rows = new ContactRow[ContactsVisible];
            private readonly TMP_Text emptyIcon, emptyReadout, emptyTitle, emptySub, pageLabel;
            private readonly AvControl prevBtn, nextBtn;
            private readonly Action<int> onPick;
            private readonly Action relayout;
            private int pageIndex, totalCount, visibleCount, scopeGen = -1;
            private float scopeW, scopeH;
            private bool emptyFlying = true, emptyInit, scopeFlying;

            private sealed class ContactRow : MonoBehaviour, IPointerClickHandler
            {
                public AvFrame Frame;
                public Image Rule;
                public App6Graphic Shape;
                public TMP_Text ClassIcon, Name, Tag, Range, Bearing, Action;
                public int Index;
                public bool Picked;
                public Action<int> OnClick;

                public void OnPointerClick(PointerEventData _) => OnClick?.Invoke(Index);
            }

            public KnownContactsTable(RectTransform parent, Action<int> onPick, Action relayout)
            {
                this.onPick = onPick;
                this.relayout = relayout;
                Rect = AvLay.Child(parent, "ContactsTable");
                frame = AvFrame.Add(Rect, "Frame", default);
                frame.Radius = 4f; frame.Stroke = 0f; frame.Bracket = 0f;
                AvLay.Fill(frame.rectTransform);
                emptyScope = AvVector.Create(Rect, "EmptyScope", 192);
                emptyIcon = AvIcons.Make(Rect, AvIcon.Radar2, 14f, Color.white);
                emptyReadout = AvText.Make(Rect, "EmptyReadout", AvTextRole.Micro, "[RDR // DATALINK SCANNING]", TextAlignmentOptions.MidlineLeft);
                AvText.Fit(emptyReadout, false);
                emptyTitle = AvText.Make(Rect, "EmptyTitle", AvTextRole.Head, "No contacts within filter", TextAlignmentOptions.MidlineLeft);
                AvText.Fit(emptyTitle, false);
                emptySub = AvText.Make(Rect, "EmptySub", AvTextRole.ProseSmall, "Datalink scanning · widen range or check Filter", TextAlignmentOptions.TopLeft, true);
                AvText.Fit(emptySub, true);

                for (int i = 0; i < ContactsVisible; i++)
                {
                    RectTransform rowRect = AvLay.Child(Rect, "Contact " + i);
                    AvFrame rowFrame = AvFrame.Add(rowRect, "Back", default);
                    rowFrame.Radius = 0f; rowFrame.Stroke = 0f; rowFrame.Bracket = 0f;
                    AvLay.Fill(rowFrame.rectTransform);

                    ContactRow row = rowRect.gameObject.AddComponent<ContactRow>();
                    rowFrame.raycastTarget = true;
                    row.Frame = rowFrame;
                    row.Rule = AvLay.Solid(rowRect, "Rule", GlassKit.Hairline());
                    row.Shape = App6Graphic.Make(rowRect, "Shape", App6Kind.Hostile);
                    row.ClassIcon = AvIcons.Make(rowRect, AvIcon.Plane, 13f, Color.white);
                    row.Name = AvText.Make(rowRect, "Name", AvTextRole.Prose, "", TextAlignmentOptions.MidlineLeft);
                    row.Tag = AvText.Make(rowRect, "Tag", AvTextRole.Micro, "", TextAlignmentOptions.Center);
                    row.Range = AvText.Make(rowRect, "Range", AvTextRole.DataSmall, "", TextAlignmentOptions.MidlineRight);
                    row.Bearing = AvText.Make(rowRect, "Bearing", AvTextRole.DataSmall, "", TextAlignmentOptions.MidlineRight);
                    row.Action = AvText.Make(rowRect, "Action", AvTextRole.DataStrong, "+", TextAlignmentOptions.Center);
                    AvText.Fit(row.Name, false);
                    rows[i] = row;
                    AvLay.Show(rowRect, false);
                }

                prevBtn = AvControl.Make(Rect, new AvControl.Spec("‹ Prev", () => Step(-1), AvButtonStyle.Default), "sm");
                pageLabel = AvText.Make(Rect, "Page", AvTextRole.Micro, "", TextAlignmentOptions.Center);
                nextBtn = AvControl.Make(Rect, new AvControl.Spec("Next ›", () => Step(1), AvButtonStyle.Default), "sm");
                AvLay.Show(prevBtn.Rect, false);
                AvLay.Show(pageLabel.rectTransform, false);
                AvLay.Show(nextBtn.Rect, false);
                Restyle();
            }

            public void SetEmptyState(bool flying)
            {
                if (emptyInit && emptyFlying == flying) return;
                emptyInit = true;
                emptyFlying = flying;
                AvText.Set(emptyReadout, flying ? "[RDR // DATALINK SCANNING]" : "[RDR // STANDBY]");
                AvText.Set(emptyTitle, flying ? "No contacts within filter" : "No active aircraft");
                AvText.Set(emptySub, flying
                    ? "Datalink scanning · widen range or adjust Filter"
                    : "Take off or enter a cockpit to scan datalink contacts");
                Color stateCol = flying ? AvInk.State(AvState.Info) : AvInk.Muted;
                emptyIcon.color = stateCol;
                emptyReadout.color = stateCol;
                if (totalCount == 0)
                {
                    frame.SetBracket(4f, stateCol.WithAlpha(0.45f));
                    DrawEmptyScope(force: true);
                }
            }

            private void Step(int delta)
            {
                int pages = Mathf.Max(1, Mathf.CeilToInt(totalCount / (float)ContactsVisible));
                int next = Mathf.Clamp(pageIndex + delta, 0, pages - 1);
                if (next == pageIndex) return;
                pageIndex = next;
                relayout?.Invoke();
            }

            public void Bind(List<TargetCandidate> cands, List<Unit> held)
            {
                int prevVis = visibleCount;
                totalCount = cands.Count;
                int pages = Mathf.Max(1, Mathf.CeilToInt(totalCount / (float)ContactsVisible));
                if (pageIndex >= pages) pageIndex = pages - 1;
                int start = pageIndex * ContactsVisible;
                visibleCount = Mathf.Clamp(totalCount - start, 0, ContactsVisible);
                bool empty = totalCount == 0;
                AvBind.Active(emptyScope, empty);
                AvLay.Show(emptyIcon, empty);
                AvLay.Show(emptyReadout, empty);
                AvLay.Show(emptyTitle, empty);
                AvLay.Show(emptySub, empty);
                frame.SetBracket(empty ? 4f : 0f, (emptyFlying ? AvInk.State(AvState.Info) : AvInk.Muted).WithAlpha(0.45f));
                if (empty) DrawEmptyScope(force: false);

                Color picked = GlassKit.Picked();
                Color raised = GlassKit.Raised();
                Color ink = AvStyleHost.FuiInk("ink", AvInk.Ink);
                Color select = GlassKit.Select();

                for (int i = 0; i < ContactsVisible; i++)
                {
                    ContactRow row = rows[i];
                    bool active = i < visibleCount;
                    AvLay.Show((RectTransform)row.transform, active);
                    if (!active) continue;
                    TargetCandidate c = cands[start + i];
                    bool isPicked = c.Unit != null && held.Contains(c.Unit);
                    row.Index = start + i;
                    row.Picked = isPicked;
                    row.OnClick = onPick;
                    row.Frame.SetLeftBar(isPicked ? 3f : 0f, picked);
                    row.Frame.Paint(isPicked ? raised : Color.clear, Color.clear);
                    App6Kind kind = UnitApp6Kind(c.Unit);
                    Color kindCol = App6Graphic.ColorFor(kind);
                    row.Shape.Kind = kind;
                    row.Shape.color = kindCol;
                    AvIcons.Set(row.ClassIcon, UnitClassIcon(c.Unit), 13f);
                    row.ClassIcon.color = isPicked ? picked : kindCol;
                    row.Name.text = TargetUnitLabel(c.Unit);
                    row.Name.color = isPicked ? picked : ink;
                    row.Tag.text = ClassTag(c.Unit);
                    row.Range.text = AvNum.Fixed(c.DistanceKm, 1) + " km";
                    row.Bearing.text = c.BearingDeg.ToString("000") + "°";
                    row.Action.text = isPicked ? "✓" : "+";
                    row.Action.color = isPicked ? picked : select;
                }

                bool paged = totalCount > ContactsVisible;
                AvLay.Show(prevBtn.Rect, paged);
                AvLay.Show(pageLabel.rectTransform, paged);
                AvLay.Show(nextBtn.Rect, paged);
                if (paged)
                {
                    pageLabel.text = (pageIndex + 1) + " / " + pages;
                    prevBtn.Interactable = pageIndex > 0;
                    nextBtn.Interactable = pageIndex < pages - 1;
                }
                if (visibleCount != prevVis) relayout?.Invoke();
            }

            public override float Measure(float width) =>
                (totalCount == 0 ? EmptyH : visibleCount * RowH) + (totalCount > ContactsVisible ? PagerH + 6f : 0f);

            public override void Place(AvSlot s)
            {
                base.Place(s);
                float bodyH = totalCount == 0 ? EmptyH : visibleCount * RowH;
                AvLay.Place(frame.rectTransform, 0f, 0f, s.W, bodyH);
                const float scopeCx = 48f;
                AvLay.Place(emptyIcon, scopeCx - 7f, (EmptyH - 14f) * 0.5f, 14f, 14f);
                float emptyTextX = 92f;
                float emptyTextW = Mathf.Max(80f, s.W - emptyTextX - 12f);
                AvLay.Place(emptyReadout, emptyTextX, 14f, emptyTextW, 15f);
                AvLay.Place(emptyTitle, emptyTextX, 31f, emptyTextW, 18f);
                AvLay.Place(emptySub, emptyTextX, 51f, emptyTextW, 30f);
                if (totalCount == 0)
                {
                    bool resized = !Mathf.Approximately(scopeW, s.W) || !Mathf.Approximately(scopeH, bodyH);
                    scopeW = s.W;
                    scopeH = bodyH;
                    if (resized) DrawEmptyScope(force: true);
                }
                for (int i = 0; i < visibleCount; i++)
                {
                    float y = i * RowH;
                    ContactRow row = rows[i];
                    AvLay.Place((RectTransform)row.transform, 0f, y, s.W, RowH);
                    AvLay.Place(row.Rule.rectTransform, 10f, RowH - 1f, s.W - 20f, 1f);
                    row.Rule.gameObject.SetActive(i < visibleCount - 1);
                    AvLay.Place(row.Shape.rectTransform, 10f, (RowH - 14f) * 0.5f, 16f, 14f);
                    AvLay.Place(row.ClassIcon.rectTransform, 30f, (RowH - 14f) * 0.5f, 14f, 14f);
                    AvLay.Place(row.Name, 48f, 0f, Mathf.Max(60f, s.W - 212f), RowH);
                    AvLay.Place(row.Tag, s.W - 160f, 0f, 34f, RowH);
                    AvLay.Place(row.Range, s.W - 124f, 0f, 54f, RowH);
                    AvLay.Place(row.Bearing, s.W - 68f, 0f, 38f, RowH);
                    AvLay.Place(row.Action, s.W - 26f, 0f, 22f, RowH);
                }
                if (totalCount > ContactsVisible)
                {
                    float py = bodyH + 6f;
                    AvLay.Place(prevBtn.Rect, 0f, py, 68f, PagerH);
                    AvLay.Place(pageLabel, 72f, py, s.W - 144f, PagerH);
                    AvLay.Place(nextBtn.Rect, s.W - 68f, py, 68f, PagerH);
                }
            }

            public override void Restyle()
            {
                frame.Paint(GlassKit.Card(), Color.clear);
                Color ink = AvStyleHost.FuiInk("ink", AvInk.Ink);
                Color sub = AvStyleHost.FuiInk("row-sub", AvInk.Dim);
                Color stateCol = emptyFlying ? AvInk.State(AvState.Info) : AvInk.Muted;
                emptyIcon.color = stateCol;
                emptyReadout.color = stateCol;
                emptyTitle.color = ink;
                emptySub.color = sub;
                frame.SetBracket(totalCount == 0 ? 4f : 0f, stateCol.WithAlpha(0.45f));
                DrawEmptyScope(force: true);
                Color picked = GlassKit.Picked();
                Color raised = GlassKit.Raised();
                Color select = GlassKit.Select();
                Color hair = GlassKit.Hairline();
                for (int i = 0; i < ContactsVisible; i++)
                {
                    rows[i].Frame.Paint(rows[i].Picked ? raised : Color.clear, Color.clear);
                    rows[i].Frame.SetLeftBar(rows[i].Picked ? 3f : 0f, picked);
                    rows[i].Name.color = rows[i].Picked ? picked : ink;
                    rows[i].Tag.color = sub;
                    rows[i].Range.color = ink;
                    rows[i].Bearing.color = sub;
                    rows[i].Action.color = rows[i].Picked ? picked : select;
                    rows[i].Rule.color = hair;
                }
                pageLabel.color = sub;
                prevBtn.Restyle();
                nextBtn.Restyle();
            }

            private void DrawEmptyScope(bool force)
            {
                if (emptyScope == null || scopeW <= 0f || scopeH <= 0f) return;
                int gen = AvStyleHost.FuiGeneration;
                if (!force && scopeGen == gen && scopeFlying == emptyFlying) return;
                scopeGen = gen;
                scopeFlying = emptyFlying;

                AvQuadBuffer b = emptyScope.Buffer;
                b.Clear();
                const float cx = 48f;
                float cy = scopeH * 0.5f;
                Color baseCol = emptyFlying ? AvInk.State(AvState.Info) : AvInk.Muted;
                Rgba ringCol = baseCol.WithAlpha(emptyFlying ? 0.36f : 0.22f).ToRgba();
                Rgba tickCol = baseCol.WithAlpha(emptyFlying ? 0.58f : 0.30f).ToRgba();
                Rgba hairCol = GlassKit.Hairline().WithAlpha(0.45f).ToRgba();
                Rgba sweepCol = baseCol.WithAlpha(emptyFlying ? 0.65f : 0.25f).ToRgba();

                AvStrokes.DashedRing(b, cx, cy, 32f, 24, 0.55f, 1.1f, ringCol);
                AvStrokes.DashedRing(b, cx, cy, 22f, 16, 0.50f, 1.0f, ringCol);
                AvStrokes.DashedRing(b, cx, cy, 12f, 12, 0.50f, 0.9f, hairCol);

                // Crosshairs with center clearance for Radar2 icon.
                AvStrokes.Line(b, cx - 35f, cy, cx - 10f, cy, 1f, hairCol);
                AvStrokes.Line(b, cx + 10f, cy, cx + 35f, cy, 1f, hairCol);
                AvStrokes.Line(b, cx, cy - 35f, cx, cy - 10f, 1f, hairCol);
                AvStrokes.Line(b, cx, cy + 10f, cx, cy + 35f, 1f, hairCol);

                // 45° bearing ticks around outer range ring.
                for (int i = 0; i < 8; i++)
                {
                    float rad = i * 45f * Mathf.Deg2Rad;
                    float cos = Mathf.Cos(rad), sin = Mathf.Sin(rad);
                    bool cardinal = (i & 1) == 0;
                    float rIn = cardinal ? 27.5f : 29f;
                    float rOut = cardinal ? 34f : 33f;
                    AvStrokes.Line(b, cx + cos * rIn, cy + sin * rIn, cx + cos * rOut, cy + sin * rOut,
                        cardinal ? 1.3f : 1f, cardinal ? tickCol : ringCol);
                }

                // B-scope framing brackets & active scan vector.
                AvStrokes.Bracket(b, cx - 36f, cy - 36f, 72f, 72f, 6f, 1f, hairCol);
                const float sweepRad = 40f * Mathf.Deg2Rad;
                AvStrokes.Line(b, cx + Mathf.Cos(sweepRad) * 10f, cy + Mathf.Sin(sweepRad) * 10f,
                    cx + Mathf.Cos(sweepRad) * 31.5f, cy + Mathf.Sin(sweepRad) * 31.5f, 1.4f, sweepCol);

                emptyScope.Commit();
            }
        }

        private sealed class CameraReadoutPart : AvPart
        {
            private const float TopH = 26f, RowH = 20f, ReticleSize = 54f;
            private readonly InlineChip chip;
            private readonly AvVector tgpVector;
            private readonly TMP_Text tgpTag, podIcon, age;
            private readonly TMP_Text[] keys = new TMP_Text[3];
            private readonly TMP_Text[] vals = new TMP_Text[3];
            private readonly Image[] rules = new Image[2];
            private bool lastAvailable, lastView, lastMarked, tgpInit, placed;
            private int tgpGen = -1;
            private AvSlot lastSlot;

            public CameraReadoutPart(RectTransform parent)
            {
                Rect = AvLay.Child(parent, "CameraReadout");
                chip = new InlineChip(Rect);
                tgpTag = AvText.Make(Rect, "TgpTag", AvTextRole.Micro, "TGP // FLIR", TextAlignmentOptions.Center);
                AvText.Fit(tgpTag, false);
                age = AvText.Make(Rect, "Age", AvTextRole.DataSmall, "—", TextAlignmentOptions.MidlineRight);
                tgpVector = AvVector.Create(Rect, "TgpReticle", 96);
                podIcon = AvIcons.Make(Rect, AvIcon.Crosshair, 12f, Color.white);
                string[] labels = { "Mark", "Range", "Armed operation" };
                for (int i = 0; i < 3; i++)
                {
                    keys[i] = AvText.Make(Rect, "Key " + i, AvTextRole.ProseSmall, labels[i], TextAlignmentOptions.Left);
                    vals[i] = AvText.Make(Rect, "Val " + i, AvTextRole.DataStrong, "—", TextAlignmentOptions.Right);
                    if (i < 2) rules[i] = AvLay.Solid(Rect, "Rule " + i, GlassKit.Hairline());
                }
                Sync(false, false, false, default, 0, "None");
                Restyle();
            }

            public void Sync(bool available, bool view, bool marked, ObservationPoint pt, int leftSec, string armedName)
            {
                chip.Set(!available ? "Offline" : view ? "Camera live" : "No view",
                    !available || !view ? AvState.Inert : AvState.Ready);
                age.text = marked ? AvNum.Fixed(leftSec, 0) + " s left" : "No mark";
                if (!tgpInit || lastAvailable != available || lastView != view || lastMarked != marked)
                {
                    tgpInit = true;
                    lastAvailable = available;
                    lastView = view;
                    lastMarked = marked;
                    DrawTgpReticle(force: true);
                }
                DynamicMap map = SceneSingleton<DynamicMap>.i;
                if (marked)
                {
                    vals[0].text = GlassKit.FormatGridFix(map, new GlobalPosition(pt.X, pt.Y, pt.Z));
                    vals[1].text = pt.Range > 0f ? AvNum.Fixed(pt.Range / 1000f, 1) + " km" : "—";
                }
                else
                {
                    vals[0].text = "NO MARK";
                    vals[1].text = "--.- KM";
                }
                vals[2].text = string.IsNullOrEmpty(armedName) ? "None" : armedName;
                if (placed) ArrangeHeader(lastSlot);
            }

            public override float Measure(float width) => TopH + RowH * 3f + 4f;

            public override void Place(AvSlot s)
            {
                base.Place(s);
                lastSlot = s;
                placed = true;
                ArrangeHeader(s);

                const float pad = 12f;
                float bodyTop = TopH + 2f;
                float bodyH = RowH * 3f;
                AvLay.Place(podIcon.rectTransform, pad + (ReticleSize - 12f) * 0.5f, bodyTop + (bodyH - 12f) * 0.5f, 12f, 12f);

                float textX = pad + ReticleSize + 10f;
                float textW = Mathf.Max(80f, s.W - textX - pad);
                for (int i = 0; i < 3; i++)
                {
                    float y = TopH + i * RowH;
                    AvLay.Place(keys[i], textX, y, textW * 0.46f, RowH);
                    AvLay.Place(vals[i], textX + textW * 0.40f, y, textW * 0.60f, RowH);
                    if (i < 2) AvLay.Place(rules[i].rectTransform, textX, y + RowH - 1f, textW, 1f);
                }
                DrawTgpReticle(force: true);
            }

            private void ArrangeHeader(AvSlot s)
            {
                const float pad = 12f;
                float inner = s.W - pad * 2f;
                float cw = Mathf.Clamp(chip.PreferredWidth() + 8f, 88f, inner * 0.40f);
                chip.Place(new AvSlot(pad, 2f, cw, 22f));
                float tagX = pad + cw + 10f;
                AvLay.Place(tgpTag, tagX, 2f, 82f, 22f);
                float ageX = tagX + 86f;
                AvLay.Place(age, ageX, 2f, Mathf.Max(40f, s.W - pad - ageX), 22f);
            }

            public override void Restyle()
            {
                chip.Restyle();
                Color sub = AvStyleHost.FuiInk("row-sub", AvInk.Dim);
                Color ink = AvStyleHost.FuiInk("ink", AvInk.Ink);
                Color hair = GlassKit.Hairline();
                age.color = sub;
                for (int i = 0; i < 3; i++)
                {
                    keys[i].color = sub;
                    vals[i].color = i == 0 ? GlassKit.Select() : ink;
                    if (i < 2) rules[i].color = hair;
                }
                DrawTgpReticle(force: true);
            }

            private void DrawTgpReticle(bool force = false)
            {
                if (tgpVector == null) return;
                int gen = AvStyleHost.FuiGeneration;
                if (!force && tgpGen == gen) return;
                tgpGen = gen;

                Color accent = lastMarked ? AvInk.State(AvState.Ready)
                    : lastView ? AvInk.State(AvState.Info)
                    : AvInk.Muted;
                tgpTag.color = lastAvailable && lastView ? accent : AvInk.Muted;
                podIcon.color = accent;

                AvQuadBuffer b = tgpVector.Buffer;
                b.Clear();
                const float cx = 12f + ReticleSize * 0.5f;
                const float cy = 32f;
                Rgba retCol = accent.WithAlpha(lastMarked ? 0.85f : lastView ? 0.62f : 0.38f).ToRgba();
                Rgba hairCol = GlassKit.Hairline().WithAlpha(0.55f).ToRgba();

                // Outer EO/IR sight bezel & corner brackets
                AvStrokes.Bracket(b, cx - 25f, cy - 25f, 50f, 50f, 6f, 1.1f, retCol);
                AvStrokes.DashedRing(b, cx, cy, 19f, 20, 0.55f, 1.0f, hairCol);
                AvStrokes.Bracket(b, cx - 11f, cy - 11f, 22f, 22f, 4.5f, 1.1f, retCol);

                // FLIR stadiametric crosshair lines with center aperture
                AvStrokes.Line(b, cx - 24f, cy, cx - 9f, cy, 1.0f, retCol);
                AvStrokes.Line(b, cx + 9f, cy, cx + 24f, cy, 1.0f, retCol);
                AvStrokes.Line(b, cx, cy - 24f, cx, cy - 9f, 1.0f, retCol);
                AvStrokes.Line(b, cx, cy + 9f, cx, cy + 24f, 1.0f, retCol);

                // Elevation stadia tick marks
                AvStrokes.Line(b, cx - 4f, cy + 15f, cx + 4f, cy + 15f, 0.9f, hairCol);
                AvStrokes.Line(b, cx - 4f, cy - 15f, cx + 4f, cy - 15f, 0.9f, hairCol);
                tgpVector.Commit();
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
            return NativeLabel(entry, "FILTER");
        }

        private static string TargetUnitLabel(Unit unit)
        {
            if (unit == null) return "UNKNOWN TARGET";
            string code = unit.definition == null ? "UNIT" : unit.definition.code;
            string name = string.IsNullOrEmpty(unit.unitName) ? code : unit.unitName;
            return (string.IsNullOrEmpty(name) ? "UNIT" : name).ToUpperInvariant();
        }
    }
}
