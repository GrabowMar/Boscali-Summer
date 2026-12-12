using System.Collections.Generic;
using UnityEngine;

namespace BoscaliSummer.Features.Command.Presentation.MapUi;

internal sealed partial class SatelliteInk
{
    private readonly SupportMapPlot plot = new();
    private float sampleAt, sampledTime = -1f;
    internal int OpsLinkCount { get; private set; }
    internal int OpsBaseCount { get; private set; }
    private readonly (Vector2 Point, WarOpsBaseView Base)[] baseMarks = new (Vector2, WarOpsBaseView)[32];
    internal int OpsLaunchSeconds { get; private set; }
    internal bool AwaitingPass { get; private set; }

    // The strategic clock steps in snapshots. Ease motion between samples for at most one tick.
    // The published time still governs whether assets, missions and launches exist.
    private float ChartTime(float now)
    {
        if (sampledTime != now) { sampleAt = Time.time; sampledTime = now; }
        return now + Mathf.Clamp(Time.time - sampleAt, 0f, 1.5f);
    }

    private static Color32 Fade(Color32 ink, byte opacity) { ink.a = opacity; return ink; }

    private void Network(byte side)
    {
        WarSnapshotView snapshot = WarState.Snapshot;
        Color32 ink = FamilyInk(WarOpsFamily.Cyber);
        // Only actual friendly links. Contested routes are broken and idle routes remain faint.
        for (int i = 0; i < snapshot.Links.Count && OpsLinkCount < 48 && strokes.Count < 1050; i++)
        {
            WarLinkView link = snapshot.Links[i];
            if (!WarMapRoute.TryZone(in snapshot, link.ZoneA, out WarZoneView a) || a.Owner != side ||
                !WarMapRoute.TryZone(in snapshot, link.ZoneB, out WarZoneView b) || b.Owner != side ||
                !Project(a.X, a.Z, out Vector2 start) || !Project(b.X, b.Z, out Vector2 end)) continue;
            int before = strokes.Count;
            if (link.IsContested) Dash(start, end, Fade(SatelliteOverlay.Gold, 130));
            else Add(start, end, 1.15f, Fade(ink, (byte)(link.SupplyFlow > 0f ? 145 : 80)));
            if (before == strokes.Count) continue;
            OpsLinkCount++;
            if (InView(start)) Node(start, 3f, ink);
            if (InView(end)) Node(end, 3f, ink);
        }
        if (OpsLinkCount > 0) DrawnOpsMask |= 1 << (int)WarOpsFamily.Cyber;
    }

    private void Bases(byte side)
    {
        if (plot.Home is WarPoint home && Project(home.X, home.Z, out Vector2 gate))
        {
            for (int i = 0; i < plot.Trucks.Count && i < 10; i++)
            {
                WarPoint truck = plot.Trucks[i];
                if (!Project(truck.X, truck.Z, out Vector2 at) || (at - gate).sqrMagnitude < 225f * pixel * pixel) continue;
                Dash(at, gate, Fade(SatelliteOverlay.Gold, 165));
                Box(at, 3.5f, SatelliteOverlay.Gold);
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
            }
            DrawBaseGlyph(p, hostile ? -1 : b.Core, ink);
            baseMarks[OpsBaseCount++] = (p, b);
        }
    }

    private void DrawBaseFootprint(in WarOpsBaseView b, Vector2 center, Color32 ink)
    {
        const float radius = WarOpsBaseView.FootprintM;
        if (!Project(b.X + radius, b.Z, out Vector2 east) || !Project(b.X, b.Z + radius, out Vector2 north)) return;
        if (Mathf.Max((east - center).sqrMagnitude, (north - center).sqrMagnitude) >= 81f * pixel * pixel)
            Range(new Vector3(b.X, 0f, b.Z), radius, ink, b.Phase != WarOpsBasePhase.Online);
    }

    private void DrawBaseGlyph(Vector2 center, int core, Color32 ink)
    {
        Box(center, 7.6f, ink);
        Vector2 x = Vector2.right * pixel, y = Vector2.up * pixel;
        Vector2 pole = center - x * 2.6f, top = pole + y * 4.2f, tip = center + x * 4f + y * 2f;
        Add(pole - y * 4f, top, 1.7f, ink);
        Add(top, tip, 1.5f, ink);
        Add(tip, pole - y * .5f, 1.5f, ink);
        // A tracked opposing base only discloses its location.
        if (core < 0) return;
        for (int level = 0; level < 3; level++)
        {
            Vector2 tick = center + x * (level - 1) * 4.6f - y * 12f;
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
            int before = strokes.Count;
            if (Project(start.X, start.Z, out Vector2 a) && Project(end.X, end.Z, out Vector2 b))
            {
                if (overhead) Add(a, b, 1.25f, Fade(ink, 138));
                else Dash(a, b, Fade(ink, 106));
                Arrow(Vector2.Lerp(a, b, .5f), b - a, Fade(ink, 200));
            }
            bool inPass = false;
            Vector2 raised = default;
            if (overhead && Project(fix.X, fix.Z, out Vector2 ground))
            {
                raised = ground + Vector2.up * 54f * pixel;
                inPass = true;
                if (friendly)
                {
                    Range(new Vector3(fix.X, 0f, fix.Z), footprint, Fade(ink, 120), true);
                    Downlinks(sites, side, raised, clock);
                }
                Node(ground, 4f, ink);
                Dash(ground, raised, Fade(ink, 172));
                if (InView(raised))
                {
                    // Hostile ephemeris is public. Do not expose its station, task or hover data.
                    if (friendly && OpsSiteCount < opsMarks.Length) opsMarks[OpsSiteCount++] = (raised, raised, s);
                    else Orbiter(raised, ink);
                }
            }
            if (strokes.Count != before) { OpsEffectCount++; DrawnOpsMask |= 1 << (int)s.Family; }
            if (friendly && s.ActiveUntil > now) Mission(in s, raised, inPass, clock);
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
            Add(pad, raised, 1f, Fade(ink, 134));
            if (strokes.Count == before) continue;
            OpsLinkCount++;
            Vector2 packet = Vector2.Lerp(raised, pad, Mathf.Repeat(clock * .36f, 1f));
            Add(packet, packet + (pad - raised).normalized * (7f * pixel), 2.5f, ink);
        }
    }

    private void Orbiter(Vector2 p, Color32 ink)
    {
        Vector2 x = new Vector2(.96f, .28f) * pixel, y = new Vector2(-x.y, x.x);
        Add(p - x * 7f, p + x * 7f, 1.7f, ink);
        Add(p - y * 4f, p + y * 4f, 6f, ink);
        for (int sign = -1; sign <= 1; sign += 2)
        {
            for (int i = 0; i < 3; i++)
            {
                Vector2 cell = p + x * sign * (6f + 3.6f * i);
                Add(cell - y * 3.7f, cell + y * 3.7f, 2.7f, ink);
            }
        }
        Add(p - x * 3f - y * 5f, p - y * 7f, 1.6f, ink);
        Add(p + x * 3f - y * 5f, p - y * 7f, 1.6f, ink);
    }

    private void Mission(in WarOpsSiteView s, Vector2 source, bool projected, float clock)
    {
        int before = strokes.Count;
        Color32 ink = FamilyInk(s.Family);
        float age = Mathf.Max(0f, clock - s.ActiveFrom);
        if (s.ActiveAction == WarOpsActionId.AsatLaunch)
        {
            if (projected && age < 20f) Ascent(source, age * .05f, ink);
        }
        else if (Project(s.TargetX, s.TargetZ, out Vector2 p))
        {
            if (s.ActiveAction == WarOpsActionId.TungstenRod)
            {
                if (s.Stage == 1)
                {
                    Vector2 head = p + Vector2.up * (1f - Mathf.Clamp01(age / 6f)) * (110f * pixel);
                    Add(p, head, 1.3f, Fade(ink, 170));
                    Add(head, head + Vector2.up * 17f * pixel, 3f, SatelliteOverlay.Gold);
                    Arrow(head, Vector2.down, SatelliteOverlay.Gold);
                }
                else Pulse(p, age, SatelliteOverlay.Gold);
            }
            else if (projected && s.Family == WarOpsFamily.Fires && s.Stage != 1)
            {
                if (s.ActiveAction == WarOpsActionId.SmokeEmp) Pulse(p, age * .45f, SatelliteOverlay.Neutral);
                else Strike(source, p, age, s.ActiveUntil - s.ActiveFrom, s.ActiveAction == WarOpsActionId.Barrage ? (s.Mode == 1 ? 4 : 8) : 1, ink);
            }
            else
            {
                if (projected) Dash(source, p, Fade(ink, 190));
                if (s.Stage != 1) Pulse(p, age * .7f, ink);
            }
            Node(p, 5f, SatelliteOverlay.Gold);
        }
        if (before != strokes.Count) { OpsMissionCount++; OpsEffectCount++; }
    }

    // Schematic salvo over the mission's published interval, never individual hidden contacts.
    private void Strike(Vector2 source, Vector2 target, float age, float duration, int rounds, Color32 ink)
    {
        float rise = Mathf.Clamp((source - target).magnitude * .22f, 16f * pixel, 70f * pixel);
        Vector2 Arc(float t) => Vector2.Lerp(source, target, t) + Vector2.up * (4f * t * (1f - t) * rise);
        for (int i = 0; i < 16; i++) Add(Arc(i / 16f), Arc((i + 1) / 16f), 1.35f, Fade(ink, 175));
        float flight = Mathf.Max(1f, duration - (rounds - 1) * 1.1f - 1.5f);
        for (int i = 0; i < rounds; i++)
        {
            float t = (age - i * 1.1f) / flight;
            if (t <= 0f) continue;
            if (t < 1f) Add(Arc(Mathf.Max(0f, t - .035f)), Arc(t), 3f, SatelliteOverlay.Gold);
            else if ((t - 1f) * flight < 1.5f) Pulse(target, (t - 1f) * flight / 1.5f, ink);
        }
    }

    private void Ascent(Vector2 p, float t, Color32 ink)
    {
        Vector2 head = p + new Vector2(30f * t * t, 14f + t * 88f) * pixel;
        Box(p, 5f, ink);
        Add(p, head, 1.5f, Fade(ink, 185));
        Add(head, head - Vector2.up * 9f * pixel, 3f, SatelliteOverlay.Gold);
        Arrow(head, head - p, ink);
    }

    private void Pulse(Vector2 center, float phase, Color32 ink)
    {
        float t = Mathf.Repeat(phase, 1f);
        float radius = (8f + 17f * t) * pixel;
        Vector2 a = center + Vector2.right * radius;
        for (int i = 1; i <= 16; i++)
        {
            float angle = i * Mathf.PI / 8f;
            Vector2 b = center + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius;
            Add(a, b, 1.6f, Fade(ink, (byte)(215f * (1f - t))));
            a = b;
        }
    }

    private void Arrow(Vector2 tip, Vector2 direction, Color32 ink)
    {
        Vector2 forward = direction.normalized * pixel, right = new Vector2(forward.y, -forward.x);
        Add(tip, tip - forward * 7f + right * 4f, 2f, ink);
        Add(tip, tip - forward * 7f - right * 4f, 2f, ink);
    }

    private void Dash(Vector2 a, Vector2 b, Color32 ink)
    {
        int count = Mathf.Clamp(Mathf.CeilToInt((b - a).magnitude / (12f * pixel)), 1, 52);
        Vector2 step = (b - a) / count;
        for (int i = 0; i < count; i++) Add(a + i * step, a + (i + .56f) * step, 1.2f, ink);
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
