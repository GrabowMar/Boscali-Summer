using System;
using System.Collections.Generic;
using System.Globalization;
using TMPro;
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
/// 2D flat-map OPS C2 tactical overlay. Draws orbital corridors, EW jamming domes &amp; severed-link ticks,
/// ballistic salvo arcs &amp; CEP halos, SOF stealth splines &amp; laser brackets, fortified octagonal FOBs,
/// readable mission callouts, and the live cursor aim reticle.
/// </summary>
[DefaultExecutionOrder(1002)]
internal sealed class OpsMapLayer : MonoBehaviour, ISceneService
{
    private const float RedrawIntervalS = 0.08f, ZoomThrottleS = 0.05f;
    private const float SiteRadiusM = WarOpsBaseView.FootprintM;
    private const int MaxCallouts = 16;

    private static readonly Rgba Friendly = new Rgba(0.22f, 0.70f, 1.00f, 0.96f);
    private static readonly Rgba Hostile = new Rgba(0.96f, 0.28f, 0.24f, 0.96f);
    private static readonly Rgba Ready = new Rgba(0.24f, 0.88f, 0.56f, 0.96f);
    private static readonly Rgba Casing = new Rgba(0.03f, 0.05f, 0.08f, 0.92f);
    private static readonly Rgba Down = new Rgba(0.64f, 0.70f, 0.76f, 0.60f);
    private static readonly Rgba Mission = new Rgba(1.00f, 0.74f, 0.26f, 0.96f);
    private static readonly Rgba Aim = new Rgba(1.00f, 0.95f, 0.78f, 0.98f);
    private static readonly Rgba SpaceInk = new Rgba(0.45f, 0.86f, 1.00f, 0.96f);
    private static readonly Rgba CyberInk = new Rgba(0.78f, 0.62f, 0.96f, 0.96f);
    private static readonly Rgba SofInk = new Rgba(0.56f, 0.88f, 0.58f, 0.96f);
    private static readonly Rgba FiresInk = new Rgba(1.00f, 0.62f, 0.34f, 0.96f);
    private static readonly Rgba Site = new Rgba(0.45f, 0.92f, 1.00f, 0.95f);
    private static readonly Rgba SiteBuild = new Rgba(1.00f, 0.82f, 0.30f, 0.95f);
    private static readonly Rgba Route = new Rgba(1.00f, 0.86f, 0.25f, 0.98f);

    private static readonly List<OpsPlot> PlotScratch = new List<OpsPlot>(20);
    private static readonly List<(float X, float Z)> WaypointScratch = new List<(float X, float Z)>(16);
    private static readonly Vector2[] OctVerts = new Vector2[8];
    private static readonly Vector2[] PolyVerts = new Vector2[OpsBaseLayout.PerimeterSides];
    private static readonly float[] SwathLX = new float[7];
    private static readonly float[] SwathLY = new float[7];
    private static readonly float[] SwathRX = new float[7];
    private static readonly float[] SwathRY = new float[7];

    private sealed class CalloutBadge
    {
        public RectTransform Root;
        public AvFrame Frame;
        public TMP_Text Label;
        public bool Active;
    }

    private RectTransform mapRoot, calloutRoot;
    private MapOverlayHost host;
    private readonly CalloutBadge[] callouts = new CalloutBadge[MaxCallouts];
    private int activeCallouts;
    private float nextRedrawAt, nextZoomAt, lastScale = -1f, lastFactor = -1f;
    private int lastOpsRev = -1, lastFocusRev = -1, lastProjRev = -1;
    private bool lastProjected;
    private Vector3 lastMousePos;

    public void ResetForScene()
    {
        host?.Destroy();
        host = null;
        if (calloutRoot != null) Destroy(calloutRoot.gameObject);
        calloutRoot = null;
        for (int i = 0; i < callouts.Length; i++) callouts[i] = null;
        activeCallouts = 0;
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
            HideCallouts();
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
        bool aiming = SupportFrontState.ArmedAimPreview.Active;
        Vector3 mouse = Input.mousePosition;
        bool aimMoved = aiming && (mouse - lastMousePos).sqrMagnitude > 1f;
        bool dataDirty = WarState.OpsRevision != lastOpsRev || OpsSitesPanel.FocusRevision != lastFocusRev ||
                         projected != lastProjected || projRev != lastProjRev || aimMoved;
        bool zoomDirty = lastScale < 0f || Mathf.Abs(scale - lastScale) > lastScale * 0.02f || Mathf.Abs(factor - lastFactor) > lastFactor * 0.02f;
        if (!dataDirty && now < nextRedrawAt && !(zoomDirty && now >= nextZoomAt)) return;

        nextRedrawAt = now + RedrawIntervalS;
        nextZoomAt = now + ZoomThrottleS;
        lastOpsRev = WarState.OpsRevision;
        lastFocusRev = OpsSitesPanel.FocusRevision;
        lastProjected = projected;
        lastProjRev = projRev;
        lastScale = scale;
        lastFactor = factor;
        lastMousePos = mouse;
        Redraw(map, tab, projected, factor, 1f / scale);
    }

    private void Redraw(DynamicMap map, int tab, bool projected, float factor, float px)
    {
        if (host == null || host.Vector == null) return;
        AvQuadBuffer buf = host.Vector.Buffer;
        buf.Clear();
        BeginCallouts();
        byte side = WarState.LocalSide;
        if (side != 0) DrawTab(map, buf, tab, side, projected, factor, px);
        EndCallouts();
        host.Vector.Commit();
    }

    private void DrawTab(DynamicMap map, AvQuadBuffer buf, int tab, byte side, bool projected, float factor, float px)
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
                AvStrokes.Line(buf, ax0, ay0, bx0, by0, 1.4f * px, (link.IsContested ? Mission : CyberInk).WithAlpha(0.45f));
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

        // Fortified octagonal FOBs.
        if (svc != null)
        {
            IReadOnlyList<OpsBaseWire> bases = svc.Bases;
            for (int i = 0; i < bases.Count && !buf.Overflowed; i++)
            {
                OpsBaseWire b = bases[i];
                bool mine = hasOwn && b.Id == own.Id;
                if (!mine && (!fobTab || b.Side != side && !b.Tracked)) continue;
                Rgba col = b.Side != side ? Hostile : mine ? Friendly : Friendly.WithAlpha(0.60f);
                DrawBase(buf, b, projected, factor, px, mine ? 1f : 0.78f, b.Moving ? col.WithAlpha(0.55f) : col);
                if (mine && Project(projected, factor, b.X, b.Z, out float fbx, out float fby))
                {
                    string fobTag = FormatFobTag(b);
                    AddCallout(fbx + 14f * px, fby + 12f * px, px, fobTag, col);
                    if (fobTab && !b.Moving && b.Doctrine.Security > 0)
                    {
                        float adRangeM = b.Doctrine.Security >= 3 ? 8500f : b.Doctrine.Security == 2 ? 6000f : 2500f;
                        Ring(buf, b.X, b.Z, adRangeM, projected, factor, 1.3f * px, Ready.WithAlpha(0.38f), 48);
                    }
                }
            }
        }

        if (hasOwn)
        {
            DrawBaseSite(buf, own, gameTime, projected, factor, px);
            DrawTruckRoutes(buf, own, projected, factor, px);
        }

        IReadOnlyList<WarOpsSiteView> sites = WarState.OpsSites;
        for (int i = 0; i < sites.Count && !buf.Overflowed; i++)
        {
            WarOpsSiteView s = sites[i];
            if (s.Kind == WarOpsSiteKind.Satellite)
            {
                if (tab == OpsSitesPanel.TabSpace && s.Alive)
                {
                    DrawSatellite(buf, s.Side, gameTime, span, s.Side == side ? SpaceInk : Hostile, projected, factor, px);
                    if (s.Side == side && s.ActiveUntil > gameTime)
                        DrawSpaceMission(buf, in s, gameTime, span, projected, factor, px);
                }
                continue;
            }
            if (s.Side != side) continue;
            bool ownSite = hasOwn && Array.IndexOf(own.SiteIds, s.Id) >= 0;
            if (!ownSite && !SupportFrontState.OpsWithoutFob) continue;
            if (!fobTab && OpsDefinitions.FamilyOf(s.Kind) != family) continue;
            if (!Project(projected, factor, s.X, s.Z, out float cx, out float cy)) continue;

            bool out_ = ownSite && Rolls(s.Kind) && Far(s.X, s.Z, own.X, own.Z);
            if (out_ && Project(projected, factor, own.X, own.Z, out float bx, out float by))
                AvStrokes.DashedLine(buf, bx, by, cx, cy, 5f * px, 4f * px, 1.4f * px, (s.ActiveUntil > gameTime ? Mission : Friendly).WithAlpha(0.75f));
            if (fobTab)
            {
                if (out_) DrawAsset(buf, s.Kind, cx, cy, px * 0.85f, Friendly);
                continue;
            }
            if (!s.Alive)
            {
                DrawX(buf, cx, cy, 5.5f * px, 1.6f * px, Down);
                continue;
            }

            Rgba famCol = FamilyColor(s.Family);
            if (!SupportFrontState.OpsWithoutFob)
            {
                float reach = Reach(s.Kind);
                if (reach > 0f)
                {
                    float alpha = s.Family == WarOpsFamily.Fires ? 0.28f : 0.34f;
                    Ring(buf, s.X, s.Z, reach, projected, factor, 1.2f * px, famCol.WithAlpha(alpha), 56);
                }
            }

            if (s.ActiveUntil > gameTime)
            {
                DrawActiveMission(map, buf, in s, cx, cy, gameTime, projected, factor, px);
            }

            DrawAsset(buf, s.Kind, cx, cy, px, s.Phase == WarOpsSiteView.PhaseReady ? famCol : famCol.WithAlpha(0.48f));
            DrawTier(buf, s.Tier, cx, cy + 12f * px, px, famCol);
        }

        // Live Cursor Aim Reticle
        OpsAimPreview preview = SupportFrontState.ArmedAimPreview;
        if (preview.Active && !MapControlRects.OverRects(Input.mousePosition) && map.TryGetCursorCoordinates(out GlobalPosition cursorPos))
        {
            DrawAimReticle(buf, in preview, side, gameTime, span, cursorPos.x, cursorPos.z, projected, factor, px);
        }
    }

    private void DrawSpaceMission(AvQuadBuffer buf, in WarOpsSiteView s, float gameTime, Vector2 span, bool projected, float factor, float px)
    {
        if (!Project(projected, factor, s.TargetX, s.TargetZ, out float tx, out float ty)) return;
        float aoeM = s.ActiveAction == WarOpsActionId.MoverTracking ? 12000f : (s.Mode == 1 ? 18000f : 9000f);
        float aoePx = WorldRadiusPx(s.TargetX, s.TargetZ, aoeM, projected, factor);

        if (s.Stage == 1)
        {
            // Tasked, waiting for pass
            Ring(buf, s.TargetX, s.TargetZ, aoeM, projected, factor, 1.5f * px, SpaceInk.WithAlpha(0.6f), 28);
            AvStrokes.Cross(buf, tx, ty, 6f * px, 1.5f * px, SpaceInk);
            float wait = OpsOrbit.SecondsUntilOverhead(s.Side, gameTime, span.x, span.y, s.TargetX, s.TargetZ);
            AddCallout(tx + 12f * px, ty + 10f * px, px, wait > 0f ? "TASKED · " + Clock(wait) : "PASSING", SpaceInk);
        }
        else
        {
            // Illuminated Recon/GMTI footprint
            if (aoePx > 2f)
            {
                FillDisk(buf, tx, ty, aoePx, 20, SpaceInk.WithAlpha(0.08f));
                AvStrokes.Ring(buf, tx, ty, aoePx, 36, 2.2f * px, Casing);
                AvStrokes.Ring(buf, tx, ty, aoePx, 36, 1.4f * px, SpaceInk);
                AvStrokes.DashedRing(buf, tx, ty, aoePx * 0.72f, 20, 0.5f, 1.1f * px, SpaceInk.WithAlpha(0.55f), Time.unscaledTime * 22f);
                // 4 cardinal cross-ticks
                float tIn = aoePx * 0.85f, tOut = aoePx * 1.12f;
                AvStrokes.Line(buf, tx + tIn, ty, tx + tOut, ty, 1.8f * px, SpaceInk);
                AvStrokes.Line(buf, tx - tIn, ty, tx - tOut, ty, 1.8f * px, SpaceInk);
                AvStrokes.Line(buf, tx, ty + tIn, tx, ty + tOut, 1.8f * px, SpaceInk);
                AvStrokes.Line(buf, tx, ty - tIn, tx, ty - tOut, 1.8f * px, SpaceInk);
            }
            if (OpsOrbit.GroundPoint(s.Side, gameTime, span.x, span.y, out float sx, out float sz) &&
                Project(projected, factor, sx, sz, out float gx, out float gy))
            {
                AvStrokes.DashedLine(buf, gx, gy + 54f * px, tx, ty, 6f * px, 4f * px, 1.3f * px, SpaceInk.WithAlpha(0.75f));
            }
            string tag = (s.ActiveAction == WarOpsActionId.MoverTracking ? "GMTI · " : "RECON · ") + Clock(s.ActiveUntil - gameTime);
            AddCallout(tx + 12f * px, ty + 10f * px, px, tag, SpaceInk);
        }
    }

    private void DrawActiveMission(DynamicMap map, AvQuadBuffer buf, in WarOpsSiteView s, float cx, float cy, float gameTime, bool projected, float factor, float px)
    {
        if (s.ActiveAction == WarOpsActionId.AsatLaunch)
        {
            float t = (gameTime - s.ActiveFrom) / SpaceOpsHandler.AsatAscentDurationS;
            if (t < 1f) Launch(buf, cx, cy, px, Mathf.Clamp01(t));
            AddCallout(cx + 12f * px, cy + 12f * px, px, "ASAT · " + Clock(s.ActiveUntil - gameTime), SpaceInk);
            return;
        }
        if (!Project(projected, factor, s.TargetX, s.TargetZ, out float tx, out float ty)) return;

        switch (s.Family)
        {
            case WarOpsFamily.Space:
                if (s.ActiveAction == WarOpsActionId.TungstenRod)
                {
                    if (s.Stage == 1)
                    {
                        float p = Mathf.Clamp01(1f - (gameTime - s.ActiveFrom) / OpsOrders.DropSeconds);
                        float y = ty + p * 110f * px;
                        AvStrokes.Line(buf, tx, ty, tx, y, 1.4f * px, Mission.WithAlpha(0.45f));
                        AvStrokes.Line(buf, tx, y, tx, y + 18f * px, 3.4f * px, Aim);
                        AvStrokes.Chevron(buf, tx, y, 7f * px, -90f, 2.2f * px, Mission);
                        AvStrokes.Ring(buf, tx, ty, (8f + 12f * p) * px, 20, 1.8f * px, Hostile);
                        AvStrokes.Cross(buf, tx, ty, 7f * px, 1.5f * px, Aim);
                        AddCallout(tx + 12f * px, ty + 10f * px, px, "ROD IMPACT · " + Mathf.CeilToInt(p * OpsOrders.DropSeconds) + "s", Hostile);
                    }
                    else
                    {
                        float phase = Mathf.Repeat(Time.unscaledTime * 1.4f, 1f);
                        AvStrokes.Ring(buf, tx, ty, (8f + 22f * phase) * px, 24, 2.2f * px, Mission.WithAlpha(1f - phase));
                        AvStrokes.Ring(buf, tx, ty, (5f + 12f * phase) * px, 20, 1.6f * px, Hostile.WithAlpha(1f - phase * 0.7f));
                        AvStrokes.Cross(buf, tx, ty, 6f * px, 1.6f * px, Mission);
                        AddCallout(tx + 12f * px, ty + 10f * px, px, "ROD · " + Clock(s.ActiveUntil - gameTime), Mission);
                    }
                }
                break;

            case WarOpsFamily.Cyber:
                DrawCyberMission(map, buf, in s, cx, cy, tx, ty, gameTime, projected, factor, px);
                break;

            case WarOpsFamily.Fires:
                DrawFiresMission(buf, in s, cx, cy, tx, ty, gameTime, projected, factor, px);
                break;

            case WarOpsFamily.Sof:
                DrawSofMission(buf, in s, cx, cy, tx, ty, gameTime, projected, factor, px);
                break;
        }
    }

    private void DrawCyberMission(DynamicMap map, AvQuadBuffer buf, in WarOpsSiteView s, float cx, float cy, float tx, float ty, float gameTime, bool projected, float factor, float px)
    {
        float radiusM = s.ActiveAction == WarOpsActionId.JamRadar && s.Mode == 1 ? 12000f : 6000f;
        float rPx = WorldRadiusPx(s.TargetX, s.TargetZ, radiusM, projected, factor);
        Rgba col = s.ActiveAction == WarOpsActionId.AdNetDown ? Hostile : CyberInk;

        if (s.Stage != 1 && rPx > 2f)
        {
            FillDisk(buf, tx, ty, rPx, 20, col.WithAlpha(0.11f));
            FillDisk(buf, tx, ty, rPx * 0.45f, 16, col.WithAlpha(0.09f));
            float rot = Time.unscaledTime * 28f;
            AvStrokes.DashedRing(buf, tx, ty, rPx, 24, 0.58f, 2.4f * px, Casing, rot);
            AvStrokes.DashedRing(buf, tx, ty, rPx, 24, 0.58f, 1.5f * px, col, rot);
            AvStrokes.Ring(buf, tx, ty, rPx * 0.72f, 24, 1.0f * px, col.WithAlpha(0.40f));
        }

        // Radial azimuth emitter spokes from FOB/jammer to target dome
        Vector2 delta = new Vector2(tx - cx, ty - cy);
        float len = delta.magnitude;
        if (len > 4f * px)
        {
            Vector2 dir = delta / len;
            Vector2 perp = new Vector2(-dir.y, dir.x);
            AvStrokes.DashedLine(buf, cx, cy, tx, ty, 7f * px, 4f * px, 2.0f * px, col, Time.unscaledTime * 24f);
            float fan = Mathf.Min(rPx > 4f ? rPx * 0.65f : 18f * px, len * 0.25f);
            AvStrokes.Line(buf, cx, cy, tx + perp.x * fan, ty + perp.y * fan, 1.1f * px, col.WithAlpha(0.55f));
            AvStrokes.Line(buf, cx, cy, tx - perp.x * fan, ty - perp.y * fan, 1.1f * px, col.WithAlpha(0.55f));
        }

        // Severed-link X ticks on jammed enemy AD sites (observed enemy SAM/radar units inside dome)
        int markedAd = 0;
        if (s.Stage != 1 && map != null && map.mapIcons != null)
        {
            float r2 = radiusM * radiusM;
            for (int i = 0; i < map.mapIcons.Count && markedAd < 8; i++)
            {
                if (!(map.mapIcons[i] is UnitMapIcon ui) || ui.unit == null || ui.unit.disabled ||
                    ui.trackingInfo == null || !ui.trackingInfo.Observed()) continue;
                if (DynamicMap.GetFactionMode(ui.unit.NetworkHQ, true) != FactionMode.Enemy) continue;
                bool isAd = ui.unit.radar != null ||
                    (ui.unit.definition is VehicleDefinition vd && (vd.vehicleType == VehicleType.R_SAM || vd.vehicleType == VehicleType.IR_SAM || vd.vehicleType == VehicleType.AAA || vd.vehicleType == VehicleType.RDR)) ||
                    (ui.unit.definition is BuildingDefinition bd && bd.buildingType == BuildingType.DEF);
                if (!isAd) continue;
                GlobalPosition gp = ui.trackingInfo.lastKnownPosition;
                if (DistSq(gp.x, gp.z, s.TargetX, s.TargetZ) > r2) continue;
                if (!Project(projected, factor, gp.x, gp.z, out float ux, out float uy)) continue;
                DrawX(buf, ux, uy, 6.5f * px, 2.8f * px, Casing);
                DrawX(buf, ux, uy, 6.5f * px, 1.7f * px, Hostile);
                AvStrokes.DashedLine(buf, tx, ty, ux, uy, 3f * px, 4f * px, 1.0f * px, Hostile.WithAlpha(0.6f));
                markedAd++;
            }
        }
        if (s.Stage != 1 && markedAd == 0 && rPx > 6f)
        {
            for (int k = 0; k < 4; k++)
            {
                float a = k * 90f * Mathf.Deg2Rad + 0.785f;
                DrawX(buf, tx + Mathf.Cos(a) * rPx * 0.55f, ty + Mathf.Sin(a) * rPx * 0.55f, 4.5f * px, 1.5f * px, col);
            }
        }

        string label = s.ActiveAction == WarOpsActionId.JamRadar ? "JAM"
            : s.ActiveAction == WarOpsActionId.AdNetDown ? "AD DOWN" : "BLACKOUT";
        AddCallout(tx + 12f * px, ty + 10f * px, px, label + " · " + Clock(s.ActiveUntil - gameTime), col);
    }

    private void DrawFiresMission(AvQuadBuffer buf, in WarOpsSiteView s, float cx, float cy, float tx, float ty, float gameTime, bool projected, float factor, float px)
    {
        float cepM = s.ActiveAction == WarOpsActionId.PrecisionStrike ? (s.Mode == 1 ? 1200f : 2500f)
            : s.ActiveAction == WarOpsActionId.SmokeEmp ? (s.Mode == 1 ? 3000f : 6000f)
            : (s.Mode == 1 ? 3000f : 4000f);
        float cepPx = Mathf.Max(8f * px, WorldRadiusPx(s.TargetX, s.TargetZ, cepM, projected, factor));

        if (s.Stage == 1)
        {
            AvStrokes.DashedLine(buf, cx, cy, tx, ty, 6f * px, 5f * px, 1.6f * px, FiresInk);
            AvStrokes.DashedRing(buf, tx, ty, cepPx, 20, 0.55f, 1.5f * px, FiresInk);
            AddCallout(tx + 12f * px, ty + 10f * px, px, "ROLLING · " + Clock(s.ActiveUntil - gameTime), FiresInk);
            return;
        }

        if (s.ActiveAction == WarOpsActionId.SmokeEmp)
        {
            FillDisk(buf, tx, ty, cepPx, 18, Down.WithAlpha(0.18f));
            AvStrokes.DashedRing(buf, tx, ty, cepPx, 24, 0.6f, 1.8f * px, Aim);
            AvStrokes.DashedLine(buf, cx, cy, tx, ty, 7f * px, 5f * px, 1.5f * px, FiresInk.WithAlpha(0.7f));
            AddCallout(tx + 12f * px, ty + 10f * px, px, "SMOKE/EMP · " + Clock(s.ActiveUntil - gameTime), Aim);
            return;
        }

        // Parabolic ballistic salvo arc + moving projectile pips
        float arcLift = Mathf.Clamp(Mathf.Sqrt((tx - cx) * (tx - cx) + (ty - cy) * (ty - cy)) * 0.25f, 24f * px, 96f * px);
        float px0 = cx, py0 = cy;
        for (int k = 1; k <= 18; k++)
        {
            float t = k / 18f;
            float x1 = Mathf.Lerp(cx, tx, t);
            float y1 = Mathf.Lerp(cy, ty, t) + 4f * t * (1f - t) * arcLift;
            AvStrokes.Line(buf, px0, py0, x1, y1, 3.0f * px, Casing);
            AvStrokes.Line(buf, px0, py0, x1, y1, 1.7f * px, FiresInk);
            px0 = x1; py0 = y1;
        }

        int rounds = s.ActiveAction == WarOpsActionId.Barrage ? (s.Mode == 1 ? 4 : 8) : 1;
        float age = Mathf.Max(0f, gameTime - s.ActiveFrom);
        float duration = Mathf.Max(2f, s.ActiveUntil - s.ActiveFrom);
        float flight = Mathf.Max(1.5f, duration - (rounds - 1) * 1.1f - 1.5f);
        for (int r = 0; r < rounds; r++)
        {
            float rt = (age - r * 1.1f) / flight;
            if (rt <= 0f) continue;
            if (rt < 1f)
            {
                float rPrev = Mathf.Max(0f, rt - 0.045f);
                float ax0 = Mathf.Lerp(cx, tx, rPrev), ay0 = Mathf.Lerp(cy, ty, rPrev) + 4f * rPrev * (1f - rPrev) * arcLift;
                float ax1 = Mathf.Lerp(cx, tx, rt), ay1 = Mathf.Lerp(cy, ty, rt) + 4f * rt * (1f - rt) * arcLift;
                AvStrokes.Line(buf, ax0, ay0, ax1, ay1, 3.4f * px, Aim);
                AvStrokes.Diamond(buf, ax1, ay1, 3.5f * px, 1.6f * px, Mission);
            }
            else if ((rt - 1f) * flight < 2.0f)
            {
                float shock = Mathf.Clamp01((rt - 1f) * flight / 2.0f);
                AvStrokes.Ring(buf, tx, ty, (5f + 18f * shock) * px, 18, 2.0f * px, Mission.WithAlpha(1f - shock));
            }
        }

        // CEP dispersion circle + expanding detonation halo
        FillDisk(buf, tx, ty, cepPx, 18, FiresInk.WithAlpha(0.10f));
        AvStrokes.Ring(buf, tx, ty, cepPx, 28, 2.2f * px, Casing);
        AvStrokes.Ring(buf, tx, ty, cepPx, 28, 1.4f * px, FiresInk);
        AvStrokes.Cross(buf, tx, ty, 5f * px, 1.5f * px, Aim);
        string tag = s.ActiveAction == WarOpsActionId.PrecisionStrike ? "PRECISION · " : "BARRAGE · ";
        AddCallout(tx + 12f * px, ty + 10f * px, px, tag + Clock(s.ActiveUntil - gameTime), FiresInk);
    }

    private void DrawSofMission(AvQuadBuffer buf, in WarOpsSiteView s, float cx, float cy, float tx, float ty, float gameTime, bool projected, float factor, float px)
    {
        float aoeM = s.ActiveAction == WarOpsActionId.WatchPost && s.Mode == 1 ? 8250f
            : s.ActiveAction == WarOpsActionId.Lase ? 4500f : 5500f;
        float aoePx = Mathf.Max(10f * px, WorldRadiusPx(s.TargetX, s.TargetZ, aoeM, projected, factor));

        // Dashed stealth infiltration spline with waypoint diamonds
        Vector2 delta = new Vector2(tx - cx, ty - cy);
        float len = delta.magnitude;
        if (len > 4f * px)
        {
            Vector2 perp = new Vector2(-delta.y, delta.x) / len;
            float curve = Mathf.Min(len * 0.22f, 44f * px);
            float ctrlX = (cx + tx) * 0.5f + perp.x * curve;
            float ctrlY = (cy + ty) * 0.5f + perp.y * curve;
            float prevX = cx, prevY = cy;
            for (int k = 1; k <= 12; k++)
            {
                float t = k / 12f;
                float u = 1f - t;
                float x1 = u * u * cx + 2f * u * t * ctrlX + t * t * tx;
                float y1 = u * u * cy + 2f * u * t * ctrlY + t * t * ty;
                if ((k & 1) == 1)
                {
                    AvStrokes.Line(buf, prevX, prevY, x1, y1, 2.6f * px, Casing);
                    AvStrokes.Line(buf, prevX, prevY, x1, y1, 1.5f * px, SofInk);
                }
                if (k == 3 || k == 6 || k == 9)
                    AvStrokes.Diamond(buf, x1, y1, 3.8f * px, 1.5f * px, SofInk);
                prevX = x1; prevY = y1;
            }
            if (s.Stage == 1)
            {
                float ht = Mathf.Repeat(Time.unscaledTime * 0.35f, 1f);
                float hu = 1f - ht;
                float hx = hu * hu * cx + 2f * hu * ht * ctrlX + ht * ht * tx;
                float hy = hu * hu * cy + 2f * hu * ht * ctrlY + ht * ht * ty;
                AvStrokes.Chevron(buf, hx, hy, 6.5f * px, Mathf.Atan2(ty - cy, tx - cx) * Mathf.Rad2Deg, 2.2f * px, Aim);
            }
        }

        // Covert recon radius halo + sharp corner-bracket laser designation crosshair
        FillDisk(buf, tx, ty, aoePx, 18, SofInk.WithAlpha(0.10f));
        AvStrokes.DashedRing(buf, tx, ty, aoePx, 24, 0.55f, 1.5f * px, SofInk);
        AvStrokes.Bracket(buf, tx - 11f * px, ty - 11f * px, 22f * px, 22f * px, 6.5f * px, 2.2f * px, Casing);
        AvStrokes.Bracket(buf, tx - 11f * px, ty - 11f * px, 22f * px, 22f * px, 6.5f * px, 1.5f * px, Aim);
        AvStrokes.Cross(buf, tx, ty, 4.5f * px, 1.3f * px, SofInk);

        string tag = s.Stage == 1 ? "SOF INBOUND · " + Clock(s.ActiveUntil - gameTime)
            : (s.ActiveAction == WarOpsActionId.Lase ? "LASE · " : s.ActiveAction == WarOpsActionId.Sabotage ? "SABOTAGE · " : "WATCH · ") + Clock(s.ActiveUntil - gameTime);
        AddCallout(tx + 12f * px, ty + 10f * px, px, tag, SofInk);
    }

    private void DrawAimReticle(
        AvQuadBuffer buf, in OpsAimPreview p, byte side, float gameTime, Vector2 span,
        float wx, float wz, bool projected, float factor, float px)
    {
        if (!Project(projected, factor, wx, wz, out float cx, out float cy)) return;

        bool inRange = !p.HasOrigin || p.MaxRangeM <= 0f || DistSq(p.OriginX, p.OriginZ, wx, wz) <= p.MaxRangeM * p.MaxRangeM;
        bool blocked = !inRange;
        float waitPass = -1f;
        string note = string.Empty;

        if ((WarOpsFamily)p.Family == WarOpsFamily.Space)
        {
            waitPass = OpsOrbit.SecondsUntilOverhead(side, gameTime, span.x, span.y, wx, wz, OpsOrbit.TaskHorizonS);
            if ((WarOpsActionId)p.ActionId == WarOpsActionId.TungstenRod)
            {
                bool hostile = TryNearestZoneHostile(side, wx, wz);
                if (!hostile) { blocked = true; note = "HOSTILE SECTOR ONLY"; }
                else if (waitPass != 0f) { blocked = true; note = waitPass > 0f ? "WINDOW IN " + Clock(waitPass) : "NO PASS SOON"; }
                else note = "RELEASE READY";
            }
            else if (waitPass > 0f) note = "PASS IN " + Clock(waitPass);
            else if (waitPass == 0f) note = "OVERHEAD NOW";
            else { blocked = true; note = "NO PASS SOON"; }
        }
        else if (p.HasOrigin)
        {
            float distKm = Mathf.Sqrt(DistSq(p.OriginX, p.OriginZ, wx, wz)) / 1000f;
            if (p.MaxRangeM > 0f)
            {
                float maxKm = p.MaxRangeM / 1000f;
                note = inRange
                    ? distKm.ToString("0.0", CultureInfo.InvariantCulture) + " km · IN RANGE"
                    : "OUT OF RANGE (" + distKm.ToString("0.0", CultureInfo.InvariantCulture) + "/" + maxKm.ToString("0.0", CultureInfo.InvariantCulture) + " km)";
            }
            else
            {
                note = distKm.ToString("0.0", CultureInfo.InvariantCulture) + " km · GLOBAL";
            }
        }

        Rgba col = blocked ? Hostile : (waitPass > 0f ? Mission : Ready);

        if (p.HasOrigin && Project(projected, factor, p.OriginX, p.OriginZ, out float ox, out float oy))
        {
            if (p.MaxRangeM > 0f)
                Ring(buf, p.OriginX, p.OriginZ, p.MaxRangeM, projected, factor, 1.8f * px, col.WithAlpha(0.55f), 64);
            AvStrokes.DashedLine(buf, ox, oy, cx, cy, 7f * px, 5f * px, 2.2f * px, Casing);
            AvStrokes.DashedLine(buf, ox, oy, cx, cy, 7f * px, 5f * px, 1.4f * px, col);
        }

        float aoePx = Mathf.Max(10f * px, WorldRadiusPx(wx, wz, p.AoeRadiusM, projected, factor));
        FillDisk(buf, cx, cy, aoePx, 24, col.WithAlpha(0.11f));
        AvStrokes.Ring(buf, cx, cy, aoePx, 36, 2.8f * px, Casing);
        AvStrokes.Ring(buf, cx, cy, aoePx, 36, 1.8f * px, col);
        AvStrokes.Bracket(buf, cx - 12f * px, cy - 12f * px, 24f * px, 24f * px, 6f * px, 2.0f * px, col);
        AvStrokes.Cross(buf, cx, cy, 6f * px, 1.5f * px, Aim);
        AddCallout(cx + 14f * px, cy - 14f * px, px, p.Title + (note.Length > 0 ? " · " + note : ""), col);
    }

    private static bool TryNearestZoneHostile(byte side, float wx, float wz)
    {
        if (!WarState.Available) return false;
        IReadOnlyList<WarZoneView> zones = WarState.Snapshot.Zones;
        float best = float.MaxValue;
        WarZoneView z = default;
        for (int i = 0; i < zones.Count; i++)
        {
            float d2 = DistSq(wx, wz, zones[i].X, zones[i].Z);
            if (d2 < best) { best = d2; z = zones[i]; }
        }
        return best < float.MaxValue && OpsOrders.Hostile(side, z);
    }

    // ---- shared primitives ----

    internal static void ReadPlot(byte side, SupportMapPlot plot)
    {
        OpsService svc = OpsService.Active;
        if (svc == null || side == 0 || side != WarState.LocalSide) return;
        float now = WarState.GameTime;
        int tab = OpsSitesPanel.ActiveTab;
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
        int pass = OpsOrbit.PassIndex(side, time) + (above ? 0 : 1);
        OpsOrbit.TrackFor(side, pass, span.x, span.y, out float ax, out float az, out float bx, out float bz);
        start = new WarPoint(ax, az);
        end = new WarPoint(bx, bz);
        overhead = new WarPoint(x, z);
        footprint = OpsOrbit.FootprintM;
        return above;
    }

    private static Rgba FamilyColor(WarOpsFamily family) => family switch
    {
        WarOpsFamily.Space => SpaceInk,
        WarOpsFamily.Cyber => CyberInk,
        WarOpsFamily.Sof => SofInk,
        _ => FiresInk,
    };

    private static bool Rolls(WarOpsSiteKind kind) => kind == WarOpsSiteKind.Artillery || kind == WarOpsSiteKind.EwTruck;

    private static bool Far(float ax, float az, float bx, float bz)
    {
        float dx = ax - bx, dz = az - bz;
        return dx * dx + dz * dz > 120f * 120f;
    }

    private static float DistSq(float ax, float az, float bx, float bz)
    {
        float dx = ax - bx, dz = az - bz;
        return dx * dx + dz * dz;
    }

    private static float WorldRadiusPx(float x, float z, float radiusM, bool projected, float factor)
    {
        if (radiusM <= 0f || !Project(projected, factor, x, z, out float cx, out float cy) ||
            !Project(projected, factor, x + radiusM, z, out float rx, out float ry)) return 0f;
        return Mathf.Sqrt((rx - cx) * (rx - cx) + (ry - cy) * (ry - cy));
    }

    private static void FillDisk(AvQuadBuffer buf, float cx, float cy, float radiusPx, int slices, Rgba col)
    {
        if (radiusPx < 1f || slices < 3) return;
        float step = Mathf.PI * 2f / slices;
        float prevX = cx + radiusPx, prevY = cy;
        for (int i = 1; i <= slices; i++)
        {
            float a = i * step;
            float nx = cx + Mathf.Cos(a) * radiusPx, ny = cy + Mathf.Sin(a) * radiusPx;
            buf.Add(cx, cy, prevX, prevY, nx, ny, cx, cy, col, col, col, col);
            prevX = nx; prevY = ny;
        }
    }

    private static string FormatFobTag(OpsBaseWire b)
    {
        if (b.Moving) return "FOB · MOVING";
        string tag = "FOB · L" + b.Doctrine.Core;
        if (b.Doctrine.Fortify > 0 || b.Doctrine.Security > 0)
            tag += " · F" + b.Doctrine.Fortify + " S" + b.Doctrine.Security;
        return tag;
    }

    /// <summary>Adaptive fortified FOB compound perimeter + directional gate chevron + fortification bastion rings.</summary>
    private static void DrawBase(AvQuadBuffer buf, OpsBaseWire b, bool projected, float factor, float px, float size, Rgba col)
    {
        if (!Project(projected, factor, b.X, b.Z, out float cx, out float cy)) return;
        float r = 9.5f * px * size;
        float w = 1.9f * px, cw = w + 1.5f * px;
        float baseRad = b.Heading * Mathf.Deg2Rad;
        byte fort = b.Doctrine.Fortify;

        // When zoomed in closely on the compound, draw the true 12-sided adaptive perimeter polygon and radial modules.
        float compoundPx = WorldRadiusPx(b.X, b.Z, 70f, projected, factor);
        if (compoundPx >= 18f * px && b.Modules != null && b.Modules.Length > 0)
        {
            PlotScratch.Clear();
            for (int i = 0; i < b.Modules.Length; i++) PlotScratch.Add(b.Modules[i].Plot);
            Span<(float X, float Z)> poly = stackalloc (float X, float Z)[OpsBaseLayout.PerimeterSides];
            OpsBaseLayout.PerimeterPolygon(PlotScratch, poly);
            bool allProjected = true;
            for (int i = 0; i < OpsBaseLayout.PerimeterSides; i++)
            {
                Vector2 wp = BaseToWorld(b, poly[i].X, poly[i].Z);
                if (!Project(projected, factor, wp.x, wp.y, out float vx, out float vy)) { allProjected = false; break; }
                PolyVerts[i] = new Vector2(vx, vy);
            }
            if (allProjected)
            {
                for (int i = 0; i < OpsBaseLayout.PerimeterSides; i++)
                {
                    Vector2 v0 = PolyVerts[i], v1 = PolyVerts[(i + 1) % OpsBaseLayout.PerimeterSides];
                    AvStrokes.Line(buf, v0.x, v0.y, v1.x, v1.y, cw, Casing);
                    if (fort == 0) AvStrokes.DashedLine(buf, v0.x, v0.y, v1.x, v1.y, 4f * px, 3f * px, w * 0.85f, col.WithAlpha(0.75f));
                    else AvStrokes.Line(buf, v0.x, v0.y, v1.x, v1.y, fort >= 3 ? w * 1.25f : w, col);
                }
                for (int i = 0; i < b.Modules.Length; i++)
                {
                    OpsModuleWire m = b.Modules[i];
                    Vector2 mp = BaseToWorld(b, m.PlotX, m.PlotZ);
                    if (!Project(projected, factor, mp.x, mp.y, out float mx, out float my)) continue;
                    Rgba mc = m.State == OpsService.ModuleLost ? Hostile
                        : m.State == OpsService.ModuleEnRoute ? SiteBuild
                        : m.State == OpsService.ModuleOut ? Mission : Ready;
                    Box(buf, mx, my, 2.5f * px, 1.4f * px, mc);
                }
            }
        }

        for (int i = 0; i < 8; i++)
        {
            float a = baseRad + (i + 0.5f) * (Mathf.PI * 0.25f);
            OctVerts[i] = new Vector2(cx + Mathf.Sin(a) * r, cy + Mathf.Cos(a) * r);
        }
        FillDisk(buf, cx, cy, r * 0.92f, 8, col.WithAlpha(fort >= 2 ? 0.22f : 0.14f));
        for (int i = 0; i < 8; i++)
        {
            Vector2 v0 = OctVerts[i], v1 = OctVerts[(i + 1) & 7];
            AvStrokes.Line(buf, v0.x, v0.y, v1.x, v1.y, cw, Casing);
            AvStrokes.Line(buf, v0.x, v0.y, v1.x, v1.y, fort >= 2 ? w * 1.15f : w, col);
        }
        if (fort >= 2)
            AvStrokes.Ring(buf, cx, cy, r + 3.2f * px, 16, fort >= 3 ? 1.6f * px : 1.1f * px, col.WithAlpha(fort >= 3 ? 0.88f : 0.55f));
        if (fort >= 3)
        {
            for (int k = 0; k < 4; k++)
            {
                float a = baseRad + (k * 90f + 45f) * Mathf.Deg2Rad;
                AvStrokes.Diamond(buf, cx + Mathf.Sin(a) * (r + 3.2f * px), cy + Mathf.Cos(a) * (r + 3.2f * px), 2.5f * px, 1.3f * px, col);
            }
        }
        if (Project(projected, factor, b.X + Mathf.Sin(baseRad) * 1000f, b.Z + Mathf.Cos(baseRad) * 1000f, out float fx, out float fy))
        {
            float dx = fx - cx, dy = fy - cy, n = Mathf.Sqrt(dx * dx + dy * dy);
            if (n > 0.001f)
            {
                dx /= n; dy /= n;
                float tipX = cx + dx * (r + 7.0f * px), tipY = cy + dy * (r + 7.0f * px);
                AvStrokes.Line(buf, cx + dx * r, cy + dy * r, tipX, tipY, cw, Casing);
                AvStrokes.Line(buf, cx + dx * r, cy + dy * r, tipX, tipY, w, col);
                AvStrokes.Chevron(buf, tipX, tipY, 5.5f * px, Mathf.Atan2(dy, dx) * Mathf.Rad2Deg, 1.8f * px, col);
            }
        }
        AvStrokes.Cross(buf, cx, cy, 3.2f * px, 1.5f * px, col);
        DrawTier(buf, b.Doctrine.Core, cx, cy - r - 5.5f * px, px, col);
    }

    private static void DrawBaseSite(AvQuadBuffer buf, OpsBaseWire b, float gameTime, bool projected, float factor, float px)
    {
        if (!Project(projected, factor, b.X, b.Z, out float cx, out float cy)) return;
        bool building = b.Moving || b.Until > gameTime;
        float pulse = building ? 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 4f) : 0f;
        Rgba col = building ? SiteBuild.WithAlpha(0.65f + 0.3f * pulse) : Site;
        Ring(buf, b.X, b.Z, SiteRadiusM, projected, factor, 2.2f * px, Casing, 40);
        Ring(buf, b.X, b.Z, SiteRadiusM, projected, factor, 1.4f * px, col, 40);
        if (building) Ring(buf, b.X, b.Z, SiteRadiusM * (1.15f + 0.2f * pulse), projected, factor, 1.1f * px, col.WithAlpha(0.45f), 48);
    }

    private static void DrawTruckRoutes(AvQuadBuffer buf, OpsBaseWire b, bool projected, float factor, float px)
    {
        PlotScratch.Clear();
        for (int i = 0; i < b.Modules.Length; i++) PlotScratch.Add(b.Modules[i].Plot);
        for (int i = 0; i < b.Modules.Length && !buf.Overflowed; i++)
        {
            OpsModuleWire m = b.Modules[i];
            if (m.State != OpsService.ModuleEnRoute || m.TruckId == 0u) continue;
            if (!UnitRegistry.TryGetUnit(new PersistentID { Id = m.TruckId }, out Unit truck) || truck == null || truck.disabled) continue;
            OpsPlot plot = m.Plot;
            OpsBaseLayout.InboundWaypoints(PlotScratch, in plot, WaypointScratch);
            if (WaypointScratch.Count == 0) continue;
            GlobalPosition at = truck.GlobalPosition();
            Vector2 dest = BaseToWorld(b, WaypointScratch[WaypointScratch.Count - 1].X, WaypointScratch[WaypointScratch.Count - 1].Z);
            float remaining = (new Vector2(at.x, at.z) - dest).sqrMagnitude;
            float prevX = at.x, prevZ = at.z;
            for (int k = 0; k < WaypointScratch.Count; k++)
            {
                Vector2 wp = BaseToWorld(b, WaypointScratch[k].X, WaypointScratch[k].Z);
                if (k < WaypointScratch.Count - 1 && (wp - dest).sqrMagnitude >= remaining) continue;
                if (Project(projected, factor, prevX, prevZ, out float x0, out float y0) && Project(projected, factor, wp.x, wp.y, out float x1, out float y1))
                {
                    AvStrokes.DashedLine(buf, x0, y0, x1, y1, 7f * px, 4f * px, 3.4f * px, Casing);
                    AvStrokes.DashedLine(buf, x0, y0, x1, y1, 7f * px, 4f * px, 2f * px, Route);
                }
                prevX = wp.x;
                prevZ = wp.y;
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

    /// <summary>Shaded orbital ground-track swath corridor, orbit chevrons, 30s pass ticks, sharp orbiter &amp; nadir scan cone.</summary>
    private void DrawSatellite(AvQuadBuffer buf, byte side, float gameTime, Vector2 span, Rgba col, bool projected, float factor, float px)
    {
        bool overhead = OpsOrbit.GroundPoint(side, gameTime, span.x, span.y, out float sx, out float sz);
        int pass = OpsOrbit.PassIndex(side, gameTime) + (overhead ? 0 : 1);
        OpsOrbit.TrackFor(side, pass, span.x, span.y, out float ax, out float az, out float bx, out float bz);
        DrawSwathCorridor(buf, ax, az, bx, bz, OpsOrbit.FootprintM * 0.45f, overhead, col, projected, factor, px);

        if (!overhead || !Project(projected, factor, sx, sz, out float cx, out float cy)) return;
        float footPx = WorldRadiusPx(sx, sz, OpsOrbit.FootprintM, projected, factor);
        if (footPx > 2f)
        {
            FillDisk(buf, cx, cy, footPx, 20, col.WithAlpha(0.018f));
            AvStrokes.DashedRing(buf, cx, cy, footPx, 36, 0.58f, 1.4f * px, col.WithAlpha(0.58f));
        }
        AvStrokes.Cross(buf, cx, cy, 6.5f * px, 2.6f * px, Casing);
        AvStrokes.Cross(buf, cx, cy, 6.5f * px, 1.5f * px, col);

        float raised = cy + 52f * px;
        // Oriented translucent nadir scan cone aligned perpendicular to orbital track
        Vector2 trackPerp = Vector2.right;
        if (Project(projected, factor, ax, az, out float tax, out float taz) &&
            Project(projected, factor, bx, bz, out float tbx, out float tbz))
        {
            Vector2 td = new Vector2(tbx - tax, tbz - taz);
            if (td.sqrMagnitude > 1f)
            {
                td.Normalize();
                trackPerp = new Vector2(-td.y, td.x);
            }
        }
        if (footPx > 4f)
        {
            float fanHalf = Mathf.Clamp(footPx * 0.48f, 12f * px, 42f * px);
            Vector2 edgeL = new Vector2(cx, cy) - trackPerp * fanHalf;
            Vector2 edgeR = new Vector2(cx, cy) + trackPerp * fanHalf;
            Rgba topCol = col.WithAlpha(0.095f);
            Rgba botCol = col.WithAlpha(0.005f);
            buf.Add(cx, raised, edgeL.x, edgeL.y, edgeR.x, edgeR.y, cx, raised, topCol, botCol, botCol, topCol);
            AvStrokes.Line(buf, cx, raised, edgeL.x, edgeL.y, 1.05f * px, col.WithAlpha(0.45f));
            AvStrokes.Line(buf, cx, raised, edgeR.x, edgeR.y, 1.05f * px, col.WithAlpha(0.45f));
        }
        AvStrokes.DashedLine(buf, cx, cy, cx, raised, 4f * px, 3f * px, 1.2f * px, col.WithAlpha(0.68f));

        // Crisp tactical satellite icon (angled framed solar wings + bus + nadir dish)
        Vector2 sxDir = new Vector2(0.95f, 0.31f) * px;
        Vector2 syDir = new Vector2(-sxDir.y, sxDir.x);
        Vector2 p = new Vector2(cx, raised);
        Rgba wingFill = col.WithAlpha(0.24f);
        for (int sign = -1; sign <= 1; sign += 2)
        {
            Vector2 inner = p + sxDir * (sign * 5.2f);
            Vector2 outer = p + sxDir * (sign * 16.5f);
            Vector2 halfH = syDir * 4.4f;
            AvStrokes.Line(buf, p.x + sxDir.x * (sign * 3.5f), p.y + sxDir.y * (sign * 3.5f), inner.x, inner.y, 1.6f * px, col);
            Vector2 q0 = inner - halfH, q1 = outer - halfH, q2 = outer + halfH, q3 = inner + halfH;
            buf.Add(q0.x, q0.y, q1.x, q1.y, q2.x, q2.y, q3.x, q3.y, wingFill, wingFill, wingFill, wingFill);
            AvStrokes.Line(buf, q0.x, q0.y, q1.x, q1.y, 1.3f * px, col);
            AvStrokes.Line(buf, q1.x, q1.y, q2.x, q2.y, 1.3f * px, col);
            AvStrokes.Line(buf, q2.x, q2.y, q3.x, q3.y, 1.3f * px, col);
            AvStrokes.Line(buf, q3.x, q3.y, q0.x, q0.y, 1.3f * px, col);
            for (int c = 1; c <= 2; c++)
            {
                Vector2 m = Vector2.Lerp(inner, outer, c / 3f);
                AvStrokes.Line(buf, m.x - halfH.x, m.y - halfH.y, m.x + halfH.x, m.y + halfH.y, 1.0f * px, col.WithAlpha(0.68f));
            }
        }
        Vector2 bxv = sxDir * 3.6f, byv = syDir * 4.2f;
        Vector2 b0 = p - bxv - byv, b1 = p + bxv - byv, b2 = p + bxv + byv, b3 = p - bxv + byv;
        buf.Add(b0.x, b0.y, b1.x, b1.y, b2.x, b2.y, b3.x, b3.y, Casing, Casing, Casing, Casing);
        AvStrokes.Line(buf, b0.x, b0.y, b1.x, b1.y, 1.7f * px, col);
        AvStrokes.Line(buf, b1.x, b1.y, b2.x, b2.y, 1.7f * px, col);
        AvStrokes.Line(buf, b2.x, b2.y, b3.x, b3.y, 1.7f * px, col);
        AvStrokes.Line(buf, b3.x, b3.y, b0.x, b0.y, 1.7f * px, col);
        Vector2 dishTip = p - syDir * 7.4f;
        AvStrokes.Line(buf, p.x - sxDir.x * 3.0f - syDir.x * 4.6f, p.y - sxDir.y * 3.0f - syDir.y * 4.6f, dishTip.x, dishTip.y, 1.4f * px, col);
        AvStrokes.Line(buf, p.x + sxDir.x * 3.0f - syDir.x * 4.6f, p.y + sxDir.y * 3.0f - syDir.y * 4.6f, dishTip.x, dishTip.y, 1.4f * px, col);
        AddCallout(cx + 18f * px, raised + 8f * px, px, side == WarState.LocalSide ? "RECON SAT" : "ENEMY SAT", col);
    }

    private static void DrawSwathCorridor(AvQuadBuffer buf, float ax, float az, float bx, float bz, float swathHalfM, bool overhead, Rgba col, bool projected, float factor, float px)
    {
        float dx = bx - ax, dz = bz - az, len = Mathf.Sqrt(dx * dx + dz * dz);
        if (len < 1f) return;
        float nx = -dz / len * swathHalfM, nz = dx / len * swathHalfM;
        const int segs = 6;
        bool allOk = true;
        for (int i = 0; i <= segs; i++)
        {
            float t = i / (float)segs;
            float wx = Mathf.Lerp(ax, bx, t), wz = Mathf.Lerp(az, bz, t);
            if (!Project(projected, factor, wx + nx, wz + nz, out SwathLX[i], out SwathLY[i]) ||
                !Project(projected, factor, wx - nx, wz - nz, out SwathRX[i], out SwathRY[i]))
            {
                allOk = false;
                break;
            }
        }
        // Calibrated for Linear-space blending over dark 2D ocean: subtle tinted swath when overhead, whisper-faint track when off-pass.
        float centerMaxA = overhead ? 0.020f : 0.006f;
        float edgeMaxA = overhead ? 0.003f : 0.001f;
        float borderMaxA = overhead ? 0.24f : 0.13f;
        if (allOk)
        {
            for (int i = 0; i < segs; i++)
            {
                float t0 = i / (float)segs, t1 = (i + 1) / (float)segs;
                float f0 = Mathf.Clamp01(Mathf.Min(t0, 1f - t0) / 0.18f);
                float f1 = Mathf.Clamp01(Mathf.Min(t1, 1f - t1) / 0.18f);
                float cx0 = (SwathLX[i] + SwathRX[i]) * 0.5f, cy0 = (SwathLY[i] + SwathRY[i]) * 0.5f;
                float cx1 = (SwathLX[i + 1] + SwathRX[i + 1]) * 0.5f, cy1 = (SwathLY[i + 1] + SwathRY[i + 1]) * 0.5f;
                Rgba cc0 = col.WithAlpha(centerMaxA * f0), cc1 = col.WithAlpha(centerMaxA * f1);
                Rgba ec0 = col.WithAlpha(edgeMaxA * f0), ec1 = col.WithAlpha(edgeMaxA * f1);
                buf.Add(SwathLX[i], SwathLY[i], SwathLX[i + 1], SwathLY[i + 1], cx1, cy1, cx0, cy0, ec0, ec1, cc1, cc0);
                buf.Add(cx0, cy0, cx1, cy1, SwathRX[i + 1], SwathRY[i + 1], SwathRX[i], SwathRY[i], cc0, cc1, ec1, ec0);
                float ba = borderMaxA * Mathf.Max(f0, f1);
                if (ba > 0.04f)
                {
                    AvStrokes.DashedLine(buf, SwathLX[i], SwathLY[i], SwathLX[i + 1], SwathLY[i + 1], 6f * px, 5f * px, 1.0f * px, col.WithAlpha(ba));
                    AvStrokes.DashedLine(buf, SwathRX[i], SwathRY[i], SwathRX[i + 1], SwathRY[i + 1], 6f * px, 5f * px, 1.0f * px, col.WithAlpha(ba));
                }
            }
        }
        if (Project(projected, factor, ax, az, out float x0, out float y0) && Project(projected, factor, bx, bz, out float x1, out float y1))
        {
            AvStrokes.DashedLine(buf, x0, y0, x1, y1, 7f * px, 5f * px, 1.3f * px, col.WithAlpha(overhead ? 0.52f : 0.30f));
            float dirDeg = Mathf.Atan2(y1 - y0, x1 - x0) * Mathf.Rad2Deg;
            for (int k = 1; k <= 3; k++)
            {
                float t = k * 0.25f;
                AvStrokes.Chevron(buf, Mathf.Lerp(x0, x1, t), Mathf.Lerp(y0, y1, t), 6.0f * px, dirDeg, 1.6f * px, col.WithAlpha(overhead ? 0.72f : 0.42f));
            }
            // 30s pass-time tick marks along track (transit is ~39.6s)
            Vector2 trackDir = new Vector2(x1 - x0, y1 - y0).normalized;
            Vector2 tickN = new Vector2(-trackDir.y, trackDir.x);
            float[] stations = { 10f / 39.6f, 20f / 39.6f, 30f / 39.6f };
            for (int i = 0; i < stations.Length; i++)
            {
                float st = stations[i];
                float stx = Mathf.Lerp(x0, x1, st), sty = Mathf.Lerp(y0, y1, st);
                float tickLen = i == 2 ? 6.0f * px : 3.8f * px;
                AvStrokes.Line(buf, stx - tickN.x * tickLen, sty - tickN.y * tickLen, stx + tickN.x * tickLen, sty + tickN.y * tickLen,
                    (i == 2 ? 1.6f : 1.1f) * px, col.WithAlpha((i == 2 ? 0.72f : 0.48f) * (overhead ? 1f : 0.6f)));
            }
        }
    }

    private static void Launch(AvQuadBuffer buf, float x, float y, float px, float progress)
    {
        float head = y + (14f + 88f * progress) * px;
        AvStrokes.Line(buf, x, y, x, head, 2.0f * px, Mission);
        AvStrokes.Chevron(buf, x, head, 7.5f * px, 90f, 2.5f * px, Aim);
    }

    private static void DrawAsset(AvQuadBuffer buf, WarOpsSiteKind kind, float cx, float cy, float px, Rgba col)
    {
        float w = 1.7f * px, cw = w + 1.5f * px;
        switch (kind)
        {
            case WarOpsSiteKind.EwTruck:
            case WarOpsSiteKind.DataCenter:
                AvStrokes.Diamond(buf, cx, cy, 6.4f * px, cw, Casing);
                AvStrokes.Diamond(buf, cx, cy, 6.4f * px, w, col);
                AvStrokes.Arc(buf, cx, cy, 9.5f * px, 35f, 145f, 4, 1.4f * px, col);
                break;
            case WarOpsSiteKind.Artillery:
            case WarOpsSiteKind.LaunchPad:
                AvStrokes.Chevron(buf, cx, cy, 7.2f * px, 90f, cw, Casing);
                AvStrokes.Chevron(buf, cx, cy, 7.2f * px, 90f, w, col);
                AvStrokes.Line(buf, cx - 4.2f * px, cy - 3.6f * px, cx + 4.2f * px, cy - 3.6f * px, w, col);
                break;
            default:
                Box(buf, cx, cy, 5.4f * px, cw, Casing);
                Box(buf, cx, cy, 5.4f * px, w, col);
                break;
        }
    }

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
        float r = WorldRadiusPx(x, z, radiusM, projected, factor);
        if (r > 1f && Project(projected, factor, x, z, out float cx, out float cy))
            AvStrokes.DashedRing(buf, cx, cy, r, dashes, 0.55f, width, col);
    }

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

    private static string Clock(float s)
    {
        int t = Mathf.CeilToInt(Mathf.Max(0f, s));
        return (t / 60).ToString(CultureInfo.InvariantCulture) + ":" + (t % 60).ToString("00", CultureInfo.InvariantCulture);
    }

    private static bool Project(bool projected, float factor, float wx, float wz, out float lx, out float ly)
    {
        if (projected) return CommandOverlayState.MapProjection.TryProject(wx, wz, out lx, out ly);
        lx = wx * factor;
        ly = wz * factor;
        return true;
    }

    // ---- Pooled Callouts ----

    private void BeginCallouts()
    {
        activeCallouts = 0;
        if (calloutRoot != null) AvBind.Active(calloutRoot, true);
    }

    private void EndCallouts()
    {
        for (int i = activeCallouts; i < MaxCallouts; i++)
        {
            CalloutBadge b = callouts[i];
            if (b != null && b.Active)
            {
                b.Active = false;
                AvBind.Active(b.Root, false);
            }
        }
    }

    private void HideCallouts()
    {
        activeCallouts = 0;
        if (calloutRoot != null) AvBind.Active(calloutRoot, false);
    }

    private void AddCallout(float lx, float ly, float px, string text, Rgba accent)
    {
        if (calloutRoot == null || activeCallouts >= MaxCallouts || string.IsNullOrEmpty(text)) return;
        CalloutBadge b = callouts[activeCallouts++];
        if (b == null) return;
        if (!b.Active)
        {
            b.Active = true;
            AvBind.Active(b.Root, true);
        }
        AvText.Set(b.Label, text);
        float w = Mathf.Clamp(AvText.Width(b.Label) + 14f, 48f, 220f);
        float h = 18f;
        b.Root.localScale = new Vector3(px, px, 1f);
        b.Root.anchoredPosition = new Vector2(lx, ly);
        b.Root.sizeDelta = new Vector2(w, h);
        Color32 col32 = new Color32((byte)(accent.R * 255f), (byte)(accent.G * 255f), (byte)(accent.B * 255f), 255);
        b.Frame.Paint(AvInk.Ground.WithAlpha(0.92f), col32);
        b.Frame.SetLeftBar(2f, col32);
        b.Label.color = AvInk.Ink;
    }

    private bool EnsureLayer(DynamicMap map)
    {
        var rootGo = new GameObject("Boscali OPS Map Layer", typeof(RectTransform));
        mapRoot = (RectTransform)rootGo.transform;
        Attach(map.mapImage.transform);
        CanvasGroup group = rootGo.AddComponent<CanvasGroup>();
        group.blocksRaycasts = false;
        group.interactable = false;
        host = MapOverlayHost.Create(mapRoot, "OpsCanvas", interactive: false, vectorCapacity: 4096);
        if (host == null) return false;

        calloutRoot = AvLay.Child(mapRoot, "OpsCallouts");
        AvLay.Fill(calloutRoot);
        for (int i = 0; i < MaxCallouts; i++)
        {
            RectTransform rt = AvLay.Child(calloutRoot, "OpsCallout" + i.ToString(CultureInfo.InvariantCulture));
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0f, 0.5f);
            AvFrame frame = AvFrame.Add(rt, "Frame", default);
            frame.TacticalCut = 0f;
            frame.Radius = 0f;
            frame.Stroke = 1f;
            AvLay.Fill(frame.rectTransform);
            TMP_Text label = AvText.Make(rt, "Label", AvTextRole.DataSmall, string.Empty, TextAlignmentOptions.MidlineLeft, false);
            label.raycastTarget = false;
            AvText.Fit(label, false);
            RectTransform lr = label.rectTransform;
            lr.anchorMin = Vector2.zero;
            lr.anchorMax = Vector2.one;
            lr.offsetMin = new Vector2(7f, 0f);
            lr.offsetMax = new Vector2(-5f, 0f);
            AvBind.Active(rt, false);
            callouts[i] = new CalloutBadge { Root = rt, Frame = frame, Label = label };
        }
        return true;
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
