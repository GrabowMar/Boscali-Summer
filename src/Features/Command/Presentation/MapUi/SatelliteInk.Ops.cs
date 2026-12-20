using System;
using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Command.Presentation.MapUi;

internal sealed partial class SatelliteInk
{
    private const int MaxOpsCallouts = 16;
    private static readonly Color32 ReadyGreen = new Color32(72, 224, 148, 255);
    private static readonly Color32 HostileRed = new Color32(244, 78, 72, 255);

    private readonly SupportMapPlot plot = new();
    private readonly (Vector2 Point, WarOpsBaseView Base)[] baseMarks = new (Vector2, WarOpsBaseView)[32];
    private readonly OpsCalloutBadge[] opsCallouts = new OpsCalloutBadge[MaxOpsCallouts];
    private RectTransform opsCalloutRoot;
    private int activeOpsCallouts;
    private float sampleAt, sampledTime = -1f;

    internal int OpsLinkCount { get; private set; }
    internal int OpsBaseCount { get; private set; }
    internal int OpsLaunchSeconds { get; private set; }
    internal bool AwaitingPass { get; private set; }

    private sealed class OpsCalloutBadge
    {
        public RectTransform Root;
        public AvFrame Frame;
        public TMP_Text Label;
        public bool Active;
    }

    private sealed class OpsCalloutGuard : MonoBehaviour
    {
        private void LateUpdate()
        {
            if (SatelliteOverlay.Mode != SatelliteMode.Ops || !DynamicMap.mapMaximized)
                gameObject.SetActive(false);
        }
    }

    private float ChartTime(float now)
    {
        if (sampledTime != now) { sampleAt = Time.time; sampledTime = now; }
        return now + Mathf.Clamp(Time.time - sampleAt, 0f, 1.5f);
    }

    private static Color32 Fade(Color32 ink, byte opacity) { ink.a = opacity; return ink; }

    private void BeginOpsCallouts()
    {
        if (opsCalloutRoot == null && rectTransform != null)
        {
            opsCalloutRoot = AvLay.Child(rectTransform, "OpsReliefCallouts");
            AvLay.Fill(opsCalloutRoot);
            CanvasGroup cg = opsCalloutRoot.gameObject.AddComponent<CanvasGroup>();
            cg.blocksRaycasts = false;
            cg.interactable = false;
            opsCalloutRoot.gameObject.AddComponent<OpsCalloutGuard>();
            for (int i = 0; i < MaxOpsCallouts; i++)
            {
                RectTransform rt = AvLay.Child(opsCalloutRoot, "OpsCallout" + i.ToString(CultureInfo.InvariantCulture));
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
                opsCallouts[i] = new OpsCalloutBadge { Root = rt, Frame = frame, Label = label };
            }
        }
        activeOpsCallouts = 0;
        if (opsCalloutRoot != null)
        {
            AvBind.Active(opsCalloutRoot, true);
            for (int i = 0; i < MaxOpsCallouts; i++)
            {
                OpsCalloutBadge b = opsCallouts[i];
                if (b != null && b.Active)
                {
                    b.Active = false;
                    AvBind.Active(b.Root, false);
                }
            }
        }
    }

    private void AddOpsCallout(Vector2 localPt, string text, Color32 accent)
    {
        if (opsCalloutRoot == null || activeOpsCallouts >= MaxOpsCallouts || string.IsNullOrEmpty(text)) return;
        if (!InView(localPt)) return;
        OpsCalloutBadge b = opsCallouts[activeOpsCallouts++];
        if (b == null) return;
        if (!b.Active)
        {
            b.Active = true;
            AvBind.Active(b.Root, true);
        }
        AvText.Set(b.Label, text);
        float w = Mathf.Clamp(AvText.Width(b.Label) + 14f, 48f, 220f);
        b.Root.localScale = new Vector3(pixel, pixel, 1f);
        b.Root.localPosition = new Vector3(localPt.x, localPt.y, 0f);
        b.Root.sizeDelta = new Vector2(w, 18f);
        b.Frame.Paint(AvInk.Ground.WithAlpha(0.92f), accent);
        b.Frame.SetLeftBar(2f, accent);
        b.Label.color = AvInk.Ink;
    }

    private static string OpsClock(float s)
    {
        int t = Mathf.CeilToInt(Mathf.Max(0f, s));
        return (t / 60).ToString(CultureInfo.InvariantCulture) + ":" + (t % 60).ToString("00", CultureInfo.InvariantCulture);
    }

    private void Network(byte side)
    {
        WarSnapshotView snapshot = WarState.Snapshot;
        Color32 ink = FamilyInk(WarOpsFamily.Cyber);
        for (int i = 0; i < snapshot.Links.Count && OpsLinkCount < 48 && strokes.Count < 1100; i++)
        {
            WarLinkView link = snapshot.Links[i];
            if (!WarMapRoute.TryZone(in snapshot, link.ZoneA, out WarZoneView a) || a.Owner != side ||
                !WarMapRoute.TryZone(in snapshot, link.ZoneB, out WarZoneView b) || b.Owner != side ||
                !Project(a.X, a.Z, out Vector2 start) || !Project(b.X, b.Z, out Vector2 end)) continue;
            int before = strokes.Count;
            if (link.IsContested) Dash(start, end, Fade(SatelliteOverlay.Gold, 130));
            else Add(start, end, 1.25f, Fade(ink, (byte)(link.SupplyFlow > 0f ? 150 : 85)));
            if (before == strokes.Count) continue;
            OpsLinkCount++;
            if (InView(start)) Node(start, 3f, ink);
            if (InView(end)) Node(end, 3f, ink);
        }
        if (OpsLinkCount > 0) DrawnOpsMask |= 1 << (int)WarOpsFamily.Cyber;
    }

    private void Bases(byte side)
    {
        BeginOpsCallouts();
        if (plot.Home is WarPoint home && Project(home.X, home.Z, out Vector2 gate))
        {
            for (int i = 0; i < plot.Trucks.Count && i < 10; i++)
            {
                WarPoint truck = plot.Trucks[i];
                if (!Project(truck.X, truck.Z, out Vector2 at) || (at - gate).sqrMagnitude < 225f * pixel * pixel) continue;
                Dash(at, gate, Fade(SatelliteOverlay.Gold, 180));
                Box(at, 3.8f, SatelliteOverlay.Gold);
            }
        }
        IReadOnlyList<WarOpsBaseView> bases = WarState.OpsBases;
        bool overview = !SatelliteOverlay.FocusedFamily.HasValue;
        for (int i = 0; i < bases.Count && OpsBaseCount < baseMarks.Length; i++)
        {
            WarOpsBaseView b = bases[i];
            bool hostile = b.Side != side;
            if (!b.Own && (!overview || hostile && !b.Tracked)) continue;
            if (!Project(b.X, b.Z, out Vector2 p) || !InView(p)) continue;
            bool transit = b.Phase == WarOpsBasePhase.Moving || b.Inbound > 0;
            Color32 ink = hostile ? SatelliteOverlay.Hostile :
                b.Phase == WarOpsBasePhase.Wrecked ? Fade(SatelliteOverlay.Neutral, 150) :
                !b.Own ? Fade(SatelliteOverlay.Friendly, 185) : transit ? SatelliteOverlay.Gold : LandingZoneInk;
            if (b.Own && b.Phase != WarOpsBasePhase.Wrecked)
            {
                DrawBaseFootprint(in b, p, ink);
                if (transit) Pulse(p, Time.time * .65f, ink);
                AddOpsCallout(p + new Vector2(14f, 12f) * pixel,
                    b.Phase == WarOpsBasePhase.Moving ? "FOB · MOVING" : "FOB · L" + b.Core, ink);
            }
            DrawBaseGlyph(p, b.Heading, hostile ? -1 : b.Core, ink);
            baseMarks[OpsBaseCount++] = (p, b);
        }

        if (SatelliteOverlay.SupportsOps(WarOpsFamily.Fires) && !SupportFrontState.OpsWithoutFob)
        {
            IReadOnlyList<WarOpsSiteView> allSites = WarState.OpsSites;
            Color32 firesInk = Fade(FamilyInk(WarOpsFamily.Fires), 75);
            for (int i = 0; i < allSites.Count && i < 128; i++)
            {
                WarOpsSiteView fs = allSites[i];
                if (fs.Side == side && fs.Alive && fs.Kind == WarOpsSiteKind.Artillery)
                    Range(new Vector3(fs.X, 0f, fs.Z), 22000f, firesInk, true);
            }
        }
        DrawAimReticle(side, ChartTime(WarState.GameTime));
    }

    private void DrawBaseFootprint(in WarOpsBaseView b, Vector2 center, Color32 ink)
    {
        const float radius = WarOpsBaseView.FootprintM;
        if (!Project(b.X + radius, b.Z, out Vector2 east) || !Project(b.X, b.Z + radius, out Vector2 north)) return;
        if (Mathf.Max((east - center).sqrMagnitude, (north - center).sqrMagnitude) >= 81f * pixel * pixel)
            Range(new Vector3(b.X, 0f, b.Z), radius, ink, b.Phase != WarOpsBasePhase.Online);
    }

    /// <summary>Open truck-laager FOB cluster glyph + heading arrow + core tier pips.</summary>
    private void DrawBaseGlyph(Vector2 center, float headingDeg, int core, Color32 ink)
    {
        float r = 8.4f * pixel;
        float baseRad = headingDeg * Mathf.Deg2Rad;
        float cr = Mathf.Cos(baseRad), sr = Mathf.Sin(baseRad);
        Vector2 x = Vector2.right * pixel, y = Vector2.up * pixel;
        // Open dashed camp ring (never a closed wall) + 4 dispersed truck-pad marks.
        for (int i = 0; i < 8; i++)
        {
            float a0 = baseRad + i * (Mathf.PI * 0.25f);
            float a1 = a0 + Mathf.PI * 0.14f;
            Add(center + new Vector2(Mathf.Sin(a0), Mathf.Cos(a0)) * r,
                center + new Vector2(Mathf.Sin(a1), Mathf.Cos(a1)) * r, 1.4f, Fade(ink, 175));
        }
        Box(center + new Vector2(-5.0f * cr + 2.8f * sr, 5.0f * sr + 2.8f * cr) * pixel, 1.8f, ink);
        Box(center + new Vector2(5.2f * cr + 2.4f * sr, -5.2f * sr + 2.4f * cr) * pixel, 1.8f, ink);
        Box(center + new Vector2(-4.8f * cr - 3.2f * sr, 4.8f * sr - 3.2f * cr) * pixel, 1.8f, ink);
        Box(center + new Vector2(4.9f * cr - 3.0f * sr, -4.9f * sr - 3.0f * cr) * pixel, 1.8f, ink);

        Vector2 fwd = new Vector2(sr, cr);
        Add(center + fwd * r, center + fwd * (r + 5.5f * pixel), 1.7f, ink);
        Arrow(center + fwd * (r + 6f * pixel), fwd, ink);

        // Inner CP cross
        Add(center - x * 2.8f, center + x * 2.8f, 1.4f, ink);
        Add(center - y * 2.8f, center + y * 2.8f, 1.4f, ink);

        if (core < 0) return;
        for (int level = 0; level < 3; level++)
        {
            Vector2 tick = center + x * (level - 1) * 4.6f - y * 13f;
            Add(tick - x * 1.4f, tick + x * 1.4f, level < core ? 2.8f : 1.2f, level < core ? ink : Fade(ink, 85));
        }
    }

    private int NearestBase(Vector2 at, float radius)
    {
        int closest = -1;
        float distance = radius * radius;
        for (int i = 0; i < OpsBaseCount; i++)
        {
            float sq = (at - baseMarks[i].Point).sqrMagnitude;
            if (sq < distance) { closest = i; distance = sq; }
        }
        return closest;
    }

    private bool NearBase(Vector2 at, float radius, out Vector2 point)
    {
        int i = NearestBase(at, radius);
        point = i >= 0 ? baseMarks[i].Point : default;
        return i >= 0;
    }

    internal bool InspectBase(Vector2 at, out WarOpsBaseView fob)
    {
        int i = NearestBase(at, 12f * pixel);
        fob = i >= 0 ? baseMarks[i].Base : default;
        return i >= 0;
    }

    private void SpaceLayer(IReadOnlyList<WarOpsSiteView> sites, byte side, float now, float clock)
    {
        if (plot.Launch is { } launch)
        {
            OpsLaunchSeconds = Mathf.Max(1, Mathf.CeilToInt(launch.End - clock));
            if (Project(launch.At.X, launch.At.Z, out Vector2 origin))
            {
                int before = strokes.Count;
                Ascent(origin, Mathf.InverseLerp(launch.Start, launch.End, clock), FamilyInk(WarOpsFamily.Space));
                if (before != strokes.Count) { OpsMissionCount++; OpsEffectCount++; DrawnOpsMask |= 1 << (int)WarOpsFamily.Space; }
            }
        }
        var orbit = SupportMapMode.ReadOrbit;
        if (orbit == null) return;
        for (int i = 0; i < sites.Count && i < 256; i++)
        {
            WarOpsSiteView s = sites[i];
            if (!s.Alive || s.Kind != WarOpsSiteKind.Satellite || s.Side == 0) continue;
            bool friendly = s.Side == side;
            Color32 ink = friendly ? FamilyInk(WarOpsFamily.Space) : SatelliteOverlay.Hostile;
            bool overhead = orbit(s.Side, clock, out WarPoint start, out WarPoint end, out WarPoint fix, out float footprint);
            if (friendly) AwaitingPass = !overhead;
            int beforeStrokes = strokes.Count, beforeFills = fills.Count;
            DrawOrbitCorridor(start, end, footprint * 0.45f, overhead, ink);

            bool inPass = false;
            Vector2 raised = default;
            if (overhead && Project(fix.X, fix.Z, out Vector2 ground))
            {
                raised = ground + Vector2.up * 54f * pixel;
                inPass = true;

                // Sensor ground footprint (both friendly and hostile, subtler for hostile)
                float footPx = 18f * pixel;
                if (Project(fix.X + footprint, fix.Z, out Vector2 eastFoot))
                    footPx = (eastFoot - ground).magnitude;
                if (footPx > 3f * pixel)
                    FillDisc(ground, footPx, Fade(ink, (byte)(friendly ? 16 : 12)));
                Range(new Vector3(fix.X, 0f, fix.Z), footprint, Fade(ink, (byte)(friendly ? 155 : 120)), true);
                if (friendly) Downlinks(sites, side, raised, clock);

                // Oriented translucent nadir scan cone aligned perpendicular to ground track
                Vector2 trackPerp = Vector2.right;
                if (Project(start.X, start.Z, out Vector2 trA) && Project(end.X, end.Z, out Vector2 trB) && (trB - trA).sqrMagnitude > 1f)
                {
                    Vector2 trDir = (trB - trA).normalized;
                    trackPerp = new Vector2(-trDir.y, trDir.x);
                }
                float coneHalf = Mathf.Clamp(footPx * 0.48f, 12f * pixel, 44f * pixel);
                Vector2 edgeL = ground - trackPerp * coneHalf;
                Vector2 edgeR = ground + trackPerp * coneHalf;
                AddTri(raised, edgeL, edgeR, Fade(ink, 48), Fade(ink, 6), Fade(ink, 6));
                Add(raised, edgeL, 1.0f, Fade(ink, 115));
                Add(raised, edgeR, 1.0f, Fade(ink, 115));

                Node(ground, 4.0f, ink);
                Dash(ground, raised, Fade(ink, 155));
                if (InView(raised))
                {
                    if (friendly && OpsSiteCount < opsMarks.Length) opsMarks[OpsSiteCount++] = (raised, raised, s);
                    else Orbiter(raised, ink);
                    AddOpsCallout(raised + new Vector2(18f, 8f) * pixel, friendly ? "RECON SAT" : "ENEMY SAT", ink);
                }
            }
            if (strokes.Count != beforeStrokes || fills.Count != beforeFills) { OpsEffectCount++; DrawnOpsMask |= 1 << (int)s.Family; }
            if (friendly && s.ActiveUntil > now) Mission(in s, raised, inPass, clock);
        }
    }

    private void DrawOrbitCorridor(WarPoint start, WarPoint end, float swathHalfM, bool overhead, Color32 ink)
    {
        float dx = end.X - start.X, dz = end.Z - start.Z;
        float len = Mathf.Sqrt(dx * dx + dz * dz);
        if (len > 1f)
        {
            float nx = -dz / len * swathHalfM, nz = dx / len * swathHalfM;
            const int segs = 10;
            float centerMaxA = overhead ? 24f : 11f;
            float edgeMaxA = overhead ? 6f : 3f;
            float borderMaxA = overhead ? 76f : 42f;
            for (int i = 0; i < segs; i++)
            {
                float t0 = i / (float)segs, t1 = (i + 1) / (float)segs;
                float f0 = Mathf.Clamp01(Mathf.Min(t0, 1f - t0) / 0.16f);
                float f1 = Mathf.Clamp01(Mathf.Min(t1, 1f - t1) / 0.16f);
                float x0 = Mathf.Lerp(start.X, end.X, t0), z0 = Mathf.Lerp(start.Z, end.Z, t0);
                float x1 = Mathf.Lerp(start.X, end.X, t1), z1 = Mathf.Lerp(start.Z, end.Z, t1);
                if (Project(x0, z0, out Vector2 c0) && Project(x1, z1, out Vector2 c1) &&
                    Project(x0 + nx, z0 + nz, out Vector2 l0) && Project(x1 + nx, z1 + nz, out Vector2 l1) &&
                    Project(x0 - nx, z0 - nz, out Vector2 r0) && Project(x1 - nx, z1 - nz, out Vector2 r1))
                {
                    Color32 cc0 = Fade(ink, (byte)(centerMaxA * f0));
                    Color32 cc1 = Fade(ink, (byte)(centerMaxA * f1));
                    Color32 ec0 = Fade(ink, (byte)(edgeMaxA * f0));
                    Color32 ec1 = Fade(ink, (byte)(edgeMaxA * f1));
                    AddQuad(l0, l1, c1, c0, ec0, ec1, cc1, cc0);
                    AddQuad(c0, c1, r1, r0, cc0, cc1, ec1, ec0);

                    byte borderA = (byte)(borderMaxA * Mathf.Max(f0, f1));
                    if (borderA >= 12)
                    {
                        Dash(l0, l1, Fade(ink, borderA));
                        Dash(r0, r1, Fade(ink, borderA));
                    }
                }
            }
        }
        if (Project(start.X, start.Z, out Vector2 a) && Project(end.X, end.Z, out Vector2 b))
        {
            if (overhead) Dash(a, b, Fade(ink, 155));
            else Dash(a, b, Fade(ink, 95));
            for (int k = 1; k <= 3; k++)
                Arrow(Vector2.Lerp(a, b, k * 0.25f), b - a, Fade(ink, (byte)(overhead ? 200 : 130)));
            // 30s pass-time tick marks along track
            Vector2 dir = (b - a).normalized;
            Vector2 norm = new Vector2(-dir.y, dir.x);
            float[] stations = { 10f / 39.6f, 20f / 39.6f, 30f / 39.6f };
            for (int i = 0; i < stations.Length; i++)
            {
                Vector2 pt = Vector2.Lerp(a, b, stations[i]);
                float tickLen = (i == 2 ? 6.5f : 4.0f) * pixel;
                Add(pt - norm * tickLen, pt + norm * tickLen, i == 2 ? 1.8f : 1.15f, Fade(ink, (byte)(i == 2 ? 210 : 140)));
            }
        }
    }

    private void Downlinks(IReadOnlyList<WarOpsSiteView> sites, byte side, Vector2 raised, float clock)
    {
        Color32 ink = FamilyInk(WarOpsFamily.Space);
        for (int i = 0; i < sites.Count && i < 256 && strokes.Count < 1400; i++)
        {
            WarOpsSiteView s = sites[i];
            if (s.Side != side || !s.Alive || s.Kind != WarOpsSiteKind.LaunchPad || !Project(s.X, s.Z, out Vector2 pad)) continue;
            int before = strokes.Count;
            Add(pad, raised, 1.15f, Fade(ink, 145));
            if (strokes.Count == before) continue;
            OpsLinkCount++;
            Vector2 packet = Vector2.Lerp(raised, pad, Mathf.Repeat(clock * .36f, 1f));
            Add(packet, packet + (pad - raised).normalized * (7.5f * pixel), 2.6f, ink);
        }
    }

    private void Orbiter(Vector2 p, Color32 ink)
    {
        // Crisp tactical reconnaissance satellite: central spacecraft bus, twin framed solar wings, nadir optics dish.
        Vector2 x = new Vector2(.95f, .31f) * pixel, y = new Vector2(-x.y, x.x);
        Color32 panelFill = Fade(ink, 62);
        Color32 busFill = new Color32(14, 22, 28, 220);

        // Twin solar array wings (filled translucent quad + crisp border + 2 cell dividers each)
        for (int sign = -1; sign <= 1; sign += 2)
        {
            Vector2 inner = p + x * (sign * 5.2f);
            Vector2 outer = p + x * (sign * 16.5f);
            Vector2 halfH = y * 4.4f;
            Add(p + x * (sign * 3.5f), inner, 1.6f, ink);
            Vector2 q0 = inner - halfH, q1 = outer - halfH, q2 = outer + halfH, q3 = inner + halfH;
            AddQuad(q0, q1, q2, q3, panelFill, panelFill, panelFill, panelFill);
            Add(q0, q1, 1.3f, ink);
            Add(q1, q2, 1.3f, ink);
            Add(q2, q3, 1.3f, ink);
            Add(q3, q0, 1.3f, ink);
            for (int c = 1; c <= 2; c++)
            {
                Vector2 m = Vector2.Lerp(inner, outer, c / 3f);
                Add(m - halfH, m + halfH, 1.0f, Fade(ink, 175));
            }
        }

        // Central spacecraft bus
        Vector2 bx = x * 3.6f, by = y * 4.2f;
        Vector2 b0 = p - bx - by, b1 = p + bx - by, b2 = p + bx + by, b3 = p - bx + by;
        AddQuad(b0, b1, b2, b3, busFill, busFill, busFill, busFill);
        Add(b0, b1, 1.7f, ink);
        Add(b1, b2, 1.7f, ink);
        Add(b2, b3, 1.7f, ink);
        Add(b3, b0, 1.7f, ink);
        Add(p - x * 1.4f, p + x * 1.4f, 2.2f, ink);

        // Nadir optics dish beneath bus
        Vector2 dishL = p - x * 3.0f - y * 4.6f;
        Vector2 dishR = p + x * 3.0f - y * 4.6f;
        Vector2 dishTip = p - y * 7.4f;
        Add(dishL, dishTip, 1.4f, ink);
        Add(dishR, dishTip, 1.4f, ink);
    }

    private void Mission(in WarOpsSiteView s, Vector2 source, bool projected, float clock)
    {
        int before = strokes.Count;
        Color32 ink = FamilyInk(s.Family);
        float now = WarState.GameTime;
        float age = Mathf.Max(0f, clock - s.ActiveFrom);
        float rem = Mathf.Max(0f, s.ActiveUntil - now);

        if (s.ActiveAction == WarOpsActionId.AsatLaunch)
        {
            if (projected && age < 20f)
            {
                Ascent(source, age * .05f, ink);
                AddOpsCallout(source + new Vector2(12f, 12f) * pixel, "ASAT · " + OpsClock(rem), ink);
            }
        }
        else if (Project(s.TargetX, s.TargetZ, out Vector2 p))
        {
            if (s.ActiveAction == WarOpsActionId.TungstenRod)
            {
                if (s.Stage == 1)
                {
                    Vector2 head = p + Vector2.up * (1f - Mathf.Clamp01(age / 6f)) * (110f * pixel);
                    Add(p, head, 1.4f, Fade(ink, 180));
                    Add(head, head + Vector2.up * 18f * pixel, 3.2f, SatelliteOverlay.Gold);
                    Arrow(head, Vector2.down, SatelliteOverlay.Gold);
                    Range(new Vector3(s.TargetX, 0f, s.TargetZ), 3500f, HostileRed, false);
                    AddOpsCallout(p + new Vector2(12f, 10f) * pixel, "ROD IMPACT · " + Mathf.CeilToInt(Mathf.Max(0f, 6f - age)) + "s", HostileRed);
                }
                else
                {
                    Pulse(p, age, SatelliteOverlay.Gold);
                    Pulse(p, age + 0.5f, HostileRed);
                    AddOpsCallout(p + new Vector2(12f, 10f) * pixel, "ROD · " + OpsClock(rem), SatelliteOverlay.Gold);
                }
            }
            else if (s.Family == WarOpsFamily.Space)
            {
                float aoeM = s.ActiveAction == WarOpsActionId.MoverTracking ? 12000f : (s.Mode == 1 ? 18000f : 9000f);
                Range(new Vector3(s.TargetX, 0f, s.TargetZ), aoeM, ink, s.Stage == 1);
                if (s.Stage != 1)
                {
                    if (Project(s.TargetX + aoeM, s.TargetZ, out Vector2 east))
                    {
                        float rPx = (east - p).magnitude;
                        FillDisc(p, rPx, Fade(ink, 24));
                        float tIn = rPx * 0.85f, tOut = rPx * 1.12f;
                        Add(p + Vector2.right * tIn, p + Vector2.right * tOut, 1.8f, ink);
                        Add(p - Vector2.right * tIn, p - Vector2.right * tOut, 1.8f, ink);
                        Add(p + Vector2.up * tIn, p + Vector2.up * tOut, 1.8f, ink);
                        Add(p - Vector2.up * tIn, p - Vector2.up * tOut, 1.8f, ink);
                    }
                    Pulse(p, age * .6f, ink);
                }
                if (projected) Dash(source, p, Fade(ink, 190));
                string tag = s.Stage == 1 ? "TASKED · " + OpsClock(rem)
                    : (s.ActiveAction == WarOpsActionId.MoverTracking ? "GMTI · " : "RECON · ") + OpsClock(rem);
                AddOpsCallout(p + new Vector2(12f, 10f) * pixel, tag, ink);
            }
            else if (s.Family == WarOpsFamily.Cyber)
            {
                float radiusM = s.ActiveAction == WarOpsActionId.JamRadar && s.Mode == 1 ? 12000f : 6000f;
                Color32 cInk = s.ActiveAction == WarOpsActionId.AdNetDown ? HostileRed : ink;
                if (s.Stage != 1)
                {
                    if (Project(s.TargetX + radiusM, s.TargetZ, out Vector2 east))
                    {
                        float rPx = (east - p).magnitude;
                        FillDisc(p, rPx, Fade(cInk, 28));
                        FillDisc(p, rPx * 0.45f, Fade(cInk, 26));
                    }
                    Range(new Vector3(s.TargetX, 0f, s.TargetZ), radiusM, cInk, true);
                    DrawSeveredAdTicks(s.TargetX, s.TargetZ, radiusM, p, cInk);
                }
                if (projected)
                {
                    Dash(source, p, cInk);
                    Vector2 delta = p - source;
                    if (delta.magnitude > 6f * pixel)
                    {
                        Vector2 perp = new Vector2(-delta.y, delta.x).normalized * (14f * pixel);
                        Add(source, p + perp, 1.0f, Fade(cInk, 120));
                        Add(source, p - perp, 1.0f, Fade(cInk, 120));
                    }
                }
                string tag = s.ActiveAction == WarOpsActionId.JamRadar ? "JAM · "
                    : s.ActiveAction == WarOpsActionId.AdNetDown ? "AD DOWN · " : "BLACKOUT · ";
                AddOpsCallout(p + new Vector2(12f, 10f) * pixel, tag + OpsClock(rem), cInk);
            }
            else if (s.Family == WarOpsFamily.Fires)
            {
                float cepM = s.ActiveAction == WarOpsActionId.PrecisionStrike ? (s.Mode == 1 ? 1200f : 2500f)
                    : s.ActiveAction == WarOpsActionId.SmokeEmp ? (s.Mode == 1 ? 3000f : 6000f)
                    : (s.Mode == 1 ? 3000f : 4000f);
                if (s.Stage != 1 && Project(s.TargetX + cepM, s.TargetZ, out Vector2 east))
                    FillDisc(p, (east - p).magnitude, Fade(ink, 26));
                Range(new Vector3(s.TargetX, 0f, s.TargetZ), cepM, s.ActiveAction == WarOpsActionId.SmokeEmp ? SatelliteOverlay.Neutral : ink, s.Stage == 1);
                if (s.Stage == 1)
                {
                    if (projected) Dash(source, p, ink);
                    AddOpsCallout(p + new Vector2(12f, 10f) * pixel, "ROLLING · " + OpsClock(rem), ink);
                }
                else if (s.ActiveAction == WarOpsActionId.SmokeEmp)
                {
                    if (projected) Dash(source, p, Fade(ink, 175));
                    Pulse(p, age * .45f, SatelliteOverlay.Neutral);
                    AddOpsCallout(p + new Vector2(12f, 10f) * pixel, "SMOKE/EMP · " + OpsClock(rem), SatelliteOverlay.Neutral);
                }
                else
                {
                    if (projected) Strike(source, p, age, s.ActiveUntil - s.ActiveFrom, s.ActiveAction == WarOpsActionId.Barrage ? (s.Mode == 1 ? 4 : 8) : 1, ink);
                    string tag = s.ActiveAction == WarOpsActionId.PrecisionStrike ? "PRECISION · " : "BARRAGE · ";
                    AddOpsCallout(p + new Vector2(12f, 10f) * pixel, tag + OpsClock(rem), ink);
                }
            }
            else // SOF
            {
                float aoeM = s.ActiveAction == WarOpsActionId.WatchPost && s.Mode == 1 ? 8250f
                    : s.ActiveAction == WarOpsActionId.Lase ? 4500f : 5500f;
                if (Project(s.TargetX + aoeM, s.TargetZ, out Vector2 east))
                    FillDisc(p, (east - p).magnitude, Fade(ink, 24));
                Range(new Vector3(s.TargetX, 0f, s.TargetZ), aoeM, ink, true);
                if (projected)
                {
                    Vector2 delta = p - source;
                    float len = delta.magnitude;
                    if (len > 4f * pixel)
                    {
                        Vector2 perp = new Vector2(-delta.y, delta.x) / len;
                        Vector2 ctrl = (source + p) * 0.5f + perp * Mathf.Min(len * 0.22f, 44f * pixel);
                        Vector2 prev = source;
                        for (int k = 1; k <= 12; k++)
                        {
                            float t = k / 12f, u = 1f - t;
                            Vector2 next = u * u * source + 2f * u * t * ctrl + t * t * p;
                            if ((k & 1) == 1) Add(prev, next, 1.5f, ink);
                            if (k == 3 || k == 6 || k == 9) Node(next, 3.6f, ink);
                            prev = next;
                        }
                        if (s.Stage == 1)
                        {
                            float ht = Mathf.Repeat(Time.time * 0.35f, 1f), hu = 1f - ht;
                            Vector2 hp = hu * hu * source + 2f * hu * ht * ctrl + ht * ht * p;
                            Arrow(hp, p - source, SatelliteOverlay.Gold);
                        }
                    }
                }
                Brackets(p, 11f, SatelliteOverlay.Gold);
                Add(p - Vector2.right * 4f * pixel, p + Vector2.right * 4f * pixel, 1.3f, ink);
                Add(p - Vector2.up * 4f * pixel, p + Vector2.up * 4f * pixel, 1.3f, ink);
                string tag = s.Stage == 1 ? "SOF INBOUND · "
                    : s.ActiveAction == WarOpsActionId.Lase ? "LASE · "
                    : s.ActiveAction == WarOpsActionId.Sabotage ? "SABOTAGE · " : "WATCH · ";
                AddOpsCallout(p + new Vector2(12f, 10f) * pixel, tag + OpsClock(rem), ink);
            }
            Node(p, 5f, SatelliteOverlay.Gold);
        }
        if (before != strokes.Count) { OpsMissionCount++; OpsEffectCount++; }
    }

    private void DrawSeveredAdTicks(float tx, float tz, float radiusM, Vector2 targetPt, Color32 fallbackCol)
    {
        int marked = 0;
        if (map != null && map.mapIcons != null)
        {
            float r2 = radiusM * radiusM;
            for (int i = 0; i < map.mapIcons.Count && marked < 8; i++)
            {
                if (!(map.mapIcons[i] is UnitMapIcon ui) || ui.unit == null || ui.unit.disabled ||
                    ui.trackingInfo == null || !ui.trackingInfo.Observed()) continue;
                if (DynamicMap.GetFactionMode(ui.unit.NetworkHQ, true) != FactionMode.Enemy) continue;
                bool isAd = ui.unit.radar != null ||
                    (ui.unit.definition is VehicleDefinition vd && (vd.vehicleType == VehicleType.R_SAM || vd.vehicleType == VehicleType.IR_SAM || vd.vehicleType == VehicleType.AAA || vd.vehicleType == VehicleType.RDR)) ||
                    (ui.unit.definition is BuildingDefinition bd && bd.buildingType == BuildingType.DEF);
                if (!isAd) continue;
                GlobalPosition gp = ui.trackingInfo.lastKnownPosition;
                float dx = gp.x - tx, dz = gp.z - tz;
                if (dx * dx + dz * dz > r2) continue;
                if (!Project(gp.x, gp.z, out Vector2 uPt)) continue;
                float xr = 6f * pixel;
                Add(uPt - new Vector2(xr, xr), uPt + new Vector2(xr, xr), 1.8f, HostileRed);
                Add(uPt - new Vector2(xr, -xr), uPt + new Vector2(xr, -xr), 1.8f, HostileRed);
                Dash(targetPt, uPt, Fade(HostileRed, 145));
                marked++;
            }
        }
        if (marked == 0 && Project(tx + radiusM * 0.55f, tz, out Vector2 east))
        {
            float rPx = (east - targetPt).magnitude;
            float xr = 4.5f * pixel;
            for (int k = 0; k < 4; k++)
            {
                float a = k * Mathf.PI * 0.5f + 0.785f;
                Vector2 pt = targetPt + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * rPx;
                Add(pt - new Vector2(xr, xr), pt + new Vector2(xr, xr), 1.5f, fallbackCol);
                Add(pt - new Vector2(xr, -xr), pt + new Vector2(xr, -xr), 1.5f, fallbackCol);
            }
        }
    }

    private void FillDisc(Vector2 center, float radiusPx, Color32 fill)
    {
        if (radiusPx < 3f * pixel) return;
        const int slices = 20;
        float step = Mathf.PI * 2f / slices;
        Vector2 prev = center + new Vector2(radiusPx, 0f);
        Color32 edge = Fade(fill, (byte)(fill.a * 0.72f));
        for (int i = 1; i <= slices; i++)
        {
            float a = i * step;
            Vector2 next = center + new Vector2(Mathf.Cos(a) * radiusPx, Mathf.Sin(a) * radiusPx);
            AddTri(center, prev, next, fill, edge, edge);
            prev = next;
        }
    }

    private void DrawAimReticle(byte side, float clock)
    {
        OpsAimPreview p = SupportFrontState.ArmedAimPreview;
        if (!p.Active || map == null || MapUiPointer.OverControls() || !map.TryGetCursorCoordinates(out GlobalPosition cursorPos)) return;
        if (!Project(cursorPos.x, cursorPos.z, out Vector2 cPt)) return;

        float distM = 0f;
        bool inRange = true;
        if (p.HasOrigin)
        {
            float dx = cursorPos.x - p.OriginX, dz = cursorPos.z - p.OriginZ;
            distM = Mathf.Sqrt(dx * dx + dz * dz);
            if (p.MaxRangeM > 0f && distM > p.MaxRangeM) inRange = false;
        }
        bool blocked = !inRange;
        bool passWait = false;
        string note = string.Empty;

        if ((WarOpsFamily)p.Family == WarOpsFamily.Space)
        {
            var orbit = SupportMapMode.ReadOrbit;
            bool overheadNow = false;
            if (orbit != null && orbit(side, clock, out _, out _, out WarPoint satPt, out float footprint))
            {
                float sdx = cursorPos.x - satPt.X, sdz = cursorPos.z - satPt.Z;
                overheadNow = sdx * sdx + sdz * sdz <= footprint * footprint;
            }
            if ((WarOpsActionId)p.ActionId == WarOpsActionId.TungstenRod)
            {
                if (!IsNearestZoneHostile(side, cursorPos.x, cursorPos.z)) { blocked = true; note = "HOSTILE SECTOR ONLY"; }
                else if (!overheadNow) { blocked = true; note = "OUTSIDE ORBITAL WINDOW"; }
                else note = "RELEASE READY";
            }
            else
            {
                passWait = !overheadNow;
                note = overheadNow ? "OVERHEAD NOW" : "TASKS NEXT PASS";
            }
        }
        else if (p.HasOrigin)
        {
            float distKm = distM / 1000f;
            note = p.MaxRangeM > 0f
                ? (inRange ? distKm.ToString("0.0", CultureInfo.InvariantCulture) + " km · IN RANGE"
                    : "OUT OF RANGE (" + distKm.ToString("0.0", CultureInfo.InvariantCulture) + "/" + (p.MaxRangeM / 1000f).ToString("0.0", CultureInfo.InvariantCulture) + " km)")
                : distKm.ToString("0.0", CultureInfo.InvariantCulture) + " km · GLOBAL";
        }

        Color32 col = blocked ? HostileRed : (passWait ? SatelliteOverlay.Gold : ReadyGreen);
        if (p.HasOrigin && Project(p.OriginX, p.OriginZ, out Vector2 oPt))
        {
            if (p.MaxRangeM > 0f)
                Range(new Vector3(p.OriginX, 0f, p.OriginZ), p.MaxRangeM, Fade(col, 150), true);
            Dash(oPt, cPt, col);
        }

        if (Project(cursorPos.x + p.AoeRadiusM, cursorPos.z, out Vector2 east))
            FillDisc(cPt, (east - cPt).magnitude, Fade(col, 28));
        Range(new Vector3(cursorPos.x, 0f, cursorPos.z), p.AoeRadiusM, col, false);
        Brackets(cPt, 13f, col);
        Add(cPt - Vector2.right * 6f * pixel, cPt + Vector2.right * 6f * pixel, 1.5f, SatelliteOverlay.Gold);
        Add(cPt - Vector2.up * 6f * pixel, cPt + Vector2.up * 6f * pixel, 1.5f, SatelliteOverlay.Gold);
        AddOpsCallout(cPt + new Vector2(14f, -14f) * pixel, p.Title + (note.Length > 0 ? " · " + note : ""), col);
    }

    private static bool IsNearestZoneHostile(byte side, float wx, float wz)
    {
        if (!WarState.Available) return false;
        IReadOnlyList<WarZoneView> zones = WarState.Snapshot.Zones;
        float best = float.MaxValue;
        WarZoneView z = default;
        for (int i = 0; i < zones.Count; i++)
        {
            float dx = wx - zones[i].X, dz = wz - zones[i].Z;
            float d2 = dx * dx + dz * dz;
            if (d2 < best) { best = d2; z = zones[i]; }
        }
        return best < float.MaxValue && z.Owner != 0 && z.Owner != side;
    }

    private void Strike(Vector2 source, Vector2 target, float age, float duration, int rounds, Color32 ink)
    {
        float rise = Mathf.Clamp((source - target).magnitude * .24f, 18f * pixel, 78f * pixel);
        Vector2 Arc(float t) => Vector2.Lerp(source, target, t) + Vector2.up * (4f * t * (1f - t) * rise);
        for (int i = 0; i < 16; i++) Add(Arc(i / 16f), Arc((i + 1) / 16f), 1.65f, Fade(ink, 195));
        float flight = Mathf.Max(1f, duration - (rounds - 1) * 1.1f - 1.5f);
        for (int i = 0; i < rounds; i++)
        {
            float t = (age - i * 1.1f) / flight;
            if (t <= 0f) continue;
            if (t < 1f) Add(Arc(Mathf.Max(0f, t - .04f)), Arc(t), 3.4f, SatelliteOverlay.Gold);
            else if ((t - 1f) * flight < 1.5f) Pulse(target, (t - 1f) * flight / 1.5f, ink);
        }
    }

    private void Ascent(Vector2 p, float t, Color32 ink)
    {
        Vector2 head = p + new Vector2(30f * t * t, 14f + t * 88f) * pixel;
        Box(p, 5f, ink);
        Add(p, head, 1.6f, Fade(ink, 190));
        Add(head, head - Vector2.up * 9f * pixel, 3.2f, SatelliteOverlay.Gold);
        Arrow(head, head - p, ink);
    }

    private void Pulse(Vector2 center, float phase, Color32 ink)
    {
        float t = Mathf.Repeat(phase, 1f);
        float radius = (8f + 18f * t) * pixel;
        Vector2 a = center + Vector2.right * radius;
        for (int i = 1; i <= 16; i++)
        {
            float angle = i * Mathf.PI / 8f;
            Vector2 b = center + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius;
            Add(a, b, 1.7f, Fade(ink, (byte)(215f * (1f - t))));
            a = b;
        }
    }

    private void Arrow(Vector2 tip, Vector2 direction, Color32 ink)
    {
        if (direction.sqrMagnitude < 0.0001f) return;
        Vector2 forward = direction.normalized * pixel, right = new Vector2(forward.y, -forward.x);
        Add(tip, tip - forward * 7f + right * 4f, 2f, ink);
        Add(tip, tip - forward * 7f - right * 4f, 2f, ink);
    }

    private void Dash(Vector2 a, Vector2 b, Color32 ink)
    {
        int count = Mathf.Clamp(Mathf.CeilToInt((b - a).magnitude / (12f * pixel)), 1, 52);
        Vector2 step = (b - a) / count;
        for (int i = 0; i < count; i++) Add(a + i * step, a + (i + .56f) * step, 1.4f, ink);
    }

    private void Brackets(Vector2 p, float radius, Color32 ink)
    {
        for (int i = 0; i < 4; i++)
        {
            Vector2 x = Vector2.right * ((i & 1) == 0 ? pixel : -pixel), y = Vector2.up * (i < 2 ? pixel : -pixel);
            Vector2 corner = p + (x + y) * radius;
            Add(corner, corner - x * 6f, 2f, ink);
            Add(corner, corner - y * 6f, 2f, ink);
        }
    }
}
