using System;
using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using BoscaliSummer.Core.Ai.Flight.Game;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Wing.Domain;
using BoscaliSummer.Features.Wing.Runtime;

namespace BoscaliSummer.Features.Wing.Presentation;

internal static class WmcMap
{
    private static bool pending, hasZoom, follow, warned;
    private static float atX, atZ, zoom;

    public static void Fit(in MapBox box)
    {
        DynamicMap map = SceneSingleton<DynamicMap>.i;
        if (!box.Any || map == null || map.mapBackground == null) return;
        Rect r = map.mapBackground.rectTransform.rect;
        zoom = MapFit.Zoom(box.Span, Mathf.Min(r.width, r.height) * 0.75f, map.mapDisplayFactor);
        atX = box.CenterX; atZ = box.CenterZ; follow = false; hasZoom = true; pending = true;
    }

    public static void All() { zoom = MapFit.MinZoom; atX = atZ = 0f; follow = false; hasZoom = true; pending = true; }
    public static void Follow() { follow = true; hasZoom = false; pending = true; }
    public static bool Following { get { DynamicMap map = SceneSingleton<DynamicMap>.i; return map == null || map.positionOffset == Vector2.zero; } }

    internal static void Apply(DynamicMap map)
    {
        if (!pending || map == null) return;
        pending = false;
        try
        {
            if (CommandOverlayState.MapProjection.IsActive)
            {
                if (follow)
                {
                    if (BoscaliSummer.Core.Game.GameAccess.TryGetLiveLocalAircraft(out Aircraft ac, allowEjected: true))
                    {
                        GlobalPosition gp = ac.GlobalPosition();
                        CommandOverlayState.MapProjection.Focus(gp.x, gp.z);
                    }
                }
                else
                {
                    CommandOverlayState.MapProjection.Focus(atX, atZ);
                }
            }
            else
            {
                if (hasZoom) map.SetZoomLevel(zoom);
                if (follow) map.positionOffset = Vector2.zero;
                else
                {
                    Vector2 st = map.stationaryOffset;
                    var (ox, oy) = MapFit.Offset(atX, atZ, map.mapDisplayFactor, st.x, st.y);
                    map.positionOffset = new Vector2(ox, oy);
                }
            }
            WmcPanel.Instance?.Overlay.Dirty();
        }
        catch (Exception e) { if (warned) return; warned = true; WingLog.Logger?.LogWarning("[WMC] could not move the map: " + e.Message); }
    }
}

internal static class WmcMapProjection
{
    public static bool Relief => TacticalMapHost.TryRead(out TacticalMapViewport vp)
        ? vp.ProjectionActive
        : CommandOverlayState.MapProjection.IsActive;

    public static int Revision => TacticalMapHost.TryRead(out TacticalMapViewport vp)
        ? (vp.ProjectionActive ? vp.ProjectionRevision : 0)
        : (CommandOverlayState.MapProjection.IsActive ? CommandOverlayState.MapProjection.Revision : 0);

    public static Vector3 At(DynamicMap map, Transform layer, float x, float z)
    {
        if (TacticalMapHost.TryRead(out TacticalMapViewport vp) && vp.MapImage != null)
        {
            if (!vp.ProjectionActive || !vp.TryProject(x, z, out float px, out float py))
                return new Vector3(x * vp.DisplayFactor, z * vp.DisplayFactor, 0f);
            Vector3 local = layer.InverseTransformPoint(vp.MapImage.TransformPoint(new Vector3(px, py, 0f)));
            return new Vector3(local.x, local.y, 0f);
        }
        float f = map.mapDisplayFactor;
        return new Vector3(x * f, z * f, 0f);
    }
}

internal static class WmcMapPointer
{
    private static readonly List<RaycastResult> hits = new List<RaycastResult>();
    private const float SelectedPickPixels = 24f;

    public static bool TryGet(DynamicMap map, out GlobalPosition point, out Unit unit, out bool overIcon)
    {
        unit = null; point = default; overIcon = false;
        if (map == null || !map.TryGetCursorCoordinates(out point)) return false;
        EventSystem events = EventSystem.current;
        if (events == null) return true;
        var pointer = new PointerEventData(events) { position = Input.mousePosition };
        hits.Clear(); events.RaycastAll(pointer, hits);
        GraphicRaycaster mapRaycaster = map.GetComponent<GraphicRaycaster>();
        foreach (RaycastResult hit in hits)
        {
            if (hit.gameObject == null || !(hit.module is GraphicRaycaster raycaster)) continue;
            if (mapRaycaster != null && MapSelectionPolicy.IsBehindMap(raycaster.sortOrderPriority, raycaster.renderOrderPriority,
                    mapRaycaster.sortOrderPriority, mapRaycaster.renderOrderPriority)) continue;
            MapIcon icon = hit.gameObject.GetComponentInParent<MapIcon>();
            if (icon == null) { UnitMapMarker marker = hit.gameObject.GetComponentInParent<UnitMapMarker>(); if (marker != null) icon = marker.Icon; }
            if (icon != null)
            {
                overIcon = true;
                unit = icon is UnitMapIcon unitIcon ? unitIcon.unit : null;
                hits.Clear(); return true;
            }
            Transform target = hit.gameObject.transform;
            bool overMap = (map.mapBackground != null && target.IsChildOf(map.mapBackground.transform)) ||
                           (map.mapImage != null && target.IsChildOf(map.mapImage.transform));
            hits.Clear();
            if (overMap) unit = NearestSelected(map, out overIcon);
            return overMap;
        }
        hits.Clear();
        unit = NearestSelected(map, out overIcon);
        return true;
    }

    private static Unit NearestSelected(DynamicMap map, out bool overIcon)
    {
        overIcon = false; Unit best = null;
        float bestSq = SelectedPickPixels * SelectedPickPixels; Vector2 mouse = Input.mousePosition;
        foreach (MapIcon icon in map.selectedIcons)
        {
            if (!(icon is UnitMapIcon u) || u.unit == null || u.unit.disabled || !u.gameObject.activeInHierarchy) continue;
            float d = ((Vector2)u.transform.position - mouse).sqrMagnitude;
            if (d >= bestSq) continue;
            bestSq = d; best = u.unit;
        }
        overIcon = best != null;
        return best;
    }
}

internal static class WmcMapSelection
{
    public static bool Take(UnitMapIcon icon, MapIcon.ClickSource source)
    {
        WmcPanel panel = WmcPanel.Instance;
        WingService w = WingService.Instance;
        if (panel == null || !panel.Visible || w == null || icon == null || !(icon.unit is Aircraft a)) return false;
        bool member = false;
        foreach (WingMember m in w.Members) member |= ReferenceEquals(m.Aircraft, a);
        if (!member) return false;
        if (!WmcMapPointer.TryGet(SceneSingleton<DynamicMap>.i, out _, out _, out bool overIcon)) return true;
        bool mouse = Input.GetMouseButton(0) || Input.GetMouseButtonDown(0) || Input.GetMouseButtonUp(0);
        if (MapSelectionPolicy.DeferToMouseClick(source == MapIcon.ClickSource.Controller, mouse, overIcon)) return true;
        WmcContext c = panel.Context; uint id = a.persistentID.Id;
        if (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)) c.Selection.Toggle(id);
        else c.Selection.SelectOnly(id);
        c.Rescope(); panel.Refresh();
        return true;
    }
}

/// <summary>
/// Turns right clicks and drags on the full-size map into wing orders: move, orbit, hold, attack, CAP or sweep circles and
/// route points, with Shift to queue; also arms and cancels the map tool.
/// </summary>
internal sealed class WmcMapInput
{
    private static WmcMapInput active;
    private readonly MapGesture gesture = new MapGesture();
    private readonly List<uint> targets = new List<uint>(WingOrder.MaxUnits);
    private bool pressed, pressOnMap, canOrder;
    private GlobalPosition pressAt;
    private int selected;
    private string armedScope;

    public MapMode Mode { get; private set; }
    public bool Dragging { get; private set; }
    public float DragX { get; private set; }
    public float DragZ { get; private set; }
    public float DragRadius { get; private set; }
    private bool Armed => Mode != MapMode.Off;
    private bool Area => MapOrders.IsArea(Mode);
    public event Action<GlobalPosition> Placed;

    public WmcMapInput() => active = this;
    internal void ReleaseActive() { if (ReferenceEquals(active, this)) active = null; }
    internal static void ClearActive() { active?.Disarm(); active = null; }
    public string Prompt(string scope) => MapOrders.Prompt(Mode, scope);

    public bool Arm(WmcContext c, MapMode mode)
    {
        if (mode == MapMode.Off) { Disarm(); return true; }
        if (!DynamicMap.mapMaximized || SceneSingleton<DynamicMap>.i == null) { WingToast.Show(MfdStrings.Wing.OpenTheMapToPlaceOrders); return false; }
        if (c == null || !c.CanOrder) { WingToast.Show(c != null && c.Client ? MfdStrings.Wing.WmcOrdersAreHostOnlyForNow : MfdStrings.Wing.WingCommandIsNotReady); return false; }
        if (OtherOwner() || !MapPicker.TryArm(MapPicker.WingPoint, MapPicker.GestureRight, MapOrders.Prompt(mode, c.ScopeLabel)))
        { WingToast.Show(MfdStrings.Wing.AnotherMapToolIsArmedCancelIt); return false; }
        Mode = mode; armedScope = c.ScopeLabel; gesture.Clear(); pressed = false; targets.Clear(); Publish();
        return true;
    }

    public void Disarm() { Mode = MapMode.Off; Dragging = false; MapPicker.Disarm(MapPicker.WingPoint); gesture.Clear(); pressed = false; targets.Clear(); Publish(); }
    private void Publish() => PauseKeyHold.Set(KeyHold.Map, Armed);

    public static bool TakesRightClick
    {
        get
        {
            WmcMapInput m = active;
            return m != null && !m.Armed && m.selected > 0 && m.canOrder && DynamicMap.mapMaximized && !MapPicker.IsBusy &&
                WmcPanel.Instance != null && WmcPanel.Instance.Visible;
        }
    }

    public void Update(WmcContext c, bool visible)
    {
        bool command = WmcPanel.Instance != null && WmcPanel.Instance.CommandShowing;
        selected = c != null && command ? c.Selection.Count : 0;
        canOrder = c != null && c.CanOrder;
        if (!visible || (Armed && !DynamicMap.mapMaximized)) { if (Armed) Disarm(); pressed = false; return; }
        if (Armed && MapTool.CancelPressed() && !WmcNameField.Typing) { Disarm(); WingToast.Show(MfdStrings.Wing.MapToolCancelled); return; }
        if (Armed && c != null && !string.Equals(armedScope, c.ScopeLabel, StringComparison.Ordinal))
        { armedScope = c.ScopeLabel; MapPicker.TryArm(MapPicker.WingPoint, MapPicker.GestureRight, MapOrders.Prompt(Mode, armedScope)); }
        if (!MapOrders.Consumes(Armed, selected > 0 && canOrder, OtherOwner())) { pressed = false; Dragging = false; return; }
        Vector3 mouse = Input.mousePosition;
        DynamicMap map = SceneSingleton<DynamicMap>.i;
        if (Input.GetMouseButtonDown(1))
        { pressed = true; gesture.NotePointerDown(mouse.x, mouse.y); pressOnMap = WmcMapPointer.TryGet(map, out pressAt, out _, out _); return; }
        if (pressed && Area && pressOnMap && (Dragging || gesture.Moved(mouse.x, mouse.y)) && WmcMapPointer.TryGet(map, out GlobalPosition now, out _, out _))
        { Dragging = true; DragX = pressAt.x; DragZ = pressAt.z; DragRadius = MapOrders.DragRadius(pressAt.x, pressAt.z, now.x, now.z); }
        if (!pressed || !Input.GetMouseButtonUp(1)) return;
        pressed = false;
        bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
        if (Dragging) { Dragging = false; Place(c, pressAt, null, shift, DragRadius); return; }
        if (!gesture.ReleasedAsClick(mouse.x, mouse.y)) return;
        if (!WmcMapPointer.TryGet(map, out GlobalPosition point, out Unit unit, out _)) return;
        Place(c, point, unit, shift);
    }

    public void Place(WmcContext c, GlobalPosition point, Unit unit, bool shift, float radius = 0f)
    {
        MapPointer pointer = unit == null || unit.disabled ? MapPointer.Empty
            : DynamicMap.GetFactionMode(unit.NetworkHQ, false) == FactionMode.Enemy ? MapPointer.Enemy : MapPointer.Other;
        MapClick click = MapOrders.Resolve(Mode, selected > 0, pointer, shift);
        if (click == MapClick.None) return;
        if (shift && WmcQueue.TryKind(click, out PlanKind queued)) { WmcQueue.Append(c, queued, point, radius); return; }
        if (click == MapClick.NeedEnemy) { WingToast.Show(MfdStrings.Wing.RightClickAnEnemyOnTheMap); return; }
        if (click == MapClick.AddPoint) { WingToast.Show(c.Draft.Add(point.x, point.z) ? MfdStrings.Wing.PointAdded(c.Draft.Count) : MfdStrings.Wing.TheRouteIsFull16Points); return; }
        WmcUi.Order(c, () => { if (WingOrders.Run(Build(c, click, point, unit, radius)).Accepted) Placed?.Invoke(point); });
    }

    private WingOrder Build(WmcContext c, MapClick click, GlobalPosition point, Unit unit, float radius)
    {
        Waypoint at = Waypoint.At(point.x, point.z);
        switch (click)
        {
            case MapClick.Orbit: return WingOrder.Tasked(WingTask.Orbit(at), c.Scope);
            case MapClick.Hold: Vec3 from = From(c, out _); return WingOrder.Tasked(WingTask.Hold(at, Vec3.HeadingDeg(new Vec3(point.x - from.X, 0f, point.z - from.Z))), c.Scope);
            case MapClick.Cargo: at.Action = ArrivalAction.Cargo; return WingOrder.Tasked(WingTask.Move(at), c.Scope);
            case MapClick.Land: at.Action = ArrivalAction.Land; return WingOrder.Tasked(WingTask.Move(at), c.Scope);
            case MapClick.Cap: return WingOrder.Tasked(WingTask.Cap(at, radius > 0f ? radius : AreaGuard.CapRadius), c.Scope);
            case MapClick.Sweep: return WingOrder.Tasked(WingTask.Sweep(at, radius > 0f ? radius : AreaGuard.SweepRadius), c.Scope);
            case MapClick.Attack:
            case MapClick.AddTarget:
                if (click == MapClick.Attack) targets.Clear();
                uint id = unit.persistentID.Id;
                if (!targets.Contains(id) && targets.Count < WingOrder.MaxUnits) targets.Add(id);
                return new WingOrder { Kind = OrderKind.Attack, Units = targets.ToArray(), Scope = c.Scope };
            default: return WingOrder.Tasked(WingTask.Move(at), c.Scope);
        }
    }

    public static Vec3 From(WmcContext c, out float speed)
    {
        speed = 0f;
        WingService w = c?.Wing;
        if (w == null) return Vec3.Zero;
        WingPlanner p = w.PlannerOf(c.ScopeElement);
        if (p != null && p.Active && p.Lead != null) { speed = p.Lead.Speed; return p.Lead.Position; }
        Vec3 sum = Vec3.Zero; float v = 0f; int n = 0;
        foreach (WingMember m in w.Members)
        {
            if (m.Aircraft == null || !m.Alive) continue;
            if (c.Selection.Count > 0 && !c.Selection.Contains(m.Aircraft.persistentID.Id)) continue;
            sum += m.Last.Pos; v += m.Last.Vel.Length; n++;
        }
        if (n > 0) { speed = v / n; return sum * (1f / n); }
        Aircraft player = w.Player;
        if (player == null) return Vec3.Zero;
        speed = player.rb != null ? player.rb.linearVelocity.magnitude : 0f;
        return player.GlobalPosition().ToVec3();
    }

    private static bool OtherOwner() => MapPicker.IsBusy && !MapPicker.IsOwner(MapPicker.WingPoint);

    public static bool ConsumesNow()
    {
        WmcMapInput m = active;
        if (m == null || !DynamicMap.mapMaximized || WmcPanel.Instance == null || !WmcPanel.Instance.Visible) return false;
        if (!Input.GetMouseButton(1) && !Input.GetMouseButtonDown(1) && !Input.GetMouseButtonUp(1)) return false;
        return MapOrders.Consumes(m.Armed, m.selected > 0 && m.canOrder, OtherOwner());
    }
}

/// <summary>
/// Draws the wing's lines on the full-size map: routes and area rings in element colours, lines from wingmen to targets,
/// the draft route, planned steps, the drag circle and the order ping.
/// </summary>
internal sealed class WmcMapOverlay
{
    private const float LineWidth = 2f, NodeSize = 9f, LabelWidth = 190f, LabelHeight = 16f, PingSeconds = 1.2f;
    private const int RingSegments = 32;
    private static Color DraftColor => AvInk.Ink.WithAlpha(0.85f);

    private readonly List<RouteLeg> legs = new List<RouteLeg>();
    private readonly List<RouteRing> rings = new List<RouteRing>();
    private readonly List<Color> legColors = new List<Color>(), ringColors = new List<Color>(), tetherColors = new List<Color>();
    private readonly List<Unit> tetherFrom = new List<Unit>(), tetherTo = new List<Unit>();
    private readonly List<TMP_Text> labels = new List<TMP_Text>();
    private readonly List<long> labelKeys = new List<long>();
    private Transform layer;
    private MapOverlayHost host, animHost;
    private TMP_Text ghostLabel;
    private float ghostRadius = -1f, pingStart = -1f, nextRefresh, drawnInverse = -1f;
    private GlobalPosition pingAt;
    private int drawnRevision;
    private bool dirty, shown;

    public static Color ElementColor(int e) =>
        e == 0 ? AvStyleHost.FuiColor("friendly", AvTheme.Friendly)
        : e == 1 ? AvStyleHost.FuiColor("caution", AvTheme.RailCaution)
        : e == 2 ? AvStyleHost.FuiColor("ready", AvTheme.RailReady)
        : AvStyleHost.FuiColor("info", AvTheme.RailInfo);
    public void Dirty() => dirty = true;
    public void Ping(GlobalPosition at) { pingAt = at; pingStart = Time.unscaledTime; }

    public void Tick(WmcContext c, bool wmcVisible)
    {
        DynamicMap map = SceneSingleton<DynamicMap>.i;
        if (map == null || !DynamicMap.mapMaximized || map.iconLayer == null) { Hide(); return; }
        if (layer != map.iconLayer.transform || host == null || host.Root == null) Rebind(map);
        if (host == null) return;
        if (Time.unscaledTime >= nextRefresh) { nextRefresh = Time.unscaledTime + 0.2f; Collect(c, wmcVisible); Draw(map); }
        else if ((dirty && !Mathf.Approximately(Inverse(map), drawnInverse)) || WmcMapProjection.Revision != drawnRevision) Draw(map);
        dirty = false;
        DrawAnim(map, c.Map);
    }

    public void LateTick()
    {
        DynamicMap map = SceneSingleton<DynamicMap>.i;
        if (!shown || map == null || map.iconLayer == null || layer != map.iconLayer.transform || !DynamicMap.mapMaximized) return;
        if (WmcMapProjection.Revision != drawnRevision)
        {
            Draw(map);
            WingMarkerBadge.Tick(force: true);
        }
    }

    private void DrawAnim(DynamicMap map, WmcMapInput input)
    {
        if (animHost == null || animHost.Vector == null) return;
        float inverse = Inverse(map);
        bool hasPing = pingStart >= 0f;
        bool hasGhost = input.Dragging;
        if (!hasPing && !hasGhost)
        {
            AvBind.Active(ghostLabel, false);
            animHost.SetVisible(false);
            return;
        }

        AvQuadBuffer ab = animHost.Vector.Buffer;
        ab.Clear();
        bool drawn = false;

        if (hasPing)
        {
            float t = (Time.unscaledTime - pingStart) / PingSeconds;
            if (t >= 1f) pingStart = -1f;
            else
            {
                Vector3 at = WmcMapProjection.At(map, animHost.Vector.rectTransform, pingAt.x, pingAt.z);
                float r = inverse * Mathf.Lerp(12f, 48f, t);
                AvStrokes.Ring(ab, at.x, at.y, r, RingSegments, 2f * inverse, AvInk.Ink.WithAlpha(1f - t).ToRgba());
                drawn = true;
            }
        }

        if (hasGhost)
        {
            Vector3 at = WmcMapProjection.At(map, animHost.Vector.rectTransform, input.DragX, input.DragZ);
            float dx = (WmcMapProjection.At(map, animHost.Vector.rectTransform, input.DragX + input.DragRadius, input.DragZ) - at).magnitude;
            float dz = (WmcMapProjection.At(map, animHost.Vector.rectTransform, input.DragX, input.DragZ + input.DragRadius) - at).magnitude;
            float r = Mathf.Max(Mathf.Max(dx, dz), NodeSize * inverse);
            AvStrokes.Ring(ab, at.x, at.y, r, RingSegments, 2f * inverse, AvInk.Ink.WithAlpha(0.9f).ToRgba());
            drawn = true;

            if (ghostLabel == null) ghostLabel = MakeMapLabel(animHost.Root);
            AvBind.Active(ghostLabel, true);
            SetLocalPos(ghostLabel.rectTransform, at + new Vector3(7f, 3f, 0f) * inverse);
            SetLocalScale(ghostLabel.rectTransform, Vector3.one * inverse);
            if (!Mathf.Approximately(ghostRadius, input.DragRadius))
            {
                ghostRadius = input.DragRadius;
                AvBind.Text(ghostLabel, "R " + (input.DragRadius / 1000f).ToString("0.0", CultureInfo.InvariantCulture) + " KM");
            }
        }
        else AvBind.Active(ghostLabel, false);

        animHost.SetVisible(drawn);
        if (drawn) animHost.Vector.Commit();
    }

    private void Collect(WmcContext c, bool wmcVisible)
    {
        legs.Clear(); rings.Clear(); legColors.Clear(); ringColors.Clear();
        tetherFrom.Clear(); tetherTo.Clear(); tetherColors.Clear();
        WingService w = WingService.Instance;
        if (w != null && WingSettings.Instance.MapMarkers.Value == HighlightMode.WingAndTargets)
            foreach (WingMember m in w.Members)
            {
                if (!m.Alive || m.Released) continue;
                Unit t = WingMarkers.TargetOf(m);
                if (t == null) continue;
                tetherFrom.Add(m.Aircraft); tetherTo.Add(t); tetherColors.Add(ElementColor(w.ElementOf(m)));
            }
        if (w != null && w.Selection != null && !c.Client)
            for (int e = 0; e < ElementRoster.MaxElements; e++)
            {
                if (!w.Roster.InUse(e)) continue;
                WingPlanner p = w.PlannerOf(e);
                if (!p.Active || p.Lead == null) continue;
                RouteView.Task(p.Current, p.Leg, p.Lead.Position, p.Lead.Speed, legs, rings);
                while (legColors.Count < legs.Count) legColors.Add(ElementColor(e));
                while (ringColors.Count < rings.Count) ringColors.Add(ElementColor(e));
            }
        if (wmcVisible && c.Draft.Count > 0)
        {
            Vec3 from = WmcMapInput.From(c, out float speed);
            RouteView.Draft(c.Draft, from, speed, legs);
            while (legColors.Count < legs.Count) legColors.Add(DraftColor);
        }
        WingPlans plans = WingPlans.Instance; WmcPanel panel = WmcPanel.Instance;
        bool planShowing = wmcVisible && panel != null && panel.OrdersShowing;
        if (w != null && plans != null && !c.Client && (planShowing || plans.Running)) CollectPlan(w, plans, -1, -1);
    }

    private void CollectPlan(WingService w, WingPlans plans, int selLane, int selStep)
    {
        WingPlan plan = plans.Plan; PlanRunner r = plans.Runner;
        bool live = r != null && (r.Running || plans.Completed);
        for (int e = 0; e < WingPlan.Lanes; e++)
        {
            var steps = plan.Steps[e];
            if (steps.Count == 0) continue;
            if (!WingPlans.ElementFrom(w, e, out float x0, out float z0, out float speed) && !PlanEdit.EndPoint(steps[0], out x0, out z0)) continue;
            Color color = ElementColor(e);
            for (int i = 0; i < steps.Count; i++)
            {
                PlanStep p = steps[i];
                StepState st = live ? r.State(e, i) : StepState.Pending;
                bool gone = live && (st == StepState.Done || st == StepState.Skipped), selected = e == selLane && i == selStep;
                if (!gone)
                {
                    int first = legs.Count, firstRing = rings.Count;
                    if (p.Kind == PlanKind.Attack)
                        foreach (uint id in p.Targets ?? Array.Empty<uint>())
                        {
                            Unit u = WmcContext.UnitOf(id);
                            if (u == null) continue;
                            GlobalPosition t = u.GlobalPosition();
                            legs.Add(new RouteLeg { FromX = x0, FromZ = z0, ToX = t.x, ToZ = t.z, Number = 1, Km = float.NaN, Eta = float.NaN });
                            rings.Add(new RouteRing { X = t.x, Z = t.z, Radius = 400f });
                        }
                    else if (p.Points != null && p.Points.Length > 0)
                        RouteView.Task(PlanCompile.Order(p, e).Task, 0, new Vec3(x0, 0f, z0), speed, legs, rings);
                    string tag = PlanRules.Name(e, i) + " " + PlanWords.Kind(p.Kind) + " · " + PlanWords.Start(plan, e, i)
                                 + (st == StepState.Held ? " · HELD" : st == StepState.Blocked ? " · BLOCKED" : "");
                    bool anchored = false;
                    for (int j = first; j < legs.Count; j++) anchored |= legs[j].Number > 0;
                    if (!anchored && p.Points != null && p.Points.Length > 0)
                        legs.Add(new RouteLeg { FromX = p.Points[0].X, FromZ = p.Points[0].Z, ToX = p.Points[0].X, ToZ = p.Points[0].Z, Number = 1 });
                    float alpha = selected || st == StepState.Running ? 1f : 0.55f;
                    for (int j = first; j < legs.Count; j++)
                    {
                        RouteLeg l = legs[j];
                        if (j == legs.Count - 1) l.Text = tag; else if (!selected) l.Number = 0;
                        l.Wide = selected; legs[j] = l;
                        Color lc = color; lc.a *= alpha; legColors.Add(lc);
                    }
                    for (int j = firstRing; j < rings.Count; j++) { Color rc = color; rc.a *= alpha; ringColors.Add(rc); }
                }
                if (PlanEdit.EndPoint(p, out float ex, out float ez)) { x0 = ex; z0 = ez; }
            }
        }
    }

    private static float Inverse(DynamicMap map) => 1f / Mathf.Max(0.01f, map.mapImage.transform.localScale.x);
    private Vector3 At(DynamicMap map, float x, float z) => WmcMapProjection.At(map, host.Vector.rectTransform, x, z);

    private void Draw(DynamicMap map)
    {
        if (host == null || host.Vector == null) return;
        float inverse = Inverse(map); bool relief = WmcMapProjection.Relief;
        drawnInverse = inverse; drawnRevision = WmcMapProjection.Revision;
        AvQuadBuffer b = host.Vector.Buffer;
        b.Clear();

        int node = 0;
        for (int i = 0; i < legs.Count; i++)
        {
            RouteLeg l = legs[i]; Color color = legColors[i];
            if (l.Closing) color.a *= 0.5f;
            Vector3 from = At(map, l.FromX, l.FromZ);
            Vector3 to = At(map, l.ToX, l.ToZ);
            float lineW = (l.Wide ? 1.5f * LineWidth : LineWidth) * inverse;
            AvStrokes.Line(b, from.x, from.y, to.x, to.y, lineW, color.ToRgba());
            if (l.Number <= 0) continue;

            float nodeR = NodeSize * 0.5f * inverse;
            AvStrokes.Ring(b, to.x, to.y, nodeR * 0.5f, 12, nodeR, color.ToRgba());

            TMP_Text label = Label(node);
            SetLocalPos(label.rectTransform, to + new Vector3(7f, 3f, 0f) * inverse);
            SetLocalScale(label.rectTransform, Vector3.one * inverse);
            long key = Key(l);
            if (labelKeys[node] != key)
            {
                labelKeys[node] = key;
                AvBind.Text(label, l.Text != null ? l.Text
                    : l.Action == ArrivalAction.None || l.Action == ArrivalAction.Orbit ? RouteView.Label(l)
                    : RouteView.Label(l) + " · " + (l.Action == ArrivalAction.Land ? "LAND" : "CARGO"));
            }
            AvBind.Color(label, color);
            AvBind.Active(label, true);
            node++;
        }

        TacticalMapViewport ringVp = default;
        TacticalMapViewport rawVp = default;
        bool haveRingVp = relief && TacticalMapHost.TryRead(out rawVp) && rawVp.MapImage != null;
        if (haveRingVp)
            ringVp = rawVp.WithSurfaceMatrix(true, host.Vector.rectTransform.worldToLocalMatrix * rawVp.MapImage.localToWorldMatrix);

        for (int i = 0; i < rings.Count; i++)
        {
            Color color = ringColors[i]; color.a *= 0.8f; RouteRing g = rings[i];
            Rgba rgba = color.ToRgba();
            if (haveRingVp)
            {
                ringVp.DrawWorldRing(b, g.X, g.Z, g.Radius, LineWidth * inverse, rgba, RingSegments);
                continue;
            }
            Vector3 center = At(map, g.X, g.Z);
            float radius = Mathf.Max(g.Radius * map.mapDisplayFactor, NodeSize * inverse);
            AvStrokes.Ring(b, center.x, center.y, radius, RingSegments, LineWidth * inverse, rgba);
        }

        for (int i = 0; i < tetherFrom.Count; i++)
        {
            if (!IconAt(tetherFrom[i], out Vector3 from) || !IconAt(tetherTo[i], out Vector3 to)) continue;
            Color color = tetherColors[i]; color.a = 0.55f;
            AvStrokes.Line(b, from.x, from.y, to.x, to.y, inverse, color.ToRgba());
        }

        for (int i = node; i < labels.Count; i++) AvBind.Active(labels[i], false);
        bool anyStatic = b.Count > 0 || node > 0;
        host.SetVisible(anyStatic);
        if (anyStatic)
        {
            host.ToFirst();
            host.Vector.Commit();
        }
        shown = true;
    }

    private bool IconAt(Unit unit, out Vector3 at)
    {
        at = default;
        if (unit == null || !DynamicMap.TryGetMapIcon(unit, out UnitMapIcon icon) || icon == null || icon.iconImage == null ||
            !icon.iconImage.gameObject.activeInHierarchy) return false;
        at = host.Vector.rectTransform.InverseTransformPoint(icon.iconImage.transform.position);
        at.z = 0f;
        return true;
    }

    private static long Key(in RouteLeg l)
    {
        long km = float.IsNaN(l.Km) ? 0xFFFFF : (long)(l.Km * 10f) & 0xFFFFF, eta = float.IsNaN(l.Eta) ? 0xFFFFF : (long)l.Eta & 0xFFFFF;
        return (((long)l.Number << 44) | (km << 24) | (eta << 4) | (long)l.Action) ^ ((long)(l.Text?.GetHashCode() ?? 0) << 12);
    }

    public void Hide()
    {
        if (!shown && pingStart < 0f) return;
        for (int i = 0; i < labels.Count; i++) AvBind.Active(labels[i], false);
        AvBind.Active(ghostLabel, false);
        host?.SetVisible(false);
        animHost?.SetVisible(false);
        pingStart = -1f;
        shown = false;
    }

    public void Destroy()
    {
        host?.Destroy();
        host = null;
        animHost = null;
        labels.Clear();
        labelKeys.Clear();
        ghostLabel = null;
        ghostRadius = -1f;
        layer = null;
        pingStart = -1f;
        shown = false;
    }

    private void Rebind(DynamicMap map)
    {
        Destroy();
        layer = map.iconLayer.transform;
        host = MapOverlayHost.Create((RectTransform)layer, "WmcMapOverlay", interactive: false, vectorCapacity: 2048, firstSibling: true);
        if (host == null) return;
        AvLay.Fill(host.Vector.rectTransform);
        animHost = MapOverlayHost.Create(host.Root, "WmcMapAnim", interactive: false, vectorCapacity: 256);
        if (animHost != null && animHost.Vector != null) AvLay.Fill(animHost.Vector.rectTransform);
        host.SetVisible(false);
        animHost?.SetVisible(false);
    }

    private TMP_Text Label(int i)
    {
        while (labels.Count <= i)
        {
            labels.Add(MakeMapLabel(host.Root));
            labelKeys.Add(-1L);
        }
        return labels[i];
    }

    private static TMP_Text MakeMapLabel(RectTransform parent)
    {
        TMP_Text t = AvText.Make(parent, "Label", AvTextRole.ProseSmall, "");
        t.color = AvStyleHost.FuiInk("row-sub", AvInk.Dim);
        t.isTextObjectScaleStatic = false;
        t.raycastTarget = false;
        t.textWrappingMode = TextWrappingModes.NoWrap;
        t.overflowMode = TextOverflowModes.Overflow;
        RectTransform rt = t.rectTransform;
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = Vector2.zero;
        rt.sizeDelta = new Vector2(LabelWidth, LabelHeight);
        AvBind.Active(t, false);
        return t;
    }

    private static void SetLocalPos(RectTransform rt, Vector3 pos)
    {
        if ((rt.localPosition - pos).sqrMagnitude > 1e-4f) rt.localPosition = pos;
    }

    private static void SetLocalScale(RectTransform rt, Vector3 scale)
    {
        if ((rt.localScale - scale).sqrMagnitude > 1e-6f) rt.localScale = scale;
    }
}

internal static class PlanEdit
{

    public static bool EndPoint(PlanStep p, out float x, out float z)
    {
        x = z = 0f;
        if (p?.Points == null || p.Points.Length == 0 || p.Kind == PlanKind.Attack) return false;
        Waypoint w = p.Points[p.Points.Length - 1];
        x = w.X; z = w.Z; return true;
    }
}
