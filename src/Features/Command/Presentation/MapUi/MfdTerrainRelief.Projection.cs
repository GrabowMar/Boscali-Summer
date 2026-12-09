using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;
using BoscaliSummer.Features.Command.Domain;

namespace BoscaliSummer.Features.Command.Presentation.MapUi;

internal static partial class MfdTerrainRelief
{
    internal static bool TryProject(float worldX, float worldZ, Rect rect, out Vector2 point)
    {
        if (!IsDrawing || source == null)
        {
            point = default;
            return false;
        }
        return ProjectAt(worldX, worldZ, GroundHeight(worldX, worldZ) + SurfaceClearance, out point);
    }

    internal static float AirTrackHeight(GlobalPosition point)
    {
        float ground = GroundHeight(point.x, point.z);
        float lift = AirLift(point.y, ground);
        return ground + SurfaceClearance + (lift > .5f ? lift : 0f);
    }

    internal static bool TryProjectAirTrack(GlobalPosition fix, out Vector2 point)
    {
        point = default;
        return IsDrawing && source != null && ProjectAt(fix.x, fix.z, AirTrackHeight(fix), out point);
    }

    private static float AirLift(float altitude, float ground) =>
        Mathf.Clamp((altitude - seaLevel) * VerticalScale * ModelWidth / 81920f - ground, 0f, MaximumAirLift);

    private static bool TryProjectAtHeight(float worldX, float worldZ, float modelY,
        out Vector2 point)
    {
        point = default;
        if (!IsDrawing || source == null) return false;
        return ProjectAt(worldX, worldZ, modelY, out point);
    }

    private static bool ProjectAt(float worldX, float worldZ, float modelY, out Vector2 point)
    {
        point = default;
        Vector3 model = ModelAt(worldX, modelY, worldZ);
        if (poseExact)
        {
            if (Vector4.Dot(modelDepth, new Vector4(model.x, model.y, model.z, 1f)) >= 0f) return false;
            Vector3 at = modelToImage.MultiplyPoint3x4(model);
            point = (Vector2)at;
            return true;
        }
        if (owner == null || owner.mapBackground == null || owner.mapImage == null) return false;
        Vector3 world = sceneRoot.transform.position + model;
        Vector3 screen = camera.WorldToViewportPoint(world);
        if (screen.z <= 0f) return false;
        RectTransform viewport = owner.mapBackground.rectTransform;
        Rect bounds = viewport.rect;
        Vector3 uiWorld = viewport.TransformPoint(new Vector3(
            bounds.xMin + screen.x * bounds.width,
            bounds.yMin + screen.y * bounds.height));
        Vector3 imageLocal = owner.mapImage.transform.InverseTransformPoint(uiWorld);
        point = (Vector2)imageLocal;
        return true;
    }

    internal static void ProjectIcon(MapIcon icon, float mapDisplayFactor)
    {
        if (!IsDrawing || icon == null || icon.iconImage == null || mapDisplayFactor <= 0f ||
            owner == null || owner.mapImage == null) return;
        Transform symbol = icon.iconImage.transform;
        if (icon is UnitMapIcon still && Unchanged(still, symbol)) return;
        Quaternion nativeRotation = symbol.localRotation;
        Vector3 native = symbol.localPosition;
        float fixX = native.x / mapDisplayFactor, fixZ = native.y / mapDisplayFactor;
        if (!iconFixes.TryGetValue(icon, out IconFix fix))
        {
            fix = new IconFix { Airborne = true };
            if (iconFixes.Count < MaximumIcons) iconFixes.Add(icon, fix);
            minisMoved = true;
        }

        else if (Mathf.Abs(fixX - fix.X) > MiniMoveMetres || Mathf.Abs(fixZ - fix.Z) > MiniMoveMetres)
            minisMoved = true;
        fix.X = fixX;
        fix.Z = fixZ;
        fix.Depth = native.z;
        fix.NativeScale = symbol.localScale;
        bool wasAirborne = fix.Airborne;
        fix.Airborne = false;
        if (icon is UnitMapIcon trackedIcon &&
            (trackedIcon.unit is Aircraft || trackedIcon.unit is Missile))
        {
            fix.Altitude = icon.globalPosition.y / mapDisplayFactor;

            TrackingInfo tracking = trackedIcon.trackingInfo;
            bool observed = tracking == null || tracking.Observed();
            if (trackedIcon.unit is Missile) fix.Airborne = true;
            else if (!observed) fix.Airborne = wasAirborne;

            else fix.Airborne = ((Aircraft)trackedIcon.unit).radarAlt > .2f;
        }
        if (wasAirborne != fix.Airborne) minisMoved = true;
        if (icon is UnitMapIcon unitIcon && unitIcon.unit != null && unitIcon.unit.definition != null && unitIcon.unit.definition.mapOrient)
        {
            float nativeAngle = symbol.eulerAngles.z;
            if (!headings.TryGetValue(unitIcon, out HeadingMark headingMark))
            {
                headingMark = new HeadingMark();
                if (headings.Count < MaximumIcons) headings.Add(unitIcon, headingMark);
            }
            if (!(Mathf.Abs(Mathf.DeltaAngle(nativeAngle, headingMark.Projected)) < .01f))
                headingMark.Native = nativeAngle;
        }

        PlaceProjectedIcon(icon, fix, poseExact);
        if (icon is UnitMapIcon placed) Remember(placed, fix, symbol, nativeRotation);
    }

    // Vanilla re-sends a fifth of all icons every frame; one whose inputs match the last full placement in this epoch
    // gets that placement's transform back, skipping projection, stems and plates (about a microsecond against five).
    private static bool Unchanged(UnitMapIcon icon, Transform symbol)
    {
        if (!poseExact || !iconFixes.TryGetValue(icon, out IconFix fix) || fix.Epoch != placeEpoch ||
            fix.KeyPosition != icon.globalPosition || fix.KeyColor != icon.iconImage.color ||
            fix.KeySelected != selectedSet.Contains(icon) || fix.KeyScale != symbol.localScale ||
            fix.KeyRotation != symbol.localRotation || fix.KeyShown != icon.iconImage.isActiveAndEnabled) return false;
        symbol.localPosition = fix.OutPosition;
        symbol.localScale = fix.OutScale;
        symbol.localRotation = fix.OutRotation;
        return true;
    }

    private static void Remember(UnitMapIcon icon, IconFix fix, Transform symbol, Quaternion nativeRotation)
    {
        fix.Epoch = poseExact ? placeEpoch : -1;
        fix.LookEpoch = lookEpoch;
        fix.KeyPosition = icon.globalPosition;
        fix.KeyScale = fix.NativeScale;
        fix.KeyRotation = nativeRotation;
        fix.KeyShown = icon.iconImage.isActiveAndEnabled;
        fix.KeySelected = selectedSet.Contains(icon);
        fix.KeyColor = icon.iconImage.color;
        fix.OutPosition = symbol.localPosition;
        fix.OutScale = symbol.localScale;
        fix.OutRotation = symbol.localRotation;
    }

    private static void ReprojectCachedIcons(bool place, bool move = false)
    {
        if (owner == null || owner.mapImage == null) return;
        RectTransform imageRect = MapImageRect(owner.mapImage);
        if (imageRect == null) return;
        bool fast = poseExact;
        float overview = MapSymbology.Overview();
        staleIconFixes.Clear();
        foreach (KeyValuePair<MapIcon, IconFix> entry in iconFixes)
        {
            if (entry.Key == null || entry.Key.iconImage == null)
            {
                if (staleIconFixes.Count < 64) staleIconFixes.Add(entry.Key);
                continue;
            }
            if (!place) continue;
            // Stems (airborne, selected, airbases) change length and lift with the view: those few get the full placement.
            if (move && !entry.Value.Stem) MoveProjectedIcon(entry.Key, entry.Value, overview);
            else PlaceProjectedIcon(entry.Key, entry.Value, fast, bulk: true);
        }
        foreach (MapIcon icon in staleIconFixes)
        {
            iconFixes.Remove(icon);
            minisMoved = true;
            if (icon is UnitMapIcon unitIcon)
            {
                headings.Remove(unitIcon);
                miniKinds.Remove(unitIcon);
            }
            if (stems.TryGetValue(icon, out StemMark stem))
            {
                if (stem.Line != null) Object.Destroy(stem.Line.gameObject);
                if (stem.Foot != null) Object.Destroy(stem.Foot.gameObject);
            }
            stems.Remove(icon);
            if (icon is AirbaseMapIcon airbase && airbaseMarks.TryGetValue(airbase, out AirbaseMark airbaseMark))
            {
                if (airbaseMark.Image != null) Object.Destroy(airbaseMark.Image.gameObject);
                airbaseMarks.Remove(airbase);
            }
        }
    }

    private static bool BuildProjection()
    {
        if (!IsDrawing || source == null || owner == null || owner.mapBackground == null || owner.mapImage == null ||
            !camera.orthographic) return false;
        RectTransform viewport = owner.mapBackground.rectTransform;
        Rect bounds = viewport.rect;

        Matrix4x4 toViewport = Matrix4x4.TRS(new Vector3(bounds.center.x, bounds.center.y, 0f),
            Quaternion.identity, new Vector3(bounds.width * .5f, bounds.height * .5f, 0f));
        Matrix4x4 modelToView = camera.worldToCameraMatrix * Matrix4x4.Translate(sceneRoot.transform.position);
        modelToUi = viewport.localToWorldMatrix * toViewport * camera.projectionMatrix * modelToView;
        modelToImage = owner.mapImage.transform.worldToLocalMatrix * modelToUi;
        modelDepth = modelToView.GetRow(2);
        fastParent = null;
        return true;
    }

    private static Matrix4x4 ToParent(Transform parent)
    {
        if (ReferenceEquals(parent, fastParent)) return modelToParent;
        fastParent = parent;
        modelToParent = parent.worldToLocalMatrix * modelToUi;
        parentToWorld = parent.localToWorldMatrix;
        return modelToParent;
    }

    // True when the projection only grew or shrank and shifted since `then` (a zoom or pan of the orthographic camera):
    // every model direction then lands at the same angle, so headings, stems and plates placed under `then` still hold.
    private static bool Scaled(Matrix4x4 now, Matrix4x4 then)
    {
        float a = 0f, b = 0f;
        for (int c = 0; c < 3; c++)
        for (int r = 0; r < 3; r++)
        {
            a += now[r, c] * now[r, c];
            b += then[r, c] * then[r, c];
        }
        if (b <= 0f) return false;
        float k = Mathf.Sqrt(a / b), tolerance = 1e-4f * Mathf.Sqrt(a);
        for (int c = 0; c < 3; c++)
        for (int r = 0; r < 3; r++)
            if (Mathf.Abs(now[r, c] - k * then[r, c]) > tolerance) return false;
        return true;
    }
}

internal sealed class MfdMapProjection
{
    internal static readonly MfdMapProjection Instance = new MfdMapProjection();

    public bool IsActive => MfdTerrainRelief.IsDrawing;
    public int Revision => MfdTerrainRelief.ViewRevision;

    public bool TryProject(float worldX, float worldZ, out float mapX, out float mapY)
    {
        mapX = mapY = 0f;

        if (!MfdTerrainRelief.TryProject(worldX, worldZ, default, out Vector2 at)) return false;
        mapX = at.x;
        mapY = at.y;
        return true;
    }

    public bool TryGetIsLand(out Func<float, float, bool> isLand)
    {
        isLand = MfdTerrainRelief.TryGetHeightField(out TerrainHeightField terrain) ? terrain.IsLand : null;
        return isLand != null;
    }
}
