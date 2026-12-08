using System;
using System.Collections.Generic;
using UnityEngine;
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
        private static readonly (AvIcon Icon, string Label)[] Pages = { (AvIcon.Target, "TARGETS"), (AvIcon.Filter, "FILTER") };

        private AvSection selectedSection, contactsSection, presetSection, vehicleSection, cameraSection;
        private MfdPagingGrid selectedGrid, candidateGrid, presetGrid, factionGrid, unitGrid, vehicleGrid;
        private MfdPagingGrid[] filterGrids;
        private AvControl dropAll, weaponReach, saveAs, updatePreset, renamePreset, deletePreset, laser, resetFilters;
        private AvControl cameraCapture, cameraCall, cameraClear;
        private AvControl[] storeGroup, recallGroup, rangeChoice, slotKeys;
        private PresetEditor editorPart;
        private AvNote filterNote;
        private HudPriority hudPriority;
        private AvMetric[] tiles;

        private float nextCandidateScan, echoUntil, confirmDeleteUntil;
        private int cameraStamp = -1, catalogVersion = -1, catalogStamp = -1, activeStamp = -1, sentenceStamp = int.MinValue;
        private ulong renderedHeldSig, renderedCandSig;
        private int renderedFilterSig;
        private bool hasRenderedHeld, hasRenderedCand, hasRenderedFilter;
        private string cameraArmed, activePreset = MfdTargetPresets.Names[0], selectedPreset = "";
        private string echo, confirmDelete, activeCached = TargetPresetLibrary.CustomProfile, sentence = "";
        private EditMode editorMode = EditMode.None;
        private readonly Func<int, bool> alwaysTrueFn;
        private readonly Func<int, string> heldLabelFn, heldDetailFn, heldSubFn, candLabelFn, candDetailFn, candSubFn;
        private readonly Func<int, string> presetLabelFn, presetSubFn, presetDetailFn, factionLabelFn, factionDetailFn, unitLabelFn, unitDetailFn, vehicleLabelFn, vehicleDetailFn;
        private readonly Func<int, bool> candSelectedFn, presetSelectedFn, factionSelectedFn, unitSelectedFn, vehicleSelectedFn;
        private readonly Func<int, Sprite> heldIconFn, candIconFn, vehicleIconFn;
        private readonly Action<int> heldClickFn, candClickFn, presetClickFn, factionClickFn, unitClickFn, vehicleClickFn;
        private bool cachedPresetHud;

        private const int HeldVisible = 6, ContactsVisible = 8;

        public TargetPresenter(MFDScreen screen, TargetListSelector selector) : base(screen, VanillaMfdPanelId.Tgt)
        {
            this.selector = selector;
            alwaysTrueFn = _ => true;
            heldLabelFn = i => TargetUnitLabel(selectedUnits[i]);
            heldClickFn = DropHeld;
            heldIconFn = i => selectedUnits[i].definition == null ? null : selectedUnits[i].definition.mapIcon;
            heldDetailFn = i => TargetUnitLabel(selectedUnits[i]) + ". Click to drop it from your targets.";
            heldSubFn = i => TrackSub(selectedUnits[i]);
            candLabelFn = i => TargetUnitLabel(candidates[i].Unit);
            candSelectedFn = i => selectedUnits.Contains(candidates[i].Unit);
            candClickFn = ToggleCandidate;
            candIconFn = i => candidates[i].Unit.definition == null ? null : candidates[i].Unit.definition.mapIcon;
            candDetailFn = i => TargetUnitLabel(candidates[i].Unit) +
                (selectedUnits.Contains(candidates[i].Unit) ? ". Held. Click to drop it." : ". Click to add it to your targets.");
            candSubFn = i => AvNum.Fixed(candidates[i].DistanceKm, 1) + " KM · BRG " + candidates[i].BearingDeg.ToString("000") +
                " · " + candidates[i].Side + " · " + ClassWord(candidates[i].Unit);
            presetLabelFn = i => i == 0 ? "FOLLOW HUD" : LibraryLabel(i - 1);
            presetSelectedFn = i => i == 0 ? cachedPresetHud : !cachedPresetHud && catalog[i - 1] != null && catalog[i - 1].Name == activePreset;
            presetClickFn = i => { if (i == 0) ToggleFollowHud(); else ApplyCatalog(i - 1); };
            presetSubFn = i => i == 0 ? "" : LibrarySub(i - 1);
            presetDetailFn = i =>
            {
                if (i == 0) return "Follow HUD: the target list lists whatever the HUD mode shows. Click again to set the filter yourself.";
                TargetPresetSnapshot preset = catalog[i - 1];
                if (preset == null) return null;
                return preset.Name + " — " + (TargetPresetRuntime.IsBuiltIn(i - 1)
                    ? MfdTargetPresets.Descriptions[i - 1] : TargetPresetRules.Summary(preset)) + "  ·  Click to apply.";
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
            tiles = Console.Metrics("HELD", "CONTACTS", "PROFILE", "MARK");
            foreach (AvMetric t in tiles) t.Set("—", "", 0f, AvState.Inert);
            BuildTargetsPage(CreatePage());
            BuildFilterPage(CreatePage());
            Console.Orders(0, "Click a known contact to add it to your targets; click a held target to drop it.");
            Console.Orders(1, "A contact is listed only when its side and its type are both lit.");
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
            RefreshMark();
            if (Console.CurrentPage == 1) hudPriority.Refresh();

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
                Echo("DELETE CANCELLED");
            }

            activePreset = CachedActive();
            EnsureCatalog();
            TrackSelectedPreset();
            SetFilterInput(true);

            RefreshHeld();
            RefreshContacts();
            if (Console.CurrentPage == 1)
            {
                RefreshFilter();
                filterNote.Set(FilterSentence());
            }

            tiles[0].Set(selectedUnits.Count.ToString(), "", 0f, selectedUnits.Count > 0 ? AvState.Ready : AvState.Inert);
            tiles[1].Set(candidates.Count.ToString(), "", 0f, AvState.Info);
            tiles[2].Set(activePreset, "", 0f, AvState.Ready);
        }

        protected override string AmbientStatus()
        {
            if (!string.IsNullOrEmpty(echo) && Time.unscaledTime < echoUntil) return echo;
            return Console.CurrentPage == 0
                ? "CLICK A CONTACT TO ADD · A HELD TARGET TO DROP"
                : "LIT = LISTED · RIGHT CLICK KEEPS ONLY THAT ONE";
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
            selectedSection = page.Section(AvIcon.Target, "HELD TARGETS", "NONE HELD");
            selectedGrid = AddGrid(page, 1, HeldVisible, rowHeight: 40f, words: false,
                emptyMessage: "NO TARGETS HELD. ADD ONE FROM THE CONTACTS BELOW.");

            AvControl[] store = MakeButtons(page,
                new ButtonSpec("CLEAR", () => { if (Ready) { selector.DeselectAll(); RequestRefresh(); } }, AvButtonStyle.Default, AvIcon.Eraser),
                new ButtonSpec("STORE 1", () => StoreGroup(0), AvButtonStyle.Default, AvIcon.Plus, GroupStoreHelp(1)),
                new ButtonSpec("STORE 2", () => StoreGroup(1), AvButtonStyle.Default, AvIcon.Plus, GroupStoreHelp(2)),
                new ButtonSpec("STORE 3", () => StoreGroup(2), AvButtonStyle.Default, AvIcon.Plus, GroupStoreHelp(3)));
            dropAll = store[0];
            storeGroup = new[] { store[1], store[2], store[3] };
            recallGroup = MakeButtons(page,
                new ButtonSpec("GROUP 1", () => RecallGroup(0), AvButtonStyle.Default, AvIcon.UsersGroup, GroupRecallHelp(1)),
                new ButtonSpec("GROUP 2", () => RecallGroup(1), AvButtonStyle.Default, AvIcon.UsersGroup, GroupRecallHelp(2)),
                new ButtonSpec("GROUP 3", () => RecallGroup(2), AvButtonStyle.Default, AvIcon.UsersGroup, GroupRecallHelp(3)));

            contactsSection = page.Section(AvIcon.Eye, "KNOWN CONTACTS", "NEAREST FIRST");
            AvControl[] narrow = MakeButtons(page,
                new ButtonSpec("ANY", () => SetRange(0), AvButtonStyle.Tab, help: "Any range: list every known contact, however far."),
                new ButtonSpec("10 KM", () => SetRange(1), AvButtonStyle.Tab, help: RangeHelp(10)),
                new ButtonSpec("25 KM", () => SetRange(2), AvButtonStyle.Tab, help: RangeHelp(25)),
                new ButtonSpec("50 KM", () => SetRange(3), AvButtonStyle.Tab, help: RangeHelp(50)),
                new ButtonSpec("100 KM", () => SetRange(4), AvButtonStyle.Tab, help: RangeHelp(100)),
                new ButtonSpec("REACH", ToggleWeaponReach, AvButtonStyle.Toggle,
                    help: "Reach: list only contacts the selected weapon can engage right now."));
            rangeChoice = new[] { narrow[0], narrow[1], narrow[2], narrow[3], narrow[4] };
            weaponReach = narrow[5];

            candidateGrid = AddGrid(page, 1, ContactsVisible, rowHeight: 40f, words: false, emptyMessage: "NO CONTACTS");

            cameraSection = page.Section(AvIcon.Camera, "CAMERA MARK", "WAITING FOR THE CAMERA SERVICE");
            AvControl[] actions = MakeButtons(page,
                new ButtonSpec("MARK", () => { SupportFrontState.CameraTarget.Capture(); RequestRefresh(); }, AvButtonStyle.Default, AvIcon.Camera),
                new ButtonSpec("CALL AT MARK", () => { SupportFrontState.CameraTarget.CallAtMark(); RequestRefresh(); }, AvButtonStyle.Primary, AvIcon.CurrentLocation),
                new ButtonSpec("CLEAR", () => { SupportFrontState.CameraTarget.Clear(); RequestRefresh(); }, AvButtonStyle.Default, AvIcon.Eraser));
            cameraCapture = actions[0];
            cameraCall = actions[1];
            cameraClear = actions[2];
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
                    selectedGrid.SetData(selectedUnits.Count,
                        heldLabelFn, alwaysTrueFn, heldClickFn,
                        icons: heldIconFn, details: heldDetailFn, subs: heldSubFn);
                }
            }
            selectedSection.SetCaption(selectedUnits.Count > 0 ? selectedUnits.Count + " HELD · CLICK TO DROP" : "NONE HELD");

            bool any = selectedUnits.Count > 0;
            dropAll.Interactable = any;
            dropAll.Help = any ? "Drop every held target." : "No held targets to drop.";
            for (int i = 0; i < targetGroups.Length; i++)
            {
                List<Unit> group = targetGroups[i];
                for (int j = group.Count - 1; j >= 0; j--)
                    if (group[j] == null || group[j].disabled) group.RemoveAt(j);
                storeGroup[i].Interactable = any;
                recallGroup[i].Interactable = group.Count > 0;
                recallGroup[i].Label = "GROUP " + (i + 1) + " · " + (group.Count > 0 ? group.Count.ToString() : "EMPTY");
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
            candidateGrid.SetEmptyMessage(flying ? "NO CONTACTS MATCH THE FILTER" : "NO AIRCRAFT");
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
                candidateGrid.SetData(candidates.Count,
                    candLabelFn, candSelectedFn, candClickFn,
                    icons: candIconFn, details: candDetailFn, subs: candSubFn);
                contactsSection.SetCaption(flying ? candidates.Count + " · NEAREST FIRST · CLICK TO ADD" : "NO AIRCRAFT");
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

        private static string TrackSub(Unit unit)
        {
            if (unit == null) return "";
            string head = ClassWord(unit) + " · " + SideWord(unit);
            DynamicMap map = SceneSingleton<DynamicMap>.i;
            CombatHUD hud = SceneSingleton<CombatHUD>.i;
            if (map == null || map.HQ == null || hud == null || hud.aircraft == null ||
                !map.HQ.TryGetKnownPosition(unit, out GlobalPosition at)) return head + " · POSITION UNKNOWN";
            float km = FastMath.Distance(hud.aircraft.GlobalPosition(), at) / 1000f;
            return !float.IsFinite(km) ? head + " · POSITION UNKNOWN" : head + " · " + AvNum.Fixed(km, 1) + " KM";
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
            presetSection = page.Section(AvIcon.Bookmark, "PROFILES", SavedNote());
            presetGrid = AddGrid(page, 3, 3, rowHeight: 40f, words: false);

            AvControl[] actions = MakeButtons(page,
                new ButtonSpec("SAVE AS", BeginSaveAs, AvButtonStyle.Default, AvIcon.Plus,
                    "Save as: store the switches below as a new named profile. Names are A-Z, 0-9, up to 14 characters."),
                new ButtonSpec("OVERWRITE", UpdateSelected, AvButtonStyle.Default, AvIcon.Refresh),
                new ButtonSpec("RENAME", BeginRename, AvButtonStyle.Default, AvIcon.Pencil),
                new ButtonSpec("DELETE", PressDelete, AvButtonStyle.Danger, AvIcon.X));
            saveAs = actions[0];
            updatePreset = actions[1];
            renamePreset = actions[2];
            deletePreset = actions[3];

            slotKeys = MakeButtons(page,
                new ButtonSpec("KEY 1", () => PressSlot(0), AvButtonStyle.Toggle),
                new ButtonSpec("KEY 2", () => PressSlot(1), AvButtonStyle.Toggle),
                new ButtonSpec("KEY 3", () => PressSlot(2), AvButtonStyle.Toggle));
            editorPart = page.Add(new PresetEditor(page, CommitEdit, CancelEdit));

            page.Section(AvIcon.Shield, "SIDE", "LIT = LISTED");
            factionGrid = AddGrid(page, 2, 1, pager: false, rowHeight: 56f, tile: true, words: false,
                glyphs: i => FilterGlyph(selector == null ? null : selector.toggleFactionItems, i, i == 0 ? "FRIENDLY" : i == 1 ? "ENEMY" : ""),
                onRightClick: i => Switch(selector.toggleFactionItems, i, only: true));

            page.Section(AvIcon.LayersSubtract, "TYPE", "LIT = LISTED");
            unitGrid = AddGrid(page, 5, 1, pager: false, rowHeight: 56f, tile: true, words: false,
                glyphs: i => FilterGlyph(selector == null ? null : selector.toggleUnitTypesItems, i, i >= 0 && i < UnitFallback.Length ? UnitFallback[i] : ""),
                onRightClick: i => Switch(selector.toggleUnitTypesItems, i, only: true));

            vehicleSection = page.Section(AvIcon.Stack2, "GROUND VEHICLES", "NARROWS GROUND");
            vehicleGrid = AddGrid(page, 5, 2, pager: false, rowHeight: 56f, tile: true, words: false,
                glyphs: i => VehicleGlyph(selector != null && selector.toggleVehicleTypesItems != null && i >= 0 && i < selector.toggleVehicleTypesItems.Count
                    ? NativeTargetLabel(selector.toggleVehicleTypesItems[i]) : "", i),
                onRightClick: i => Switch(selector.toggleVehicleTypesItems, i, only: true));

            AvControl[] extra = MakeButtons(page,
                new ButtonSpec("LASED ONLY", () =>
                {
                    if (!Ready) return;
                    CancelDeleteConfirm();
                    selector.toggleLaser.Toggle();
                    selector.NeedUpdateIcons();
                    RequestRefresh();
                }, AvButtonStyle.Toggle, AvIcon.Bolt, "Lased only: list only targets that are being lased right now."),
                new ButtonSpec("LIST EVERYTHING", () =>
                {
                    if (!Ready) return;
                    CancelDeleteConfirm();
                    selector.ResetFilters();
                    selector.NeedUpdateIcons();
                    Echo("FILTER RESET");
                    RequestRefresh();
                }, AvButtonStyle.Default, AvIcon.Refresh, "List everything: light every side, type and vehicle and turn LASED ONLY off."));
            laser = extra[0];
            resetFilters = extra[1];

            filterNote = page.Add(new AvNote(page.Content, "Waiting for the target filters."));
            hudPriority = new HudPriority(page, RequestRefresh);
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

            factionGrid.SetData(selector.toggleFactionItems == null ? 0 : selector.toggleFactionItems.Count,
                factionLabelFn, factionSelectedFn, factionClickFn, details: factionDetailFn);
            unitGrid.SetData(selector.toggleUnitTypesItems == null ? 0 : selector.toggleUnitTypesItems.Count,
                unitLabelFn, unitSelectedFn, unitClickFn, details: unitDetailFn);
            vehicleGrid.SetData(selector.toggleVehicleTypesItems == null ? 0 : selector.toggleVehicleTypesItems.Count,
                vehicleLabelFn, vehicleSelectedFn, vehicleClickFn, icons: vehicleIconFn, details: vehicleDetailFn);
            bool ground = GroundOpen();
            vehicleSection.SetShown(ground);
            vehicleGrid.SetShown(ground);
            laser.Latched = selector.toggleLaser.status;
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
                cameraSection.SetCaption("OFFLINE");
                tiles[3].Set("—", "OFF", 0f, AvState.Inert);
                return;
            }

            bool view = SupportFrontState.CameraTarget.CanCapture, marked = SupportFrontState.CameraTarget.HasMark;
            string armedName = SupportFrontState.CameraTarget.ArmedActionName;
            bool armed = !string.IsNullOrEmpty(armedName);
            int left = marked ? Mathf.RoundToInt(Mathf.Max(0f, 120f - Mathf.Max(0f, SupportFrontState.CameraTarget.AgeSeconds))) : 0;
            int stamp = (view ? 1 : 0) | (marked ? 2 : 0) | (armed ? 4 : 0) | (SupportFrontState.CameraTarget.CanCallAtMark ? 8 : 0) | (left << 4);
            if (stamp == cameraStamp && armedName == cameraArmed) return;
            cameraStamp = stamp;
            cameraArmed = armedName;

            tiles[3].Set(marked ? AvNum.Fixed(left, 0) : "NONE", marked ? "S LEFT" : "",
                marked ? Mathf.Clamp01(1f - SupportFrontState.CameraTarget.AgeSeconds / 120f) : 0f, marked ? AvState.Ready : AvState.Inert);
            cameraSection.SetCaption((view ? "CAMERA LIVE" : "NO CAMERA VIEW") + " · " +
                (marked ? "MARKED, " + left + " S LEFT" : "NO MARK") + " · " + (armed ? armedName : "NO OPERATION ARMED"));

            cameraCapture.Interactable = view;
            cameraCall.Interactable = SupportFrontState.CameraTarget.CanCallAtMark;
            cameraClear.Interactable = marked;
            cameraCapture.Help = view ? "Record the surface point under the targeting camera. A mark lapses after 120 seconds."
                : "Needs a live targeting camera view on your aircraft.";
            cameraCall.Help = !marked ? "Take a mark first."
                : !armed ? "Arm an operation on OPS PERKS first."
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
            filterGrids ??= new[] { selectedGrid, candidateGrid, presetGrid, factionGrid, unitGrid, vehicleGrid };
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
