using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Ui;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Command.Presentation;

/// <summary>
/// The part of the 3D relief map that places unit icons, objective markers, waypoint lines and the camera arrow on the
/// terrain, and reads position and height under the cursor.
/// </summary>
internal static partial class MfdTerrainRelief
{
    private static readonly Dictionary<UnitMapIcon, int> symbolKinds = new Dictionary<UnitMapIcon, int>();

    internal static bool TryGlyph(UnitMapIcon icon, out MapGlyph glyph)
    {
        if (!symbolKinds.TryGetValue(icon, out int kind))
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
            if (symbolKinds.Count < MaximumIcons) symbolKinds.Add(icon, kind);
        }
        glyph = (MapGlyph)Mathf.Max(kind, 0);
        return kind >= 0;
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
        if (icon is UnitMapIcon plated) MapSymbology.Sync(plated);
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

    internal static void ProjectMarker(Transform marker, float mapDisplayFactor)
    {
        if (!IsDrawing || marker == null || mapDisplayFactor <= 0f ||
            owner == null || owner.mapImage == null) return;
        Vector3 native = marker.localPosition;
        StoreAndPlaceMarker(marker, new Vector3(native.x / mapDisplayFactor, native.y / mapDisplayFactor, native.z));
    }

    private static void StoreAndPlaceMarker(Transform marker, Vector3 fix)
    {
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
            Vector3 nextPos = new Vector3(at.x, at.y, vector.localPosition.z);
            if (vector.localPosition != nextPos) vector.localPosition = nextPos;
            Vector3 nextEuler = new Vector3(0f, 0f, -Mathf.Atan2(at.x - previous.x, at.y - previous.y) * Mathf.Rad2Deg + 180f);
            if (vector.localEulerAngles != nextEuler) vector.localEulerAngles = nextEuler;
            Vector3 nextScale = new Vector3(4f * inverse, (at - previous).magnitude, 4f * inverse);
            if (vector.localScale != nextScale) vector.localScale = nextScale;
            float z = nextPos.z;
            if (w.marker != null)
            {
                z = w.marker.transform.localPosition.z;
                Vector3 markerPos = new Vector3(at.x, at.y, z);
                if (w.marker.transform.localPosition != markerPos) w.marker.transform.localPosition = markerPos;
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

    private static bool lastCamIndicatorValid;
    private static int lastCamIndicatorRev = -1;
    private static Transform lastCamIndicatorMarker;
    private static float lastCamIndicatorFactor;
    private static GlobalPosition lastCamIndicatorPos;
    private static float lastCamIndicatorYaw;

    private static void ProjectCameraIndicator()
    {
        Transform marker = owner != null && owner.viewIndicator != null ? owner.viewIndicator.transform : null;
        CameraStateManager main = SceneSingleton<CameraStateManager>.i;
        if (marker == null || main == null) return;
        RectTransform image = MapImageRect(owner.mapImage);
        if (image == null) return;

        GlobalPosition position = main.transform.GlobalPosition();
        float yaw = main.transform.eulerAngles.y;
        float factor = owner.mapDisplayFactor;
        if (lastCamIndicatorValid && lastCamIndicatorRev == viewRevision &&
            ReferenceEquals(marker, lastCamIndicatorMarker) &&
            factor == lastCamIndicatorFactor &&
            Mathf.Abs(Mathf.DeltaAngle(yaw, lastCamIndicatorYaw)) < 0.1f &&
            (position.x - lastCamIndicatorPos.x) * (position.x - lastCamIndicatorPos.x) +
            (position.z - lastCamIndicatorPos.z) * (position.z - lastCamIndicatorPos.z) < 0.25f)
            return;
        lastCamIndicatorValid = true;
        lastCamIndicatorRev = viewRevision;
        lastCamIndicatorMarker = marker;
        lastCamIndicatorFactor = factor;
        lastCamIndicatorPos = position;
        lastCamIndicatorYaw = yaw;

        StoreAndPlaceMarker(marker, new Vector3(position.x, position.z, marker.localPosition.z));
        float heading = yaw * Mathf.Deg2Rad;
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

    private static readonly Dictionary<ObjectiveMarker, Text> objectiveText = new Dictionary<ObjectiveMarker, Text>();
    private static readonly Color HaloInk = AvTheme.TextInk.WithAlpha(.8f);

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
        if (marker == null || objectiveText.ContainsKey(marker)) return;
        Text field = marker.GetComponentInChildren<Text>(true);
        objectiveText.Add(marker, field);
        Halo(field);
    }

    private static bool TryCursor(DynamicMap map, out GlobalPosition position) =>
        TryMapCursor(map, Input.mousePosition, out position);

    internal static bool TryMapCursor(DynamicMap map, Vector2 screen, out GlobalPosition position)
    {
        position = default;
        if (!IsDrawing || map != owner) return false;
        if (!ViewportPoint(screen, out float u, out float v)) return false;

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
