using UnityEngine;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Core.Ui;

// Shared by the flat viewport and the satellite surface for non-overlapping strategic resource plant
// markers. Clickable Front pin buttons were retired in favor of StrMapHitLayer so map drags are never
// intercepted and folded STR drawers stay clean.
internal sealed class WarMapPins
{
    private const int Capacity = 12;
    private const float Height = 24f;
    private readonly Rect[] occupied = new Rect[2 * Capacity + WarResourceMarkers.Capacity];
    private Rect[] callouts;
    private int calloutCount;
    private WarResourceMarkers resources;
    private RectTransform root;
    private Matrix4x4 toSurface;
    private Vector2 size;
    private bool projected;
    private float factor;
    private int occupiedCount;
    private (int topoRev, int view, byte side, bool economy, bool deposits, WarResource? filter, int theme, int plants) previous;

    public void Hide()
    {
        resources?.Hide();
        AvBind.Active(root, false);
    }

    public void Dispose()
    {
        Hide();
        if (root != null) UnityEngine.Object.Destroy(root.gameObject);
        root = null;
        resources = null;
    }

    // The flat map also draws its own staff callouts in viewport coordinates.
    internal void SetCallouts(Rect[] placed, int visible)
    {
        if (visible == 0 && calloutCount == 0) return;
        callouts = placed;
        calloutCount = visible;
        previous = default;
    }

    public void Refresh(DynamicMap map, RectTransform surface, bool relief, byte side, bool logistics = false)
    {
        bool economy = CommandOverlayState.IsCommanderActive || CommandOverlayState.ProductionVisible;
        bool resourceLayer = relief ? logistics : CommandOverlayState.IndustryVisible;
        bool filterActive = CommandOverlayState.ResourceFilter.HasValue;
        bool deposits = filterActive || (resourceLayer && (!economy || CommandOverlayState.ProductionVisible || CommandOverlayState.ResourcesVisible));
        WarResource? filter = deposits && (economy || filterActive) ? CommandOverlayState.ResourceFilter : null;
        if (!deposits || side == 0 || !WarState.Available || surface == null ||
            map == null || map.mapImage == null || !DynamicMap.mapMaximized)
        {
            Hide();
            return;
        }

        if (root == null || root.parent != surface)
        {
            Dispose();
            root = AvLay.Child(surface, "STR Resource Badges");
            AvLay.Fill(root);
            AvLay.Nest(root, false);
        }

        var state = (WarState.TopologyRevision, CommandOverlayState.MapProjection.Revision,
            side, economy, deposits, filter, AvStyleHost.FuiGeneration, WarResources.Revision);
        Matrix4x4 transform = root.worldToLocalMatrix * map.mapImage.transform.localToWorldMatrix;
        if (root.gameObject.activeSelf && previous == state && size == root.rect.size &&
            toSurface == transform && factor == map.mapDisplayFactor && projected == relief)
        {
            resources?.Hover(this);
            return;
        }

        previous = state;
        factor = map.mapDisplayFactor;
        projected = relief;
        toSurface = transform;
        size = root.rect.size;
        AvBind.Active(root, true);
        occupiedCount = 0;

        WarSnapshotView snapshot = WarState.ViewerSnapshot;
        resources ??= new WarResourceMarkers(root);
        resources.Begin();
        // Give friendly plants priority when zoomed out.
        for (int pass = 0; pass < 2; pass++)
        for (int i = 0; i < WarResources.Count; i++)
        {
            WarPlantView plant = WarResources.Plants[i];
            var kind = (WarResource)i;
            byte owner = WarMapRoute.TryZone(in snapshot, plant.ZoneId, out WarZoneView zone) ? zone.Owner : (byte)0;
            if (!plant.Known || (owner == side) != (pass == 0) ||
                (filter.HasValue && filter.Value != kind) || !Point(plant.X, plant.Z, out Vector2 at) ||
                !TryPlace(at, WarResourceMarkers.Width, out Rect rect, true)) continue;
            Reserve(rect, economy ? 4f : 12f);
            resources.Draw(at, rect, kind, plant.Standing ? WarResources.Yield(kind) : 0, owner, side);
        }
        resources.Commit();
        resources.Hover(this);
    }

    private bool Point(float x, float z, out Vector2 point)
    {
        point = default;
        float u = x * factor, v = z * factor;
        if (projected && !CommandOverlayState.MapProjection.TryProject(x, z, out u, out v)) return false;
        point = (Vector2)toSurface.MultiplyPoint3x4(new Vector3(u, v, 0f)) - root.rect.min;
        return point.x >= 0f && point.x <= size.x && point.y >= 0f && point.y <= size.y;
    }

    private void Reserve(Rect rect, float pad)
    {
        if (occupiedCount >= occupied.Length) return;
        occupied[occupiedCount++] = new Rect(rect.x - pad, rect.y - pad, rect.width + 2f * pad, rect.height + 2f * pad);
    }

    internal bool TryPlace(Vector2 at, float width, out Rect rect, bool deposit = false)
    {
        float height = deposit ? WarResourceMarkers.Height : Height;
        float minY = projected ? 14f : 54f;
        float maxY = size.y - height - (projected ? 14f : 88f);
        rect = default;
        if (maxY < minY || width > size.x - 24f) return false;
        for (int i = 0; i < (deposit ? 8 : 18); i++)
        {
            float gap = deposit ? 14f : 18f;
            float left = (i % 3) switch { 0 => at.x + gap, 1 => at.x - width - gap, _ => at.x - width * .5f };
            float offset = gap + (i / 6) * (height + 5f);
            float bottom = i % 6 < 3 ? at.y + offset : at.y - height - offset;
            if (deposit && i >= 6) bottom = at.y - height * .5f;
            rect = new Rect(Mathf.Clamp(left, 12f, size.x - width - 12f), Mathf.Clamp(bottom, minY, maxY), width, height);
            if (Mathf.Abs(rect.center.x - at.x) < width * .5f + 12f && Mathf.Abs(rect.center.y - at.y) < height * .5f + 12f) continue;
            bool free = true;
            for (int k = 0; k < occupiedCount; k++)
                if (rect.Overlaps(occupied[k])) { free = false; break; }
            if (free && calloutCount != 0)
            {
                Rect candidate = rect;
                candidate.position += root.rect.min;
                for (int k = 0; k < calloutCount; k++)
                    if (candidate.Overlaps(callouts[k])) { free = false; break; }
            }
            if (free) return true;
        }
        return false;
    }
}
