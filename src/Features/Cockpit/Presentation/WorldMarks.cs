using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Ai.Flight.Ground;
using BoscaliSummer.Core.Ai.Flight.Guidance;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Cockpit.Domain;
using BoscaliSummer.Features.Cockpit.Runtime;
using NuclearOption.PhysicalHUD;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Presentation;

/// <summary>
/// Marks that stand on things in the world: where to fly, the runway, own shots, inbound missiles, new locks. They add to the game's own
/// marks and leave out what those already show. What lies outside the view is an arrow on an ellipse round the middle.
/// </summary>
internal sealed class WorldMarks
{
    private const int SpinMax = 6, InboundMax = 8, OwnMax = 4, MaxOpsSteerpoints = 3, MaxLosSlots = 12;
    private const float MarkR = 9f, BoxHalf = 14f, RunwayPickIntervalS = 1f;

    private struct OpsSteerpoint
    {
        public int Id;
        public string Tag;
        public float X, Y, Z;
    }

    private struct LosEntry
    {
        public int Id;
        public Vector3 WorldPos;
        public float NextCheckAt;
        public bool Occluded;
        public bool UsedThisFrame;
    }

    private GlassPen pen;
    private HudView view;
    private readonly char[] buf = new char[48];

    private bool on, showMissiles, showBeacons, showFx;
    private BoardDeclutter level = BoardDeclutter.Full;
    private Aircraft aircraft;
    private AvUnits units = AvUnits.Metric;

    private Airbase home;
    private bool objectiveOn;
    private float objectiveX, objectiveZ, objectiveY;
    private string objectiveTag = "OBJ";
    private bool haveObjectiveGround;

    private NavPoint waypoint;
    private int waypointLeg, waypointSeconds;
    private float waypointRange;
    private int waypointSide, objectiveSide, homeSide, markpointSide;

    private readonly OpsSteerpoint[] opsPoints = new OpsSteerpoint[MaxOpsSteerpoints];
    private readonly int[] opsSides = new int[MaxOpsSteerpoints];
    private int opsCount;

    private readonly LosEntry[] losSlots = new LosEntry[MaxLosSlots];
    private int losCount, losCursor;

    private Airbase.Runway rwyCached;
    private bool rwyReverse, hasRunwayPick, rwyAutoland;
    private float nextRunwayPick, rwySlopeDeg = ArHmdDomain.DefaultGlideslopeDeg;
    private Airbase.Runway.RunwayUsage rwyUsage;

    private readonly List<Unit> lastTargets = new List<Unit>(16);
    private readonly Unit[] spinUnits = new Unit[SpinMax];
    private readonly float[] spinAt = new float[SpinMax];

    private readonly Missile[] inbound = new Missile[InboundMax];
    private readonly int[] inboundNumbers = new int[InboundMax];

    // Labels step down out of the blocks at the top centre: the alert plate, the ace card, the game's rank popup.
    private readonly ZoneRect[] keepOut = new ZoneRect[3];
    private int keepCount;

    // ---- reading, ten times a second ----

    public void Read(bool show, in BoardOptions options, Aircraft own, BoardFrame frame, Airbase field, float now)
    {
        on = show && own != null;
        aircraft = on ? own : null;
        if (!on) return;
        units = frame.Units;
        showMissiles = options.ArMissiles;
        showBeacons = options.ArBeacons;
        showFx = options.HudFx;
        level = options.Declutter;
        ReadBeacons(own, frame, field);
        ReadRunway(own, now);
        ReadLocks(now);
    }

    private static float Ground(float x, float z)
    {
        Vector3 top = new GlobalPosition(x, 12000f, z).ToLocalPosition();
        float sea = Datum.LocalSeaY;
        float y = Physics.Raycast(top, Vector3.down, out RaycastHit hit, 14000f, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore) && hit.point.y > sea ? hit.point.y : sea;
        return y - top.y + 12000f;
    }

    private void ReadBeacons(Aircraft own, BoardFrame frame, Airbase field)
    {
        home = null;
        objectiveOn = false;
        waypointLeg = 0;
        opsCount = 0;
        if (!showBeacons) return;

        if (ModuleServices.TryGet(out PlayerAutopilot ap) && ap != null && ap.TryWaypoint(own, out waypoint))
        {
            Vector3 origin = own.transform.position.ToGlobalPosition().AsVector3();
            float dx = waypoint.X - origin.x, dz = waypoint.Z - origin.z;
            waypointRange = Mathf.Sqrt(dx * dx + dz * dz);
            if (waypointRange > 1f && float.IsFinite(waypointRange))
            {
                waypointLeg = ap.Nav.Index + 1;
                if (!float.IsFinite(waypoint.Altitude)) waypoint.Altitude = origin.y;
                Vector3 v = own.rb != null ? own.rb.linearVelocity : Vector3.zero;
                waypointSeconds = WaypointCue.Seconds(waypointRange, (dx * v.x + dz * v.z) / waypointRange);
            }
        }

        DamageState d = frame.Damage;
        if (field != null && field.center != null && ArRules.HomeWanted(frame.Fuel.Joker, frame.Fuel.Bingo, frame.Arms == ArmsState.Empty, d.Flags, d.EnginesOut, d.DetachedRatio))
            home = field;

        ReadWarObjective(own);
        ReadOpsSteerpoints(own);
    }

    private void ReadWarObjective(Aircraft own)
    {
        float candX = 0f, candZ = 0f;
        bool hasCand = false;
        string tag = "OBJ";

        if (WarState.Available)
        {
            byte side = WarState.LocalSide;
            IReadOnlyList<WarContractView> contracts = WarState.Contracts;
            for (int i = 0; contracts != null && i < contracts.Count; i++)
            {
                WarContractView c = contracts[i];
                if (c.Status != WarContractStatus.Active) continue;
                if (side != 0 && c.Side != side) continue;
                float cx = c.X, cz = c.Z;
                if (cx == 0f && cz == 0f && c.TargetZoneId > 0 && WarState.TryGetZone(c.TargetZoneId, out WarZoneView z))
                {
                    cx = z.X;
                    cz = z.Z;
                }
                candX = cx;
                candZ = cz;
                tag = "OBJ";
                hasCand = true;
                break;
            }

            if (!hasCand)
            {
                WarSnapshotView snap = WarState.Snapshot;
                for (int i = 0; snap.Offensives != null && i < snap.Offensives.Count; i++)
                {
                    WarOffensiveView off = snap.Offensives[i];
                    if (side != 0 && off.Side != side) continue;
                    if (off.Phase != WarOffensivePhase.Attack && off.Phase != WarOffensivePhase.BuildUp) continue;
                    if (off.PathZoneIds != null && off.PathZoneIds.Length > 0 &&
                        WarState.TryGetZone(off.PathZoneIds[off.PathZoneIds.Length - 1], out WarZoneView z))
                    {
                        candX = z.X;
                        candZ = z.Z;
                        tag = "FRONT";
                        hasCand = true;
                        break;
                    }
                }
            }

            if (!hasCand)
            {
                WarSnapshotView snap = WarState.Snapshot;
                for (int i = 0; snap.Fronts != null && i < snap.Fronts.Count; i++)
                {
                    WarFrontView f = snap.Fronts[i];
                    if (side != 0 && f.Side != side) continue;
                    if (f.Directive.ObjectiveId > 0 && WarState.TryGetZone(f.Directive.ObjectiveId, out WarZoneView z))
                    {
                        candX = z.X;
                        candZ = z.Z;
                        tag = "FRONT";
                        hasCand = true;
                        break;
                    }
                }
            }
        }

        if (!hasCand && ScopeBus.TryRead(out ObjectiveScope o) && o.Id != 0 && o.HasMarker)
        {
            candX = o.X;
            candZ = o.Z;
            tag = "OBJ";
            hasCand = true;
        }

        if (!hasCand) return;
        Vector3 at = own.transform.position.ToGlobalPosition().AsVector3();
        float dx = candX - at.x, dz = candZ - at.z;
        if (dx * dx + dz * dz <= ArRules.ObjectiveMinM * ArRules.ObjectiveMinM) return;
        if (GameOverlays.MarksObjective(candX, candZ)) return;

        objectiveOn = true;
        objectiveTag = tag;
        if (!haveObjectiveGround || !ArHmdDomain.IsWithinDedupDistance(candX, candZ, objectiveX, objectiveZ, 15f))
        {
            objectiveY = Ground(candX, candZ);
            haveObjectiveGround = true;
        }
        objectiveX = candX;
        objectiveZ = candZ;
    }

    private void ReadOpsSteerpoints(Aircraft own)
    {
        if (!WarState.Available) return;
        byte side = WarState.LocalSide;
        if (side == 0) return;

        Vector3 ownG = own.transform.position.ToGlobalPosition().AsVector3();
        // The pilot's own missions first: the unit one works on, else its aim point.
        IReadOnlyList<WarOpsSiteView> sites = WarState.OpsSites;
        for (int i = 0; i < sites.Count && opsCount < MaxOpsSteerpoints; i++)
        {
            WarOpsSiteView s = sites[i];
            if (s.ActiveUntil <= WarState.GameTime || !WarState.OwnOpsSite(s.Id) ||
                s.Family == WarOpsFamily.Space && s.ActiveAction != WarOpsActionId.TungstenRod) continue;
            float x = s.TargetX, z = s.TargetZ, y = float.NaN;
            if (s.TargetUnit != 0 && own.NetworkHQ != null && UnitRegistry.TryGetUnit(new PersistentID { Id = s.TargetUnit }, out Unit marked) &&
                own.NetworkHQ.TryGetKnownPosition(marked, out GlobalPosition known)) { x = known.x; y = known.y; z = known.z; }
            if (!NearOpsPoint(x, z)) AddOpsPoint(3000 + s.Id, s.ActiveActionLabel, x, z, y);
        }

        IReadOnlyList<WarOpsBaseView> bases = WarState.OpsBases;
        for (int pass = 0; pass < 2 && opsCount < MaxOpsSteerpoints; pass++)
        {
            bool wantOwn = pass == 0;
            for (int i = 0; bases != null && i < bases.Count && opsCount < MaxOpsSteerpoints; i++)
            {
                WarOpsBaseView b = bases[i];
                if (b.Side != side || b.Phase == WarOpsBasePhase.Wrecked) continue;
                if (b.Own != wantOwn) continue;
                AddOpsPoint(100 + b.Id, "FOB", b.X, b.Z);
            }
        }

        int bestSiteIdx = -1;
        float bestDistSq = float.MaxValue;
        for (int i = 0; sites != null && i < sites.Count; i++)
        {
            WarOpsSiteView s = sites[i];
            if (!s.Alive || s.Side != side || s.Kind != WarOpsSiteKind.SofCamp || NearOpsPoint(s.X, s.Z)) continue;
            float dx = s.X - ownG.x, dz = s.Z - ownG.z;
            float d2 = dx * dx + dz * dz;
            if (d2 < bestDistSq)
            {
                bestDistSq = d2;
                bestSiteIdx = i;
            }
        }
        if (bestSiteIdx >= 0 && opsCount < MaxOpsSteerpoints)
        {
            WarOpsSiteView sof = sites[bestSiteIdx];
            AddOpsPoint(2000 + sof.Id, "SOF", sof.X, sof.Z);
        }
    }

    private bool NearOpsPoint(float x, float z)
    {
        for (int k = 0; k < opsCount; k++)
            if (ArHmdDomain.IsWithinDedupDistance(x, z, opsPoints[k].X, opsPoints[k].Z)) return true;
        return false;
    }

    private void AddOpsPoint(int id, string tag, float x, float z, float y = float.NaN)
    {
        for (int i = 0; i < opsPoints.Length && float.IsNaN(y); i++)
        {
            if (opsPoints[i].Id == id && ArHmdDomain.IsWithinDedupDistance(x, z, opsPoints[i].X, opsPoints[i].Z, 15f))
            {
                y = opsPoints[i].Y;
                break;
            }
        }
        if (float.IsNaN(y)) y = Ground(x, z);
        opsPoints[opsCount++] = new OpsSteerpoint { Id = id, Tag = tag, X = x, Y = y, Z = z };
    }

    private void ReadRunway(Aircraft own, float now)
    {
        bool gearDown = own.gearState == LandingGear.GearState.LockedExtended || own.gearDeployed;
        LandingSnapshot snap = default;
        rwyAutoland = ModuleServices.TryGet(out AutopilotLandController land) && land != null && land.TryHudLanding(out snap);
        if (!gearDown && !rwyAutoland)
        {
            hasRunwayPick = false;
            return;
        }

        if (rwyAutoland)
        {
            if (!snap.Pad && snap.Usage.Runway != null)
            {
                rwyUsage = snap.Usage;
                rwyCached = snap.Usage.Runway;
                hasRunwayPick = true;
            }
            else
            {
                hasRunwayPick = false;
            }
        }
        else if (now >= nextRunwayPick || rwyCached == null)
        {
            nextRunwayPick = now + RunwayPickIntervalS;
            Airbase.Runway before = rwyCached;
            hasRunwayPick = false;
            rwyCached = null;
            if (own.NetworkHQ != null)
            {
                var query = new RunwayQuery { RunwayType = RunwayQueryType.Landing, MinSize = 0f, LandingSpeed = 0f, TailHook = false };
                Airbase f = own.NetworkHQ.GetNearestAirbase(own.transform.position, query);
                Airbase.Runway r = f != null ? f.GetLandingRunway() : null;
                if (r != null && r.Start != null && r.End != null)
                {
                    Vector3 p = own.transform.position;
                    float toStart = (r.Start.position - p).sqrMagnitude, toEnd = (r.End.position - p).sqrMagnitude;
                    bool toEndNearer = toEnd < toStart;
                    bool keep = ReferenceEquals(before, r);
                    rwyReverse = keep ? (rwyReverse ? toStart >= toEnd * 0.64f : toEnd < toStart * 0.64f) : toEndNearer;
                    rwyCached = r;
                    rwyUsage = new Airbase.Runway.RunwayUsage(r, rwyReverse);
                    hasRunwayPick = true;
                }
            }
        }

        if (ScopeBus.TryRead(out ApproachScope app) && app.SlopeDeg > 0f)
            rwySlopeDeg = app.SlopeDeg;
        else if (rwyAutoland)
            rwySlopeDeg = IlsGuidance.AutolandSlopeDegrees;
        else if (Plugin.Settings != null && Plugin.Settings.TryGet<float>("Autopilot", "GlideslopeDegrees", out var gsEntry))
            rwySlopeDeg = ArHmdDomain.ClampGlideslopeDeg(gsEntry.Value);
        else
            rwySlopeDeg = ArHmdDomain.DefaultGlideslopeDeg;
    }

    private void ReadLocks(float now)
    {
        CombatHUD hud = SceneSingleton<CombatHUD>.i;
        List<Unit> targets = hud != null ? hud.GetTargetList() : null;
        if (targets == null) { lastTargets.Clear(); return; }
        if (showFx)
            for (int i = 0; i < targets.Count; i++)
            {
                Unit u = targets[i];
                if (u == null || lastTargets.Contains(u)) continue;
                int slot = 0;
                for (int s = 1; s < SpinMax; s++) if (spinAt[s] < spinAt[slot]) slot = s;
                spinUnits[slot] = u;
                spinAt[slot] = now;
            }
        lastTargets.Clear();
        lastTargets.AddRange(targets);
    }

    // ---- drawing, every frame ----

    public void Paint(in HudView frameView, in ZoneRect lane, MissileTracker tracker, ThreatWatch threats, float now)
    {
        bool show = on && aircraft != null && !aircraft.disabled && frameView.Valid && GlassPen.Ready(ref pen, HudLayer.Under, "World");
        if (pen != null && pen.Alive) pen.Show(show ? 1f : 0f);
        if (!show) return;
        view = frameView;
        keepCount = 0;
        KeepOut(lane);
        KeepOut(TopCentre.Card);
        KeepOut(GameOverlays.RankBox(view));
        for (int i = 0; i < losCount; i++) losSlots[i].UsedThisFrame = false;

        HmdDeclutterMask mask = HmdDeclutterMask.For(level);
        pen.Begin();
        if (showBeacons)
        {
            Beacons(mask);
            if (mask.ShowRunwayAr) Runway();
        }
        if (showMissiles && mask.ShowShots) OwnShots(tracker);
        if (showMissiles && mask.ShowThreats) Inbound(threats);
        if (showFx) Spins(now);
        pen.End();
        StepLosChecks(view.Eye, now);
    }

    private void Beacons(in HmdDeclutterMask mask)
    {
        if (mask.ShowNav && waypointLeg != 0)
            Mark(1, new GlobalPosition(waypoint.X, waypoint.Altitude, waypoint.Z).ToLocalPosition(), buf.AsSpan(0, WaypointCue.Format(buf, waypointLeg, waypointRange, units, waypointSeconds)), ref waypointSide);
        if (mask.ShowWarOps)
        {
            if (objectiveOn) Steerpoint(3, new GlobalPosition(objectiveX, objectiveY, objectiveZ).ToLocalPosition(), objectiveTag, ref objectiveSide);
            for (int i = 0; i < opsCount; i++)
                Steerpoint(10 + i, new GlobalPosition(opsPoints[i].X, opsPoints[i].Y, opsPoints[i].Z).ToLocalPosition(), opsPoints[i].Tag, ref opsSides[i]);
        }
        if (mask.ShowMarkpoint && CockpitState.Markpoint.Active)
            Steerpoint(4, CockpitState.Markpoint.GlobalPos.ToLocalPosition(), string.IsNullOrEmpty(CockpitState.Markpoint.Label) ? "MK1" : CockpitState.Markpoint.Label, ref markpointSide, cross: true);
        // The game already writes the name of the nearest base on it; the diamond then only says that this is the way home.
        if (mask.ShowNav && home != null && home.center != null)
        {
            if (GameOverlays.Names(home)) Mark(2, home.center.position, default, ref homeSide);
            else Steerpoint(2, home.center.position, "HOME", ref homeSide);
        }
    }

    private void Steerpoint(int id, Vector3 at, string tag, ref int side, bool cross = false) =>
        Mark(id, at, buf.AsSpan(0, WaypointCue.FormatSteerpoint(buf, tag, Vector3.Distance(aircraft.transform.position, at), units)), ref side, cross);

    private void Mark(int id, Vector3 at, ReadOnlySpan<char> label, ref int side, bool cross = false)
    {
        bool hidden = TrackLos(id, at);
        Vector3 local = view.Cam.transform.InverseTransformPoint(at);
        bool projected = view.Project(at, out Vector2 c) && local.z > 0f;
        EllipseClampResult place = ArHmdDomain.ClampToEllipse(local.x, local.y, local.z, projected, c.x, c.y, view.CanvasSize.x, view.CanvasSize.y, side);
        side = place.Side;
        float alpha = Fade(Vector3.Distance(view.Eye, at)) * (hidden ? ArHmdDomain.OccludedAlpha : place.OnScreen ? Mathf.Max(0.65f, HudFraming.NavigationOpacity(place.X, place.Y)) : 0.9f);
        float x = place.X, y = -place.Y, k = pen.K, w = pen.Width(label.Length, GlassType.Label), edge = view.CanvasSize.x * 0.5f - HudZones.Edge - w * 0.5f;
        if (place.OnScreen)
        {
            if (hidden)
            {
                pen.Dashes(x + MarkR, y, x, y - MarkR, 3.5f, 3f, ScopeTone.Ink, alpha);
                pen.Dashes(x, y - MarkR, x - MarkR, y, 3.5f, 3f, ScopeTone.Ink, alpha);
                pen.Dashes(x - MarkR, y, x, y + MarkR, 3.5f, 3f, ScopeTone.Ink, alpha);
                pen.Dashes(x, y + MarkR, x + MarkR, y, 3.5f, 3f, ScopeTone.Ink, alpha);
            }
            else pen.Diamond(x, y, MarkR, ScopeTone.Ink, alpha);
            if (cross)
            {
                pen.Line(x - 3f, y, x + 3f, y, ScopeTone.Ink, alpha, GlassType.Thin);
                pen.Line(x, y - 3f, x, y + 3f, ScopeTone.Ink, alpha, GlassType.Thin);
            }
            Label(label, Mathf.Clamp(x, -edge, edge), y < -484f ? y + 26f * k : y - 24f * k, w, alpha);
            return;
        }
        // The arrow stands on the ellipse; its words always lie on the side of the middle.
        float deg = Mathf.Atan2(place.X, place.Y) * Mathf.Rad2Deg;
        GlassPen.Polar(deg, 1f, out float dx, out float dy);
        pen.Arrow(x, y, deg, 11f, ScopeTone.Ink, alpha);
        Label(label, x - dx * (18f + w * 0.5f), y - dy * 24f * k, w, alpha);
    }

    private void Label(ReadOnlySpan<char> text, float x, float y, float w, float alpha, ScopeTone tone = ScopeTone.Ink)
    {
        if (!text.IsEmpty) pen.Text(text, x, Clear(x, y, w), GlassType.Label, tone, GlassAlign.Center, alpha);
    }

    private void KeepOut(in ZoneRect block)
    {
        if (block.W > 0f) keepOut[keepCount++] = block;
    }

    // Below every block the label would touch. A label only ever moves down, so one pass more than there are blocks settles it.
    private float Clear(float x, float y, float w)
    {
        float h = GlassType.Label * pen.K * 1.3f;
        for (int pass = 0; pass <= keepCount; pass++)
        {
            bool moved = false;
            for (int i = 0; i < keepCount; i++)
            {
                if (!new ZoneRect(x - w * 0.5f, y - h * 0.5f, w, h).Overlaps(keepOut[i])) continue;
                y = keepOut[i].Bottom + h * 0.5f + 4f;
                moved = true;
            }
            if (!moved) break;
        }
        return y;
    }

    private void Runway()
    {
        if (!hasRunwayPick || rwyUsage.Runway == null) return;
        Transform start = rwyUsage.GetStart(), end = rwyUsage.GetEnd();
        if (start == null || end == null) return;
        Vector3 along = rwyUsage.GetDirection(), ahead = aircraft.transform.forward, own = aircraft.transform.position;
        along.y = ahead.y = 0f;
        if (along.sqrMagnitude < 1e-4f || ahead.sqrMagnitude < 1e-4f) return;
        along.Normalize();
        ahead.Normalize();
        if (Vector3.Dot(end.position - own, along) <= 0f) return;
        bool gearDown = aircraft.gearState == LandingGear.GearState.LockedExtended || aircraft.gearDeployed;
        if (!ArHmdDomain.IsRunwayArActive(gearDown, rwyAutoland, Vector3.Distance(own, start.position), Vector3.Dot(ahead, along))) return;

        // Once the tower has cleared the landing, the game draws the border itself.
        if (!GameOverlays.DrawsRunway)
        {
            Vector3 right = Vector3.Cross(Vector3.up, along).normalized * Mathf.Max(8f, rwyUsage.Runway.GetWidth() * 0.5f);
            Vector3 s0 = start.position - right, s1 = start.position + right, e1 = end.position + right, e0 = end.position - right;
            Seg(s0, s1, 1f);
            Seg(s1, e1, 0.75f);
            Seg(e1, e0, 0.75f);
            Seg(e0, s0, 0.75f);
        }
        Vector3 touch = rwyUsage.GetTouchdownPoint().ToLocalPosition();
        if (Project(touch, out float tx, out float ty))
        {
            pen.Line(tx - 16f, ty, tx - 6f, ty);
            pen.Line(tx + 6f, ty, tx + 16f, ty);
        }

        // The bracket hangs in the sky at the chosen slope: put the runway in it. The diamond shows which way the slope lies.
        float slope = ArHmdDomain.ClampGlideslopeDeg(rwySlopeDeg) * Mathf.Deg2Rad;
        if (!Project(view.Eye + (along * Mathf.Cos(slope) - Vector3.up * Mathf.Sin(slope)) * 4000f, out float gx, out float gy)) return;
        const float half = 22f, arm = 8f, gap = 8f;
        for (int s = -1; s <= 1; s += 2)
        {
            pen.Line(gx + s * half, gy, gx + s * gap, gy, ScopeTone.Hi, 0.9f);
            pen.Line(gx + s * half, gy - arm, gx + s * half, gy + arm, ScopeTone.Hi, 0.9f);
        }
        float away = Mathf.Max(0f, Vector3.Dot(touch - own, along)), height = own.y - touch.y - (aircraft.definition != null ? aircraft.definition.spawnOffset.y : 0f);
        pen.Diamond(gx, gy + Mathf.Clamp(ArHmdDomain.GlideslopeErrorDeg(height, away, rwySlopeDeg) * 6f, -24f, 24f), 5f, ScopeTone.Hi, 0.9f);
    }

    private void OwnShots(MissileTracker tracker)
    {
        IReadOnlyList<Missile> own = tracker.Missiles;
        int shown = 0;
        for (int i = 0; i < own.Count && shown < OwnMax; i++)
        {
            Missile m = own[i];
            if (m == null || m.disabled) continue;
            shown++;
            Vector3 pos = m.transform.position, velocity = m.rb != null ? m.rb.linearVelocity : Vector3.zero;
            if (Project(pos, out float x, out float y) && Project(pos + velocity * 0.2f, out float ax, out float ay))
                pen.Arrow(x, y, Mathf.Atan2(ax - x, y - ay) * Mathf.Rad2Deg, 10f);
            Unit target = m.target;
            if (target == null || target.disabled) continue;
            bool first = true;
            for (int j = 0; j < i; j++) if (own[j] != null && own[j].target == target) first = false;
            if (!first || !Anchor(target, out float tx, out float ty, out float half, out Vector3 to)) continue;
            float range = Vector3.Distance(pos, to), closure = range > 1f ? Vector3.Dot(velocity - (target.rb != null ? target.rb.linearVelocity : Vector3.zero), (to - pos) / range) : 0f;
            if (closure <= 5f) continue;
            int n = WaypointCue.FormatTti(buf, Mathf.Clamp(Mathf.CeilToInt(range / closure), 0, 99));
            Label(buf.AsSpan(0, n), tx, ty + half + 18f * pen.K, pen.Width(n, GlassType.Label), Ramp(target, to));
        }
    }

    // Outside the ring of the alert arrows, the arrow is a missile's one mark.
    private void Inbound(ThreatWatch threats)
    {
        int n = threats.LiveMissiles(inbound, inboundNumbers);
        for (int i = 0; i < n; i++)
            if (inbound[i] != null && Project(inbound[i].transform.position, out float x, out float y) && x * x + y * y <= AlertLine.RingR * AlertLine.RingR)
                pen.Diamond(x, y, 12f, ScopeTone.Red, 1f, GlassType.Bold);
        Array.Clear(inbound, 0, inbound.Length);
    }

    // Two arcs close round a target that was just locked.
    private void Spins(float now)
    {
        for (int s = 0; s < SpinMax; s++)
        {
            Unit u = spinUnits[s];
            if (u == null) continue;
            if (u.disabled || !ArRules.Spin(now - spinAt[s], AvMotion.ReducedMotion, out float close, out float angle, out float alpha)) { spinUnits[s] = null; continue; }
            if (!Anchor(u, out float x, out float y, out float half, out Vector3 at)) continue;
            float r = ArRules.SpinRadius(close, half);
            alpha *= Ramp(u, at);
            pen.Arc(x, y, r, 45f - angle, 135f - angle, ScopeTone.Hi, alpha);
            pen.Arc(x, y, r, 225f - angle, 315f - angle, ScopeTone.Hi, alpha);
        }
    }

    private bool Project(Vector3 world, out float x, out float y)
    {
        bool ahead = view.Project(world, out Vector2 c);
        x = c.x;
        y = -c.y;
        return ahead && Mathf.Abs(x) < view.CanvasSize.x * 0.75f && Mathf.Abs(y) < view.CanvasSize.y * 0.75f;
    }

    private void Seg(Vector3 a, Vector3 b, float alpha)
    {
        if (view.Clip(a, b, out Vector2 p, out Vector2 q)) pen.Line(p.x, -p.y, q.x, -q.y, ScopeTone.Ink, alpha);
    }

    // Where the game marks a unit, which for an old track is not where the unit is.
    private bool Anchor(Unit u, out float x, out float y, out float half, out Vector3 world)
    {
        half = BoxHalf;
        world = u.transform.position;
        if (PhysicalHUDMarkerManager.i != null && PhysicalHUDMarkerManager.i.TryGetMarker(u, out PhysicalHUDMarkerManager.MarkerData m))
        {
            world = m.worldPos;
            half = Mathf.Clamp(m.pixelSize.x * 0.5f / view.Scale, 6f, 100f);
        }
        else if (aircraft.NetworkHQ != null && aircraft.NetworkHQ.TryGetKnownPosition(u, out GlobalPosition known)) world = known.ToLocalPosition();
        return Project(world, out x, out y);
    }

    private static float Fade(float metres) => HudInk.Range(new Rgba(1f, 1f, 1f), metres).A;
    private float Ramp(Unit target, Vector3 at) => lastTargets.Contains(target) ? 1f : Fade(Vector3.Distance(view.Eye, at));

    // ---- line of sight, two casts a frame ----

    private bool TrackLos(int id, Vector3 worldPos)
    {
        for (int i = 0; i < losCount; i++)
        {
            if (losSlots[i].Id == id)
            {
                losSlots[i].WorldPos = worldPos;
                losSlots[i].UsedThisFrame = true;
                return losSlots[i].Occluded;
            }
        }
        if (losCount < MaxLosSlots)
        {
            losSlots[losCount++] = new LosEntry
            {
                Id = id,
                WorldPos = worldPos,
                NextCheckAt = 0f,
                Occluded = false,
                UsedThisFrame = true,
            };
        }
        return false;
    }

    private void StepLosChecks(Vector3 eye, float now)
    {
        if (losCount <= 0) return;
        int checkedCount = 0;
        for (int step = 0; step < losCount && checkedCount < ArHmdDomain.MaxLosRaycastsPerFrame; step++)
        {
            int idx = (losCursor + step) % losCount;
            ref LosEntry slot = ref losSlots[idx];
            if (!slot.UsedThisFrame || now < slot.NextCheckAt) continue;

            slot.NextCheckAt = now + ArHmdDomain.LosCheckIntervalS;
            checkedCount++;
            Vector3 target = slot.WorldPos + Vector3.up * 5f;
            float dist = Vector3.Distance(eye, target);
            if (dist > 50f && Physics.Linecast(eye, target, out RaycastHit hit, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore))
                slot.Occluded = hit.distance < dist - 25f;
            else
                slot.Occluded = false;
        }
        losCursor = (losCursor + 1) % losCount;
    }

    public void Hide()
    {
        on = false;
        aircraft = null;
        if (pen != null && pen.Alive) pen.Show(0f);
    }

    /// <summary>Forgets everything that belongs to a scene.</summary>
    public void Reset()
    {
        Hide();
        lastTargets.Clear();
        Array.Clear(spinUnits, 0, SpinMax);
        Array.Clear(losSlots, 0, MaxLosSlots);
        losCount = losCursor = 0;
        rwyCached = null;
        hasRunwayPick = haveObjectiveGround = false;
    }
}
