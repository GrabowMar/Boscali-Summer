using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Support.Domain;
using BoscaliSummer.Features.Support.Runtime;

namespace BoscaliSummer.Features.Support.Presentation;

/// <summary>
/// OPS map layer: follows the tab on the visible OPS page. The FOB tab shows the player's base, the side's other
/// FOBs and every enemy FOB found so far, with the trucks out on missions; a family tab shows only that branch's
/// sites at the player's own FOB, their reach, running missions and the selected target. Space also shows both
/// satellites' passes.
/// </summary>
[DefaultExecutionOrder(1002)]
internal sealed class OpsMapLayer : MonoBehaviour, ISceneService
{
    private const float RedrawIntervalS = 0.2f, ZoomThrottleS = 0.1f;
    private static readonly Rgba Friendly = new Rgba(0.20f, 0.62f, 0.98f, 0.96f);
    private static readonly Rgba Hostile = new Rgba(0.94f, 0.27f, 0.24f, 0.96f);
    private static readonly Rgba Casing = new Rgba(0.03f, 0.05f, 0.08f, 0.90f);
    private static readonly Rgba Down = new Rgba(0.64f, 0.70f, 0.76f, 0.60f);
    private static readonly Rgba Mission = new Rgba(1.00f, 0.74f, 0.26f, 0.94f);
    private static readonly Rgba Aim = new Rgba(1.00f, 0.95f, 0.78f, 0.98f);

    private const float SiteRadiusM = WarOpsBaseView.FootprintM;
    private static readonly Rgba Site = new Rgba(0.45f, 0.92f, 1.00f, 0.95f);
    private static readonly Rgba SiteBuild = new Rgba(1.00f, 0.82f, 0.30f, 0.95f);
    private static readonly Rgba Route = new Rgba(1.00f, 0.86f, 0.25f, 0.98f);
    private static readonly List<OpsPlot> PlotScratch = new List<OpsPlot>(10);
    private static readonly Vector2[] RoutePoints = new Vector2[4];

    private RectTransform mapRoot;
    private MapOverlayHost host;
    private float nextRedrawAt, nextZoomAt, lastScale = -1f, lastFactor = -1f;
    private int lastOpsRev = -1, lastFocusRev = -1, lastProjRev = -1;
    private bool lastProjected;

    public void ResetForScene()
    {
        host?.Destroy();
        host = null;
        if (mapRoot != null) Destroy(mapRoot.gameObject);
        mapRoot = null;
        nextRedrawAt = nextZoomAt = 0f;
        lastScale = lastFactor = -1f;
        lastOpsRev = lastFocusRev = lastProjRev = -1;
        lastProjected = false;
    }

    private void OnDestroy() => ResetForScene();

    private void LateUpdate()
    {
        if (Application.isBatchMode) return;
        DynamicMap map = SceneSingleton<DynamicMap>.i;
        int tab = OpsSitesPanel.ActiveTab;
        if (tab < 0 || map == null || map.mapImage == null || !DynamicMap.mapMaximized || CommandOverlayState.MapProjection.IsActive ||
            !WarState.Available || !MissionProfile.AllowsModule("support"))
        {
            AvBind.Active(mapRoot, false);
            lastOpsRev = -1;
            return;
        }
        if (mapRoot == null && !EnsureLayer(map)) return;
        AvBind.Active(mapRoot, true);
        if (mapRoot.parent != map.mapImage.transform) Attach(map.mapImage.transform);
        AvBind.SiblingLast(mapRoot);

        float factor = map.mapDisplayFactor, scale = Mathf.Abs(mapRoot.lossyScale.x);
        if (!float.IsFinite(factor) || factor <= 0f || !float.IsFinite(scale) || scale < 0.001f) return;
        bool projected = CommandOverlayState.MapProjection.IsActive;
        int projRev = projected ? CommandOverlayState.MapProjection.Revision : 0;
        float now = Time.unscaledTime;
        bool dataDirty = WarState.OpsRevision != lastOpsRev || OpsSitesPanel.FocusRevision != lastFocusRev ||
                         projected != lastProjected || projRev != lastProjRev;
        bool zoomDirty = lastScale < 0f || Mathf.Abs(scale - lastScale) > lastScale * 0.02f || Mathf.Abs(factor - lastFactor) > lastFactor * 0.02f;
        // Satellites and missions move, so the layer also redraws on a short timer.
        if (!dataDirty && now < nextRedrawAt && !(zoomDirty && now >= nextZoomAt)) return;

        nextRedrawAt = now + RedrawIntervalS;
        nextZoomAt = now + ZoomThrottleS;
        lastOpsRev = WarState.OpsRevision; lastFocusRev = OpsSitesPanel.FocusRevision;
        lastProjected = projected; lastProjRev = projRev; lastScale = scale; lastFactor = factor;
        Redraw(tab, projected, factor, 1f / scale);
    }

    private void Redraw(int tab, bool projected, float factor, float px)
    {
        if (host == null || host.Vector == null) return;
        AvQuadBuffer buf = host.Vector.Buffer;
        buf.Clear();
        byte side = WarState.LocalSide;
        if (side != 0) DrawTab(buf, tab, side, projected, factor, px);
        host.Vector.Commit();
    }

    private static void DrawTab(AvQuadBuffer buf, int tab, byte side, bool projected, float factor, float px)
    {
        float gameTime = WarState.GameTime;
        Vector2 span = TheaterFrame.Resolve();
        OpsService svc = OpsService.Active;
        OpsBaseWire own = null;
        bool hasOwn = svc != null && svc.TryGetOwnBase(out own);
        bool fobTab = tab == OpsSitesPanel.TabFob;
        WarOpsFamily family = fobTab ? default : OpsSitesPanel.TabFamily[tab];
        if (tab == OpsSitesPanel.TabCyber)
        {
            WarSnapshotView snapshot = WarState.Snapshot;
            for (int i = 0; i < snapshot.Links.Count && i < 128; i++)
            {
                WarLinkView link = snapshot.Links[i];
                if (!WarMapRoute.TryZone(in snapshot, link.ZoneA, out WarZoneView a) || a.Owner != side ||
                    !WarMapRoute.TryZone(in snapshot, link.ZoneB, out WarZoneView b) || b.Owner != side ||
                    !Project(projected, factor, a.X, a.Z, out float ax0, out float ay0) ||
                    !Project(projected, factor, b.X, b.Z, out float bx0, out float by0)) continue;
                AvStrokes.Line(buf, ax0, ay0, bx0, by0, 1.2f * px, (link.IsContested ? Mission : Site).WithAlpha(.45f));
            }
        }
        if (tab == OpsSitesPanel.TabSpace && svc != null)
        {
            var launches = svc.Launches;
            for (int i = 0; i < launches.Count; i++)
            {
                var launch = launches[i];
                if (launch.Side == side && launch.Start <= gameTime && gameTime < launch.End &&
                    Project(projected, factor, launch.X, launch.Z, out float x, out float y))
                    Launch(buf, x, y, px, Mathf.InverseLerp(launch.Start, launch.End, gameTime));
            }
        }

        // FOBs under everything else: the player's own on every tab, the rest on the FOB tab only.
        if (svc != null)
        {
            IReadOnlyList<OpsBaseWire> bases = svc.Bases;
            for (int i = 0; i < bases.Count && !buf.Overflowed; i++)
            {
                OpsBaseWire b = bases[i];
                bool mine = hasOwn && b.Id == own.Id;
                if (!mine && (!fobTab || b.Side != side && !b.Tracked)) continue;
                Rgba col = b.Side != side ? Hostile : mine ? Friendly : Friendly.WithAlpha(0.55f);
                DrawBase(buf, b, projected, factor, px, mine ? 1f : 0.75f, b.Moving ? col.WithAlpha(0.5f) : col);
            }
        }

        if (hasOwn)
        {
            DrawBaseSite(buf, own, gameTime, projected, factor, px);
            DrawTruckRoutes(buf, own, projected, factor, px);
        }

        IReadOnlyList<WarOpsSiteView> sites = WarState.OpsSites;
        bool hasAnchor = false, hasArmedSite = false;
        float anchorX = 0f, anchorZ = 0f, armedX = 0f, armedZ = 0f;
        for (int i = 0; i < sites.Count && !buf.Overflowed; i++)
        {
            WarOpsSiteView s = sites[i];
            if (s.Kind == WarOpsSiteKind.Satellite)
            {
                if (tab == OpsSitesPanel.TabSpace && s.Alive) DrawSatellite(buf, s.Side, gameTime, span, s.Side == side ? Friendly : Hostile, projected, factor, px);
                continue;
            }
            if (!hasOwn || s.Side != side || Array.IndexOf(own.SiteIds, s.Id) < 0) continue;
            if (!fobTab && OpsDefinitions.FamilyOf(s.Kind) != family) continue;
            if (!Project(projected, factor, s.X, s.Z, out float cx, out float cy)) continue;
            bool out_ = Rolls(s.Kind) && Far(s.X, s.Z, own.X, own.Z);
            // A truck out of the base is tied back to it, so the player sees what left and where it went.
            if (out_ && Project(projected, factor, own.X, own.Z, out float bx, out float by))
                AvStrokes.DashedLine(buf, bx, by, cx, cy, 5f * px, 4f * px, 1.2f * px, (s.ActiveUntil > gameTime ? Mission : Friendly).WithAlpha(0.7f));
            if (fobTab)
            {
                if (out_) DrawAsset(buf, s.Kind, cx, cy, px * 0.8f, Friendly);
                continue;
            }
            if (!s.Alive)
            {
                DrawX(buf, cx, cy, 5f * px, 1.4f * px, Down);
                continue;
            }

            float reach = Reach(s.Kind);
            if (reach > 0f) Ring(buf, s.X, s.Z, reach, projected, factor, 1.1f * px, Friendly.WithAlpha(0.30f), 56);
            if (s.ActiveUntil > gameTime && s.ActiveAction == WarOpsActionId.AsatLaunch)
            {
                float t = (gameTime - s.ActiveFrom) / SpaceOpsHandler.AsatAscentDurationS;
                if (t < 1f) Launch(buf, cx, cy, px, Mathf.Clamp01(t));
            }
            else if (s.ActiveUntil > gameTime && Project(projected, factor, s.TargetX, s.TargetZ, out float tx, out float ty))
            {
                if (s.ActiveAction == WarOpsActionId.TungstenRod)
                {
                    if (s.Stage == 1)
                    {
                        float y = ty + Mathf.Clamp01(1f - (gameTime - s.ActiveFrom) / OpsOrders.DropSeconds) * 90f * px;
                        AvStrokes.Line(buf, tx, y, tx, y + 16f * px, 2.8f * px, Aim);
                    }
                }
                else if (s.Kind == WarOpsSiteKind.Artillery && s.Stage != 1 && s.ActiveAction != WarOpsActionId.SmokeEmp)
                {
                    float progress = Mathf.InverseLerp(s.ActiveFrom, s.ActiveUntil, gameTime);
                    float x0 = cx, y0 = cy;
                    for (int k = 1; k <= 18; k++)
                    {
                        float t = k / 18f, x1 = Mathf.Lerp(cx, tx, t), y1 = Mathf.Lerp(cy, ty, t) + 128f * t * (1f - t) * px;
                        bool head = Mathf.Abs(t - progress) < .055f;
                        AvStrokes.Line(buf, x0, y0, x1, y1, (head ? 3f : 1.4f) * px, head ? Aim : Mission);
                        x0 = x1; y0 = y1;
                    }
                }
                else AvStrokes.DashedLine(buf, cx, cy, tx, ty, 7f * px, 5f * px, 1.6f * px, Mission);
                AvStrokes.DashedRing(buf, tx, ty, 9f * px, 8, 0.5f, 1.5f * px, Mission);
            }
            // A branch whose trucks are still driving in is drawn faint until they park.
            DrawAsset(buf, s.Kind, cx, cy, px, s.Phase == WarOpsSiteView.PhaseReady ? Friendly : Friendly.WithAlpha(0.45f));
            DrawTier(buf, s.Tier, cx, cy + 11f * px, px);
            if (!hasAnchor) { hasAnchor = true; anchorX = s.X; anchorZ = s.Z; }
            if (!hasArmedSite && OpsSitesPanel.ArmedRangeM > 0f && s.Kind == OpsSitesPanel.ArmedSite) { hasArmedSite = true; armedX = s.X; armedZ = s.Z; }
        }
        if (!hasAnchor && hasOwn) { hasAnchor = true; anchorX = own.X; anchorZ = own.Z; }

        if (hasArmedSite) Ring(buf, armedX, armedZ, OpsSitesPanel.ArmedRangeM, projected, factor, 1.8f * px, Aim.WithAlpha(0.75f), 64);
        if (fobTab || !OpsSitesPanel.HasTarget || !Project(projected, factor, OpsSitesPanel.TargetX, OpsSitesPanel.TargetZ, out float gx, out float gy)) return;
        if (hasAnchor && tab != OpsSitesPanel.TabSpace && Project(projected, factor, anchorX, anchorZ, out float ax, out float ay))
            AvStrokes.DashedLine(buf, ax, ay, gx, gy, 4f * px, 6f * px, 1.1f * px, Aim.WithAlpha(0.55f));
        AvStrokes.Ring(buf, gx, gy, 8f * px, 16, 2.6f * px, Casing);
        AvStrokes.Ring(buf, gx, gy, 8f * px, 16, 1.4f * px, Aim);
        AvStrokes.Cross(buf, gx, gy, 4f * px, 1.2f * px, Aim);
    }

    // The projected chart replaces the flat overlay. Export just the positions it may draw,
    // never the host's raw base records, truck identities or the opponent's build state.
    internal static void ReadPlot(byte side, SupportMapPlot plot)
    {
        OpsService svc = OpsService.Active;
        if (svc == null || side == 0 || side != WarState.LocalSide) return;
        float now = WarState.GameTime;
        int tab = OpsSitesPanel.ActiveTab;
        if (tab > OpsSitesPanel.TabFob && OpsSitesPanel.HasTarget)
            plot.Target = new WarPoint(OpsSitesPanel.TargetX, OpsSitesPanel.TargetZ);
        bool own = svc.TryGetOwnBase(out OpsBaseWire home);
        var launches = svc.Launches;
        for (int i = 0; i < launches.Count; i++)
        {
            var launch = launches[i];
            if (launch.Side == side && launch.Start <= now && launch.End > now)
                plot.Launch = (new WarPoint(launch.X, launch.Z), launch.Start, launch.End);
        }
        if (!own) return;
        plot.Home = new WarPoint(home.X, home.Z);
        int kind = (int)OpsSitesPanel.ArmedSite;
        if (tab > OpsSitesPanel.TabFob && OpsSitesPanel.ArmedRangeM > 0f && (uint)kind < (uint)home.SiteIds.Length)
        {
            plot.ArmedSiteId = home.SiteIds[kind];
            plot.ArmedRange = OpsSitesPanel.ArmedRangeM;
        }
        for (int i = 0; i < home.Modules.Length; i++)
        {
            OpsModuleWire m = home.Modules[i];
            if (m.State != OpsService.ModuleEnRoute || m.TruckId == 0u ||
                !UnitRegistry.TryGetUnit(new PersistentID { Id = m.TruckId }, out Unit truck) ||
                truck == null || truck.disabled) continue;
            GlobalPosition at = truck.GlobalPosition();
            plot.Trucks.Add(new WarPoint(at.x, at.z));
        }
    }

    internal static bool ReadOrbit(byte side, float time, out WarPoint start, out WarPoint end, out WarPoint overhead, out float footprint)
    {
        Vector2 span = TheaterFrame.Resolve();
        bool above = OpsOrbit.GroundPoint(side, time, span.x, span.y, out float x, out float z);
        // Between passes, show the next approach instead of a track the satellite has already left.
        int pass = OpsOrbit.PassIndex(side, time) + (above ? 0 : 1);
        OpsOrbit.TrackFor(side, pass, span.x, span.y, out float ax, out float az, out float bx, out float bz);
        start = new WarPoint(ax, az); end = new WarPoint(bx, bz); overhead = new WarPoint(x, z);
        footprint = OpsOrbit.FootprintM;
        return above;
    }

    private static bool Rolls(WarOpsSiteKind kind) => kind == WarOpsSiteKind.Artillery || kind == WarOpsSiteKind.EwTruck;

    private static bool Far(float ax, float az, float bx, float bz)
    {
        float dx = ax - bx, dz = az - bz;
        return dx * dx + dz * dz > 120f * 120f;
    }

    /// <summary>A FOB: a square with a tick toward the front it faces, and one pip per standing core level.</summary>
    private static void DrawBase(AvQuadBuffer buf, OpsBaseWire b, bool projected, float factor, float px, float size, Rgba col)
    {
        if (!Project(projected, factor, b.X, b.Z, out float cx, out float cy)) return;
        float h = 6.5f * px * size, w = 1.7f * px, cw = w + 1.4f * px;
        Box(buf, cx, cy, h, cw, Casing);
        Box(buf, cx, cy, h, w, col);
        float r = b.Heading * Mathf.Deg2Rad;
        if (Project(projected, factor, b.X + Mathf.Sin(r) * 1000f, b.Z + Mathf.Cos(r) * 1000f, out float fx, out float fy))
        {
            float dx = fx - cx, dy = fy - cy, n = Mathf.Sqrt(dx * dx + dy * dy);
            if (n > 0.001f)
            {
                dx /= n;
                dy /= n;
                AvStrokes.Line(buf, cx + dx * h, cy + dy * h, cx + dx * (h + 6f * px), cy + dy * (h + 6f * px), cw, Casing);
                AvStrokes.Line(buf, cx + dx * h, cy + dy * h, cx + dx * (h + 6f * px), cy + dy * (h + 6f * px), w, col);
            }
        }
        AvStrokes.Line(buf, cx - 1.6f * px, cy, cx + 1.6f * px, cy, 3.2f * px, col);
        DrawTier(buf, b.Doctrine.Core, cx, cy - h - 5f * px, px, col);
    }

    /// <summary>The player's FOB site: a pulsing footprint ring with corner ticks and crosshair, brighter while it is being built or moved.</summary>
    private static void DrawBaseSite(AvQuadBuffer buf, OpsBaseWire b, float gameTime, bool projected, float factor, float px)
    {
        if (!Project(projected, factor, b.X, b.Z, out float cx, out float cy)) return;
        bool building = b.Moving || b.Until > gameTime;
        float pulse = building ? 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 4f) : 0f;
        Rgba col = building ? SiteBuild.WithAlpha(0.65f + 0.3f * pulse) : Site;
        Ring(buf, b.X, b.Z, SiteRadiusM, projected, factor, 2.2f * px, Casing, 40);
        Ring(buf, b.X, b.Z, SiteRadiusM, projected, factor, 1.4f * px, col, 40);
        if (building) Ring(buf, b.X, b.Z, SiteRadiusM * (1.15f + 0.2f * pulse), projected, factor, 1f * px, col.WithAlpha(0.45f), 48);
        float t = 13f * px, g = 5f * px;
        for (int sx = -1; sx <= 1; sx += 2)
        {
            for (int sy = -1; sy <= 1; sy += 2)
            {
                AvStrokes.Line(buf, cx + sx * t, cy + sy * t, cx + sx * (t - 6f * px), cy + sy * t, 2.8f * px, Casing);
                AvStrokes.Line(buf, cx + sx * t, cy + sy * t, cx + sx * t, cy + sy * (t - 6f * px), 2.8f * px, Casing);
                AvStrokes.Line(buf, cx + sx * t, cy + sy * t, cx + sx * (t - 6f * px), cy + sy * t, 1.5f * px, col);
                AvStrokes.Line(buf, cx + sx * t, cy + sy * t, cx + sx * t, cy + sy * (t - 6f * px), 1.5f * px, col);
            }
        }
        AvStrokes.Line(buf, cx - g, cy, cx + g, cy, 1.2f * px, col);
        AvStrokes.Line(buf, cx, cy - g, cx, cy + g, 1.2f * px, col);
    }

    /// <summary>Each of the base's inbound trucks, ringed, with its remaining route up the lane to its pad.</summary>
    private static void DrawTruckRoutes(AvQuadBuffer buf, OpsBaseWire b, bool projected, float factor, float px)
    {
        PlotScratch.Clear();
        for (int i = 0; i < b.Modules.Length; i++) PlotScratch.Add(b.Modules[i].Plot);
        OpsBaseLayout.LaneEntry(PlotScratch, out float ex, out float ez);
        for (int i = 0; i < b.Modules.Length && !buf.Overflowed; i++)
        {
            OpsModuleWire m = b.Modules[i];
            if (m.State != OpsService.ModuleEnRoute || m.TruckId == 0u) continue;
            if (!UnitRegistry.TryGetUnit(new PersistentID { Id = m.TruckId }, out Unit truck) || truck == null || truck.disabled) continue;
            OpsPlot plot = m.Plot;
            OpsBaseLayout.TurnOff(in plot, out float tx, out float tz);
            OpsBaseLayout.Approach(in plot, out float ax, out float az);
            OpsBaseLayout.TruckSpot(in plot, out float px0, out float pz0, out _);
            RoutePoints[0] = BaseToWorld(b, ex, ez);
            RoutePoints[1] = BaseToWorld(b, tx, tz);
            RoutePoints[2] = BaseToWorld(b, ax, az);
            RoutePoints[3] = BaseToWorld(b, px0, pz0);
            GlobalPosition at = truck.GlobalPosition();
            Vector2 dest = RoutePoints[3];
            float remaining = (new Vector2(at.x, at.z) - dest).sqrMagnitude;
            float prevX = at.x, prevZ = at.z;
            for (int k = 0; k < RoutePoints.Length; k++)
            {
                // Waypoints already behind the truck are skipped.
                if (k < RoutePoints.Length - 1 && (RoutePoints[k] - dest).sqrMagnitude >= remaining) continue;
                if (Project(projected, factor, prevX, prevZ, out float x0, out float y0) && Project(projected, factor, RoutePoints[k].x, RoutePoints[k].y, out float x1, out float y1))
                {
                    AvStrokes.DashedLine(buf, x0, y0, x1, y1, 7f * px, 4f * px, 3.4f * px, Casing);
                    AvStrokes.DashedLine(buf, x0, y0, x1, y1, 7f * px, 4f * px, 2f * px, Route);
                }
                prevX = RoutePoints[k].x;
                prevZ = RoutePoints[k].y;
            }
            if (Project(projected, factor, dest.x, dest.y, out float dx, out float dy))
                AvStrokes.Diamond(buf, dx, dy, 4.5f * px, 1.8f * px, Route);
            if (!Project(projected, factor, at.x, at.z, out float cx, out float cy)) continue;
            AvStrokes.Ring(buf, cx, cy, 8.5f * px, 20, 3.4f * px, Casing);
            AvStrokes.Ring(buf, cx, cy, 8.5f * px, 20, 2f * px, Route);
            Box(buf, cx, cy, 2.6f * px, 1.8f * px, Route);
        }
    }

    private static Vector2 BaseToWorld(OpsBaseWire b, float x, float z)
    {
        float r = b.Heading * Mathf.Deg2Rad, c = Mathf.Cos(r), s = Mathf.Sin(r);
        return new Vector2(b.X + x * c + z * s, b.Z - x * s + z * c);
    }

    /// <summary>Current pass as a line across the theater, the next one dashed, and the footprint while overhead.</summary>
    private static void DrawSatellite(AvQuadBuffer buf, byte side, float gameTime, Vector2 span, Rgba col, bool projected, float factor, float px)
    {
        int pass = OpsOrbit.PassIndex(side, gameTime);
        OpsOrbit.TrackFor(side, pass, span.x, span.y, out float ax, out float az, out float bx, out float bz);
        if (Project(projected, factor, ax, az, out float x0, out float y0) && Project(projected, factor, bx, bz, out float x1, out float y1))
            AvStrokes.Line(buf, x0, y0, x1, y1, 1.1f * px, col.WithAlpha(0.45f));
        OpsOrbit.TrackFor(side, pass + 1, span.x, span.y, out ax, out az, out bx, out bz);
        if (Project(projected, factor, ax, az, out x0, out y0) && Project(projected, factor, bx, bz, out x1, out y1))
            AvStrokes.DashedLine(buf, x0, y0, x1, y1, 6f * px, 8f * px, 1.0f * px, col.WithAlpha(0.30f));

        if (!OpsOrbit.GroundPoint(side, gameTime, span.x, span.y, out float sx, out float sz) || !Project(projected, factor, sx, sz, out float cx, out float cy)) return;
        Ring(buf, sx, sz, OpsOrbit.FootprintM, projected, factor, 1.3f * px, col.WithAlpha(0.55f), 48);
        AvStrokes.Cross(buf, cx, cy, 6.5f * px, 2.6f * px, Casing);
        AvStrokes.Cross(buf, cx, cy, 6.5f * px, 1.5f * px, col);
        float raised = cy + 48f * px;
        AvStrokes.DashedLine(buf, cx, cy, cx, raised, 4f * px, 3f * px, 1.3f * px, col);
        Box(buf, cx, raised, 4f * px, 2f * px, col);
        for (int sign = -1; sign <= 1; sign += 2)
            AvStrokes.Line(buf, cx + sign * 6f * px, raised, cx + sign * 15f * px, raised, 6f * px, col);
    }

    private static void Launch(AvQuadBuffer buf, float x, float y, float px, float progress)
    {
        float head = y + (14f + 88f * progress) * px;
        AvStrokes.Line(buf, x, y, x, head, 1.6f * px, Mission);
        AvStrokes.Chevron(buf, x, head, 7f * px, 90f, 2.5f * px, Aim);
    }

    private static void DrawAsset(AvQuadBuffer buf, WarOpsSiteKind kind, float cx, float cy, float px, Rgba col)
    {
        float w = 1.6f * px, cw = w + 1.4f * px;
        switch (kind)
        {
            case WarOpsSiteKind.EwTruck:
            case WarOpsSiteKind.DataCenter:
                AvStrokes.Diamond(buf, cx, cy, 6.2f * px, cw, Casing);
                AvStrokes.Diamond(buf, cx, cy, 6.2f * px, w, col);
                AvStrokes.Arc(buf, cx, cy, 9.2f * px, 35f, 145f, 4, 1.3f * px, col);
                break;
            case WarOpsSiteKind.Artillery:
            case WarOpsSiteKind.LaunchPad:
                AvStrokes.Chevron(buf, cx, cy, 7f * px, 90f, cw, Casing);
                AvStrokes.Chevron(buf, cx, cy, 7f * px, 90f, w, col);
                AvStrokes.Line(buf, cx - 4f * px, cy - 3.5f * px, cx + 4f * px, cy - 3.5f * px, w, col);
                break;
            default:
                Box(buf, cx, cy, 5.2f * px, cw, Casing);
                Box(buf, cx, cy, 5.2f * px, w, col);
                break;
        }
    }

    /// <summary>Farthest reach of the asset's own actions (none for the pad: ASAT is theater-wide).</summary>
    private static float Reach(WarOpsSiteKind kind)
    {
        if (kind == WarOpsSiteKind.LaunchPad) return 0f;
        float best = 0f;
        IReadOnlyList<OpsActionDef> all = OpsDefinitions.AllActions;
        for (int i = 0; i < all.Count; i++) if (all[i].RequiredSite == kind && all[i].RangeM > best) best = all[i].RangeM;
        return best;
    }

    private static void Ring(AvQuadBuffer buf, float x, float z, float radiusM, bool projected, float factor, float width, Rgba col, int dashes)
    {
        if (!Project(projected, factor, x, z, out float cx, out float cy) || !Project(projected, factor, x + radiusM, z, out float rx, out float ry)) return;
        float r = Mathf.Sqrt((rx - cx) * (rx - cx) + (ry - cy) * (ry - cy));
        if (r > 1f) AvStrokes.DashedRing(buf, cx, cy, r, dashes, 0.55f, width, col);
    }

    private static void DrawTier(AvQuadBuffer buf, byte tier, float cx, float cy, float px) => DrawTier(buf, tier, cx, cy, px, Friendly);

    /// <summary>Three pips, one filled per standing level of the branch (or of the core track).</summary>
    private static void DrawTier(AvQuadBuffer buf, byte tier, float cx, float cy, float px, Rgba col)
    {
        for (int i = 0; i < OpsDefinitions.MaxTier; i++)
        {
            float x = cx + (i - 1) * 4.6f * px;
            Box(buf, x, cy, 1.3f * px, 1.1f * px, Casing);
            if (i < tier) AvStrokes.Line(buf, x - 1.3f * px, cy, x + 1.3f * px, cy, 2.6f * px, col);
            else Box(buf, x, cy, 1.3f * px, 0.6f * px, col.WithAlpha(0.55f));
        }
    }

    private static void Box(AvQuadBuffer buf, float cx, float cy, float h, float w, Rgba col)
    {
        AvStrokes.Line(buf, cx - h, cy - h, cx + h, cy - h, w, col);
        AvStrokes.Line(buf, cx + h, cy - h, cx + h, cy + h, w, col);
        AvStrokes.Line(buf, cx + h, cy + h, cx - h, cy + h, w, col);
        AvStrokes.Line(buf, cx - h, cy + h, cx - h, cy - h, w, col);
    }

    private static void DrawX(AvQuadBuffer buf, float cx, float cy, float r, float w, Rgba col)
    {
        AvStrokes.Line(buf, cx - r, cy - r, cx + r, cy + r, w, col);
        AvStrokes.Line(buf, cx - r, cy + r, cx + r, cy - r, w, col);
    }

    private static bool Project(bool projected, float factor, float wx, float wz, out float lx, out float ly)
    {
        if (projected) return CommandOverlayState.MapProjection.TryProject(wx, wz, out lx, out ly);
        lx = wx * factor;
        ly = wz * factor;
        return true;
    }

    private bool EnsureLayer(DynamicMap map)
    {
        var rootGo = new GameObject("Boscali OPS Map Layer", typeof(RectTransform));
        mapRoot = (RectTransform)rootGo.transform;
        Attach(map.mapImage.transform);
        CanvasGroup group = rootGo.AddComponent<CanvasGroup>();
        group.blocksRaycasts = false;
        group.interactable = false;
        host = MapOverlayHost.Create(mapRoot, "OpsCanvas", interactive: false, vectorCapacity: 1024);
        return host != null;
    }

    private void Attach(Transform mapImage)
    {
        mapRoot.SetParent(mapImage, false);
        mapRoot.anchorMin = mapRoot.anchorMax = mapRoot.pivot = new Vector2(0.5f, 0.5f);
        mapRoot.sizeDelta = mapRoot.anchoredPosition = Vector2.zero;
        mapRoot.localScale = Vector3.one;
        mapRoot.localPosition = Vector3.zero;
    }
}
