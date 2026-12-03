using UnityEngine;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Features.Support.Domain.Fronts;
using BoscaliSummer.Features.Support.Domain.Ops;
using BoscaliSummer.Features.Support.Domain.Space;
using BoscaliSummer.Features.Support.Runtime;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Support.Presentation.Space
{
    // The per-frame layer over the 4 Hz overlay: satellites ride above the map at a height set by their orbit altitude,
    // tethered to the ground point they look down on; uplink beams carry packets from pad to bird; sensors sweep their
    // footprint on the ground; pads pulse through countdown and throw an ascent streak up to orbit height.
    internal sealed partial class SpaceMapLayer
    {
        private const float LiftPerKm = 0.09f;  // screen px per km: VIS 470 km ~ 42 px, RADAR 610 ~ 55, KINETIC 760 ~ 68
        private const int SweepPoints = 24;

        private AvVector fx;
        private readonly float[] groundX = new float[Marks], groundY = new float[Marks];   // root space, under the bird
        private readonly float[] groundWX = new float[Marks], groundWZ = new float[Marks]; // world, for the sensor sweeps
        private readonly float[] sx = new float[SweepPoints], sz = new float[SweepPoints];

        private static float LiftOf(in GeoBird g) => Mathf.Max(20f, g.AltitudeKm * LiftPerKm);

        private void DrawFx(float factor, float scale, IMapProjection projection)
        {
            AvQuadBuffer b = fx.Buffer;
            b.Clear();
            if (ops != null)
            {
                float px = 1f / scale, t = Time.unscaledTime, live = SupportManager.MissionNow();
                for (int i = 0; i < Marks; i++) if (markShown[i]) Tether(b, i, px, t);
                for (int i = 0; i < Slots; i++) if (markShown[i] && !darkMark[i]) Sensor(b, i, factor, projection, px, t, live);
                if (active)
                {
                    Beams(b, px, t);
                    PadFx(b, px, t, live);
                    EnemyFx(b, factor, projection, px, t);
                    KillRingFx(b, factor, projection, px, t);
                    CursorReticleFx(b, factor, projection, px, t);
                }
            }
            fx.Commit();
        }

        private void CursorReticleFx(AvQuadBuffer b, float factor, IMapProjection projection, float px, float t)
        {
            if (desk == null || (desk.Pick == SpacePick.None && (manager == null || !manager.LocalPickArmed))) return;
            DynamicMap map = SceneSingleton<DynamicMap>.i;
            Vector2 mouse = Input.mousePosition;
            if (map == null || !OverMap(map, mouse) || !Local(mouse, out Vector2 at)) return;
            bool inRange = true;
            int slot = desk.Slot;
            if (slot >= 0 && slot < Slots && present[slot] && markShown[slot])
            {
                float rMetres = GeoSpace.Footprint(ops.Slots[slot].Kind, geo[slot].Bus) * width;
                float rPx = Project(groundWX[slot] + rMetres, groundWZ[slot], factor, projection, out float ex, out float ey)
                    ? Mathf.Max(8f * px, Mathf.Sqrt(Sq(ex - groundX[slot], ey - groundY[slot])))
                    : rMetres * factor;
                inRange = Sq(at.x - groundX[slot], at.y - groundY[slot]) <= rPx * rPx;
            }
            Rgba ink = (inRange ? Own : FocusInk).ToRgba().WithAlpha(0.9f);
            float pulse = (12f + 2f * Mathf.Sin(t * 6f)) * px;
            if (inRange) AvStrokes.Ring(b, at.x, at.y, pulse, 20, 1.4f * px, ink);
            else AvStrokes.DashedRing(b, at.x, at.y, pulse, 16, 0.55f, 1.4f * px, ink);
            AvStrokes.Cross(b, at.x, at.y, 7f * px, 1.1f * px, ink);
        }

        private void KillRingFx(AvQuadBuffer b, float factor, IMapProjection projection, float px, float t)
        {
            float age = t - killRingBorn;
            if (age < 0f || age > 20f) return;
            if (!Project(killRingX, killRingZ, factor, projection, out float kx, out float ky)) return;
            float u = age / 20f;
            float r = (12f + 26f * u) * px;
            Rgba c = Foe.ToRgba().WithAlpha(1f - u);
            AvStrokes.DashedRing(b, kx, ky, r, 16, 0.55f, 1.6f * px, c);
            AvStrokes.Ring(b, kx, ky, 5f * px, 8, 1.2f * px, c.WithAlpha((1f - u) * 0.7f));
        }

        // ---- tether, ground shadow, nav light, selection reticle ----

        private void Tether(AvQuadBuffer b, int i, float px, float t)
        {
            bool own = i < Slots;
            Color c = darkMark[i] ? MutedInk : own ? Own : Foe;
            Rgba ink = c.ToRgba();
            float gx = groundX[i], gy = groundY[i], x = markX[i], y = markY[i];
            if (own) Grad(b, gx, gy, x, y - 8f * px, 1.2f * px, ink.WithAlpha(0.08f), ink.WithAlpha(0.45f));
            else Dashed(b, gx, gy, x, y - 9f * px, 3f * px, 3f * px, 1f * px, ink.WithAlpha(0.35f));
            Ellipse(b, gx, gy, 6f * px, 2.4f * px, 1f * px, ink.WithAlpha(0.55f));
            AvStrokes.Fill(b, gx - 1f * px, gy - 1f * px, 2f * px, 2f * px, ink.WithAlpha(0.8f));
            bool selected = desk != null && (own ? desk.Slot == i : desk.Hostile != 0 && desk.Hostile == trackIds[i - Slots]);
            if (!selected) return;
            Rgba selection = FocusInk.ToRgba();
            float spin = t * 26f;
            for (int k = 0; k < 4; k++)
                AvStrokes.Arc(b, gx, gy, 10f * px, spin + k * 90f, spin + k * 90f + 36f, 4, 1.2f * px, selection.WithAlpha(0.7f));
        }

        // ---- sensor on the ground footprint: RADAR sweeps, OPTICAL scans out, KINETIC rotates its reticle ----

        private void Sensor(AvQuadBuffer b, int i, float factor, IMapProjection projection, float px, float t, float live)
        {
            OpsSlotRow row = ops.Slots[i];
            if (row.RechargeEnd > live || row.BusyUntil > live) return; // only a ready payload works the ground
            float cx = groundWX[i], cz = groundWZ[i];
            float r = GeoSpace.Footprint(row.Kind, geo[i].Bus) * width;
            bool selected = active && desk.Slot == i;
            Rgba ink = (selected ? FocusInk : Own).ToRgba();
            float signal = selected ? 1f : 0.44f;
            switch (row.Kind)
            {
                case BirdKind.Radar:
                {
                    float a0 = t * 2.1f + i;
                    for (int k = 0; k < 7; k++)
                    {
                        float a = a0 - k * 0.07f;
                        if (Project(cx + Mathf.Cos(a) * r, cz + Mathf.Sin(a) * r, factor, projection, out float ex, out float ey))
                            AvStrokes.Line(b, groundX[i], groundY[i], ex, ey, (k == 0 ? 1.6f : 1.1f) * px, ink.WithAlpha(signal * 0.5f * (1f - k / 7f)));
                    }
                    break;
                }
                case BirdKind.Kinetic:
                {
                    float a0 = -t * 0.8f + i;
                    for (int k = 0; k < 4; k++)
                    {
                        float a = a0 + k * Mathf.PI * 0.5f;
                        if (Project(cx + Mathf.Cos(a) * r, cz + Mathf.Sin(a) * r, factor, projection, out float ox, out float oy) &&
                            Project(cx + Mathf.Cos(a) * r * 0.8f, cz + Mathf.Sin(a) * r * 0.8f, factor, projection, out float ix, out float iy))
                            AvStrokes.Line(b, ox, oy, ix, iy, 1.8f * px, ink.WithAlpha(signal * 0.75f));
                    }
                    break;
                }
                default:
                {
                    float f = Mathf.Repeat(t / 2.4f + i * 0.3f, 1f);
                    SpaceMarks.Circle(cx, cz, r * f, sx, sz);
                    float lx = 0f, ly = 0f, fx0 = 0f, fy0 = 0f;
                    bool last = false, first = false;
                    Rgba c = ink.WithAlpha(signal * 0.5f * (1f - f));
                    for (int k = 0; k < SweepPoints; k++)
                    {
                        bool ok = Project(sx[k], sz[k], factor, projection, out float mx, out float my);
                        if (k == 0) { first = ok; fx0 = mx; fy0 = my; }
                        else if (ok && last) AvStrokes.Line(b, lx, ly, mx, my, 1.2f * px, c);
                        lx = mx; ly = my; last = ok;
                    }
                    if (first && last) AvStrokes.Line(b, lx, ly, fx0, fy0, 1.2f * px, c);
                    break;
                }
            }
        }

        // ---- uplink beams pad -> bird, with packets riding them ----

        private void Beams(AvQuadBuffer b, float px, float t)
        {
            Rgba ink = Own.ToRgba();
            for (int i = 0; i < Slots; i++)
            {
                int home = SpaceFleet.Home(i);
                LinkStyle style = LinkOf(i);
                if (style == LinkStyle.None || !padShown[home] || !markShown[i]) continue;
                bool selected = desk.Slot == i;
                float ax = padMx[home], ay = padMy[home] + 12f * px, bx = markX[i], by = markY[i];
                float a = selected ? 0.75f : 0.38f;
                switch (style)
                {
                    case LinkStyle.Solid:
                        AvStrokes.Line(b, ax, ay, bx, by, 4f * px, ink.WithAlpha(0.06f));
                        Grad(b, ax, ay, bx, by, (selected ? 1.5f : 1.1f) * px, ink.WithAlpha(a * 0.4f), ink.WithAlpha(a));
                        Packets(b, ax, ay, bx, by, px, t, 0.55f, i, ink);
                        break;
                    case LinkStyle.Dashed:  // handover: the new pad is still acquiring
                        Dashed(b, ax, ay, bx, by, 8f * px, 5f * px, 1.1f * px, ink.WithAlpha(a));
                        Packets(b, ax, ay, bx, by, px, t, 0.25f, i, ink);
                        break;
                    default:                // grace: the link is going dark, it flickers
                        float flicker = 0.5f + 0.5f * Mathf.Sin(t * 13f + i);
                        Dashed(b, ax, ay, bx, by, 2f * px, 5f * px, 1.1f * px, FocusInk.ToRgba().WithAlpha(a * flicker));
                        break;
                }
            }
        }

        private static void Packets(AvQuadBuffer b, float ax, float ay, float bx, float by, float px, float t, float speed, int i, Rgba ink)
        {
            for (int k = 0; k < 3; k++)
            {
                float f = Mathf.Repeat(t * speed + k / 3f + i * 0.13f, 1f);
                float x = Mathf.Lerp(ax, bx, f), y = Mathf.Lerp(ay, by, f);
                AvStrokes.Fill(b, x - 1.3f * px, y - 1.3f * px, 2.6f * px, 2.6f * px, ink.WithAlpha(0.95f * Mathf.Sin(f * Mathf.PI)));
            }
        }

        // ---- pads: countdown pulse, ascent streak up to orbit height, turnaround service ring ----

        private void PadFx(AvQuadBuffer b, float px, float t, float live)
        {
            for (int p = 0; p < Pads; p++)
            {
                if (!padShown[p] || pads[p].State == SiteState.Down || pads[p].State == SiteState.Rebuilding) continue;
                float x = padMx[p], y = padMy[p];
                switch (pads[p].Phase)
                {
                    case PadPhase.Countdown:
                    {
                        float f = Mathf.Repeat(t, 1f);
                        AvStrokes.Ring(b, x, y, (12f + 14f * f) * px, 24, 1.4f * px, FocusInk.ToRgba().WithAlpha(0.8f * (1f - f)));
                        break;
                    }
                    case PadPhase.Ascent:
                        Ascent(b, x, y, px, t, 1f - Mathf.Clamp01((pads[p].PhaseEnd - live) / SpaceProgression.AscentSeconds), FocusInk.ToRgba());
                        break;
                    case PadPhase.Turnaround:
                    {
                        float a = t * 40f;
                        AvStrokes.Arc(b, x, y, 13f * px, a, a + 70f, 8, 1.2f * px, Own.ToRgba().WithAlpha(0.45f));
                        AvStrokes.Arc(b, x, y, 13f * px, a + 180f, a + 250f, 8, 1.2f * px, Own.ToRgba().WithAlpha(0.45f));
                        break;
                    }
                }
            }
        }

        // A climbing streak with a bright head, a fading trail and a flickering plume at the pad.
        private static void Ascent(AvQuadBuffer b, float x, float y, float px, float t, float progress, Rgba ink)
        {
            float top = y + (14f + 110f * Mathf.Sqrt(progress)) * px, drift = 10f * progress * progress * px;
            Grad(b, x, y + 8f * px, x + drift, top, 2.2f * px, ink.WithAlpha(0.05f), ink.WithAlpha(0.9f));
            AvStrokes.Line(b, x, y + 8f * px, x + drift, top, 9f * px, ink.WithAlpha(0.1f), 4f * px);
            AvStrokes.Fill(b, x + drift - 2f * px, top - 2f * px, 4f * px, 4f * px, new Rgba(1f, 0.96f, 0.85f, 1f));
            float flick = 0.6f + 0.4f * Mathf.Sin(t * 31f);
            AvStrokes.Ring(b, x, y + 4f * px, (5f + 3f * flick) * px, 14, 1.4f * px, ink.WithAlpha(0.6f * flick));
        }

        private void EnemyFx(AvQuadBuffer b, float factor, IMapProjection projection, float px, float t)
        {
            float f = Mathf.Repeat(t, 1f);
            for (int i = 0; i < enemyPadCount; i++)
            {
                OpsSiteRow s = enemyPads[i];
                if (s.Phase != PadPhase.Countdown && s.Phase != PadPhase.Ascent) continue;
                if (!Project(s.X, s.Z, factor, projection, out float x, out float y)) continue;
                Rgba foe = Foe.ToRgba();
                AvStrokes.Ring(b, x, y, (10f + 16f * f) * px, 24, 1.6f * px, foe.WithAlpha(1f - f));
                if (s.Phase == PadPhase.Ascent) Ascent(b, x, y, px, t, Mathf.Repeat(t * 0.25f, 1f), foe);
            }
        }

        // ---- primitives ----

        // A line whose colour runs from ca at (ax, ay) to cb at (bx, by).
        private static void Grad(AvQuadBuffer b, float ax, float ay, float bx, float by, float w, Rgba ca, Rgba cb)
        {
            float dx = bx - ax, dy = by - ay, len = Mathf.Sqrt(dx * dx + dy * dy);
            if (len < 1e-4f || float.IsNaN(len)) return;
            float nx = -dy / len * w * 0.5f, ny = dx / len * w * 0.5f;
            b.Add(ax + nx, ay + ny, bx + nx, by + ny, bx - nx, by - ny, ax - nx, ay - ny, ca, cb, cb, ca);
        }

        private static void Ellipse(AvQuadBuffer b, float cx, float cy, float rx, float ry, float w, Rgba c)
        {
            const int n = 14;
            float lx = cx + rx, ly = cy;
            for (int k = 1; k <= n; k++)
            {
                float a = k * Mathf.PI * 2f / n, x = cx + Mathf.Cos(a) * rx, y = cy + Mathf.Sin(a) * ry;
                AvStrokes.Line(b, lx, ly, x, y, w, c);
                lx = x; ly = y;
            }
        }

        // A filled fan from the centre to the ring points in (rx, rz), centre colour to rim colour (degenerate quads).
        private void Fan(AvQuadBuffer b, float cx, float cy, float factor, IMapProjection projection, Rgba centre, Rgba rim)
        {
            float lx = 0f, ly = 0f, fx0 = 0f, fy0 = 0f;
            bool last = false, first = false;
            for (int i = 0; i < RingPoints; i++)
            {
                bool ok = Project(rx[i], rz[i], factor, projection, out float mx, out float my);
                if (i == 0) { first = ok; fx0 = mx; fy0 = my; }
                else if (ok && last) b.Add(cx, cy, lx, ly, mx, my, cx, cy, centre, rim, rim, centre);
                lx = mx; ly = my; last = ok;
            }
            if (first && last) b.Add(cx, cy, lx, ly, fx0, fy0, cx, cy, centre, rim, rim, centre);
        }
    }
}
