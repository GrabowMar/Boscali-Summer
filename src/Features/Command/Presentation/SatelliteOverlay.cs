using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Command.Presentation;

internal enum SatelliteMode { Tactical, Logistics, Ops }

// All symbols share one canvas mesh. The colour imagery, geographical ink and contacts invalidate independently.
internal sealed class SatelliteOverlay : MaskableGraphic, IPointerClickHandler, IPointerEnterHandler, IPointerExitHandler, IPointerMoveHandler
{
    internal enum Shape : byte { Site, Unknown, Vehicle, Aircraft, Rotor, Ship, Airfield, Missile, Objective, Armor, Truck, Radar, Artillery }
    private struct Contact
    {
        internal Vector2 Point, ToAnchor;
        internal float Heading;
        internal Shape Shape;
        internal Color32 Ink;
        internal MapIcon Icon;
        internal int Priority, Group, Team, Alternate;
        internal bool Selected, Own, Dim;
    }

    private static SatelliteOverlay active;
    private static RectTransform theaterLayers;
    internal static RectTransform TheaterLayersHost => theaterLayers != null ? theaterLayers : null;
    internal static SatelliteMode Mode { get; private set; }
    private static SatelliteMode preOpsMode = SatelliteMode.Tactical;
    private static bool hasPreOpsMode;
    internal static bool RoadsOn { get; private set; }
    internal static bool SensorsOn { get; private set; }
    internal static int OpsMask { get; private set; } = 15;
    internal static WarOpsFamily? FocusedFamily { get; private set; }
    internal static int EffectiveOpsMask => FocusedFamily.HasValue ? 1 << (int)FocusedFamily.Value : OpsMask;
    internal static bool SupportsOps(WarOpsFamily family) => (EffectiveOpsMask & (1 << (int)family)) != 0;
    private static bool CurrentView => active != null && active.sampled && active.map != null &&
        active.observer == active.map.HQ && active.side == MapUiAccess.StrategicSide(active.map);
    private static bool CurrentOps => Mode == SatelliteMode.Ops && CurrentView;
    internal static int OpsSiteCount => CurrentOps ? active.ink.OpsSiteCount : 0;
    internal static int OpsBaseCount => CurrentOps ? active.ink.OpsBaseCount : 0;
    internal static int OpsEffectCount => CurrentOps ? active.ink.OpsEffectCount : 0;
    internal static int OpsMissionCount => CurrentOps ? active.ink.OpsMissionCount : 0;
    internal static int OpsLinkCount => CurrentOps ? active.ink.OpsLinkCount : 0;
    internal static int OpsLaunchSeconds => CurrentOps ? active.ink.OpsLaunchSeconds : 0;
    internal static bool AwaitingPass => CurrentOps && active.ink.AwaitingPass;
    internal static int DrawnOpsMask => CurrentOps ? active.ink.DrawnOpsMask : 0;
    internal static bool TryInspectOps(out WarOpsSiteView site)
    {
        site = default;
        return CurrentOps && !MapUiPointer.OverControls() &&
            RectTransformUtility.ScreenPointToLocalPointInRectangle(active.ink.rectTransform, Input.mousePosition,
                MapUiPointer.UiCamera(active.map.maximizedMapCanvas), out Vector2 at) && active.ink.InspectOps(at, out site);
    }
    internal static bool TryInspectBase(out WarOpsBaseView fob)
    {
        fob = default;
        return CurrentOps && !MapUiPointer.OverControls() &&
            RectTransformUtility.ScreenPointToLocalPointInRectangle(active.ink.rectTransform, Input.mousePosition,
                MapUiPointer.UiCamera(active.map.maximizedMapCanvas), out Vector2 at) && active.ink.InspectBase(at, out fob);
    }

    internal static int VisibleUnits => CurrentView ? active.unitCount : 0;
    internal static int Groups => CurrentView ? active.marks.Count : 0;
    internal static int SelectedGroups => CurrentView ? active.selectedCount : 0;
    internal static SatelliteOverlay Active => active;
    internal static readonly Color32 Friendly = new Color32(177, 209, 229, 255);
    internal static readonly Color32 Hostile = new Color32(235, 182, 174, 255);
    internal static readonly Color32 Neutral = new Color32(220, 225, 222, 255);
    internal static readonly Color32 Gold = new Color32(241, 220, 170, 255);
    private static readonly Color32 Keyline = new Color32(17, 26, 34, 248);
    private static readonly Color32 QuietKeyline = new Color32(18, 30, 39, 217);
    private static readonly Vector2[] DotRim = { Vector2.right, new Vector2(.5f, .866f), new Vector2(-.5f, .866f),
        Vector2.left, new Vector2(-.5f, -.866f), new Vector2(.5f, -.866f) };
    private static readonly Vector2[] PairDirections = { Vector2.right, new Vector2(.5f, .866f), new Vector2(.5f, -.866f),
        new Vector2(-.5f, .866f), new Vector2(-.5f, -.866f), Vector2.left };
    private readonly List<Contact> marks = new List<Contact>(192);
    private readonly List<Contact> alternates = new List<Contact>(64);
    private readonly Dictionary<Vector2Int, Rect> occupied = new Dictionary<Vector2Int, Rect>(256);
    private readonly Dictionary<Vector3Int, int> cells = new Dictionary<Vector3Int, int>(256);
    private readonly List<int> highlighted = new List<int>(8);
    private DynamicMap map;
    private FactionHQ observer;
    private byte side;
    private bool sampled;
    private SatelliteInk ink;
    // The viewer's airfields carry their own look and hit area, apart from the unit symbols.
    private AirfieldMarks fields;
    private readonly List<AirbaseMapIcon> fieldIcons = new List<AirbaseMapIcon>(32);
    private readonly AvQuadBuffer fieldQuads = new AvQuadBuffer(AirfieldMarks.Room) { Hashing = false };
    private MapIcon hover;
    private bool testHoverPinned;
    private float nextSample, pixel = 1f, symbolScale = 1f, contactDetail = 1f;
    private float oldestEnemySighting = float.PositiveInfinity;
    internal static MapIcon Hovered => CurrentView ? active.hover : null;
    private int unitCount, selectedCount, drawnRegularEnd, drawnHighlights;
    private bool meshCapped;
    private uint signature;

    internal static void Attach(RectTransform image)
    {
        if (active == null || active.transform.parent != image)
        {
            if (active != null)
            {
                if (active.ink != null) Destroy(active.ink.gameObject);
                Destroy(active.gameObject);
            }
            if (theaterLayers != null) Destroy(theaterLayers.gameObject);
            RectTransform root = AvLay.Child(image, "NOAvionics.SatelliteContacts");
            AvLay.Fill(root);
            active = root.gameObject.AddComponent<SatelliteOverlay>();
            active.fields = new AirfieldMarks(root);
            AvLay.Nest(root, true);

            RectTransform lines = AvLay.Child(image, "NOAvionics.SatelliteLayers");
            AvLay.Fill(lines);
            lines.SetAsFirstSibling();
            active.ink = lines.gameObject.AddComponent<SatelliteInk>();
            active.ink.raycastTarget = false;

            theaterLayers = AvLay.Child(image, "NOAvionics.TheaterLayers");
            AvLay.Fill(theaterLayers);
            CanvasGroup theaterGroup = theaterLayers.gameObject.AddComponent<CanvasGroup>();
            theaterGroup.blocksRaycasts = false;
            theaterGroup.interactable = false;
            theaterLayers.SetSiblingIndex(1);
            root.SetAsLastSibling();
        }
        else if (theaterLayers != null && theaterLayers.parent == image)
        {
            if (active.ink != null && active.ink.transform.GetSiblingIndex() != 0)
                active.ink.transform.SetAsFirstSibling();
            if (theaterLayers.GetSiblingIndex() != 1)
                theaterLayers.SetSiblingIndex(1);
            if (active.transform.GetSiblingIndex() != image.childCount - 1)
                active.transform.SetAsLastSibling();
        }
        // Keep the opaque relief chart immediately above mapImage so viewport chrome (STR toolbar, cards, pins) stays on top.
        DynamicMap map = SceneSingleton<DynamicMap>.i;
        if (map != null && map.mapImage != null && map.mapImage.transform.parent == image.parent)
        {
            int imgIndex = map.mapImage.transform.GetSiblingIndex();
            int curIndex = image.GetSiblingIndex();
            int wantIndex = curIndex > imgIndex ? imgIndex + 1 : imgIndex;
            if (curIndex != wantIndex) image.SetSiblingIndex(wantIndex);
        }
        CommandOverlayState.MapProjection.ReliefMode = (byte)Mode;
    }

    internal static void SetMode(SatelliteMode mode)
    {
        if (mode != SatelliteMode.Ops) hasPreOpsMode = false;
        ApplyMode(mode, null);
    }

    internal static void PanelOpsFocus(bool open, WarOpsFamily? family)
    {
        if (open)
        {
            if (Mode != SatelliteMode.Ops)
            {
                preOpsMode = Mode;
                hasPreOpsMode = true;
            }
            ApplyMode(SatelliteMode.Ops, family);
        }
        else if (Mode == SatelliteMode.Ops)
        {
            SatelliteMode restore = hasPreOpsMode ? preOpsMode : SatelliteMode.Tactical;
            hasPreOpsMode = false;
            ApplyMode(restore, null);
        }
        else if (FocusedFamily.HasValue)
        {
            ApplyMode(Mode, null);
        }
    }

    private static void ApplyMode(SatelliteMode mode, WarOpsFamily? family)
    {
        if (Mode == mode && FocusedFamily == family) return;
        Mode = mode;
        FocusedFamily = family;
        CommandOverlayState.MapProjection.ReliefMode = (byte)Mode;
        InvalidateView();
    }

    internal static void ToggleRoads() => SetTacticalLayers(!RoadsOn, SensorsOn);
    internal static void SetTacticalLayers(bool roads, bool sensors)
    {
        if (RoadsOn == roads && SensorsOn == sensors) return;
        RoadsOn = roads;
        SensorsOn = sensors;
        // These two layers share the ink mesh. Existing contacts and their hit areas are still current.
        if (Mode == SatelliteMode.Tactical && active != null) active.ink.Invalidate();
    }

    internal static void SetOpsMask(int mask)
    {
        mask &= 15;
        if (OpsMask == mask && !FocusedFamily.HasValue && Mode == SatelliteMode.Ops) return;
        OpsMask = mask;
        FocusedFamily = null;
        Mode = SatelliteMode.Ops;
        CommandOverlayState.MapProjection.ReliefMode = (byte)Mode;
        InvalidateView();
    }

    private static void InvalidateView()
    {
        if (active != null)
        {
            active.testHoverPinned = false;
            active.SetHover(null);
            active.sampled = false;
            active.nextSample = 0f;
            active.ink.Invalidate();
        }
    }

    internal static void ResetViews()
    {
        Mode = SatelliteMode.Tactical;
        preOpsMode = SatelliteMode.Tactical;
        hasPreOpsMode = false;
        FocusedFamily = null;
        OpsMask = 15;
        RoadsOn = SensorsOn = false;
        CommandOverlayState.MapProjection.ReliefMode = (byte)Mode;
        InvalidateView();
    }

    internal static void Hide(bool park)
    {
        if (active == null) return;
        active.testHoverPinned = false;
        active.SetHover(null);
        active.sampled = false;
        active.meshCapped = false;
        active.nextSample = 0f;
        if (park) return; // The owner parks the parent image.
        if (active.ink != null) Destroy(active.ink.gameObject);
        if (theaterLayers != null) Destroy(theaterLayers.gameObject);
        theaterLayers = null;
        Destroy(active.gameObject);
        active = null;
    }

    internal static void Refresh(DynamicMap owner, bool moved)
    {
        if (active == null) return;
        byte side = MapUiAccess.StrategicSide(owner);
        bool observerChanged = owner != active.map || active.observer != owner.HQ || active.side != side;
        if (observerChanged)
        {
            active.SetHover(null);
            active.observer = owner.HQ;
            active.side = side;
        }
        if (active.hover != null && (ReliefNavigator.Grabbing || ReliefNavigator.Turning || MapContextCard.Visible))
            active.SetHover(null);
        active.map = owner;
        moved |= observerChanged || !active.sampled;
        active.ink.Refresh(owner, moved);
        // Native identification expires on game time, independently of our unscaled position sample.
        if (!moved && Time.unscaledTime < active.nextSample &&
            Time.timeSinceLevelLoad - active.oldestEnemySighting < TrackingInfo.LAST_SPOTTED_EXTRA_TIME) return;
        active.nextSample = Time.unscaledTime + .12f;
        active.sampled = true;
        active.Sample();
        if (observerChanged) SatelliteConsole.ObserverChanged();
    }

    private void Sample()
    {
        marks.Clear();
        alternates.Clear();
        cells.Clear();
        highlighted.Clear();
        unitCount = selectedCount = 0;
        oldestEnemySighting = float.PositiveInfinity;
        pixel = 1f / Mathf.Max(.25f, canvas.rootCanvas.scaleFactor);
        symbolScale = MapSymbology.SizeFactor();
        contactDetail = Mathf.Lerp(.94f, 1.05f, Mathf.InverseLerp(1.4f, 4f, MfdTerrainRelief.Zoom));
        float spacing = Mathf.Lerp(18f, 11f, Mathf.InverseLerp(1f, 5f, MfdTerrainRelief.Zoom)) * pixel;
        Rect bounds = rectTransform.rect;
        bool crowded = map.mapIcons.Count > 900;
        if (crowded) spacing = Mathf.Max(spacing, Mathf.Sqrt(bounds.width * bounds.height / 1600f));
        bool groupSelection = map.selectedIcons.Count > 64;
        Matrix4x4 toLocal = rectTransform.worldToLocalMatrix;
        GameManager.GetLocalAircraft(out Aircraft own);
        bool tactical = Mode == SatelliteMode.Tactical;
        int iconCount = map.mapIcons.Count;
        for (int i = 0; i < iconCount; i++)
        {
            MapIcon icon = map.mapIcons[i];
            if (icon == null || icon.iconImage == null || !icon.iconImage.isActiveAndEnabled || icon.iconImage.color.a < .02f) continue;
            bool dim = !tactical && !(Mode == SatelliteMode.Logistics && icon is UnitMapIcon transport && LogisticsMapOverlay.IsKnownTransport(transport, map.HQ));
            Image image = icon.iconImage;
            Vector2 point = toLocal.MultiplyPoint3x4(image.transform.position);
            if (!bounds.Contains(point)) continue;
            var mark = new Contact { Point = point, Icon = icon, Group = 1, Ink = Neutral, Dim = dim };
            FactionHQ faction;
            if (icon is UnitMapIcon track && track.unit != null && !track.unit.disabled)
            {
                Unit unit = track.unit;
                faction = unit.NetworkHQ;
                mark.Own = !dim && own != null && unit == own;
                mark.Selected = !dim && track.isSelected;
                // The native icon already carries the game's last reported position and orientation.
                mark.Heading = image.transform.eulerAngles.z;
                mark.Shape = Shape.Unknown;
                bool ownOrSpectating = map.HQ == null || faction == map.HQ;
                TrackingInfo sighting = track.trackingInfo;
                if (ownOrSpectating || (sighting != null && sighting.Observed()))
                {
                    if (!ownOrSpectating) oldestEnemySighting = Mathf.Min(oldestEnemySighting, sighting.lastSpottedTime);
                    if (unit is Missile) mark.Shape = Shape.Missile;
                    else if (MfdTerrainRelief.TryGlyph(track, out MapGlyph glyph))
                        mark.Shape = glyph switch
                        {
                            MapGlyph.Aircraft => Shape.Aircraft, MapGlyph.Helicopter => Shape.Rotor,
                            MapGlyph.Hull => Shape.Ship, MapGlyph.Contact => Shape.Site,
                            MapGlyph.Armor => Shape.Armor,
                            MapGlyph.Supply => unit.definition is VehicleDefinition v && v.vehicleType == VehicleType.TRUCK ? Shape.Truck : Shape.Vehicle,
                            MapGlyph.Sam or MapGlyph.Radar or MapGlyph.AntiAir => Shape.Radar,
                            MapGlyph.Artillery => Shape.Artillery, _ => Shape.Vehicle
                        };
                }
                if (!dim) unitCount++;
            }
            else { mark.Shape = Shape.Unknown; faction = null; }
            FactionMode side = DynamicMap.GetFactionMode(faction, true);
            mark.Team = faction == null ? 0 : faction.GetInstanceID();
            mark.Ink = side == FactionMode.Friendly ? Friendly : side == FactionMode.Enemy ? Hostile :
                side == FactionMode.Spectator && faction != null ? (Color32)Color.Lerp(image.color, Color.white, .35f) : Neutral;
            mark.Priority = mark.Shape == Shape.Site ? 0 : mark.Shape == Shape.Unknown ? 1 : mark.Shape == Shape.Missile ? 2 :
                mark.Shape == Shape.Aircraft || mark.Shape == Shape.Rotor || mark.Shape == Shape.Ship ? 4 : 3;
            if (mark.Selected) selectedCount++;
            if (mark.Own || (mark.Selected && !groupSelection))
            {
                highlighted.Add(marks.Count);
                marks.Add(mark);
                continue;
            }
            var key = new Vector3Int(Mathf.FloorToInt(point.x / spacing), Mathf.FloorToInt(point.y / spacing), mark.Team);
            if (Nearby(key, point, spacing, out int index)) Merge(index, mark, tactical && !groupSelection);
            else { cells.Add(key, marks.Count); marks.Add(mark); }
        }
        if (groupSelection)
            for (int i = 0; i < marks.Count; i++)
                if (marks[i].Selected && !marks[i].Own) highlighted.Add(i);
        if (tactical) foreach (MapMarker marker in map.mapMarkers)
        {
            if (!(marker is ObjectiveMarker obj) || !obj.isActiveAndEnabled || obj.markerImg == null || !obj.markerImg.isActiveAndEnabled) continue;
            Vector2 point = toLocal.MultiplyPoint3x4(obj.transform.position);
            if (bounds.Contains(point)) marks.Add(new Contact { Point = point, Shape = Shape.Objective, Ink = Gold });
        }
        // Where to spawn is picked from any map mode.
        SampleFields(toLocal * map.mapImage.transform.localToWorldMatrix, bounds, tactical || map.ShouldShowAirbase());
        if (tactical)
        {
            DroneMapTracks.Draw(map, this);
            if (alternates.Count > 0) PlaceAlternates(bounds);
            LayoutLandmarks(bounds);
        }
        uint hash = 2166136261;
        Hash(ref hash, (int)Mode);
        Hash(ref hash, fields.Signature);
        Hash(ref hash, pixel.GetHashCode()); Hash(ref hash, symbolScale.GetHashCode());
        Hash(ref hash, Mathf.RoundToInt(contactDetail * 100f));
        for (int i = 0; i < marks.Count; i++)
        {
            Contact c = marks[i];
            Hash(ref hash, Mathf.RoundToInt(c.Point.x * 2f)); Hash(ref hash, Mathf.RoundToInt(c.Point.y * 2f));
            if (c.ToAnchor != Vector2.zero)
            {
                Hash(ref hash, Mathf.RoundToInt(c.ToAnchor.x * 2f)); Hash(ref hash, Mathf.RoundToInt(c.ToAnchor.y * 2f));
            }
            Hash(ref hash, Mathf.RoundToInt(c.Heading)); Hash(ref hash, c.Ink.GetHashCode());
            Hash(ref hash, (int)c.Shape | (c.Selected ? 16 : 0) | (c.Own ? 32 : 0) | (Mathf.Min(c.Group, 3) << 6));
        }
        if (marks.Count <= 400 && highlighted.Count <= 200) meshCapped = false;
        if (hash != signature) { signature = hash; SetVerticesDirty(); }
        if (!testHoverPinned && (hover != null || (Mode == SatelliteMode.Logistics && !MapUiPointer.OverControls())))
            SetHover(Pick(Input.mousePosition, MapUiPointer.UiCamera(map.maximizedMapCanvas)));
    }

    private bool Nearby(Vector3Int key, Vector2 point, float spacing, out int index)
    {
        if (cells.TryGetValue(key, out index)) return true;
        float best = spacing * spacing;
        index = -1;
        for (int dy = -1; dy <= 1; dy++)
        for (int dx = -1; dx <= 1; dx++)
        {
            if ((dy == 0 && dx == 0) || !cells.TryGetValue(new Vector3Int(key.x+dx, key.y+dy, key.z), out int n)) continue;
            float distance = (marks[n].Point-point).sqrMagnitude;
            if (distance < best) { best = distance; index = n; }
        }
        return index >= 0;
    }

    private static bool ShowAirfields(DynamicMap owner) => owner != null && owner.HQ != null &&
        owner.airbaseIconLookup != null && SceneSingleton<MapOptions>.i != null && SceneSingleton<MapOptions>.i.showAirbaseIcon;

    internal static bool IsChartAirfield(DynamicMap owner, AirbaseMapIcon icon) =>
        ShowAirfields(owner) && icon != null && icon.airbase != null && icon.airbase.CurrentHQ == owner.HQ &&
        owner.airbaseIconLookup.TryGetValue(icon.airbase, out AirbaseMapIcon published) && published == icon;

    private void SampleFields(Matrix4x4 toSurface, Rect bounds, bool shown)
    {
        fields.Clear();
        fieldIcons.Clear();
        if (shown && ShowAirfields(map))
        {
            GameplayUI picker = AirfieldState.Picking(map) ? SceneSingleton<GameplayUI>.i : null;
            Airbase chosen = picker != null ? picker.homeAirbase : null;
            // Vanilla publishes the viewer's airports apart from its unit tracks. The image is a spawn picker and
            // can be disabled in flight while its airport remains a valid navigation landmark.
            foreach (var entry in map.airbaseIconLookup)
            {
                Airbase field = entry.Key;
                AirbaseMapIcon icon = entry.Value;
                if (field == null || field.CurrentHQ != map.HQ || field.center == null || icon == null || icon.airbase != field) continue;
                GlobalPosition center = field.center.GlobalPosition();
                if (!MfdTerrainRelief.TryProject(center.x, center.z, default, out Vector2 projected)) continue;
                Vector2 point = toSurface.MultiplyPoint3x4(projected);
                if (!bounds.Contains(point)) continue;
                bool ring = MapAirfields.Ringed(field, icon.isSelected, chosen, out bool home);
                fields.Add(point, AirfieldState.Name(field, map.HQ), AirfieldState.Use(field, map.HQ), AvInk.Friendly,
                    hover == icon, ring, named: false, home: home);
                fieldIcons.Add(icon);
                if (icon.isSelected) selectedCount++;
            }
        }
        // Screen-sized like the other symbols, but never smaller than at 1080p, where the text beside them is drawn.
        fields.Layout(bounds, symbolScale * Mathf.Max(1f, pixel));
        SetAirfieldsDirty();
    }

    private int fieldSignature;
    private void SetAirfieldsDirty()
    {
        if (fieldSignature == fields.Signature) return;
        fieldSignature = fields.Signature;
        SetVerticesDirty();
    }

    internal static MapIcon TargetAt(DynamicMap owner, Vector2 screen) =>
        owner != null && active != null && active.map == owner ? active.Pick(screen, MapUiPointer.UiCamera(owner.maximizedMapCanvas)) : null;

    private void Merge(int index, Contact candidate, bool allowPair)
    {
        Contact first = marks[index];
        int group = first.Group + 1, slot = first.Alternate;
        bool selected = first.Selected || candidate.Selected;
        if ((first.Dim && !candidate.Dim) || (first.Dim == candidate.Dim && candidate.Selected && !first.Selected) || (first.Dim == candidate.Dim && candidate.Selected == first.Selected && candidate.Priority > first.Priority))
            (first, candidate) = (candidate, first);
        // A mixed cell can retain two actual mobile contacts. Static sites and unidentified tracks stay quiet.
        if (allowPair && first.Priority >= 3 && candidate.Priority >= 3 && first.Shape != candidate.Shape)
        {
            candidate.Group = 1;
            candidate.Alternate = 0;
            if (slot == 0 && alternates.Count < 256)
            {
                alternates.Add(candidate);
                slot = alternates.Count;
            }
            else if (slot > 0 && (alternates[slot - 1].Shape == first.Shape || candidate.Priority > alternates[slot - 1].Priority))
                alternates[slot - 1] = candidate;
        }
        first.Alternate = slot;
        first.Selected = selected;
        first.Group = group;
        marks[index] = first;
    }

    private void PlaceAlternates(Rect bounds)
    {
        int primaryCount = marks.Count;
        float clearance = 12f * pixel * symbolScale, separation = 17f * pixel * symbolScale;
        occupied.Clear();
        for (int i = 0; i < primaryCount; i++) Occupy(marks[i].Point, clearance);
        float inset = 6f * pixel * symbolScale;
        Rect visible = Rect.MinMaxRect(bounds.xMin + inset, bounds.yMin + inset, bounds.xMax - inset, bounds.yMax - inset);
        for (int i = 0; i < primaryCount; i++)
        {
            Contact first = marks[i];
            if (first.Alternate == 0) continue;
            Contact other = alternates[first.Alternate - 1];
            if (!visible.Contains(other.Point) || !Open(other.Point, clearance))
            {
                Vector2 delta = other.Point - first.Point;
                Vector2 forward = delta.sqrMagnitude < pixel * pixel ? Vector2.right : delta.normalized;
                Vector2 across = new Vector2(-forward.y, forward.x);
                bool placed = false;
                foreach (Vector2 slot in PairDirections)
                {
                    Vector2 next = first.Point + (forward * slot.x + across * slot.y) * separation;
                    if (!visible.Contains(next) || !Open(next, clearance)) continue;
                    other.ToAnchor = other.Point - next;
                    other.Point = next;
                    placed = true;
                    break;
                }
                if (!placed) continue;
            }
            // Both members retain their own glyph, position and pointer target. A remaining tally means additional tracks.
            first.Group--;
            marks[i] = first;
            marks.Add(other);
            Occupy(other.Point, clearance);
        }
    }

    private void Occupy(Vector2 point, float cell)
    {
        var key = new Vector2Int(Mathf.FloorToInt(point.x / cell), Mathf.FloorToInt(point.y / cell));
        if (occupied.TryGetValue(key, out Rect r))
            occupied[key] = Rect.MinMaxRect(Mathf.Min(point.x, r.xMin), Mathf.Min(point.y, r.yMin),
                Mathf.Max(point.x, r.xMax), Mathf.Max(point.y, r.yMax));
        else occupied.Add(key, new Rect(point, Vector2.zero));
    }

    private bool Open(Vector2 point, float cell)
    {
        int col = Mathf.FloorToInt(point.x / cell), row = Mathf.FloorToInt(point.y / cell);
        for (int y = row - 1; y <= row + 1; y++)
        for (int x = col - 1; x <= col + 1; x++)
        {
            if (!occupied.TryGetValue(new Vector2Int(x, y), out Rect r)) continue;
            Vector2 nearest = new Vector2(Mathf.Clamp(point.x, r.xMin, r.xMax), Mathf.Clamp(point.y, r.yMin, r.yMax));
            if ((point - nearest).sqrMagnitude < cell * cell) return false;
        }
        return true;
    }

    private void LayoutLandmarks(Rect bounds)
    {
        float gap = 16f * pixel * symbolScale;
        // Objectives step aside from units and airfields. Airfields stay where they are: a moved circle would be
        // picked in the wrong place.
        occupied.Clear();
        foreach (Contact c in marks)
            if (c.Shape != Shape.Objective) Occupy(c.Point, gap);
        for (int i = 0; i < fields.Count; i++) Occupy(fields.At(i), gap);
        for (int i = 0; i < marks.Count; i++)
        {
            Contact c = marks[i];
            if (c.Shape != Shape.Objective) continue;
            if (!Open(c.Point, gap))
            {
                for (int n = 0; n < 8; n++)
                {
                    float angle = n * (Mathf.PI / 4f);
                    Vector2 alternative = c.Point + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * (gap * 1.4f);
                    if (!bounds.Contains(alternative) || !Open(alternative, gap)) continue;
                    c.ToAnchor = c.Point - alternative; c.Point = alternative; marks[i] = c;
                    break;
                }
            }
            Occupy(c.Point, gap);
        }
    }

    internal void AddDrone(Vector3 world, bool linked)
    {
        marks.Add(new Contact { Point = rectTransform.InverseTransformPoint(world), Shape = linked ? Shape.Objective : Shape.Rotor,
            Ink = linked ? Gold : Friendly, Group = 1 });
        if (!linked) unitCount++;
    }

    internal static void Hash(ref uint hash, int value) { unchecked { hash = (hash ^ (uint)value) * 16777619; } }

    private MapIcon Pick(Vector2 screen, Camera eye)
    {
        if (!CurrentView || !RectTransformUtility.ScreenPointToLocalPointInRectangle(rectTransform, screen, eye, out Vector2 point)) return null;
        int field = fields.Hit(point);
        AirbaseMapIcon airfield = field >= 0 && IsChartAirfield(map, fieldIcons[field]) ? fieldIcons[field] : null;
        // Picking where to spawn: an airfield wins over whatever stands on it.
        if (airfield != null && AirfieldState.Picking(map)) return airfield;
        float maxRadius = 18f * pixel;
        float maxSq = maxRadius * maxRadius;
        float tieSlack = 3f * pixel;
        float bestDist = maxRadius;
        bool bestSelected = false;
        MapIcon hit = null;
        // A theatre that exhausts the single-mesh budget must not create invisible click targets.
        int regular = meshCapped ? Mathf.Min(drawnRegularEnd, marks.Count) : marks.Count;
        int accents = meshCapped ? Mathf.Min(drawnHighlights, highlighted.Count) : highlighted.Count;
        for (int i = 0; i < regular + accents; i++)
        {
            bool accent = i >= regular;
            Contact c = marks[accent ? highlighted[i - regular] : i];
            if (c.Dim) continue;
            if (!accent && (c.Selected || c.Own)) continue;
            if (c.Icon == null || c.Icon.iconImage == null) continue;
            bool selected = c.Selected || c.Icon.isSelected;
            if (!selected && !c.Icon.iconImage.raycastTarget) continue;
            float distance = (point - c.Point).sqrMagnitude;
            if (distance > maxSq) continue;
            float dist = Mathf.Sqrt(distance);
            if (hit != null && !BoscaliSummer.Features.Command.Domain.MapClickRules.PreferSelectedPick(
                dist, selected, bestDist, bestSelected, tieSlack))
                continue;
            bestDist = dist;
            bestSelected = selected;
            hit = c.Icon;
        }
        return airfield != null && (hit == null || fields.Distance(field, point) < bestDist) ? airfield : hit;
    }
    public override bool Raycast(Vector2 sp, Camera eventCamera) =>
        base.Raycast(sp, eventCamera) && (Mode != SatelliteMode.Tactical || Pick(sp, eventCamera) != null);

    public void OnPointerClick(PointerEventData e)
    {
        if (e.button != PointerEventData.InputButton.Left) return;
        MapIcon hit = Pick(e.position, e.pressEventCamera);
        if (hit == null) return;
        if (hit is UnitMapIcon track && MfdMapInteractions.HandleUnitClick(track, true, e.position)) return;
        if (hit is AirbaseMapIcon field) { MfdMapInteractions.HandleAirbaseClick(field); return; }
        if (hit is IPointerClickHandler handler) handler.OnPointerClick(e);
    }
    public void OnPointerEnter(PointerEventData e) => SetHover(Pick(e.position, e.enterEventCamera));
    public void OnPointerExit(PointerEventData e) => SetHover(null);
    public void OnPointerMove(PointerEventData e)
    {
        if (ReliefNavigator.Grabbing || ReliefNavigator.Turning || MapContextCard.Visible)
        {
            SetHover(null);
            return;
        }
        SetHover(Pick(e.position, e.enterEventCamera));
    }

    internal static void SetHoveredForTest(MapIcon icon)
    {
        if (active == null) return;
        active.testHoverPinned = icon != null;
        active.SetHover(icon);
    }

    private void SetHover(MapIcon next)
    {
        if (hover == next || map == null) return;
        if (hover is AirbaseMapIcon || next is AirbaseMapIcon) nextSample = 0f; // the ring follows at once
        hover = next;
        if (ink != null) ink.Invalidate();
        if (next != null) map.DisplayTooltip(next);
        else map.HideTooltip();
    }

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        // Leave room for selected contacts, which are painted last. All 16-bit indices stay below Unity's ceiling.
        bool dense = marks.Count > 700;
        const int meshLimit = 64000;
        int reserve = Mathf.Min(meshLimit, dense && highlighted.Count > 120 ? 100 + 20 * highlighted.Count : 100 * highlighted.Count);
        // Airfields lie under the symbols, so your own aircraft stays visible on its field.
        fieldQuads.Clear();
        fields?.Paint(fieldQuads);
        Append(vh, fieldQuads);
        for (drawnRegularEnd = 0; drawnRegularEnd < marks.Count && vh.currentVertCount + 80 <= meshLimit - reserve; drawnRegularEnd++)
        {
            Contact c = marks[drawnRegularEnd];
            if (!c.Selected && !c.Own) Draw(vh, c, dense);
        }
        for (drawnHighlights = 0; drawnHighlights < highlighted.Count && vh.currentVertCount + 100 <= meshLimit; drawnHighlights++)
            Draw(vh, marks[highlighted[drawnHighlights]], dense);
        meshCapped = drawnRegularEnd < marks.Count || drawnHighlights < highlighted.Count;
    }

    private void Draw(VertexHelper vh, Contact c, bool dense)
    {
        bool quiet = Mode == SatelliteMode.Tactical && !c.Own && !c.Selected;
        bool detailed = !dense || c.Own || (c.Selected && highlighted.Count <= 120);
        Color32 ink = c.Own ? Gold : c.Ink;
        if (quiet) ink.a = (byte)(c.Shape == Shape.Site ? 180 : 232);
        else if (c.Dim) ink.a = 96;
        if (!detailed && c.Selected) ink = Gold;
        Color32 casing = quiet ? QuietKeyline : Keyline;
        if (c.Dim) casing.a = 60;
        float size = c.Shape switch { Shape.Site => 2.2f, Shape.Vehicle => 4.1f, Shape.Missile => 4.6f,
            Shape.Unknown => 4.4f, _ => 6.1f };
        if (c.Own || c.Selected) size *= 1.24f;
        else if (quiet && c.Shape != Shape.Site) size *= contactDetail;
        size *= pixel * symbolScale;
        Vector2 p = c.Point;
        if (c.ToAnchor != Vector2.zero)
        {
            if (detailed) Line(vh, p + c.ToAnchor, p, 2f * pixel, casing);
            Color32 leader = ink; leader.a = 140;
            Line(vh, p + c.ToAnchor, p, pixel, leader);
        }
        // Ground symbols keep a stable reading angle at overview. Aircraft and hulls follow their reported heading.
        bool oriented = c.Shape == Shape.Aircraft || c.Shape == Shape.Rotor || c.Shape == Shape.Ship || c.Shape == Shape.Missile;
        float heading = oriented ? c.Heading : 0f;
        if (detailed) DrawGlyph(vh, c.Shape, p, size, pixel, heading, casing, true);
        DrawGlyph(vh, c.Shape, p, size, pixel, heading, ink, false);
        if (oriented && detailed && !c.Dim)
        {
            Vector2 fwd = Vector2.up;
            if (heading != 0f)
            {
                float rad = heading * Mathf.Deg2Rad;
                fwd = new Vector2(-Mathf.Sin(rad), Mathf.Cos(rad));
            }
            Vector2 a = p + fwd * (size * 1.12f);
            Vector2 b = p + fwd * (size * 1.72f);
            Line(vh, a, b, 2.2f * pixel, casing);
            Line(vh, a, b, 1.05f * pixel, ink);
        }
        if (c.Group > 1 && detailed)
        {
            Vector2 a = p + new Vector2(size + 2.5f * pixel, -size * .72f);
            float length = (c.Group > 2 ? 4.5f : 3.2f) * pixel;
            Line(vh, a, a + Vector2.up * length, 2.8f * pixel, casing);
            Line(vh, a, a + Vector2.up * length, 1.25f * pixel, ink);
        }
        if (!detailed) return;
        if (c.Selected)
        {
            float span = size + 3.6f * pixel;
            float arm = 4.4f * pixel;
            float pad = .6f * pixel;
            for (int k = 0; k < 4; k++)
            {
                float x = (k & 1) == 0 ? -1f : 1f, y = (k & 2) == 0 ? -1f : 1f;
                Vector2 corner = p + new Vector2(x, y) * span;
                Line(vh, corner + new Vector2(x * pad, 0f), corner - new Vector2(x * (arm + pad), 0f), 3.1f * pixel, Keyline);
                Line(vh, corner + new Vector2(0f, y * pad), corner - new Vector2(0f, y * (arm + pad)), 3.1f * pixel, Keyline);
                Line(vh, corner, corner - new Vector2(x * arm, 0f), 1.75f * pixel, Gold);
                Line(vh, corner, corner - new Vector2(0f, y * arm), 1.75f * pixel, Gold);
            }
        }
        else if (c.Own)
        {
            float span = size + 3.0f * pixel;
            float arm = 2.6f * pixel;
            for (int k = 0; k < 4; k++)
            {
                float x = (k & 1) == 0 ? -1f : 1f, y = (k & 2) == 0 ? -1f : 1f;
                Vector2 corner = p + new Vector2(x, y) * span;
                Line(vh, corner, corner - new Vector2(x * arm, 0f), 1.2f * pixel, Gold);
                Line(vh, corner, corner - new Vector2(0f, y * arm), 1.2f * pixel, Gold);
            }
        }
    }

    // One retained mesh pass for the live chart and its key. All geometry is in the caller's local units.
    internal static void DrawGlyph(VertexHelper vh, Shape shape, Vector2 p, float radius, float pixel, float heading, Color32 fill, bool casing)
    {
        float halo = casing ? .72f * pixel : 0f;
        float r = radius + halo;
        Vector2 forward = Vector2.up;
        if (heading != 0f)
        {
            float rad = heading * Mathf.Deg2Rad;
            forward = new Vector2(-Mathf.Sin(rad), Mathf.Cos(rad));
        }
        Vector2 x = new Vector2(forward.y, -forward.x) * r, y = forward * r;
        float stroke = Mathf.Max(1.25f * pixel, .22f * radius) + 2f * halo;
        switch (shape)
        {
            case Shape.Aircraft:
                // Sharp nose, swept delta main wings, and distinct horizontal tailplane.
                Tri(vh, p+y*1.32f, p-y*.96f-x*.19f, p-y*.96f+x*.19f, fill);
                Quad(vh, p+y*.42f, p+x-y*.36f, p-y*.06f, p-x-y*.36f, fill);
                Tri(vh, p-y*.56f, p-y*.98f-x*.44f, p-y*.98f+x*.44f, fill);
                break;
            case Shape.Rotor:
                Line(vh, p-y*.95f, p+y*.68f, stroke*1.18f, fill);
                Line(vh, p-x*.80f-y*.46f, p+x*.80f+y*.70f, stroke*.95f, fill);
                Line(vh, p+x*.80f-y*.46f, p-x*.80f+y*.70f, stroke*.95f, fill);
                break;
            case Shape.Ship:
                Quad(vh, p-x*.48f-y, p-x*.64f+y*.32f, p+x*.64f+y*.32f, p+x*.48f-y, fill);
                Tri(vh, p-x*.64f+y*.32f, p+y*1.28f, p+x*.64f+y*.32f, fill);
                break;
            case Shape.Missile:
                Tri(vh, p+y*1.30f, p-y-x*.32f, p-y+x*.32f, fill);
                break;
            case Shape.Armor:
                Line(vh, p-x*.68f-y*.74f, p-x*.68f+y*.74f, stroke*1.12f, fill);
                Line(vh, p+x*.68f-y*.74f, p+x*.68f+y*.74f, stroke*1.12f, fill);
                Quad(vh, p-x*.52f-y*.34f, p-x*.52f+y*.36f, p+x*.52f+y*.36f, p+x*.52f-y*.34f, fill);
                Line(vh, p+y*.22f, p+y*1.18f, stroke*.95f, fill);
                break;
            case Shape.Truck:
                // Side profile: the open cab/bed joint stays visible at overview scale.
                Quad(vh, p-x-y*.43f, p-x+y*.49f, p+x*.15f+y*.49f, p+x*.15f-y*.43f, fill);
                Quad(vh, p+x*.44f-y*.43f, p+x*.44f+y*.29f, p+x*.77f+y*.29f, p+x-y*.43f, fill);
                break;
            case Shape.Radar:
                // A dished receiver and mast, readable without a range ring.
                Line(vh, p-x*.84f+y*.64f, p-y*.04f, stroke*.95f, fill);
                Line(vh, p-y*.04f, p+x*.84f+y*.64f, stroke*.95f, fill);
                Line(vh, p-y*.04f, p-y*.76f, stroke*.95f, fill);
                Line(vh, p-x*.48f-y*.76f, p+x*.48f-y*.76f, stroke*.95f, fill);
                break;
            case Shape.Artillery:
                Quad(vh, p-x*.87f-y*.55f, p-x*.64f+y*.05f, p+x*.32f+y*.05f, p+x*.52f-y*.55f, fill);
                Line(vh, p-x*.10f-y*.04f, p+x*.99f+y*.98f, stroke*1.12f, fill);
                break;
            case Shape.Airfield: // the key to the airfield circles
                int hub = vh.currentVertCount;
                vh.AddVert(p, fill, Vector2.zero);
                for (int i = 0; i <= 12; i++)
                    vh.AddVert(p + new Vector2(Mathf.Cos(i * Mathf.PI / 6f), Mathf.Sin(i * Mathf.PI / 6f)) * r, fill, Vector2.zero);
                for (int i = 1; i <= 12; i++) vh.AddTriangle(hub, hub + i + 1, hub + i);
                break;
            case Shape.Unknown:
            case Shape.Objective:
                Diamond(vh, p, radius, stroke, fill);
                if (shape == Shape.Objective)
                    Quad(vh, p-x*.19f-y*.19f, p-x*.19f+y*.19f, p+x*.19f+y*.19f, p+x*.19f-y*.19f, fill);
                break;
            case Shape.Site:
                int first = vh.currentVertCount;
                for (int i = 0; i < DotRim.Length; i++) vh.AddVert(p + DotRim[i]*r, fill, Vector2.zero);
                for (int i = 2; i < DotRim.Length; i++) vh.AddTriangle(first, first+i, first+i-1);
                break;
            case Shape.Vehicle:
                Quad(vh, p-x-y*.58f, p-x*.70f+y*.60f, p+x*.70f+y*.60f, p+x-y*.58f, fill);
                break;
        }
    }

    private static void Append(VertexHelper vh, AvQuadBuffer b)
    {
        for (int q = 0; q < b.Count; q++)
        {
            int first = vh.currentVertCount;
            for (int k = 0; k < 4; k++)
            {
                int i = q * 4 + k;
                Rgba c = b.C[i];
                vh.AddVert(new Vector3(b.X[i], b.Y[i]), AvTheme.Unity(c), Vector2.zero);
            }
            vh.AddTriangle(first, first + 1, first + 2);
            vh.AddTriangle(first + 2, first + 3, first);
        }
    }

    internal static void Diamond(VertexHelper vh, Vector2 p, float r, float width, Color32 color)
    {
        Vector2 x = Vector2.right * r, y = Vector2.up * r;
        Line(vh,p+y,p+x,width,color); Line(vh,p+x,p-y,width,color);
        Line(vh,p-y,p-x,width,color); Line(vh,p-x,p+y,width,color);
    }

    internal static void Line(VertexHelper vh, Vector2 a, Vector2 b, float width, Color32 color)
    {
        Vector2 v = b - a;
        if (v.sqrMagnitude < .0001f) return;
        Vector2 n = new Vector2(-v.y, v.x) * (.5f * width / v.magnitude);
        Quad(vh, a+n, b+n, b-n, a-n, color);
    }
    internal static void Tri(VertexHelper vh, Vector2 a, Vector2 b, Vector2 c, Color32 color)
    {
        int n = vh.currentVertCount;
        vh.AddVert(a, color, Vector2.zero); vh.AddVert(b, color, Vector2.zero); vh.AddVert(c, color, Vector2.zero);
        vh.AddTriangle(n, n+1, n+2);
    }
    private static void Quad(VertexHelper vh, Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color32 color)
    {
        int n = vh.currentVertCount;
        vh.AddVert(a,color,Vector2.zero); vh.AddVert(b,color,Vector2.zero);
        vh.AddVert(c,color,Vector2.zero); vh.AddVert(d,color,Vector2.zero);
        vh.AddTriangle(n,n+1,n+2); vh.AddTriangle(n,n+2,n+3);
    }
}
