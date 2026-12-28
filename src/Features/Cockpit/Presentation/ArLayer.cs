using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Ai.Flight.Ground;
using BoscaliSummer.Core.Ai.Flight.Guidance;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Cockpit.Domain;
using BoscaliSummer.Features.Cockpit.Runtime;
using TMPro;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Cockpit.Presentation;

/// <summary>
/// Draws world-fixed cockpit marks: waypoint, objective, HOME and markpoint diamonds, the runway outline with glideslope,
/// own missiles with time to impact and inbound missiles in view.
/// </summary>
internal sealed class ArLayer
{
    // InboundMax matches CombatAlerts' Tracked: the ring leaves every in-ellipse missile to this layer's diamond.
    private const int LabelMax = 20, SpinMax = 6, InboundMax = 8, MaxOpsSteerpoints = 3, MaxLosSlots = 12;
    private const float Wire = HudStroke.Hairline, Standard = HudStroke.Standard, BoxHalf = 14f;
    private const float PointerGap = 14f, LabelHalfH = TopCentre.LabelPt * 0.75f;
    private const float SteerpointRadius = 8f, RunwayPickIntervalS = 1f;

    private sealed class LabelSlot
    {
        public TextMeshProUGUI Text;
        public int Key = int.MinValue;
    }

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

    private RectTransform root;
    private TMP_FontAsset font;
    private Material fontMaterial;
    private AvVector lines, fx;
    private AvPool<LabelSlot> labelPool;
    private readonly char[] buf = new char[48];
    private float lastK;

    private HudView view;
    private float k = 1f, halfW, halfH;

    private bool on, showMissiles, showBeacons, showFx;
    private BoardDeclutter declutterLevel = BoardDeclutter.Full;
    private Aircraft aircraft;
    private AvUnits units = AvUnits.Metric;

    private Airbase home;
    private bool objectiveOn;
    private float objectiveX, objectiveZ, objectiveY;
    private string objectiveTag = "OBJ";
    private bool haveObjectiveGround;

    private NavPoint waypoint;
    private int waypointLeg, waypointSeconds;
    private readonly char[] waypointText = new char[48];
    private int waypointLength, waypointKey = -1;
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

    private Canvas cachedFlightCanvas;
    private AirbaseOverlay cachedAirbaseOverlay;

    private readonly List<Unit> lastTargets = new List<Unit>(16);
    private readonly Unit[] spinUnits = new Unit[SpinMax];
    private readonly float[] spinAt = new float[SpinMax];

    private readonly Missile[] inbound = new Missile[InboundMax];
    private readonly int[] inboundNumbers = new int[InboundMax];

    // V6: labels step down out of the top-centre blocks: the alert lane, the ace card, the game's RANK popup.
    private readonly Rect[] keepOut = new Rect[3];
    private int keepCount;

    private static bool IsCockpitFirstPerson()
    {
        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        if (cam == null || cam.currentState != cam.cockpitState) return false;
        if (ExternalHudEnabler.IsOwnAircraftExternalView(out _)) return false;
        if (MissileCam.IsOwnMissileView(out _, out _)) return false;
        return true;
    }

    public bool Ensure()
    {
        if (root != null) return true;
        if (!HudLayer.Ensure()) return false;
        VanillaHudStyle.TryHudFont(out font, out fontMaterial);

        root = HudUi.CenterHolder(HudLayer.Under, "BoscaliArLayer");
        lines = AvVector.CreateHud(root, "World", 1600);
        fx = AvVector.CreateHud(root, "Fx", 96);
        labelPool = new AvPool<LabelSlot>(CreateLabel, (s, active) => AvBind.Active(s.Text, active), initialCapacity: LabelMax, maxCapacity: LabelMax);
        labelPool.BeginFrame();
        for (int i = 0; i < LabelMax; i++) labelPool.Rent();
        labelPool.BeginFrame();
        labelPool.EndFrame();
        root.gameObject.SetActive(false);
        lastK = 0f;
        return true;
    }

    private LabelSlot CreateLabel()
    {
        TextMeshProUGUI t = HudText.Make(root, "Label", font, fontMaterial, TextAlignmentOptions.Center, TopCentre.LabelPt);
        RectTransform rect = t.rectTransform;
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0f);
        rect.sizeDelta = new Vector2(220f, TopCentre.LabelPt * 1.5f);
        t.characterSpacing = 2f;
        t.richText = false;
        t.fontStyle |= FontStyles.Bold;
        return new LabelSlot { Text = t };
    }

    public void Read(bool show, in BoardOptions options, Aircraft own, BoardFrame frame, Airbase field, float now)
    {
        if (!show || own == null || root == null || !IsCockpitFirstPerson())
        {
            on = false;
            aircraft = null;
            return;
        }
        on = true;
        aircraft = own;
        units = frame.Units;
        showMissiles = options.ArMissiles;
        showBeacons = options.ArBeacons;
        showFx = options.HudFx;
        declutterLevel = TacBoardState.Declutter != BoardDeclutter.Full ? TacBoardState.Declutter : options.Declutter;
        ReadBeacons(own, frame, field, now);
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

    private void ReadBeacons(Aircraft own, BoardFrame frame, Airbase field, float now)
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
            float waypointRange = Mathf.Sqrt(dx * dx + dz * dz);
            if (waypointRange > 1f && float.IsFinite(waypointRange))
            {
                waypointLeg = ap.Nav.Index + 1;
                if (!float.IsFinite(waypoint.Altitude)) waypoint.Altitude = origin.y;
                Vector3 v = own.rb != null ? own.rb.linearVelocity : Vector3.zero;
                waypointSeconds = WaypointCue.Seconds(waypointRange, (dx * v.x + dz * v.z) / waypointRange);
                int n = WaypointCue.Format(buf, waypointLeg, waypointRange, units, waypointSeconds);
                if (waypointLength != n || !buf.AsSpan(0, n).SequenceEqual(waypointText.AsSpan(0, n)))
                {
                    Array.Copy(buf, waypointText, n);
                    waypointLength = n;
                    waypointKey--;
                }
            }
        }

        DamageState d = frame.Damage;
        if (field != null && field.center != null && ArRules.HomeWanted(frame.Fuel.Joker, frame.Fuel.Bingo, frame.Arms == ArmsState.Empty, d.Flags, d.EnginesOut, d.DetachedRatio))
            home = field;

        ReadWarObjective(own);
        ReadOpsSteerpoints(own);
        _ = now;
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
                        tag = "ATTACK";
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
                    if (goal.Directive.Intent == WarIntent.Secure && WarState.TryGetZone(goal.ZoneId, out WarZoneView z))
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
        if (IsNearVanillaObjective(candX, candZ)) return;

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

    private static bool IsNearVanillaObjective(float x, float z)
    {
        CombatHUD hud = SceneSingleton<CombatHUD>.i;
        ObjectiveOverlayManager mgr = hud != null ? hud.objectiveOverlay : null;
        if (mgr == null || !mgr.isActiveAndEnabled) return false;
        List<ObjectiveOverlay> overlays = mgr.overlays;
        List<MissionPosition.PositionResult> results = mgr.resultCache;
        if (overlays == null || results == null) return false;
        for (int i = 0; i < overlays.Count && i < results.Count; i++)
        {
            ObjectiveOverlay ov = overlays[i];
            if (ov == null || ov.hidden) continue;
            GlobalPosition pos = results[i].Position;
            if (ArHmdDomain.IsWithinDedupDistance(x, z, pos.x, pos.z, ArHmdDomain.ObjectiveDedupM))
                return true;
        }
        return false;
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

    public void Frame(MissileTracker tracker, ThreatWatch threats, float now, in HudView frameView)
    {
        if (root == null) return;
        bool show = on && aircraft != null && !aircraft.disabled && IsCockpitFirstPerson();
        if (root.gameObject.activeSelf != show) root.gameObject.SetActive(show);
        if (!show) return;
        float scale = frameView.CanvasSize.y / 1080f;
        if (!frameView.Valid || !(scale > 0.01f)) return;
        view = frameView;
        k = scale;
        if (k != lastK)
        {
            root.localScale = new Vector3(k, k, 1f);
            lastK = k;
        }
        if (root.anchoredPosition != Vector2.zero) root.anchoredPosition = Vector2.zero;
        halfW = view.CanvasSize.x / k * 0.5f;
        halfH = 540f;
        ReadKeepOut();

        VanillaHudStyle.Palette palette = VanillaHudStyle.Colours;
        bool calm = AvMotion.ReducedMotion;
        AvQuadBuffer b = lines.Buffer, f = fx.Buffer;
        b.Clear();
        f.Clear();
        labelPool.BeginFrame();
        Vector3 eye = view.Eye;

        HmdDeclutterMask mask = HmdDeclutterMask.For(declutterLevel);
        BeginLosFrame();

        PaintBeacons(b, palette, eye, mask, now);
        PaintRunway(b, palette, mask);
        PaintMissiles(b, palette, tracker, threats, mask);
        PaintSpins(f, palette, eye, now, calm);

        StepLosChecks(eye, now);

        labelPool.EndFrame();
        lines.Commit();
        fx.Commit();
    }

    private void BeginLosFrame()
    {
        for (int i = 0; i < losCount; i++) losSlots[i].UsedThisFrame = false;
    }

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

    private void PaintBeacons(AvQuadBuffer b, VanillaHudStyle.Palette palette, Vector3 eye, in HmdDeclutterMask mask, float now)
    {
        if (!showBeacons) return;
        Rgba allClear = palette.AllClear.ToRgba();
        float canvasW = halfW * 2f;
        float canvasH = halfH * 2f;

        if (mask.ShowNav && waypointLeg != 0)
            PaintWaypoint(b, allClear, eye, canvasW, canvasH);

        if (mask.ShowWarOps && objectiveOn)
        {
            Vector3 at = new GlobalPosition(objectiveX, objectiveY, objectiveZ).ToLocalPosition();
            bool occluded = TrackLos(3, at);
            PaintSteerpoint(b, eye, at, allClear, occluded, ref objectiveSide, 5_000_000, objectiveTag, canvasW, canvasH);
        }

        if (mask.ShowWarOps)
        {
            for (int i = 0; i < opsCount; i++)
            {
                OpsSteerpoint op = opsPoints[i];
                Vector3 at = new GlobalPosition(op.X, op.Y, op.Z).ToLocalPosition();
                bool occluded = TrackLos(10 + i, at);
                PaintSteerpoint(b, eye, at, allClear, occluded, ref opsSides[i], 5_200_000 + i * 200_000, op.Tag, canvasW, canvasH);
            }
        }

        if (mask.ShowMarkpoint && CockpitState.Markpoint.Active)
        {
            Vector3 at = CockpitState.Markpoint.GlobalPos.ToLocalPosition();
            bool occluded = TrackLos(4, at);
            string tag = string.IsNullOrEmpty(CockpitState.Markpoint.Label) ? "MK1" : CockpitState.Markpoint.Label;
            PaintSteerpoint(b, eye, at, allClear, occluded, ref markpointSide, 5_800_000, tag, canvasW, canvasH, drawCross: true);
        }

        if (mask.ShowNav && home != null && home.center != null && !IsVanillaAirbaseMarking(home))
        {
            Vector3 at = home.center.position;
            bool occluded = TrackLos(2, at);
            PaintSteerpoint(b, eye, at, allClear, occluded, ref homeSide, 4_000_000, "HOME", canvasW, canvasH);
        }

        _ = now;
    }

    private void PaintWaypoint(AvQuadBuffer b, Rgba ink, Vector3 eye, float canvasW, float canvasH)
    {
        Vector3 at = new GlobalPosition(waypoint.X, waypoint.Altitude, waypoint.Z).ToLocalPosition();
        bool occluded = TrackLos(1, at);

        Vector3 local = view.Cam.transform.InverseTransformPoint(at);
        float px = 0f, py = 0f;
        bool hasProj = local.z > 0f && Project(at, out px, out py);
        EllipseClampResult clamp = ArHmdDomain.ClampToEllipse(
            local.x, local.y, local.z,
            hasProj, px, py,
            canvasW, canvasH, waypointSide);
        waypointSide = clamp.Side;

        float dist = Vector3.Distance(eye, at);
        Rgba ranged = HudInk.Range(ink, dist);
        float alpha = occluded
            ? ArHmdDomain.OccludedAlpha
            : clamp.OnScreen ? Mathf.Max(0.60f, HudFraming.NavigationOpacity(clamp.X, clamp.Y)) : 0.90f;
        Rgba mark = ranged.WithAlpha(ranged.A * alpha);

        float labelX, labelY, pull = 0f;
        if (clamp.OnScreen)
        {
            DrawDiamond(b, clamp.X, clamp.Y, SteerpointRadius, mark, occluded);
            labelX = Mathf.Clamp(clamp.X, -halfW + 105f, halfW - 105f);
            labelY = clamp.Y > halfH - 56f ? clamp.Y - 28f : clamp.Y + 14f;
        }
        else
        {
            AvStrokes.Chevron(b, clamp.X, clamp.Y, 9f, clamp.AngleDeg, Standard, mark);
            float rad = clamp.AngleDeg * Mathf.Deg2Rad;
            pull = Mathf.Cos(rad);
            labelX = clamp.X - pull * PointerGap;
            labelY = Mathf.Clamp(clamp.Y - Mathf.Sin(rad) * 22f - LabelHalfH, -halfH + 18f, halfH - 22f);
        }

        LabelSlot slot = NextLabel(labelX, labelY, mark, TopCentre.LabelPt, pull);
        if (slot == null || slot.Key == waypointKey) return;
        slot.Key = waypointKey;
        slot.Text.SetText(waypointText, 0, waypointLength);
    }

    private void PaintSteerpoint(
        AvQuadBuffer b,
        Vector3 eye,
        Vector3 at,
        Rgba baseInk,
        bool occluded,
        ref int side,
        int keyBase,
        string tag,
        float canvasW,
        float canvasH,
        bool drawCross = false)
    {
        Vector3 local = view.Cam.transform.InverseTransformPoint(at);
        float px = 0f, py = 0f;
        bool hasProj = local.z > 0f && Project(at, out px, out py);
        EllipseClampResult clamp = ArHmdDomain.ClampToEllipse(
            local.x, local.y, local.z,
            hasProj, px, py,
            canvasW, canvasH, side);
        side = clamp.Side;

        float dist = Vector3.Distance(eye, at);
        Rgba ranged = HudInk.Range(baseInk, dist);
        float alpha = occluded
            ? ArHmdDomain.OccludedAlpha
            : clamp.OnScreen ? Mathf.Max(0.65f, HudFraming.NavigationOpacity(clamp.X, clamp.Y)) : 0.90f;
        Rgba ink = ranged.WithAlpha(ranged.A * alpha);

        float labelX, labelY, pull = 0f;
        if (clamp.OnScreen)
        {
            DrawDiamond(b, clamp.X, clamp.Y, SteerpointRadius, ink, occluded);
            if (drawCross) AvStrokes.Cross(b, clamp.X, clamp.Y, 3f, Wire, ink);
            labelX = Mathf.Clamp(clamp.X, -halfW + 96f, halfW - 96f);
            labelY = clamp.Y > halfH - 56f ? clamp.Y - 26f : clamp.Y + 12f;
        }
        else
        {
            AvStrokes.Chevron(b, clamp.X, clamp.Y, 8f, clamp.AngleDeg, Standard, ink);
            float rad = clamp.AngleDeg * Mathf.Deg2Rad;
            pull = Mathf.Cos(rad);
            labelX = clamp.X - pull * PointerGap;
            labelY = Mathf.Clamp(clamp.Y - Mathf.Sin(rad) * 20f - LabelHalfH, -halfH + 18f, halfH - 22f);
        }

        float airDist = Vector3.Distance(aircraft.transform.position, at);
        LabelSteerpoint(labelX, labelY, keyBase, ink, tag, airDist, pull: pull);
    }

    private static void DrawDiamond(AvQuadBuffer b, float cx, float cy, float r, Rgba ink, bool dashed)
    {
        if (!dashed)
        {
            AvStrokes.Diamond(b, cx, cy, r, Standard, ink);
            return;
        }
        AvStrokes.DashedLine(b, cx + r, cy, cx, cy + r, 3.5f, 3f, Standard, ink);
        AvStrokes.DashedLine(b, cx, cy + r, cx - r, cy, 3.5f, 3f, Standard, ink);
        AvStrokes.DashedLine(b, cx - r, cy, cx, cy - r, 3.5f, 3f, Standard, ink);
        AvStrokes.DashedLine(b, cx, cy - r, cx + r, cy, 3.5f, 3f, Standard, ink);
    }

    private bool IsVanillaAirbaseMarking(Airbase target)
    {
        FlightHud fh = SceneSingleton<FlightHud>.i;
        Canvas canvas = fh != null ? fh.canvas : null;
        if (canvas != cachedFlightCanvas)
        {
            cachedFlightCanvas = canvas;
            cachedAirbaseOverlay = canvas != null ? canvas.GetComponentInChildren<AirbaseOverlay>(true) : null;
        }
        return cachedAirbaseOverlay != null &&
               cachedAirbaseOverlay.isActiveAndEnabled &&
               cachedAirbaseOverlay.airbaseMarker != null &&
               cachedAirbaseOverlay.airbaseMarker.enabled &&
               cachedAirbaseOverlay.nearestAirbase == target;
    }

    private void PaintRunway(AvQuadBuffer b, VanillaHudStyle.Palette palette, in HmdDeclutterMask mask)
    {
        if (!mask.ShowRunwayAr || !showBeacons || !hasRunwayPick || rwyUsage.Runway == null) return;
        Transform start = rwyUsage.GetStart();
        Transform end = rwyUsage.GetEnd();
        if (start == null || end == null) return;

        bool gearDown = aircraft.gearState == LandingGear.GearState.LockedExtended || aircraft.gearDeployed;
        Vector3 rawDir = rwyUsage.GetDirection();
        Vector3 dirFlat = new Vector3(rawDir.x, 0f, rawDir.z);
        if (dirFlat.sqrMagnitude < 1e-4f) return;
        dirFlat.Normalize();

        Vector3 ownFwd = new Vector3(aircraft.transform.forward.x, 0f, aircraft.transform.forward.z);
        if (ownFwd.sqrMagnitude < 1e-4f) return;
        ownFwd.Normalize();

        Vector3 ownPos = aircraft.transform.position;
        if (Vector3.Dot(end.position - ownPos, dirFlat) <= 0f) return;

        float distM = Vector3.Distance(ownPos, start.position);
        float alignCos = Vector3.Dot(ownFwd, dirFlat);
        if (!ArHmdDomain.IsRunwayArActive(gearDown, rwyAutoland, distM, alignCos)) return;

        Rgba ink = palette.AllClear.ToRgba();
        float halfWidth = Mathf.Max(8f, rwyUsage.Runway.GetWidth() * 0.5f);
        Vector3 right = Vector3.Cross(Vector3.up, dirFlat).normalized * halfWidth;

        Vector3 s0 = start.position - right;
        Vector3 s1 = start.position + right;
        Vector3 e1 = end.position + right;
        Vector3 e0 = end.position - right;

        Seg(b, s0, s1, Standard, ink);
        Seg(b, s1, e1, Standard, ink.WithAlpha(0.75f));
        Seg(b, e1, e0, Standard, ink.WithAlpha(0.75f));
        Seg(b, e0, s0, Standard, ink.WithAlpha(0.75f));

        // Conformal threshold lead-in ticks and touchdown aimpoint cue.
        Vector3 touch = rwyUsage.GetTouchdownPoint().ToLocalPosition();
        if (Project(touch, out float tx, out float ty))
        {
            AvStrokes.Line(b, tx - 14f, ty, tx - 5f, ty, Standard, ink);
            AvStrokes.Line(b, tx + 5f, ty, tx + 14f, ty, Standard, ink);
        }

        // Conformal -slopeDeg glideslope reference bracket along the runway heading.
        float slopeRad = ArHmdDomain.ClampGlideslopeDeg(rwySlopeDeg) * Mathf.Deg2Rad;
        Vector3 glideDir = dirFlat * Mathf.Cos(slopeRad) - Vector3.up * Mathf.Sin(slopeRad);
        Vector3 glideWorld = view.Eye + glideDir * 4000f;
        if (Project(glideWorld, out float gx, out float gy))
        {
            const float bw = 18f, bh = 7f, gap = 6f;
            Rgba gsInk = ink.WithAlpha(0.90f);
            AvStrokes.Line(b, gx - bw, gy, gx - gap, gy, Standard, gsInk);
            AvStrokes.Line(b, gx - bw, gy - bh, gx - bw, gy + bh, Standard, gsInk);
            AvStrokes.Line(b, gx + gap, gy, gx + bw, gy, Standard, gsInk);
            AvStrokes.Line(b, gx + bw, gy - bh, gx + bw, gy + bh, Standard, gsInk);

            Vector3 toTouch = touch - ownPos;
            float horiz = Mathf.Max(0f, Vector3.Dot(toTouch, dirFlat));
            float actualHeight = ownPos.y - touch.y - (aircraft.definition != null ? aircraft.definition.spawnOffset.y : 0f);
            float gsErrDeg = ArHmdDomain.GlideslopeErrorDeg(actualHeight, horiz, rwySlopeDeg);
            float errPx = Mathf.Clamp(gsErrDeg * 6f, -24f, 24f);
            // Fly-to in this y-up buffer: above the path (errPx > 0) puts the diamond below the bracket.
            AvStrokes.Diamond(b, gx, gy - errPx, 4f, Standard, gsInk);
        }
    }

    private void PaintMissiles(AvQuadBuffer b, VanillaHudStyle.Palette palette, MissileTracker tracker, ThreatWatch threats, in HmdDeclutterMask mask)
    {
        if (!showMissiles) return;

        if (mask.ShowShots)
        {
            int ownShown = 0;
            Rgba ink = palette.AllClear.ToRgba();
            IReadOnlyList<Missile> own = tracker.Missiles;
            for (int i = 0; i < own.Count && ownShown < 4; i++)
            {
                Missile m = own[i];
                if (m == null || m.disabled) continue;
                Vector3 pos = m.transform.position;
                Vector3 velocity = m.rb != null ? m.rb.linearVelocity : Vector3.zero;
                if (Project(pos, out float mx, out float my) && Project(pos + velocity * 0.2f, out float ax, out float ay))
                    AvStrokes.Chevron(b, mx, my, 9f, Mathf.Atan2(ay - my, ax - mx) * Mathf.Rad2Deg, Standard, ink);
                Unit target = m.target;
                if (target != null && !target.disabled)
                {
                    bool first = true;
                    for (int j = 0; j < i; j++) if (own[j] != null && own[j].target == target) first = false;

                    bool boxed = Anchor(target, out float tx, out float ty, out float half, out Vector3 to);
                    float range = Vector3.Distance(pos, to);
                    Vector3 targetVelocity = target.rb != null ? target.rb.linearVelocity : Vector3.zero;
                    float closure = range > 1f ? Vector3.Dot(velocity - targetVelocity, (to - pos) / range) : 0f;
                    Rgba near = Ramp(ink, target, Vector3.Distance(view.Eye, to));
                    if (first && boxed && closure > 5f)
                    {
                        int seconds = Mathf.Clamp(Mathf.CeilToInt(range / closure), 0, 99);
                        LabelTti(tx, ty - half - 18f, 6_000_000 + i * 1000 + seconds, near, seconds);
                    }
                }
                ownShown++;
            }
        }

        if (mask.ShowThreats)
        {
            Rgba warning = VanillaHudStyle.Tokens.WarningRgba;
            float w = halfW * 2f;
            int n = threats.LiveMissiles(inbound, inboundNumbers);
            for (int i = 0; i < n && i < InboundMax; i++)
            {
                Missile m = inbound[i];
                if (m == null || !Project(m.transform.position, out float x, out float y)) continue;
                // Outside the ellipse the ring chevron is the missile's one cue: same test and frame as CombatAlerts.PaintRing.
                if (!ThreatRing.Place(0f, 0f, 1f, x, y, ThreatRing.WidthShare * w, ThreatRing.HeightShare * 1080f, w * 0.5f, 540f, out _))
                    HudKey.Diamond(b, x, y, 8f, HudStroke.Heavy, warning);
            }
            Array.Clear(inbound, 0, inbound.Length);
        }
    }

    private void PaintSpins(AvQuadBuffer f, VanillaHudStyle.Palette palette, Vector3 eye, float now, bool calm)
    {
        if (!showFx) return;
        Rgba ink = palette.AllClear.ToRgba();
        for (int s = 0; s < SpinMax; s++)
        {
            Unit u = spinUnits[s];
            if (u == null) continue;
            if (u.disabled || !ArRules.Spin(now - spinAt[s], calm, out float close, out float angle, out float alpha))
            {
                spinUnits[s] = null;
                continue;
            }
            if (!Anchor(u, out float x, out float y, out float half, out Vector3 at)) continue;
            Rgba c = Ramp(ink, u, Vector3.Distance(eye, at));
            c = c.WithAlpha(c.A * alpha);
            float r = ArRules.SpinRadius(close, half);
            AvStrokes.Arc(f, x, y, r, angle - 45f, angle + 45f, 12, Standard, c);
            AvStrokes.Arc(f, x, y, r, angle + 135f, angle + 225f, 12, Standard, c);
        }
    }

    private bool Project(Vector3 world, out float x, out float y)
    {
        if (!view.Project(world, out Vector2 c)) { x = y = 0f; return false; }
        x = c.x / k;
        y = c.y / k;
        return x > -halfW * 1.5f && x < halfW * 1.5f && y > -halfH * 1.5f && y < halfH * 1.5f;
    }

    private bool Anchor(Unit u, out float x, out float y, out float half, out Vector3 world)
    {
        half = BoxHalf;
        world = u.transform.position;
        CombatHUD hud = SceneSingleton<CombatHUD>.i;
        if (hud == null || !hud.TryGetMarker(u, out HUDUnitMarker m) || m == null || m.image == null) return Project(world, out x, out y);
        FactionHQ hq = aircraft.NetworkHQ;
        if (m.outdated && hq != null && hq.TryGetKnownPosition(u, out GlobalPosition known)) world = known.ToLocalPosition();
        if (!hud.drawUnitMarkers || !m.image.isActiveAndEnabled) return Project(world, out x, out y);
        RectTransform box = m.image.rectTransform;
        Vector2 c = view.FromScreen(box.position);
        x = c.x / k;
        y = c.y / k;
        float size = box.rect.width * 0.5f * box.lossyScale.x / view.Scale / k;
        if (size > 2f && size < 200f) half = size;
        return true;
    }

    private Rgba Ramp(Rgba ink, Unit target, float metres) => lastTargets.Contains(target) ? ink : HudInk.Range(ink, metres);

    private void Seg(AvQuadBuffer b, Vector3 a, Vector3 c, float width, Rgba ink)
    {
        if (!view.Clip(a, c, out Vector2 p, out Vector2 q)) return;
        AvStrokes.Line(b, p.x / k, p.y / k, q.x / k, q.y / k, width, ink);
    }

    private void LabelTti(float x, float y, int key, Rgba ink, int seconds)
    {
        LabelSlot s = NextLabel(x, y, ink, TopCentre.LabelPt);
        if (s == null || s.Key == key) return;
        s.Key = key;
        int n = WaypointCue.FormatTti(buf, seconds);
        s.Text.SetText(buf, 0, n);
    }

    private void LabelSteerpoint(float x, float y, int keyBase, Rgba ink, string tag, float metres, float size = TopCentre.LabelPt, float pull = 0f)
    {
        LabelSlot s = NextLabel(x, y, ink, size, pull);
        if (s == null) return;
        int key = keyBase + Mathf.Clamp(Mathf.RoundToInt(metres / 100f), 0, 49_999) * 2 + (units == AvUnits.Imperial ? 1 : 0);
        if (s.Key == key) return;
        s.Key = key;
        int n = WaypointCue.FormatSteerpoint(buf, tag, metres, units);
        s.Text.SetText(buf, 0, n);
    }

    /// <summary>pull (-1..1) slides the label back from an edge pointer by half its own width, so no word length touches the arrow.</summary>
    private LabelSlot NextLabel(float x, float y, Rgba ink, float size, float pull = 0f)
    {
        LabelSlot s = labelPool.Rent();
        if (s == null) return null;
        TextMeshProUGUI t = s.Text;
        if (t.fontSize != size) t.fontSize = size;
        if (pull != 0f) x -= pull * t.preferredWidth * 0.5f;
        if (keepCount > 0) y = KeepOut(t, x, y);
        var at = new Vector2(x, y);
        if (t.rectTransform.anchoredPosition != at) t.rectTransform.anchoredPosition = at;
        AvBind.Color(t, new Color(ink.R, ink.G, ink.B, ink.A));
        return s;
    }

    private void ReadKeepOut()
    {
        keepCount = 0;
        Rect lane = CombatAlerts.LaneBox;
        if (lane.width > 0f) keepOut[keepCount++] = lane;
        if (TopCentre.CardUp)
        {
            // shortcut: the ace card's width and shift are Wing's own, so this keeps out of the widest card at the centre; publish its box if labels step down for nothing.
            float top = halfH - TopCentre.LineTop + TopCentre.Lift;
            keepOut[keepCount++] = Rect.MinMaxRect(-TopCentre.MaxWidth * 0.5f, top - TopCentre.CardHeight, TopCentre.MaxWidth * 0.5f, top);
        }
        KillDisplay kills = SceneSingleton<KillDisplay>.i;
        UnityEngine.UI.Image rank = kills != null ? kills.rankBackground : null;
        if (rank == null || !rank.isActiveAndEnabled) return;
        RectTransform rt = rank.rectTransform;
        Rect r = rt.rect;
        Vector2 a = view.FromScreen(rt.TransformPoint(r.min)) / k, c = view.FromScreen(rt.TransformPoint(r.max)) / k;
        keepOut[keepCount++] = Rect.MinMaxRect(Mathf.Min(a.x, c.x), Mathf.Min(a.y, c.y), Mathf.Max(a.x, c.x), Mathf.Max(a.y, c.y));
    }

    /// <summary>A label's bottom y (pivot 0.5, 0) moved under every keep-out block it would touch; each move only goes down, so keepCount + 1 passes settle.</summary>
    private float KeepOut(TextMeshProUGUI t, float x, float y)
    {
        float h = t.rectTransform.sizeDelta.y;
        for (int pass = 0; pass <= keepCount; pass++)
        {
            bool moved = false;
            for (int i = 0; i < keepCount; i++)
            {
                Rect r = keepOut[i];
                if (y > r.yMax + 2f || y + h < r.yMin - 2f) continue;
                // The slot's text from its last frame: one frame late when the text changes.
                float half = t.preferredWidth * 0.5f;
                if (x + half < r.xMin - 4f || x - half > r.xMax + 4f) continue;
                y = r.yMin - h - 4f;
                moved = true;
            }
            if (!moved) break;
        }
        return y;
    }

    public void Hide()
    {
        on = false;
        aircraft = null;
        if (root != null) root.gameObject.SetActive(false);
    }

    public void Destroy()
    {
        if (root != null) Object.Destroy(root.gameObject);
        root = null;
        labelPool?.Clear();
        labelPool = null;
        Hide();
        lastTargets.Clear();
        Array.Clear(spinUnits, 0, SpinMax);
        Array.Clear(losSlots, 0, MaxLosSlots);
        losCount = losCursor = 0;
        rwyCached = null;
        hasRunwayPick = false;
        cachedFlightCanvas = null;
        cachedAirbaseOverlay = null;
    }
}
