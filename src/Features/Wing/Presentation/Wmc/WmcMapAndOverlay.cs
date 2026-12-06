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
using BoscaliSummer.Features.Wing.Configuration;
using BoscaliSummer.Features.Wing.Domain;
using BoscaliSummer.Features.Wing.Runtime;

namespace BoscaliSummer.Features.Wing.Presentation.Wmc;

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
            if (hasZoom) map.SetZoomLevel(zoom);
            if (follow) map.positionOffset = Vector2.zero;
            else
            {
                Vector2 st = map.stationaryOffset;
                var (ox, oy) = MapFit.Offset(atX, atZ, map.mapDisplayFactor, st.x, st.y);
                map.positionOffset = new Vector2(ox, oy);
            }
            WmcPanel.Instance?.Overlay.Dirty();
        }
        catch (Exception e) { if (warned) return; warned = true; WingLog.Logger?.LogWarning("[WMC] could not move the map: " + e.Message); }
    }
}

internal static class WmcMapProjection
{
    public static bool Relief => CommandOverlayState.MapProjection.IsActive;
    public static int Revision => CommandOverlayState.MapProjection.IsActive ? CommandOverlayState.MapProjection.Revision : 0;

    public static Vector3 At(DynamicMap map, Transform layer, float x, float z)
    {
        float f = map.mapDisplayFactor;
        if (map.mapImage == null || !CommandOverlayState.MapProjection.IsActive || !CommandOverlayState.MapProjection.TryProject(x, z, out float px, out float py))
            return new Vector3(x * f, z * f, 0f);
        var image = (RectTransform)map.mapImage.transform;
        Vector3 local = layer.InverseTransformPoint(image.TransformPoint(new Vector3(px, py, 0f)));
        return new Vector3(local.x, local.y, 0f);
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
        if (!DynamicMap.mapMaximized || SceneSingleton<DynamicMap>.i == null) { WingToast.Show("Open the map to place orders"); return false; }
        if (c == null || !c.CanOrder) { WingToast.Show(c != null && c.Client ? "WMC: orders are host only for now" : "Wing Command is not ready"); return false; }
        if (OtherOwner() || !MapPicker.TryArm(MapPicker.WingPoint, MapPicker.GestureRight, MapOrders.Prompt(mode, c.ScopeLabel)))
        { WingToast.Show("Another map tool is armed - cancel it first"); return false; }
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
        if (Armed && MapTool.CancelPressed() && !WmcNameField.Typing) { Disarm(); WingToast.Show("Map tool cancelled"); return; }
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
        if (click == MapClick.NeedEnemy) { WingToast.Show("Right-click an enemy on the map"); return; }
        if (click == MapClick.AddPoint) { WingToast.Show(c.Draft.Add(point.x, point.z) ? "Point " + c.Draft.Count + " added" : "The route is full (16 points)"); return; }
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
        speed = player.rb != null ? player.rb.velocity.magnitude : 0f;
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

internal sealed class WmcMapOverlay
{
    private const float LineWidth = 2f, NodeSize = 9f, LabelWidth = 190f, LabelHeight = 16f, PingSeconds = 1.2f;
    private const int RingSegments = 32;
    private static readonly Color DraftColor = new Color(1f, 1f, 1f, 0.85f);
    private static readonly Color[] Elements = { new Color(0.22f, 1f, 0.40f), new Color(0.30f, 0.85f, 1f), new Color(0.72f, 0.58f, 1f), new Color(1f, 0.45f, 0.85f) };

    private readonly List<RouteLeg> legs = new List<RouteLeg>();
    private readonly List<RouteRing> rings = new List<RouteRing>();
    private readonly List<Color> legColors = new List<Color>(), ringColors = new List<Color>(), tetherColors = new List<Color>();
    private readonly List<Unit> tetherFrom = new List<Unit>(), tetherTo = new List<Unit>();
    private readonly List<Image> lines = new List<Image>(), nodes = new List<Image>(), ringImages = new List<Image>();
    private readonly List<TMP_Text> labels = new List<TMP_Text>();
    private readonly List<long> labelKeys = new List<long>();
    private Transform layer;
    private Image ping, ghost;
    private TMP_Text ghostLabel;
    private float ghostRadius = -1f, pingStart = -1f, nextRefresh, drawnInverse = -1f;
    private GlobalPosition pingAt;
    private int drawnRevision;
    private bool dirty, shown;
    private static Sprite disc, ring;

    public static Color ElementColor(int e) => Elements[e >= 0 && e < Elements.Length ? e : 0];
    public void Dirty() => dirty = true;
    public void Ping(GlobalPosition at) { pingAt = at; pingStart = Time.unscaledTime; }

    public void Tick(WmcContext c, bool wmcVisible)
    {
        DynamicMap map = SceneSingleton<DynamicMap>.i;
        if (map == null || !DynamicMap.mapMaximized || map.iconLayer == null) { Hide(); return; }
        if (layer != map.iconLayer.transform) Rebind(map);
        if (Time.unscaledTime >= nextRefresh) { nextRefresh = Time.unscaledTime + 0.2f; Collect(c, wmcVisible); Draw(map); }
        else if ((dirty && !Mathf.Approximately(Inverse(map), drawnInverse)) || WmcMapProjection.Revision != drawnRevision) Draw(map);
        dirty = false; AnimatePing(map); DrawGhost(map, c.Map);
    }

    public void LateTick()
    {
        DynamicMap map = SceneSingleton<DynamicMap>.i;
        if (!shown || map == null || map.iconLayer == null || layer != map.iconLayer.transform || !DynamicMap.mapMaximized) return;
        if (WmcMapProjection.Revision != drawnRevision) Draw(map);
    }

    private void DrawGhost(DynamicMap map, WmcMapInput input)
    {
        if (!input.Dragging) { HideObject(ghost); HideObject(ghostLabel); return; }
        if (ghost == null) ghost = MakeImage("WmcAreaGhost", Ring());
        if (ghostLabel == null)
        {
            ghostLabel = WmcKit.Text((RectTransform)layer, new Rect(0f, 0f, LabelWidth, LabelHeight), "row-sub");
            ghostLabel.isTextObjectScaleStatic = false;
            RectTransform lt = ghostLabel.rectTransform; lt.anchorMin = lt.anchorMax = new Vector2(0.5f, 0.5f); lt.pivot = Vector2.zero;
            ghostLabel.raycastTarget = false; ghostLabel.enableWordWrapping = false; ghostLabel.overflowMode = TextOverflowModes.Overflow;
        }
        float inverse = Inverse(map);
        Vector3 at = At(map, input.DragX, input.DragZ);
        float radius = Mathf.Max((At(map, input.DragX + input.DragRadius, input.DragZ) - at).magnitude, (At(map, input.DragX, input.DragZ + input.DragRadius) - at).magnitude);
        ghost.rectTransform.localPosition = at;
        ghost.rectTransform.sizeDelta = Vector2.one * Mathf.Max(2f * radius, NodeSize * 2f * inverse);
        ghost.color = new Color(1f, 1f, 1f, 0.9f);
        ghostLabel.rectTransform.localPosition = at + new Vector3(7f, 3f, 0f) * inverse;
        ghostLabel.rectTransform.localScale = Vector3.one * inverse;
        if (!Mathf.Approximately(ghostRadius, input.DragRadius))
        { ghostRadius = input.DragRadius; ghostLabel.text = "R " + (input.DragRadius / 1000f).ToString("0.0", CultureInfo.InvariantCulture) + " KM"; }
        Show(ghost.gameObject); Show(ghostLabel.gameObject);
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
    private Vector3 At(DynamicMap map, float x, float z) => WmcMapProjection.At(map, layer, x, z);

    private void Draw(DynamicMap map)
    {
        float inverse = Inverse(map); bool relief = WmcMapProjection.Relief;
        drawnInverse = inverse; drawnRevision = WmcMapProjection.Revision;
        int node = 0, line = 0;
        for (int i = 0; i < legs.Count; i++)
        {
            RouteLeg l = legs[i]; Color color = legColors[i];
            if (l.Closing) color.a *= 0.5f;
            Vector3 to = At(map, l.ToX, l.ToZ);
            Segment(line++, At(map, l.FromX, l.FromZ), to, (l.Wide ? 1.5f * LineWidth : LineWidth) * inverse, color);
            if (l.Number <= 0) continue;
            Image n = Node(node); n.rectTransform.localPosition = to; n.rectTransform.sizeDelta = inverse * NodeSize * Vector2.one;
            if (n.color != color) n.color = color;
            Show(n.gameObject);
            TMP_Text label = Label(node);
            label.rectTransform.localPosition = to + new Vector3(7f, 3f, 0f) * inverse;
            label.rectTransform.localScale = Vector3.one * inverse;
            long key = Key(l);
            if (labelKeys[node] != key)
            {
                labelKeys[node] = key;
                label.text = l.Text != null ? l.Text
                    : l.Action == ArrivalAction.None || l.Action == ArrivalAction.Orbit ? RouteView.Label(l)
                    : RouteView.Label(l) + " · " + (l.Action == ArrivalAction.Land ? "LAND" : "CARGO");
            }
            if (label.color != color) label.color = color;
            Show(label.gameObject); node++;
        }
        int ringShown = 0;
        for (int i = 0; i < rings.Count; i++)
        {
            Color color = ringColors[i]; color.a *= 0.8f; RouteRing g = rings[i];
            if (relief)
            {
                Vector3 prev = At(map, g.X + g.Radius, g.Z);
                for (int k = 1; k <= RingSegments; k++)
                {
                    float a = k * 2f * Mathf.PI / RingSegments;
                    Vector3 next = At(map, g.X + Mathf.Cos(a) * g.Radius, g.Z + Mathf.Sin(a) * g.Radius);
                    Segment(line++, prev, next, LineWidth * inverse, color); prev = next;
                }
                continue;
            }
            Image r = RingImage(ringShown++);
            r.rectTransform.localPosition = At(map, g.X, g.Z);
            r.rectTransform.sizeDelta = Vector2.one * Mathf.Max(2f * g.Radius * map.mapDisplayFactor, NodeSize * 2f * inverse);
            if (r.color != color) r.color = color;
            Show(r.gameObject);
        }
        for (int i = 0; i < tetherFrom.Count; i++)
        {
            if (!IconAt(tetherFrom[i], out Vector3 from) || !IconAt(tetherTo[i], out Vector3 to)) continue;
            Color color = tetherColors[i]; color.a = 0.55f; Segment(line++, from, to, inverse, color);
        }
        for (int i = line; i < lines.Count; i++) HideObject(lines[i]);
        for (int i = node; i < nodes.Count; i++) { HideObject(nodes[i]); HideObject(labels[i]); }
        for (int i = ringShown; i < ringImages.Count; i++) HideObject(ringImages[i]);
        shown = true;
    }

    private bool IconAt(Unit unit, out Vector3 at)
    {
        at = default;
        if (unit == null || !DynamicMap.TryGetMapIcon(unit, out UnitMapIcon icon) || icon == null || icon.iconImage == null ||
            !icon.iconImage.gameObject.activeInHierarchy) return false;
        at = layer.InverseTransformPoint(icon.iconImage.transform.position); at.z = 0f; return true;
    }

    private void Segment(int i, Vector3 from, Vector3 to, float width, Color color)
    {
        Vector3 d = to - from; Image img = Line(i); RectTransform rt = img.rectTransform;
        rt.localPosition = from; rt.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg);
        rt.sizeDelta = new Vector2(d.magnitude, width);
        if (img.color != color) img.color = color;
        Show(img.gameObject);
    }

    private static long Key(in RouteLeg l)
    {
        long km = float.IsNaN(l.Km) ? 0xFFFFF : (long)(l.Km * 10f) & 0xFFFFF, eta = float.IsNaN(l.Eta) ? 0xFFFFF : (long)l.Eta & 0xFFFFF;
        return (((long)l.Number << 44) | (km << 24) | (eta << 4) | (long)l.Action) ^ ((long)(l.Text?.GetHashCode() ?? 0) << 12);
    }

    private void AnimatePing(DynamicMap map)
    {
        if (pingStart < 0f) return;
        float t = (Time.unscaledTime - pingStart) / PingSeconds;
        if (ping == null) ping = MakeImage("WmcPing", Ring());
        if (t >= 1f) { pingStart = -1f; HideObject(ping); return; }
        float inverse = Inverse(map);
        ping.rectTransform.localPosition = At(map, pingAt.x, pingAt.z);
        ping.rectTransform.sizeDelta = inverse * Mathf.Lerp(24f, 96f, t) * Vector2.one;
        ping.color = new Color(1f, 1f, 1f, 1f - t);
        Show(ping.gameObject);
    }

    public void Hide()
    {
        if (!shown && pingStart < 0f) return;
        foreach (Image i in lines) HideObject(i); foreach (Image i in nodes) HideObject(i);
        foreach (TMP_Text t in labels) HideObject(t); foreach (Image i in ringImages) HideObject(i);
        HideObject(ping); HideObject(ghost); HideObject(ghostLabel);
        pingStart = -1f; shown = false;
    }

    public void Destroy()
    {
        foreach (Image i in lines) if (i != null) UnityEngine.Object.Destroy(i.gameObject);
        foreach (Image i in nodes) if (i != null) UnityEngine.Object.Destroy(i.gameObject);
        foreach (TMP_Text t in labels) if (t != null) UnityEngine.Object.Destroy(t.gameObject);
        foreach (Image i in ringImages) if (i != null) UnityEngine.Object.Destroy(i.gameObject);
        if (ping != null) UnityEngine.Object.Destroy(ping.gameObject);
        if (ghost != null) UnityEngine.Object.Destroy(ghost.gameObject);
        if (ghostLabel != null) UnityEngine.Object.Destroy(ghostLabel.gameObject);
        ghost = null; ghostLabel = null; ghostRadius = -1f;
        lines.Clear(); nodes.Clear(); labels.Clear(); labelKeys.Clear(); ringImages.Clear();
        ping = null; layer = null; pingStart = -1f; shown = false;
    }

    private void Rebind(DynamicMap map) { Destroy(); layer = map.iconLayer.transform; }

    private Image Line(int i)
    {
        while (lines.Count <= i) { Image img = MakeImage("WmcRouteLine", null); img.rectTransform.pivot = new Vector2(0f, 0.5f); img.rectTransform.SetAsFirstSibling(); lines.Add(img); }
        return lines[i];
    }

    private Image Node(int i) { while (nodes.Count <= i) nodes.Add(MakeImage("WmcRoutePoint", Disc())); return nodes[i]; }

    private TMP_Text Label(int i)
    {
        while (labels.Count <= i)
        {
            TMP_Text t = WmcKit.Text((RectTransform)layer, new Rect(0f, 0f, LabelWidth, LabelHeight), "row-sub");
            t.isTextObjectScaleStatic = false;
            RectTransform rt = t.rectTransform; rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f); rt.pivot = Vector2.zero;
            t.raycastTarget = false; t.enableWordWrapping = false; t.overflowMode = TextOverflowModes.Overflow;
            labels.Add(t); labelKeys.Add(-1L);
        }
        return labels[i];
    }

    private Image RingImage(int i)
    {
        while (ringImages.Count <= i) { Image img = MakeImage("WmcOrbitRing", Ring()); img.rectTransform.SetAsFirstSibling(); ringImages.Add(img); }
        return ringImages[i];
    }

    private Image MakeImage(string name, Sprite sprite)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        var rt = (RectTransform)go.transform;
        rt.SetParent(layer, false); rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f); rt.localScale = Vector3.one;
        Image img = go.GetComponent<Image>(); img.sprite = sprite; img.raycastTarget = false; img.preserveAspect = sprite != null;
        go.SetActive(false); return img;
    }

    private static void Show(GameObject go) { if (!go.activeSelf) go.SetActive(true); }
    private static void HideObject(Component c) { if (c != null && c.gameObject.activeSelf) c.gameObject.SetActive(false); }
    internal static Sprite Disc() => disc != null ? disc : disc = Circle("WmcDisc", 16, 0f);
    internal static Sprite Ring() => ring != null ? ring : ring = Circle("WmcRing", 64, 2f);

    private static Sprite Circle(string name, int size, float stroke)
    {
        float c = size * 0.5f, outer = c - 1f;
        Texture2D tex = TextureBake.Make(name, size, size, (x, y) =>
        {
            float d = Mathf.Sqrt((x + 0.5f - c) * (x + 0.5f - c) + (y + 0.5f - c) * (y + 0.5f - c));
            float a = Mathf.Clamp01(outer - d + 0.5f);
            if (stroke > 0f) a *= Mathf.Clamp01(d - (outer - stroke) + 0.5f);
            return new Color(1f, 1f, 1f, a);
        });
        Sprite s = Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f);
        s.name = name; s.hideFlags = HideFlags.HideAndDontSave; return s;
    }
}

internal static class PlanEdit
{
    public static float OrbitSeconds = 180f;

    public static bool EndPoint(PlanStep p, out float x, out float z)
    {
        x = z = 0f;
        if (p?.Points == null || p.Points.Length == 0 || p.Kind == PlanKind.Attack) return false;
        Waypoint w = p.Points[p.Points.Length - 1];
        x = w.X; z = w.Z; return true;
    }
}
