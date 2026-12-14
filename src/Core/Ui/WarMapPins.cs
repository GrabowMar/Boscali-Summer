using System;
using System.Globalization;
using UnityEngine;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

// Shared by the flat viewport and the satellite surface. Keep controls at screen size
// while the terrain pans, without intercepting clicks on the HQ or contact underneath.
internal sealed class WarMapPins
{
    private const int Capacity = 12;
    private const float Height = 24f;
    private readonly Pin[] pins = new Pin[Capacity];
    private readonly Rect[] occupied = new Rect[2 * Capacity + WarResourceMarkers.Capacity];
    private Rect[] callouts;
    private int calloutCount;
    private WarResourceMarkers resources;
    private RectTransform root;
    private AvVector leaders;
    private Matrix4x4 toSurface;
    private Vector2 size;
    private bool projected;
    private float factor;
    private int count, occupiedCount;
    private (int revision, int preview, int front, int view, byte side, bool pick, bool planning,
        bool economy, bool deposits, WarResource? filter, bool fronts, bool operations, int theme, int plants) previous;

    private sealed class Pin
    {
        public readonly AvControl Button;
        public readonly CanvasGroup Group;
        private int frontId;
        private (int id, WarIntent intent, bool main, bool selected, int supply) captionKey;
        private string caption;
        private bool primary;

        public Pin(RectTransform parent)
        {
            Button = AvControl.Make(parent, new AvControl.Spec("STR", Click));
            Button.SetLabelRole(AvTextRole.DataSmall);
            Button.SetLabelInsets(7f, 0f, 7f, 0f);
            Button.SingleLine();
            Group = Button.gameObject.AddComponent<CanvasGroup>();
        }

        private void Click()
        {
            if (frontId != 0 && CommandOverlayState.StrPlanning && !MapPicker.IsBusy && !MapTool.Typing())
                CommandOverlayState.SelectStrFront(frontId);
        }

        public string Caption(in WarFrontView front, bool selected, float supply)
        {
            bool main = front.Directive.Priority == WarPriority.Main;
            int pct = front.HqAlive ? Mathf.RoundToInt(supply * 100f) : -1;
            var next = (front.Id, front.Directive.Intent, main, selected, pct);
            if (caption != null && captionKey == next) return caption;
            captionKey = next;
            caption = "#" + front.Id.ToString(CultureInfo.InvariantCulture) + (main ? " MAIN" : string.Empty);
            if (selected)
                caption += " · " + front.Directive.Intent.ToString().ToUpperInvariant() + " · " +
                           (pct < 0 ? "HQ LOST" : "SUP " + AvNum.PercentWhole(supply));
            return caption;
        }

        public void SetHighlight(bool highlight)
        {
            if (highlight == primary) return;
            primary = highlight;
            Button.SetStyle(highlight ? AvButtonStyle.Primary : AvButtonStyle.Default);
        }

        public void SetTarget(int id)
        {
            frontId = id;
            if (Button == null) return;
            Group.blocksRaycasts = id != 0;
            if (id == 0) MapControlRects.Unregister(Button.Rect);
            else MapControlRects.Register(Button.Rect);
        }
    }

    public void Hide()
    {
        for (int i = 0; i < count; i++)
        {
            pins[i].SetTarget(0);
            AvBind.Active(pins[i].Button, false);
        }
        count = 0;
        AvBind.Active(root, false);
    }

    public void Dispose()
    {
        Hide();
        if (root != null) UnityEngine.Object.Destroy(root.gameObject);
        Array.Clear(pins, 0, pins.Length);
        root = null;
        leaders = null;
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
        bool planning = CommandOverlayState.StrPlanning && CommandOverlayState.WarLayerEnabled;
        bool economy = CommandOverlayState.StrPlanning || CommandOverlayState.ProductionVisible;
        bool resourceLayer = relief ? logistics : CommandOverlayState.IndustryVisible;
        bool deposits = resourceLayer && (!economy || CommandOverlayState.ProductionVisible || CommandOverlayState.ResourcesVisible);
        WarResource? filter = deposits && economy ? CommandOverlayState.ResourceFilter : null;
        if ((!planning && !deposits) || side == 0 || !WarState.Available || surface == null ||
            map == null || map.mapImage == null || !DynamicMap.mapMaximized)
        {
            Hide();
            return;
        }

        if (root == null || root.parent != surface)
        {
            Dispose();
            root = AvLay.Child(surface, "STR Front Badges");
            AvLay.Fill(root);
            AvLay.Nest(root, true);
            leaders = AvVector.Create(root, "Leaders", 384);
        }

        bool fronts = planning && CommandOverlayState.WarLayerFronts;
        bool operations = planning && CommandOverlayState.WarLayerOperation;
        int selected = CommandOverlayState.SelectedFrontId;
        var state = (WarState.Revision, WarState.PreviewRevision, selected, CommandOverlayState.MapProjection.Revision,
            side, MapPicker.IsBusy, planning, economy, deposits, filter, fronts, operations, AvStyleHost.FuiGeneration,
            WarResources.Revision);
        Matrix4x4 transform = root.worldToLocalMatrix * map.mapImage.transform.localToWorldMatrix;
        if (root.gameObject.activeSelf && previous == state && size == root.rect.size &&
            toSurface == transform && factor == map.mapDisplayFactor && projected == relief)
        {
            if (deposits) resources?.Hover(this);
            return;
        }

        previous = state;
        factor = map.mapDisplayFactor;
        projected = relief;
        toSurface = transform;
        size = root.rect.size;
        AvBind.Active(root, true);
        leaders.Buffer.Clear();
        int used = count;
        count = occupiedCount = 0;

        WarSnapshotView snapshot = WarState.Snapshot;
        if (operations) Objective(in snapshot, side, selected);
        if (fronts)
        {
            // Selected and main efforts get placement first, even on maps with several HQs at one base.
            for (int pass = 0; pass < 3; pass++)
            for (int i = 0; i < snapshot.Fronts.Count && count < Capacity; i++)
            {
                WarFrontView f = snapshot.Fronts[i];
                if (f.Side != side) continue;
                bool picked = f.Id == selected;
                bool main = f.Directive.Priority == WarPriority.Main;
                if (pass != (picked ? 0 : main ? 1 : 2) || (MapPicker.IsBusy && !picked)) continue;
                if (!WarMapRoute.TryZone(in snapshot, f.HqZoneId, out WarZoneView hq) || !Point(hq.X, hq.Z, out Vector2 at)) continue;
                string text = (pins[count] ??= new Pin(root)).Caption(in f, picked, hq.Supply);
                Place(at, text, MapPicker.IsBusy ? 0 : f.Id, picked ? AvInk.Select : main ? AvTheme.Warning : AvInk.Friendly, picked);
            }
        }
        for (int i = count; i < used; i++)
        {
            pins[i].SetTarget(0);
            AvBind.Active(pins[i].Button, false);
        }
        leaders.Commit();
        if (deposits)
        {
            resources ??= new WarResourceMarkers(root);
            resources.Begin();
            // Front pins already own their space. Give friendly plants priority when zoomed out.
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
        else resources?.Hide();
    }

    private void Objective(in WarSnapshotView snapshot, byte side, int selected)
    {
        WarOrderPreview preview = WarState.ActivePreview;
        int draft = preview.Valid && preview.FrontId == selected ? preview.TargetZoneId : 0;
        if (draft != 0 && WarMapRoute.TryZone(in snapshot, draft, out WarZoneView zone) && Point(zone.X, zone.Z, out Vector2 at))
            Place(at, "DRAFT", 0, AvTheme.Warning, false);

        for (int i = 0; i < snapshot.Offensives.Count; i++)
        {
            WarOffensiveView off = snapshot.Offensives[i];
            if (off.Side != side || off.FrontId != selected || off.Phase == WarOffensivePhase.Cooldown ||
                !WarMapRoute.TryNext(in snapshot, side, off.PathZoneIds, out int step, out WarZoneView target)) continue;
            if (target.Id != draft && Point(target.X, target.Z, out Vector2 anchor))
            {
                string phase = off.Phase == WarOffensivePhase.BuildUp ? "STAGING" :
                    off.Phase == WarOffensivePhase.Attack ? "LIVE" : "REGROUP";
                Place(anchor, phase + " " + (step + 1) + "/" + off.PathZoneIds.Length, 0, AvInk.Friendly, false);
            }
            return;
        }
    }

    private bool Point(float x, float z, out Vector2 point)
    {
        point = default;
        float u = x * factor, v = z * factor;
        if (projected && !CommandOverlayState.MapProjection.TryProject(x, z, out u, out v)) return false;
        point = (Vector2)toSurface.MultiplyPoint3x4(new Vector3(u, v, 0f)) - root.rect.min;
        return point.x >= 0f && point.x <= size.x && point.y >= 0f && point.y <= size.y;
    }

    private void Place(Vector2 at, string text, int frontId, Color accent, bool highlight)
    {
        if (count >= Capacity) return;
        Pin pin = pins[count] ??= new Pin(root);
        AvControl button = pin.Button;
        button.Label = text;
        button.Accent = accent;
        pin.SetHighlight(highlight);
        float w = Mathf.Max(36f, Mathf.Ceil(button.PreferredWidth) + 2f);
        if (!TryPlace(at, w, out Rect rect))
        {
            pin.SetTarget(0);
            AvBind.Active(button, false);
            return;
        }
        pin.SetTarget(frontId);
        AvBind.Active(button, true);
        AvBind.Place(button.Rect, rect.xMin, size.y - rect.yMax, w, Height);
        count++;
        Reserve(rect, 3f);
        Reserve(new Rect(at.x - 11f, at.y - 11f, 22f, 22f), 0f);
        Vector2 edge = new Vector2(Mathf.Clamp(at.x, rect.xMin, rect.xMax), Mathf.Clamp(at.y, rect.yMin, rect.yMax));
        Vector2 start = at + (edge - at).normalized * 10f;
        AvStrokes.Line(leaders.Buffer, start.x, start.y, edge.x, edge.y, 3f, AvInk.Ground.ToRgba());
        AvStrokes.Line(leaders.Buffer, start.x, start.y, edge.x, edge.y, 1.4f, accent.ToRgba());
        if (highlight) AvStrokes.Ring(leaders.Buffer, at.x, at.y, 12f, 16, 1.6f, accent.ToRgba());
    }

    private void Reserve(Rect rect, float pad) =>
        occupied[occupiedCount++] = new Rect(rect.x - pad, rect.y - pad, rect.width + 2f * pad, rect.height + 2f * pad);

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
