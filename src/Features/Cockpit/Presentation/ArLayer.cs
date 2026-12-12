using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Ai.Flight.Guidance;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Cockpit.Domain;
using BoscaliSummer.Features.Cockpit.Runtime;
using TMPro;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Cockpit.Presentation;

internal sealed class ArLayer
{
    private const int LabelMax = 13, SpinMax = 6, InboundMax = 6, BeaconRingSegments = 32;
    private const float Wire = HudStroke.Hairline, Standard = HudStroke.Standard, Bold = HudStroke.Heavy, PillarM = 800f, InboundLeadS = 2f, BoxHalf = 14f;

    private sealed class LabelSlot
    {
        public TextMeshProUGUI Text;
        public int Key = int.MinValue;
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
    private Aircraft aircraft;
    private AvUnits units = AvUnits.Metric;

    private static readonly Vector3[] UnitRing = BuildUnitRing();

    private Airbase home;
    private bool objectiveOn;
    private float objectiveX, objectiveZ, objectiveY;
    private int objectiveId;
    private NavPoint waypoint;
    private int waypointLeg, waypointSeconds;
    private readonly char[] waypointText = new char[48];
    private int waypointLength, waypointKey = -1;
    private bool waypointLeft;

    private readonly List<Unit> lastTargets = new List<Unit>(16);
    private readonly Unit[] spinUnits = new Unit[SpinMax];
    private readonly float[] spinAt = new float[SpinMax];

    private DamageState lastDamage;
    private Aircraft damageAircraft;
    private float glitchAt = float.NegativeInfinity;
    private int glitchSeed;

    private readonly Missile[] inbound = new Missile[InboundMax];
    private readonly int[] inboundNumbers = new int[InboundMax];

    internal Transform Root => root;

    internal float Jitter(float now) => on && showFx && !AvFxDriver.ReducedMotion ? ArRules.Jitter(now - glitchAt, glitchSeed) : 0f;

    public bool Ensure()
    {
        if (root != null) return true;
        if (!HudLayer.Ensure()) return false;
        VanillaHudStyle.TryHudFont(out font, out fontMaterial);

        root = HudUi.CenterHolder(HudLayer.Under, "BoscaliArLayer");
        lines = AvVector.Create(root, "World", 1600, HudGlow.Stroke, HudGlow.Alpha);
        fx = AvVector.Create(root, "Fx", 96, HudGlow.Stroke, HudGlow.Alpha);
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
        if (!show || own == null || root == null)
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
        ReadBeacons(own, frame, field);
        ReadLocks(now);
        ReadHits(own, frame, now);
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
                Vector3 v = own.rb != null ? own.rb.velocity : Vector3.zero;
                waypointSeconds = WaypointCue.Seconds(waypointRange, (dx * v.x + dz * v.z) / waypointRange);
                int n = WaypointCue.Format(buf, waypointLeg, waypointRange, units, waypointSeconds);
                if (waypointLength != n || !buf.AsSpan(0, n).SequenceEqual(waypointText.AsSpan(0, n)))
                {
                    System.Array.Copy(buf, waypointText, n);
                    waypointLength = n;
                    waypointKey--;
                }
            }
        }
        DamageState d = frame.Damage;
        if (field != null && field.center != null && ArRules.HomeWanted(frame.Fuel.Joker, frame.Fuel.Bingo, d.Flags, d.EnginesOut, d.DetachedRatio))
            home = field;
        if (ScopeBus.TryRead(out ObjectiveScope o) && o.Id != 0 && o.HasMarker)
        {
            Vector3 at = own.transform.position.ToGlobalPosition().AsVector3();
            float dx = o.X - at.x, dz = o.Z - at.z;
            if (dx * dx + dz * dz > ArRules.ObjectiveMinM * ArRules.ObjectiveMinM)
            {
                objectiveOn = true;
                if (o.Id != objectiveId || o.X != objectiveX || o.Z != objectiveZ) objectiveY = Ground(o.X, o.Z);
                objectiveId = o.Id;
                objectiveX = o.X;
                objectiveZ = o.Z;
            }
        }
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

    private void ReadHits(Aircraft own, BoardFrame frame, float now)
    {
        if (own != damageAircraft)
        {
            damageAircraft = own;
            lastDamage = frame.Damage;
            return;
        }
        if (showFx && ArRules.IsHit(lastDamage, frame.Damage) && now - glitchAt >= ArRules.GlitchGapS) Glitch(now);
        lastDamage = frame.Damage;
    }

    internal void Glitch(float now)
    {
        glitchAt = now;
        glitchSeed++;
    }

    public void Frame(MissileTracker tracker, ThreatWatch threats, float now, in HudView frameView)
    {
        if (root == null) return;
        bool show = on && aircraft != null && !aircraft.disabled;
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
        halfW = view.CanvasSize.x / k * 0.5f;
        halfH = 540f;

        VanillaHudStyle.Palette palette = VanillaHudStyle.Colours;
        bool calm = AvFxDriver.ReducedMotion;
        AvQuadBuffer b = lines.Buffer, f = fx.Buffer;
        b.Clear();
        f.Clear();
        labelPool.BeginFrame();
        Vector3 eye = view.Eye;

        PaintBeacons(b, palette, eye);
        PaintMissiles(b, palette, tracker, threats);
        PaintSpins(f, palette, eye, now, calm);
        PaintGlitch(f, palette, now, calm);

        labelPool.EndFrame();
        lines.Commit();
        fx.Commit();
        var jitter = new Vector2(Jitter(now), 0f);
        if (root.anchoredPosition != jitter) root.anchoredPosition = jitter;
    }

    private void PaintBeacons(AvQuadBuffer b, VanillaHudStyle.Palette palette, Vector3 eye)
    {
        if (!showBeacons) return;
        if (waypointLeg != 0) PaintWaypoint(b, palette.AllClear.ToRgba());
        if (home != null && home.center != null)
        {
            Vector3 at = home.center.position;
            float far = Vector3.Distance(eye, at);
            Rgba ink = HudInk.Range(palette.AllClear.ToRgba(), far);
            if (Pillar(b, at, ink, far, true, out float x, out float y))
                NavigationLabel(x, y, 4_000_000, ink, "HOME ", at);
        }
        if (objectiveOn)
        {
            Vector3 at = new GlobalPosition(objectiveX, objectiveY, objectiveZ).ToLocalPosition();
            float far = Vector3.Distance(eye, at);
            Rgba ink = HudInk.Range(palette.Warning.ToRgba(), far);
            if (Pillar(b, at, ink, far, false, out float x, out float y))
                NavigationLabel(x, y, 5_000_000, ink, "OBJ ", at);
        }
    }

    private void PaintWaypoint(AvQuadBuffer b, Rgba ink)
    {
        Vector3 at = new GlobalPosition(waypoint.X, waypoint.Altitude, waypoint.Z).ToLocalPosition();
        float half = Mathf.Min(108f, waypointLength * 4.65f + 9f);
        bool visible = Project(at, out float x, out float y) && Mathf.Abs(x) < halfW - 20f && Mathf.Abs(y) < halfH - 28f;
        float labelX, labelY;
        if (visible)
        {
            // An open gate leaves the flight marker readable when the leg is straight ahead.
            Rgba mark = ink.WithAlpha(Mathf.Max(.60f, HudFraming.NavigationOpacity(x, y)));
            for (int side = -1; side <= 1; side += 2)
            {
                AvStrokes.Line(b, x + side * 5f, y + 9f, x + side * 12f, y, Standard, mark);
                AvStrokes.Line(b, x + side * 12f, y, x + side * 5f, y - 9f, Standard, mark);
            }
            labelX = Mathf.Clamp(x, -halfW + 112f, halfW - 112f);
            labelY = y > halfH - 65f ? y - 42f : y + 18f;
            if (Mathf.Abs(x) < 345f && Mathf.Abs(y) < 110f)
            {
                // Lift the label clear of the speed/altitude columns and the pitch ladder.
                // Leave a dead zone so small heading corrections do not bounce the
                // callout across the nose as the aircraft settles onto the route.
                if (Mathf.Abs(x) > 48f) waypointLeft = x < 0f;
                float side = waypointLeft ? -1f : 1f;
                labelX = side * Mathf.Min(300f, halfW - 112f);
                labelY = 132f;
                float tip = labelX - side * half;
                AvStrokes.Line(b, x + side * 14f, y + 8f, tip - side * 14f, labelY, Wire, ink.WithAlpha(.68f));
                AvStrokes.Line(b, tip - side * 14f, labelY, tip, labelY, Standard, ink);
            }
        }
        else
        {
            // Work in camera space even behind the near plane, where the projected x reverses.
            Vector3 local = view.Cam.transform.InverseTransformPoint(at);
            bool vertical = local.z > 0f && Mathf.Abs(local.y) > Mathf.Abs(local.x);
            float side = local.x < 0f ? -1f : 1f;
            float edge = Mathf.Min(halfW - 32f, 690f);
            float angle = vertical ? (local.y < 0f ? -90f : 90f) : (side < 0f ? 180f : 0f);
            float ax = vertical ? 0f : side * edge, ay = vertical ? Mathf.Sign(local.y) * 366f : 106f;
            AvStrokes.Chevron(b, ax, ay, 9f, angle, Bold, ink);
            labelX = vertical ? 0f : ax - side * (half + 15f);
            labelY = vertical ? ay - Mathf.Sign(ay) * 28f - 12f : ay - 12f;
        }
        // A faint wash lifts the letters over clouds and falls away above the leader.
        Rgba low = HudInk.TextEdge.WithAlpha(.33f), high = HudInk.TextEdge.WithAlpha(.09f);
        b.Add(labelX - half, labelY, labelX + half, labelY, labelX + half, labelY + 24f, labelX - half, labelY + 24f,
            low, low, high, high);
        AvStrokes.Line(b, labelX - half, labelY, labelX + half, labelY, Wire, ink);
        LabelSlot slot = NextLabel(labelX, labelY + 3f, HudInk.Hi(ink), HudType.Value);
        if (slot == null || slot.Key == waypointKey) return;
        slot.Key = waypointKey;
        slot.Text.SetText(waypointText, 0, waypointLength);
    }

    private void NavigationLabel(float x, float y, int key, Rgba ink, string text, Vector3 at)
    {
        float line = y + 12f;
        float alpha = HudFraming.NavigationOpacity(x, line);
        LabelDistance(x, line, key, ink.WithAlpha(ink.A * alpha), text, Vector3.Distance(aircraft.transform.position, at));
    }

    private static float PillarHeight(float distance) => Mathf.Clamp(distance * 0.045f, PillarM, 6000f);

    private bool Pillar(AvQuadBuffer b, Vector3 foot, Rgba ink, float far, bool diamond, out float tx, out float ty)
    {
        Ring(b, foot, Mathf.Clamp(far * 0.008f, 35f, 300f), Wire, ink.WithAlpha(ink.A * HudInk.LineLow));
        float height = PillarHeight(far);
        Vector3 top = foot + Vector3.up * height;
        Seg(b, foot, top, Bold, ink);
        for (int t = 1; t <= 3; t++)
            if (Project(foot + Vector3.up * (height * t / 4f), out float x, out float y))
                AvStrokes.Line(b, x - 5f, y, x + 5f, y, Wire, ink.WithAlpha(ink.A * 0.7f));
        if (!Project(top, out tx, out ty)) return false;
        AvStrokes.Diamond(b, tx, ty, 7f, Standard, ink);
        if (diamond) AvStrokes.Diamond(b, tx, ty, 2.5f, Bold, ink);
        else AvStrokes.Fill(b, tx - 1.5f, ty - 1.5f, 3f, 3f, ink);
        return true;
    }

    private void PaintMissiles(AvQuadBuffer b, VanillaHudStyle.Palette palette, MissileTracker tracker, ThreatWatch threats)
    {
        if (!showMissiles) return;
        int ownShown = 0;
        Rgba ink = palette.AllClear.ToRgba();
        IReadOnlyList<Missile> own = tracker.Missiles;
        for (int i = 0; i < own.Count && ownShown < 4; i++)
        {
            Missile m = own[i];
            if (m == null || m.disabled) continue;
            Vector3 pos = m.transform.position;
            Vector3 velocity = m.rb != null ? m.rb.velocity : Vector3.zero;
            if (Project(pos, out float mx, out float my) && Project(pos + velocity * 0.2f, out float ax, out float ay))
                AvStrokes.Chevron(b, mx, my, 9f, Mathf.Atan2(ay - my, ax - mx) * Mathf.Rad2Deg, 1.8f, ink);
            Unit target = m.target;
            if (target != null && !target.disabled)
            {
                bool first = true;
                for (int j = 0; j < i; j++) if (own[j] != null && own[j].target == target) first = false;

                bool boxed = Anchor(target, out float tx, out float ty, out float half, out Vector3 to);
                float range = Vector3.Distance(pos, to);
                Vector3 targetVelocity = target.rb != null ? target.rb.velocity : Vector3.zero;
                float closure = range > 1f ? Vector3.Dot(velocity - targetVelocity, (to - pos) / range) : 0f;
                Rgba near = Ramp(ink, target, Vector3.Distance(view.Eye, to));
                DashedSeg(b, pos, to, near.WithAlpha(near.A * 0.55f));
                if (first && boxed)
                {
                    float r = half + 4f;
                    AvStrokes.Ring(b, tx, ty, r, 32, Standard, near);
                    AvStrokes.Line(b, tx + r, ty, tx + r + 4f, ty, Wire, near);
                    AvStrokes.Line(b, tx - r, ty, tx - r - 4f, ty, Wire, near);
                    AvStrokes.Line(b, tx, ty + r, tx, ty + r + 4f, Wire, near);
                    AvStrokes.Line(b, tx, ty - r, tx, ty - r - 4f, Wire, near);
                    if (closure > 5f)
                    {
                        int seconds = Mathf.Clamp(Mathf.CeilToInt(range / closure), 0, 99);
                        Label(tx + r + 48f, ty - 7f, 6_000_000 + i * 1000 + seconds, near, "IMPACT ", seconds, "S");
                    }
                }
            }
            ownShown++;
        }

        Rgba alert = palette.Alert.ToRgba();
        Vector3 ownPos = aircraft.transform.position;
        Vector3 ownVel = aircraft.rb != null ? aircraft.rb.velocity : Vector3.zero;
        int n = threats.LiveMissiles(inbound, inboundNumbers);
        for (int i = 0; i < n && i < InboundMax; i++)
        {
            Missile m = inbound[i];
            if (m == null) continue;
            Vector3 pos = m.transform.position;
            if (!Project(pos, out float x, out float y)) continue;
            Vector3 velocity = m.rb != null ? m.rb.velocity : Vector3.zero;
            Vector3 leadEnd = pos + velocity * InboundLeadS;
            Seg(b, pos, leadEnd, Standard, alert.WithAlpha(HudInk.LineMid));
            if (Project(leadEnd, out float lx, out float ly))
                AvStrokes.Chevron(b, lx, ly, 7f, Mathf.Atan2(ly - y, lx - x) * Mathf.Rad2Deg, Standard, alert);
            AvStrokes.Diamond(b, x, y, 10f, Standard, alert);
            Vector3 rel = pos - ownPos;
            float range = rel.magnitude;
            float closure = range > 1f ? -Vector3.Dot(velocity - ownVel, rel / range) : float.NaN;
            float tti = ThreatWatch.Tti(range, closure, velocity.magnitude);
            int seconds = float.IsFinite(tti) ? Mathf.Clamp(Mathf.CeilToInt(tti), 0, 999) : -1;
            LabelMissile(x, y + 14f, inboundNumbers[i], seconds, alert);
        }
        System.Array.Clear(inbound, 0, inbound.Length);
    }

    private void PaintSpins(AvQuadBuffer f, VanillaHudStyle.Palette palette, Vector3 eye, float now, bool calm)
    {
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
            AvStrokes.Arc(f, x, y, r, angle - 45f, angle + 45f, 12, HudStroke.Standard, c);
            AvStrokes.Arc(f, x, y, r, angle + 135f, angle + 225f, 12, HudStroke.Standard, c);
        }
    }

    private void PaintGlitch(AvQuadBuffer f, VanillaHudStyle.Palette palette, float now, bool calm)
    {
        float age = now - glitchAt;
        if (!showFx || age < 0f || age >= ArRules.GlitchS) return;
        float life = 1f - age / ArRules.GlitchS;
        Rgba ink = palette.Alert.ToRgba();
        if (calm)
        {
            AvStrokes.Line(f, -halfW, halfH - 3f, halfW, halfH - 3f, HudStroke.Hairline, ink.WithAlpha(0.35f * life));
            return;
        }

        for (int i = 0; i < ArRules.GlitchBars; i++)
        {
            ArRules.Bar(glitchSeed, i, out float share, out _);
            float y = -halfH + share * halfH * 2f + ArRules.Noise(glitchSeed, (int)(age * 30f) + i) * 6f;
            AvStrokes.Line(f, -halfW, y, halfW, y, HudStroke.Hairline, ink.WithAlpha(0.3f * life));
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
        if (!m.image.isActiveAndEnabled) return Project(world, out x, out y);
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

    private void DashedSeg(AvQuadBuffer b, Vector3 a, Vector3 c, Rgba ink)
    {
        if (!view.Clip(a, c, out Vector2 p, out Vector2 q)) return;
        AvStrokes.DashedLine(b, p.x / k, p.y / k, q.x / k, q.y / k, 6f, 5f, 1.4f, ink);
    }

    private static Vector3[] BuildUnitRing()
    {
        var points = new Vector3[BeaconRingSegments];
        for (int i = 0; i < BeaconRingSegments; i++)
        {
            float a = i * Mathf.PI * 2f / BeaconRingSegments;
            points[i] = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
        }
        return points;
    }

    private void Ring(AvQuadBuffer b, Vector3 centre, float radius, float width, Rgba ink)
    {
        Vector3 previous = centre + UnitRing[BeaconRingSegments - 1] * radius;
        for (int i = 0; i < BeaconRingSegments; i++)
        {
            Vector3 next = centre + UnitRing[i] * radius;
            Seg(b, previous, next, width, ink);
            previous = next;
        }
    }

    private void LabelMissile(float x, float y, int number, int seconds, Rgba ink)
    {
        LabelSlot s = NextLabel(x, y, ink, TopCentre.LabelPt);
        int key = 7_000_000 + number * 1024 + (seconds >= 0 ? seconds + 1 : 0);
        if (s == null || s.Key == key) return;
        s.Key = key;
        int n = AvNumFormat.Append(buf, 0, "M");
        n = AvNumFormat.Write(buf, n, number, 0);
        if (seconds >= 0)
        {
            n = AvNumFormat.Append(buf, n, " ");
            n = AvNumFormat.Write(buf, n, seconds, 0);
            n = AvNumFormat.Append(buf, n, "S");
        }
        s.Text.SetText(buf, 0, n);
    }

    private void Label(float x, float y, int key, Rgba ink, string head, int number, string tail, float size = TopCentre.LabelPt)
    {
        LabelSlot s = NextLabel(x, y, ink, size);
        if (s == null || s.Key == key) return;
        s.Key = key;
        int n = AvNumFormat.Append(buf, 0, head);
        if (number >= 0)
        {
            n = AvNumFormat.Write(buf, n, number, 0);
            n = AvNumFormat.Append(buf, n, tail);
        }
        s.Text.SetText(buf, 0, n);
    }

    private void LabelDistance(float x, float y, int keyBase, Rgba ink, string head, float metres, float size = TopCentre.LabelPt)
    {
        LabelSlot s = NextLabel(x, y, ink, size);
        if (s == null) return;
        int key = keyBase + Mathf.Clamp(Mathf.RoundToInt(metres / 100f), 0, 49_999) * 2 + (units == AvUnits.Imperial ? 1 : 0);
        if (s.Key == key) return;
        s.Key = key;
        int n = AvNumFormat.Append(buf, 0, head);
        n = AvUnitTable.DistanceReading(buf, n, metres, units);
        for (int i = head.Length; i < n; i++) buf[i] = char.ToUpperInvariant(buf[i]);
        s.Text.SetText(buf, 0, n);
    }

    private LabelSlot NextLabel(float x, float y, Rgba ink, float size)
    {
        LabelSlot s = labelPool.Rent();
        if (s == null) return null;
        TextMeshProUGUI t = s.Text;
        if (t.fontSize != size) t.fontSize = size;
        var at = new Vector2(x, y);
        if (t.rectTransform.anchoredPosition != at) t.rectTransform.anchoredPosition = at;
        AvBind.Color(t, new Color(ink.R, ink.G, ink.B, ink.A));
        return s;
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
        System.Array.Clear(spinUnits, 0, SpinMax);
        damageAircraft = null;
    }
}
