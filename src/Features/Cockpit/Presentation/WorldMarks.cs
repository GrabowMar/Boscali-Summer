using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Ai.Flight.Ground;
using BoscaliSummer.Core.Ai.Flight.Guidance;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Cockpit.Domain;
using BoscaliSummer.Features.Cockpit.Patches;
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
    private const float Edge = 24f, MarkR = 10f, BoxHalf = 14f, RunwayPickIntervalS = 1f;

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

    private readonly GlobalPosition[] shotAt = new GlobalPosition[ShotGroups.Max];
    private readonly float[] shotHalf = new float[ShotGroups.Max];
    private readonly int[] shotSide = new int[ShotGroups.Max];
    private readonly ShotSpot[] shotSpots = new ShotSpot[ShotGroups.Max];
    // The rings, the readings already written, and the columns of speed and height.
    private readonly ZoneRect[] shotTaken = new ZoneRect[ShotGroups.Max * 2 + 2];
    private int shotTakenCount;

    private struct ShotSpot
    {
        public float X, Y, R;
        public int Hand;
        public bool OnScreen;
    }

    // Labels step down out of the blocks at the top centre: the alert plate, the ace card, the game's rank popup.
    private readonly ZoneRect[] keepOut = new ZoneRect[3 + 8];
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
                for (int i = 0; snap.Objectives != null && i < snap.Objectives.Count; i++)
                {
                    WarObjectiveView goal = snap.Objectives[i];
                    if (side != 0 && goal.Side != side) continue;
                    if (goal.Intent == WarIntent.Secure && WarState.TryGetZone(goal.ZoneId, out WarZoneView z))
                    {
                        candX = z.X;
                        candZ = z.Z;
                        tag = "ATTACK";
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
                s.Family == WarOpsFamily.Space && s.ActiveAction is not (WarOpsActionId.TungstenRod or WarOpsActionId.DropPod)) continue;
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
            Wingmen();
        }
        if (showMissiles && mask.ShowShots) { ReadShots(tracker, now); OwnShots(now); }
        else ShotFeed.Groups.Clear();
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
            // The route card has its way and its distance: out in the world only the place itself is new.
            if (objectiveOn && ScopeBus.TryRead(out ObjectiveScope card) && card.Id != 0 && card.HasMarker && ArHmdDomain.IsWithinDedupDistance(card.X, card.Z, objectiveX, objectiveZ, 15f))
                Mark(3, new GlobalPosition(objectiveX, objectiveY, objectiveZ).ToLocalPosition(), objectiveTag, ref objectiveSide, edge: false);
            else if (objectiveOn) Steerpoint(3, new GlobalPosition(objectiveX, objectiveY, objectiveZ).ToLocalPosition(), objectiveTag, ref objectiveSide);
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

    private void Mark(int id, Vector3 at, ReadOnlySpan<char> label, ref int side, bool cross = false, bool edge = true)
    {
        bool hidden = TrackLos(id, at);
        Vector3 local = view.Cam.transform.InverseTransformPoint(at);
        bool projected = view.Project(at, out Vector2 c) && local.z > 0f;
        EllipseClampResult place = ArHmdDomain.ClampToEllipse(local.x, local.y, local.z, projected, c.x, c.y, view.CanvasSize.x, view.CanvasSize.y, side);
        side = place.Side;
        float alpha = Fade(Vector3.Distance(view.Eye, at)) * (hidden ? ArHmdDomain.OccludedAlpha : place.OnScreen ? Mathf.Max(0.65f, HudFraming.NavigationOpacity(place.X, place.Y)) : 0.9f);
        float x = place.X, y = -place.Y, k = pen.K, w = pen.Width(label.Length, GlassType.Label), rim = view.CanvasSize.x * 0.5f - Edge - w * 0.5f;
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
            Label(label, Mathf.Clamp(x, -rim, rim), y < -484f ? y + 26f * k : y - 24f * k, w, alpha);
            return;
        }
        if (!edge) return;
        // The arrow stands on the ellipse as far as the blocks leave room; its words always lie on the side of the middle.
        float deg = Mathf.Atan2(place.X, place.Y) * Mathf.Rad2Deg;
        GlassPen.Polar(deg, 1f, out float dx, out float dy);
        // Between the blocks at both sides, or the route card and the dial would cover it.
        HudPlan plan = HudGlass.Plan;
        x = Mathf.Clamp(x, plan.Left + plan.RouteW * plan.LeftK + Edge - plan.Width * 0.5f, plan.Column.X - Edge - plan.Width * 0.5f);
        pen.Arrow(x, y, deg, 11f, ScopeTone.Ink, alpha);
        Label(label, x - dx * (18f + w * 0.5f), y - dy * 24f * k, w, alpha);
    }

    private void Label(ReadOnlySpan<char> text, float x, float y, float w, float alpha, ScopeTone tone = ScopeTone.Ink)
    {
        if (text.IsEmpty) return;
        float k = pen.K;
        y = Clear(x, y, w);
        pen.Soft(x - w * 0.5f, y - 8f * k, w, 16f * k, 0.4f * alpha);
        pen.Text(text, x, y, GlassType.Label, tone, HudAlign.Center, alpha);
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

    // ---- own shots, told at their target ----

    private void ReadShots(MissileTracker tracker, float now)
    {
        ShotGroups groups = ShotFeed.Groups;
        IReadOnlyList<Missile> own = tracker.Missiles;
        bool detail = ScopeBus.TryRead(out ShotScope data);
        int shown = 0;
        groups.Begin();
        for (int i = 0; i < own.Count; i++)
        {
            Missile m = own[i];
            if (m == null || m.disabled) continue;
            int id = m.GetInstanceID();
            Vector3 pos = m.transform.position, velocity = m.rb != null ? m.rb.linearVelocity : Vector3.zero;
            if (shown < OwnMax && Project(pos, out float x, out float y) && Project(pos + velocity * 0.2f, out float ax, out float ay))
            {
                shown++;
                pen.Arrow(x, y, Mathf.Atan2(ax - x, y - ay) * Mathf.Rad2Deg, 10f);
            }
            Unit target = m.target;
            bool lost = target == null, free = true;
            for (int k = 0; detail && k < data.MissileCount; k++)
            {
                ref readonly ShotMissile item = ref data.Missiles[k];
                if (item.Id != id) continue;
                lost |= item.Ghost;
                free = item.Phase is ShotPhase.Active or ShotPhase.Term;
                break;
            }
            if (lost) { groups.Tell(id, ShotVerdict.Lost, now); continue; }
            if (target.disabled) continue;
            Anchor(target, out _, out _, out float half, out Vector3 to);
            float range = Vector3.Distance(pos, to), closure = range > 1f ? Vector3.Dot(velocity - (target.rb != null ? target.rb.linearVelocity : Vector3.zero), (to - pos) / range) : 0f;
            int slot = groups.Fly(id, target.GetInstanceID(), target.definition != null && !string.IsNullOrEmpty(target.definition.unitName) ? target.definition.unitName : target.unitName, closure > 5f ? range / closure : float.NaN, free, now);
            if (slot < 0) continue;
            shotAt[slot] = to.ToGlobalPosition();
            shotHalf[slot] = half;
        }
        ShotLedger ledger = ShotFeed.Ledger;
        for (int i = 0; i < ShotLedger.Capacity; i++) groups.Tell(ledger.Id(i), ShotGroups.Of(ledger.State(i)), now);
        groups.End(now);
    }

    // The fuel gauge bent round the target: a thin rim, inside it a bar that runs out, a white tick at its end, and the seconds on a bent line.
    // The bar is in pieces while a missile still needs the pilot's radar.
    private void OwnShots(float now)
    {
        shotTakenCount = 0;
        shotTaken[shotTakenCount++] = new ZoneRect(195f, -45f, 125f, 140f);
        shotTaken[shotTakenCount++] = new ZoneRect(-320f, -45f, 125f, 140f);
        for (int i = 0; i < ShotGroups.Max; i++)
        {
            ShotGroups.Group g = ShotFeed.Groups[i];
            if (g.Target == 0) { shotSide[i] = 0; continue; }
            Vector3 at = shotAt[i].ToLocalPosition(), local = view.Cam.transform.InverseTransformPoint(at);
            bool projected = view.Project(at, out Vector2 c) && local.z > 0f;
            EllipseClampResult place = ArHmdDomain.ClampToEllipse(local.x, local.y, local.z, projected, c.x, c.y, view.CanvasSize.x, view.CanvasSize.y, shotSide[i]);
            shotSide[i] = place.Side;
            float x = place.X, y = -place.Y, r = place.OnScreen ? Mathf.Clamp(shotHalf[i] + 14f, 28f, 70f) : 17f;
            int hand = x >= 0f ? 1 : -1;
            if (!place.OnScreen)
            {
                HudPlan plan = HudGlass.Plan;
                x = Mathf.Clamp(x, plan.Left + plan.RouteW * plan.LeftK + Edge - plan.Width * 0.5f, plan.Column.X - Edge - plan.Width * 0.5f);
                // The reading leads back to the middle, the arrow away from it.
                hand = -hand;
                float deg = place.X == 0f && place.Y == 0f ? 0f : Mathf.Atan2(place.X, place.Y) * Mathf.Rad2Deg;
                GlassPen.Polar(deg, r + 11f, out float ox, out float oy);
                pen.Shape(GlassShapes.Triangle, x + ox, y + oy, 6f, 6f, deg, ScopeTone.Ink, 1f, GlassType.Line, closed: true);
            }
            shotSpots[i] = new ShotSpot { X = x, Y = y, R = r, Hand = hand, OnScreen = place.OnScreen };
            shotTaken[shotTakenCount++] = new ZoneRect(x - r, y - r, 2f * r, 2f * r);
        }
        for (int i = 0; i < ShotGroups.Max; i++)
            if (ShotFeed.Groups[i].Target != 0) OwnShot(ShotFeed.Groups[i], shotSpots[i], now);
        pen.Alpha = 1f;
    }

    private void OwnShot(in ShotGroups.Group g, in ShotSpot place, float now)
    {
        float k = pen.K, x = place.X, y = place.Y, r = place.R;
        int hand = place.Hand;
        // Speed and height stay readable: a mark that lies on them steps back.
        pen.Alpha = place.OnScreen && Mathf.Abs(x) + r > 195f && Mathf.Abs(x) - r < 320f && y + r > -45f && y - r < 95f ? 0.3f : 1f;
        bool told = g.Verdict != ShotVerdict.None;
        float age = now - g.VerdictAt, shown = told ? ShotGroups.Alpha(age) : 0f;
        if (g.Pending > 0)
        {
            pen.Ring(x, y, r, ScopeTone.Ink, 0.8f, GlassType.Thin);
            float sweep = 360f * g.Share, bar = r - 6f;
            if (g.Free || g.Flying == 0) pen.Arc(x, y, bar, 0f, sweep, ScopeTone.Ink, 1f, 4f);
            else for (float a = 0f; a < sweep; a += 30f) pen.Arc(x, y, bar, a, Mathf.Min(sweep, a + 22f), ScopeTone.Ink, 1f, 4f);
            GlassPen.Polar(sweep, 1f, out float tx, out float ty);
            pen.Line(x + tx * (r - 10f), y + ty * (r - 10f), x + tx * (r + 3f), y + ty * (r + 3f), ScopeTone.White, 1f, GlassType.Bold);
            // Its own seeker has the target now: the pilot may turn away.
            float freed = now - g.FreeAt;
            if (freed >= 0f && freed < 0.8f && !AvMotion.ReducedMotion) pen.Ring(x, y, r + 26f * freed / 0.8f, ScopeTone.Ink, 1f - freed / 0.8f);
        }
        if (told) Verdict(g.Verdict, x, y, r, shown, age);

        int n = 0;
        if (told) n = AvNumFormat.Append(buf, 0, WordOf(g.Verdict));
        else
        {
            if (!float.IsNaN(g.Tti)) n = AvNumFormat.Append(buf, AvNumFormat.Write(buf, 0, Mathf.CeilToInt(Mathf.Min(g.Tti, 999f)), 0), "s");
            if (g.Pending > 1) n = AvNumFormat.Write(buf, AvNumFormat.Append(buf, n, n > 0 ? " x" : "x"), g.Pending, 0);
        }
        // Out of view the pilot cannot see which one it is.
        int name = place.OnScreen || string.IsNullOrEmpty(g.Name) ? 0 : Mathf.Min(g.Name.Length, 18);
        if (n == 0 && name == 0) return;
        float wide = 22f * k + Mathf.Max(pen.Width(n, GlassType.Name) + 4f * k, pen.Width(name, GlassType.Label));
        ZoneRect at = ShotLabels.Place(shotTaken.AsSpan(0, shotTakenCount), x, y, r, ref hand, wide, 13f * k, (name > 0 ? 39f : 17f) * k, 34f * k, out float shift);
        if (shotTakenCount < shotTaken.Length) shotTaken[shotTakenCount++] = at;
        float from = x + hand * (r + 4f), line = y + shift, seen = told ? shown : 1f;
        ScopeTone tone = told ? ToneOf(g.Verdict) : ScopeTone.Ink;
        if (shift != 0f) pen.Line(x + hand * r, y, from, line, tone, seen);
        if (n > 0) pen.Callout(from, line, hand, buf.AsSpan(0, n), GlassType.Name, tone, told ? tone : ScopeTone.White, seen);
        if (name > 0) pen.Text(g.Name.AsSpan(0, name), from + hand * 22f * k, line + 28f * k, GlassType.Label, ScopeTone.Ink, hand > 0 ? HudAlign.Left : HudAlign.Right, seen);
    }

    private static string WordOf(ShotVerdict v) =>
        v == ShotVerdict.Hit ? MfdStrings.Glass.Hit : v == ShotVerdict.Miss ? MfdStrings.Glass.Missed : v == ShotVerdict.Decoy ? MfdStrings.Glass.Decoyed : MfdStrings.Glass.Lost;

    private static ScopeTone ToneOf(ShotVerdict v) => v == ShotVerdict.Hit ? ScopeTone.White : ScopeTone.Amber;

    // Each verdict has a shape of its own round the target.
    private void Verdict(ShotVerdict verdict, float x, float y, float r, float alpha, float age)
    {
        ScopeTone tone = ToneOf(verdict);
        switch (verdict)
        {
            case ShotVerdict.Hit:
                float grow = AvMotion.ReducedMotion ? 1f : Mathf.Clamp01(age / 0.12f);
                for (int deg = 45; deg < 360; deg += 90)
                {
                    GlassPen.Polar(deg, 1f, out float dx, out float dy);
                    pen.Line(x + dx * r * 0.55f, y + dy * r * 0.55f, x + dx * r * (0.55f + 0.6f * grow), y + dy * r * (0.55f + 0.6f * grow), tone, alpha, GlassType.Bold);
                }
                break;
            case ShotVerdict.Miss:
                pen.Line(x - r * 0.5f, y - r * 0.5f, x + r * 0.5f, y + r * 0.5f, tone, alpha);
                pen.Line(x - r * 0.5f, y + r * 0.5f, x + r * 0.5f, y - r * 0.5f, tone, alpha);
                break;
            case ShotVerdict.Decoy:
                pen.Ring(x - r * 0.25f, y, r * 0.5f, tone, alpha);
                pen.Ring(x + r * 0.25f, y, r * 0.5f, tone, alpha);
                break;
            default:
                for (int deg = 0; deg < 360; deg += 45) pen.Arc(x, y, r, deg, deg + 18f, tone, alpha);
                break;
        }
    }

    // The number of each wingman at his aircraft, and what he does unless he flies in his place.
    private void Wingmen()
    {
        const float far = 15000f;
        if (!ScopeBus.TryRead(out WingBoardScope wing) || wing.Members == null) return;
        Vector3 ahead = aircraft.transform.forward;
        ahead.y = 0f;
        if (ahead.sqrMagnitude < 1e-4f) return;
        ahead.Normalize();
        Vector3 right = Vector3.Cross(Vector3.up, ahead);
        float k = pen.K;
        for (int i = 0; i < wing.Count; i++)
        {
            WingBoardMember m = wing.Members[i];
            Vector3 at = aircraft.transform.position + ahead * m.Y + right * m.X + Vector3.up * m.Up;
            if (Vector3.Distance(view.Eye, at) > far || !Project(at, out float x, out float y)) continue;
            AvIcon sign = m.State == WingState.Form ? AvIcon.None : WingSigns.Of(m.State);
            ScopeTone tone = WingBoardMath.ToneOf(m.State) == ScopeTone.Amber || m.Damaged ? ScopeTone.Amber : ScopeTone.White;
            Label(ScopeStr.Int(m.Number), x, y + 24f * k, pen.Width(1, GlassType.Label), 1f, tone);
            if (sign != AvIcon.None) pen.Icon(sign, x + 18f * k, y + 24f * k, 18f, tone);
        }
    }

    // The ring has its seconds; here only which spot in the sky it is, and which one of several.
    private void Inbound(ThreatWatch threats)
    {
        int n = threats.LiveMissiles(inbound, inboundNumbers);
        for (int i = 0; i < n; i++)
        {
            if (inbound[i] == null || !Project(inbound[i].transform.position, out float x, out float y)) continue;
            pen.Diamond(x, y, 16f, ScopeTone.Red);
        }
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
        ShotFeed.Groups.Clear();
        if (pen != null && pen.Alive) pen.Show(0f);
    }

    /// <summary>Forgets everything that belongs to a scene.</summary>
    public void Reset()
    {
        Hide();
        lastTargets.Clear();
        ShotFeed.Groups.Clear();
        Array.Clear(spinUnits, 0, SpinMax);
        Array.Clear(losSlots, 0, MaxLosSlots);
        losCount = losCursor = 0;
        rwyCached = null;
        hasRunwayPick = haveObjectiveGround = false;
    }
}
