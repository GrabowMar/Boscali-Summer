using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Ui;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Command.Presentation.MapUi;

internal static partial class MfdTerrainRelief
{
    private const float MiniLength = .03f;

    private const float MiniMoveMetres = 3f;

    private const float MiniBeat = .2f, MiniSweep = 1f;
    // A rebuild for moved units writes a quarter of the minis per frame; in one go it was ~22k vertices and 0.7 ms.
    private const int MiniSlices = 4, MiniSliceFloor = 64;
    private static float nextMinis, lastMinis, minisSize;
    private static bool minisShown, minisMoved, minisForce;
    private static readonly Dictionary<UnitMapIcon, int> miniKinds = new Dictionary<UnitMapIcon, int>();
    private static readonly List<KeyValuePair<MapIcon, IconFix>> miniQueue = new List<KeyValuePair<MapIcon, IconFix>>(512);
    private static readonly List<Image> newlyGhosted = new List<Image>(64);
    private static int miniCursor = -1, miniStep;

    private static HashSet<Image> ghosted = new HashSet<Image>();
    private static HashSet<Image> nextGhosted = new HashSet<Image>();

    private static void RedrawMinis() => minisForce = true;

    // Selection rebuilds every mini in one frame. A zoom rescales the mesh in place, and finishes any pass in progress at
    // the new size. Units moving start a sliced pass, and the mesh (with the 2D icons it hides) changes at its last slice.
    private static bool UpdateMinis()
    {
        if (!MapSymbology.Enabled || CommandSettings.Current?.MapMinis3D?.Value != true)
        {
            if (minisShown)
            {
                RestoreGlyphs();
                return true;
            }
            return false;
        }

        float time = Time.unscaledTime, size = camera.orthographicSize * MapSymbology.SizeFactor();
        bool now = minisForce || minisSize <= 0f;
        if (!now && !Mathf.Approximately(size, minisSize))
        {
            MapMinis.Rescale(size / minisSize);
            minisSize = size;
            if (miniCursor < 0)
            {
                MapMinis.End();
                return true;
            }
            now = true;
        }
        else if (now || (miniCursor < 0 && minisMoved && time >= nextMinis)) StartMinis(time, size);
        else if (miniCursor < 0)
        {
            if (time >= lastMinis + MiniSweep)
            {
                lastMinis = time;
                foreach (Image image in ghosted)
                    if (image != null) image.canvasRenderer.SetAlpha(0f);
            }
            return false;
        }
        int end = now ? miniQueue.Count : Mathf.Min(miniQueue.Count, miniCursor + miniStep);
        for (; miniCursor < end; miniCursor++) WriteMini(miniQueue[miniCursor].Key, miniQueue[miniCursor].Value);
        if (miniCursor < miniQueue.Count) return false;
        FinishMinis();
        return true;
    }

    private static void StartMinis(float time, float size)
    {
        nextMinis = time + MiniBeat;
        lastMinis = time;
        minisSize = size;
        minisShown = true;
        minisMoved = minisForce = false;
        MapMinis.Begin(sceneRoot.transform, TerrainLayer);
        nextGhosted.Clear();
        newlyGhosted.Clear();
        miniQueue.Clear();
        foreach (KeyValuePair<MapIcon, IconFix> entry in iconFixes) miniQueue.Add(entry);
        miniStep = Mathf.Max(MiniSliceFloor, (miniQueue.Count + MiniSlices - 1) / MiniSlices);
        miniCursor = 0;
    }

    private static void WriteMini(MapIcon key, IconFix fix)
    {
        if (key == null || !(key is UnitMapIcon icon) || icon.iconImage == null) return;
        Image image = icon.iconImage;
        if (!image.isActiveAndEnabled || !MiniKind(icon, out MapGlyph glyph)) return;
        float ground = GroundHeight(fix.X, fix.Z);
        float lift = fix.Airborne
            ? AirLift(fix.Altitude, ground) : 0f;
        Vector2 forward = Vector2.up;
        if (headings.TryGetValue(icon, out HeadingMark mark))
        {
            float heading = mark.Native * Mathf.Deg2Rad;
            forward = new Vector2(-Mathf.Sin(heading), Mathf.Cos(heading));
        }
        float length = minisSize * MiniLength * (selectedSet.Contains(icon) ? 1.16f : 1f);
        Vector3 at = ModelAt(fix.X, ground + SurfaceClearance + lift, fix.Z);

        Sprite own = glyph == MapGlyph.Aircraft && icon.unit != null && icon.unit.definition != null
            ? icon.unit.definition.mapIcon : null;
        if (!MapMinis.Add(own, glyph, at, forward, length, image.color, lift <= .5f)) return;
        nextGhosted.Add(image);
        if (!ghosted.Contains(image)) newlyGhosted.Add(image);
    }

    private static void FinishMinis()
    {
        miniCursor = -1;
        miniQueue.Clear();
        MapMinis.End();
        foreach (Image image in newlyGhosted)
            if (image != null) image.canvasRenderer.SetAlpha(0f);
        newlyGhosted.Clear();
        foreach (Image image in ghosted)
            if (image != null && !nextGhosted.Contains(image)) image.canvasRenderer.SetAlpha(1f);
        HashSet<Image> spare = ghosted;
        ghosted = nextGhosted;
        nextGhosted = spare;
    }

    private static bool MiniKind(UnitMapIcon icon, out MapGlyph glyph)
    {
        if (!miniKinds.TryGetValue(icon, out int kind))
        {
            Unit unit = icon.unit;
            glyph = default;
            if (unit == null) return false;
            Sprite own = unit.definition != null ? unit.definition.mapIcon : null;
            bool fixedStructure = unit is Ship && unit.definition is ShipDefinition ship &&
                ship.shipInfo != null && ship.shipInfo.topSpeed <= 0f;
            kind = fixedStructure ? (int)MapGlyph.Contact : unit is Ship ? (int)MapGlyph.Hull
                : unit is Aircraft ? (int)(own != null && own.name.Contains("helo", StringComparison.OrdinalIgnoreCase)
                    ? MapGlyph.Helicopter : MapGlyph.Aircraft)
                : unit is GroundVehicle ? (int)MapSymbology.GroundGlyph(unit.definition is VehicleDefinition vehicle
                    ? vehicle.vehicleType : VehicleType.LCV)
                : unit is Building ? (int)MapGlyph.Contact : -1;
            if (miniKinds.Count < MaximumIcons) miniKinds.Add(icon, kind);
        }
        glyph = (MapGlyph)Mathf.Max(kind, 0);
        return kind >= 0;
    }

    private static void RestoreGlyphs()
    {
        minisShown = false;
        minisForce = true;
        nextMinis = 0f;
        miniCursor = -1;
        miniQueue.Clear();
        newlyGhosted.Clear();
        MapMinis.Clear();
        foreach (Image image in ghosted) if (image != null) image.canvasRenderer.SetAlpha(1f);
        ghosted.Clear();
        nextGhosted.Clear();
    }

    private static void UpdateAircraftTrails()
    {
        if (aircraftTrails == null || camera == null || sceneRoot == null || source == null) return;
        float time = Time.unscaledTime;
        if (time >= nextTrailSample)
        {
            aircraftTrails.BeginSample(time);
            int seen = 0;
            if (owner != null && owner.mapIcons != null)
            foreach (MapIcon mapIcon in owner.mapIcons)
            {
                if (seen >= 48) break;
                if (!(mapIcon is UnitMapIcon icon) || !(icon.unit is Aircraft) ||
                    icon.iconImage == null || !icon.iconImage.isActiveAndEnabled ||
                    !iconFixes.TryGetValue(mapIcon, out IconFix fix) || !fix.Airborne) continue;

                float ground = GroundHeight(fix.X, fix.Z);
                float lift = AirLift(fix.Altitude, ground);
                Vector3 model = ModelAt(fix.X, ground + SurfaceClearance + (lift > .5f ? lift : 0f), fix.Z);
                aircraftTrails.Record(icon, model, icon.iconImage.color);
                seen++;
            }
            aircraftTrails.EndSample(camera, sceneRoot.transform.position, viewRevision, time);
            nextTrailSample = time + .45f;
        }
        else aircraftTrails.Refresh(camera, sceneRoot.transform.position, viewRevision, time);
        aircraftTrails.Follow();
    }

    private static void PlaceProjectedIcon(MapIcon icon, IconFix fix, bool fast, bool bulk = false)
    {
        float groundHeight = GroundHeight(fix.X, fix.Z);
        Transform symbol = icon.iconImage.transform;
        float lift = fix.Airborne ? AirLift(fix.Altitude, groundHeight) : 0f;
        Vector2 point = default;
        Vector3 groundPoint, parentPoint;
        if (fast)
        {
            Matrix4x4 toParent = ToParent(symbol.parent);
            Vector3 model = ModelAt(fix.X, groundHeight + SurfaceClearance, fix.Z);
            groundPoint = parentPoint = toParent.MultiplyPoint3x4(model);
            if (lift > .5f) parentPoint = toParent.MultiplyPoint3x4(model + Vector3.up * lift);
        }
        else
        {
            if (!TryProjectAtHeight(fix.X, fix.Z, groundHeight + SurfaceClearance, out point)) return;
            Vector3 screenPoint = owner.mapImage.transform.TransformPoint(new Vector3(point.x, point.y, 0f));
            groundPoint = parentPoint = symbol.parent.InverseTransformPoint(screenPoint);
            if (lift > .5f && TryProjectAtHeight(fix.X, fix.Z,
                    groundHeight + SurfaceClearance + lift, out Vector2 iconPoint))
            {
                Vector3 raised = owner.mapImage.transform.TransformPoint(
                    new Vector3(iconPoint.x, iconPoint.y, 0f));
                parentPoint = symbol.parent.InverseTransformPoint(raised);
            }
        }
        symbol.localPosition = new Vector3(parentPoint.x, parentPoint.y, fix.Depth);

        bool selected = selectedSet.Contains(icon);
        if (bulk) symbol.localScale = fix.NativeScale;

        Vector3 unit = Vector3.zero;
        bool fitted = icon is UnitMapIcon framed && MapSymbology.Fit(framed, selected, out unit);
        fix.Unit = unit;
        fix.Overview = MapSymbology.Overview();
        if (!fitted)
        {
            RectTransform symbolRect = symbol as RectTransform;
            float pixels = symbolRect != null
                ? Mathf.Max(symbolRect.rect.width, symbolRect.rect.height) : 15f;
            float size = pixels * Mathf.Max(Mathf.Abs(symbol.lossyScale.x),
                Mathf.Abs(symbol.lossyScale.y));

            bool airfield = icon is AirbaseMapIcon;
            float cap = airfield ? 22f : selected ? 17f : 11f;
            if ((size > cap || airfield) && size > .01f) symbol.localScale *= cap / size;
        }
        if (icon is UnitMapIcon unitIcon && headings.TryGetValue(unitIcon, out HeadingMark mark))
        {
            float heading = mark.Native * Mathf.Deg2Rad;
            Vector2 direction = default;
            if (fast)
                direction = modelToImage.MultiplyVector(new Vector3(-Mathf.Sin(heading), 0f, Mathf.Cos(heading)) * 10f);
            else if (TryProject(fix.X - Mathf.Sin(heading) * 1000f,
                    fix.Z + Mathf.Cos(heading) * 1000f, default, out Vector2 ahead))
                direction = ahead - point;
            if (direction.sqrMagnitude > .01f)
            {
                float projected = Mathf.Atan2(-direction.x, direction.y) * Mathf.Rad2Deg;
                symbol.eulerAngles = new Vector3(0f, 0f, projected);
                mark.Projected = projected;
            }
        }
        fix.Stem = PlaceStem(icon, symbol, groundPoint, parentPoint, lift > .5f);
        if (icon is UnitMapIcon plated) MapSymbology.Sync(plated);
        if (icon is AirbaseMapIcon airbase) SyncAirbaseMark(airbase);
    }

    // A zoom or pan scales and shifts the whole projection, so an icon's last full placement (heading, size, plate) still
    // holds and only its position moves, with the glyph growth that follows the zoom: a few native writes instead of ~20.
    private static void MoveProjectedIcon(MapIcon icon, IconFix fix, float overview)
    {
        Transform symbol = icon.iconImage.transform;
        Matrix4x4 toParent = ToParent(symbol.parent);
        Vector3 at = toParent.MultiplyPoint3x4(ModelAt(fix.X, GroundHeight(fix.X, fix.Z) + SurfaceClearance, fix.Z));
        at.z = fix.Depth;
        symbol.localPosition = at;
        bool grows = fix.Unit != Vector3.zero;
        if (grows) symbol.localScale = fix.Unit * overview;
        if (!(icon is UnitMapIcon plated)) return;
        MapSymbology.Follow(plated, parentToWorld.MultiplyPoint3x4(at), grows ? overview / fix.Overview : 1f);
        if (fix.LookEpoch != lookEpoch) return;
        // Stamped like a full placement, so vanilla's next re-send of this icon takes the Unchanged fast path.
        fix.Epoch = placeEpoch;
        fix.OutPosition = at;
        if (grows) fix.OutScale = fix.Unit * overview;
    }

    private static void SyncAirbaseMark(AirbaseMapIcon icon)
    {
        if (!airbaseMarks.TryGetValue(icon, out AirbaseMark mark) || mark == null || mark.Image == null)
        {
            if (mark != null) airbaseMarks.Remove(icon);
            if (airbaseMarks.Count >= 64 || icon.iconImage == null) return;
            var go = new GameObject("NOAvionics.AirbaseMark", typeof(RectTransform),
                typeof(CanvasRenderer), typeof(Image), typeof(AirbaseHitTarget));
            go.transform.SetParent(icon.iconImage.transform.parent, false);
            go.transform.SetAsLastSibling();

            Image image = go.GetComponent<Image>();
            image.color = Color.clear;
            image.raycastTarget = true;
            go.GetComponent<AirbaseHitTarget>().Icon = icon;
            mark = new AirbaseMark { Image = image };
            airbaseMarks.Add(icon, mark);
        }
        else if (icon.iconImage != null && mark.Image.transform.parent != icon.iconImage.transform.parent)
        {
            mark.Image.transform.SetParent(icon.iconImage.transform.parent, false);
        }
        AvBind.Active(mark.Image, true);
        if (mark.Image.raycastTarget != icon.iconImage.raycastTarget)
            mark.Image.raycastTarget = icon.iconImage.raycastTarget;
        Transform symbol = icon.iconImage.transform;
        RectTransform marker = mark.Image.rectTransform;
        float scale = Mathf.Max(.001f, Mathf.Abs(marker.parent.lossyScale.x));
        if (marker.localPosition != symbol.localPosition)
            marker.localPosition = symbol.localPosition;
        float side = 34f / scale;
        if (!Mathf.Approximately(marker.sizeDelta.x, side))
            marker.sizeDelta = Vector2.one * side;
    }

    internal static void ProjectMarker(Transform marker, float mapDisplayFactor)
    {
        if (!IsDrawing || marker == null || mapDisplayFactor <= 0f ||
            owner == null || owner.mapImage == null) return;
        Vector3 native = marker.localPosition;
        Vector3 fix = new Vector3(native.x / mapDisplayFactor, native.y / mapDisplayFactor, native.z);
        if (markerFixes.ContainsKey(marker) || markerFixes.Count < 256) markerFixes[marker] = fix;
        PlaceProjectedMarker(marker, fix);
    }

    private static void PlaceProjectedMarker(Transform marker, Vector3 fix)
    {
        RectTransform rect = MapImageRect(owner.mapImage);
        if (rect == null || !TryProject(fix.x, fix.y, rect.rect, out Vector2 point)) return;
        Vector3 screen = rect.TransformPoint(new Vector3(point.x, point.y));
        Vector3 local = marker.parent.InverseTransformPoint(screen);
        marker.localPosition = new Vector3(local.x, local.y, fix.z);
    }

    private static MapWaypoint anchoredWaypoint;
    private static GlobalPosition waypointAnchor;

    private static void ProjectWaypoints(DynamicMap map)
    {
        List<MapWaypoint> list = map.waypoints;
        List<GlobalPosition> fixes = map.constructWaypoints;
        if (list == null || fixes == null || list.Count == 0 || list.Count != fixes.Count) return;
        if (list[0] != anchoredWaypoint)
        {
            anchoredWaypoint = list[0];
            waypointAnchor = map.selectedIcons.Count > 0 && map.selectedIcons[0] is UnitMapIcon u && u.unit != null
                ? u.unit.GlobalPosition() : fixes[0];
        }
        RectTransform image = MapImageRect(map.mapImage);
        if (image == null || list[0].vector == null) return;
        Rect rect = image.rect;
        Transform layer = list[0].vector.transform.parent;
        if (!WaypointLocal(image, rect, layer, waypointAnchor, out Vector2 previous)) return;
        float inverse = 1f / Mathf.Max(.01f, map.mapImage.transform.localScale.x);
        for (int i = 0; i < list.Count; i++)
        {
            MapWaypoint w = list[i];
            if (w.vector == null || !WaypointLocal(image, rect, layer, fixes[i], out Vector2 at)) continue;
            Transform vector = w.vector.transform;
            vector.localPosition = new Vector3(at.x, at.y, vector.localPosition.z);
            vector.localEulerAngles = new Vector3(0f, 0f, -Mathf.Atan2(at.x - previous.x, at.y - previous.y) * Mathf.Rad2Deg + 180f);
            vector.localScale = new Vector3(4f * inverse, (at - previous).magnitude, 4f * inverse);
            float z = vector.localPosition.z;
            if (w.marker != null)
            {
                z = w.marker.transform.localPosition.z;
                w.marker.transform.localPosition = new Vector3(at.x, at.y, z);
            }

            w.previousWaypoint = new Vector3(previous.x, previous.y, z);
            previous = at;
        }
    }

    private static bool WaypointLocal(RectTransform image, Rect rect, Transform layer, GlobalPosition fix, out Vector2 local)
    {
        local = default;
        if (!TryProject(fix.x, fix.z, rect, out Vector2 point)) return false;
        Vector3 at = layer.InverseTransformPoint(image.TransformPoint(new Vector3(point.x, point.y)));
        local = (Vector2)at;
        return true;
    }

    private static void ReprojectCachedMarkers()
    {
        staleMarkers.Clear();
        foreach (KeyValuePair<Transform, Vector3> entry in markerFixes)
        {
            if (entry.Key == null) staleMarkers.Add(entry.Key);
            else PlaceProjectedMarker(entry.Key, entry.Value);
        }
        foreach (Transform marker in staleMarkers) markerFixes.Remove(marker);
    }

    private static void RefreshSelectedMarkers()
    {
        labelFrame = -1;
        staleSelectedMarkers.Clear();
        foreach (KeyValuePair<TargetMarker, MarkerLabels> entry in markerLabels)
        {
            if (entry.Key == null) staleSelectedMarkers.Add(entry.Key);
            else FollowIcon(entry.Key);
        }
        foreach (TargetMarker marker in staleSelectedMarkers)
        {
            markerLabels.Remove(marker);
            markerCanvases.Remove(marker);
        }
    }

    private static void ProjectCameraIndicator()
    {
        Transform marker = owner != null && owner.viewIndicator != null ? owner.viewIndicator.transform : null;
        CameraStateManager main = SceneSingleton<CameraStateManager>.i;
        if (marker == null || main == null) return;
        RectTransform image = MapImageRect(owner.mapImage);
        if (image == null) return;

        GlobalPosition position = main.transform.GlobalPosition();
        marker.localPosition = new Vector3(position.x * owner.mapDisplayFactor,
            position.z * owner.mapDisplayFactor, marker.localPosition.z);
        ProjectMarker(marker, owner.mapDisplayFactor);
        float heading = main.transform.eulerAngles.y * Mathf.Deg2Rad;
        Rect rect = image.rect;
        if (TryProject(position.x, position.z, rect, out Vector2 point) &&
            TryProject(position.x + Mathf.Sin(heading) * 1000f,
                position.z + Mathf.Cos(heading) * 1000f, rect, out Vector2 ahead))
        {
            Vector2 direction = ahead - point;
            if (direction.sqrMagnitude > .01f)
                marker.rotation = image.rotation * Quaternion.Euler(0f, 0f,
                    Mathf.Atan2(-direction.x, direction.y) * Mathf.Rad2Deg);
        }
    }

    private static readonly HashSet<int> haloedObjectives = new HashSet<int>();
    private static readonly Color HaloInk = new Color(.01f, .04f, .06f, .8f);

    // Vanilla legacy text sits straight on busy relief: a thin dark halo keeps it legible (map labelling practice, 2026-12-07).
    internal static void Halo(Text text)
    {
        if (text == null || text.GetComponent<Outline>() != null) return;
        Outline halo = text.gameObject.AddComponent<Outline>();
        halo.effectColor = HaloInk;
        halo.effectDistance = new Vector2(1f, -1f);
    }

    internal static void HaloObjective(ObjectiveMarker marker)
    {
        if (marker != null && haloedObjectives.Add(marker.GetInstanceID())) Halo(marker.GetComponentInChildren<Text>(true));
    }

    internal static void FollowIcon(TargetMarker marker)
    {
        if (!IsDrawing || marker == null || marker.Icon == null || marker.Icon.iconImage == null) return;
        marker.transform.position = marker.Icon.iconImage.transform.position;

        if (labelFrame != Time.frameCount)
        {
            labelFrame = Time.frameCount;
            labelSpaces.Clear();
        }
        if (!markerLabels.TryGetValue(marker, out MarkerLabels labels))
        {
            if (markerLabels.Count >= 256) return;
            TMP_Text[] text = marker.GetComponentsInChildren<TMP_Text>(true);
            labels = new MarkerLabels { Text = text, InitiallyEnabled = new bool[text.Length] };
            for (int i = 0; i < text.Length; i++)
                labels.InitiallyEnabled[i] = text[i] != null && text[i].enabled;
            markerLabels.Add(marker, labels);
        }
        if (!markerCanvases.TryGetValue(marker, out Canvas canvas) || canvas == null)
        {
            if (markerCanvases.Count >= 256) markerCanvases.Clear();
            canvas = marker.GetComponentInParent<Canvas>();
            markerCanvases[marker] = canvas;
        }
        Camera uiCamera = MapUiPointer.UiCamera(canvas);
        Vector2 point = RectTransformUtility.WorldToScreenPoint(uiCamera, marker.transform.position);
        Rect area = new Rect(point.x + 12f, point.y - 42f, 112f, 50f);
        bool hovered = ((Vector2)Input.mousePosition - point).sqrMagnitude < 24f * 24f;
        bool show = owner != null && owner.mapBackground != null &&
            MapUiPointer.Contains(owner.mapBackground.rectTransform, point) &&
            (hovered || labelSpaces.Count < 16);
        for (int i = 0; show && i < labelSpaces.Count; i++)
            if (!hovered && area.Overlaps(labelSpaces[i])) show = false;
        if (show) labelSpaces.Add(area);
        for (int i = 0; i < labels.Text.Length; i++)
            if (labels.Text[i] != null && labels.Text[i].enabled != (show && labels.InitiallyEnabled[i]))
                labels.Text[i].enabled = show && labels.InitiallyEnabled[i];
    }

    // Returns whether the icon wants a stem (even past the stem cap), which also lifts a ground icon off its foot.
    private static bool PlaceStem(MapIcon icon, Transform symbol, Vector3 ground,
        Vector3 projected, bool airborne)
    {
        bool show = airborne || icon is AirbaseMapIcon || selectedSet.Contains(icon);
        if (!stems.TryGetValue(icon, out StemMark mark) || mark == null || mark.Line == null || mark.Foot == null)
        {
            if (mark != null)
            {
                if (mark.Line != null) Object.Destroy(mark.Line.gameObject);
                if (mark.Foot != null) Object.Destroy(mark.Foot.gameObject);
                stems.Remove(icon);
            }
            if (!show || stems.Count >= MaximumStems) return show;
            mark = new StemMark();
            mark.Line = MakeStemPart(symbol.parent, "NOAvionics.MapStem", 0);
            mark.Foot = MakeStemPart(symbol.parent, "NOAvionics.MapFoot", 1);
            stems.Add(icon, mark);
        }
        else if (show && mark.Line.transform.parent != symbol.parent)
        {
            mark.Line.transform.SetParent(symbol.parent, false);
            mark.Foot.transform.SetParent(symbol.parent, false);
        }
        AvBind.Active(mark.Line, show);
        AvBind.Active(mark.Foot, show);
        if (!show) return false;
        float scale = Mathf.Max(.001f, Mathf.Abs(symbol.parent.lossyScale.x));
        Vector3 tip = airborne ? projected : ground + Vector3.up * (12f / scale);
        Vector3 span = tip - ground;
        float length = Mathf.Max(1f / scale, span.magnitude);
        symbol.localPosition = new Vector3(tip.x, tip.y, symbol.localPosition.z);
        RectTransform line = mark.Line.rectTransform;
        line.localPosition = ground + span * .5f;
        line.localEulerAngles = new Vector3(0f, 0f,
            -Mathf.Atan2(span.x, span.y) * Mathf.Rad2Deg);
        line.sizeDelta = new Vector2(1.25f / scale, length);
        RectTransform foot = mark.Foot.rectTransform;
        foot.localPosition = ground;
        foot.localEulerAngles = new Vector3(0f, 0f, 45f);
        foot.sizeDelta = Vector2.one * (4.2f / scale);
        Color tone = icon.iconImage.color;
        mark.Line.color = tone.WithAlpha(.72f);
        mark.Foot.color = tone.WithAlpha(.95f);
        return true;
    }

    private static Image MakeStemPart(Transform parent, string name, int sibling)
    {
        var part = new GameObject(name, typeof(RectTransform), typeof(Image));
        part.transform.SetParent(parent, false);
        part.transform.SetSiblingIndex(sibling);
        Image image = part.GetComponent<Image>();
        image.raycastTarget = false;
        return image;
    }

    private static bool TryCursor(DynamicMap map, out GlobalPosition position)
    {
        position = default;
        if (!IsDrawing || map != owner) return false;
        if (!ViewportPoint(Input.mousePosition, out float u, out float v)) return false;

        if (!poseExact || !cursorSampleValid || cursorSampleViewport.x != u || cursorSampleViewport.y != v)
        {
            cursorSampleHit = TryGround(u, v, out Vector3 point);
            cursorSamplePosition = cursorSampleHit
                ? new GlobalPosition(point.x / ModelSpanX * source.MapSize.x, 0f,
                    point.z / ModelSpanZ * source.MapSize.y)
                : default;
            cursorSampleViewport = new Vector2(u, v);
            cursorSampleValid = poseExact;
        }
        position = cursorSamplePosition;
        return cursorSampleHit;
    }

    internal static bool CursorInTerrain(DynamicMap map) => TryCursor(map, out _);
    internal static bool TryMapCursor(DynamicMap map, out GlobalPosition position) =>
        TryCursor(map, out position);

    internal static bool TryInspectCursor(out GlobalPosition position, out float elevation)
    {
        position = default;
        elevation = 0f;
        return owner != null && !MapUiPointer.OverControls() && TryCursor(owner, out position) &&
            TryElevation(position, out elevation);
    }

    internal static bool TryElevation(GlobalPosition position, out float elevation)
    {
        elevation = 0f;
        if (!IsDrawing || source == null) return false;
        elevation = seaLevel + GroundHeight(position.x, position.z) *
            81920f / (VerticalScale * ModelWidth);
        return true;
    }

    internal static bool TryFocusPosition(out GlobalPosition position)
    {
        position = default;
        if (!IsDrawing || source == null || ModelSpanX <= 0f || ModelSpanZ <= 0f) return false;
        position = new GlobalPosition(rig.FocusX / ModelSpanX * source.MapSize.x, 0f,
            rig.FocusZ / ModelSpanZ * source.MapSize.y);
        return true;
    }
}
