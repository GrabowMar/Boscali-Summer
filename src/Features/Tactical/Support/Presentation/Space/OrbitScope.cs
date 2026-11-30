using TMPro;
using UnityEngine;
using BoscaliSummer.Features.Support.Domain.Fronts;
using BoscaliSummer.Features.Support.Domain.Ops;
using BoscaliSummer.Features.Support.Domain.Space;
using BoscaliSummer.Features.Support.Presentation.Fronts;
using BoscaliSummer.Features.Support.Runtime;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Support.Presentation.Space
{
    // SPACE tab top: the theatre seen edge-on, west to east. Earth's limb, the three orbit shells (VIS 470, RADAR 610,
    // KINETIC 760 km), our pads on the ground, our satellites on their shell above the spot they look down on, uplink
    // beams, launches climbing, hostile tracks in red and a scan sweep. Purely a picture: the map is where you act.
    internal sealed class OrbitScope : AvPart
    {
        private const float Height = 160f, Margin = 14f, GroundY = 32f, ShellPerKm = 0.11f, Curve = 2.6f; // edge sag ~20 px
        private const int Labels = 16, LimbSegments = 40;
        private static readonly float[] Shells = { 470f, 610f, 760f };
        private static readonly string[] ShellNames = { "VIS 470", "RAD 610", "KIN 760" };

        private readonly AvVector vectors;
        private readonly TMP_Text title, status;
        private readonly TMP_Text[] labels = new TMP_Text[Labels];
        private readonly string[] labelText = new string[Labels];
        private int labelCount;
        private float w = 480f;
        private SpacePage page;

        internal OrbitScope(RectTransform parent)
        {
            Rect = AvLay.Child(parent, "Orbital picture");
            vectors = AvVector.Create(Rect, "Orbital picture vectors", 1800);
            for (int i = 0; i < Labels; i++)
            {
                labels[i] = Text(Rect, "Label " + i, TextAlignmentOptions.Center);
                labels[i].gameObject.SetActive(false);
                labelText[i] = "";
            }
            title = Text(Rect, "Title", TextAlignmentOptions.TopLeft);
            status = Text(Rect, "Status", TextAlignmentOptions.TopRight);
            AvText.Set(title, "ORBITAL PICTURE // THEATRE W-E");
        }

        private static TMP_Text Text(RectTransform parent, string name, TextAlignmentOptions align)
        {
            TMP_Text t = AvText.Make(parent, name, AvTextRole.Micro, "", align);
            t.raycastTarget = false;
            t.rectTransform.anchorMin = t.rectTransform.anchorMax = t.rectTransform.pivot = Vector2.zero;
            t.rectTransform.sizeDelta = new Vector2(160f, 14f);
            return t;
        }

        public override float Measure(float width) => Height;

        public override void Place(AvSlot slot)
        {
            base.Place(slot);
            w = Mathf.Max(200f, slot.W);
            title.rectTransform.anchoredPosition = new Vector2(10f, Height - 18f);
            status.rectTransform.anchoredPosition = new Vector2(w - 170f, Height - 18f);
        }

        internal void Set(SpacePage p) => page = p;

        // ---- geometry: a big circle for the limb; shells are concentric with it ----

        private float R => w * Curve;
        private float Cx => w * 0.5f;
        private float Cy => GroundY - R;
        private float XOf(float u) => Margin + Mathf.Clamp01(u) * (w - 2f * Margin);

        private float YOn(float x, float km)
        {
            float r = R + km * ShellPerKm, dx = x - Cx;
            return Cy + Mathf.Sqrt(Mathf.Max(0f, r * r - dx * dx));
        }

        // Every frame while the SPACE tab is up.
        internal void Tick()
        {
            if (Rect == null || !Rect.gameObject.activeInHierarchy) return;
            AvQuadBuffer b = vectors.Buffer;
            b.Clear();
            labelCount = 0;
            float t = Time.unscaledTime;
            Frame(b);
            Limb(b, t);
            if (page != null && page.Linked)
            {
                float now = SupportManager.MissionNow();
                MapFrame frame = FrontController.Frame();
                Pads(b, page.F, page.Ops, frame, now, t);
                Hostiles(b, page.Ops, now);
                Satellites(b, page.F, page.Ops, frame, now, t);
                Status(page.F, page.Ops, now);
            }
            else AvText.Set(status, "NO DOWNLINK");
            Sweep(b, t);
            for (int i = labelCount; i < Labels; i++) if (labels[i].gameObject.activeSelf) labels[i].gameObject.SetActive(false);
            vectors.Commit();
        }

        private void Frame(AvQuadBuffer b)
        {
            AvStrokes.Fill(b, 0f, 0f, w, Height, RoomInk.Crt.ToRgba());
            Rgba edge = RoomInk.Bezel.ToRgba();
            AvStrokes.Line(b, 0f, Height - 0.5f, w, Height - 0.5f, 1f, edge.WithAlpha(0.5f));
            AvStrokes.Line(b, 0f, 0.5f, w, 0.5f, 1f, edge.WithAlpha(0.5f));
            AvStrokes.Bracket(b, 2f, 2f, w - 4f, Height - 4f, 10f, 1.6f, edge);
            Rgba grid = RoomInk.Phosphor.ToRgba().WithAlpha(0.06f);
            for (int k = 1; k < 10; k++) AvStrokes.Line(b, XOf(k / 10f), GroundY, XOf(k / 10f), Height - 22f, 1f, grid);
        }

        private void Limb(AvQuadBuffer b, float t)
        {
            Rgba ground = RoomInk.Ice.ToRgba(), haze = RoomInk.Phosphor.ToRgba();
            float px0 = 0f, py0 = 0f;
            for (int k = 0; k <= LimbSegments; k++)
            {
                float x = w * k / LimbSegments, y = YOn(x, 0f);
                if (k > 0)
                {
                    // land below the limb, darker toward the bottom; an atmosphere glow along it
                    b.Add(px0, py0, x, y, x, 0f, px0, 0f, ground.WithAlpha(0.16f), ground.WithAlpha(0.16f), ground.WithAlpha(0.02f), ground.WithAlpha(0.02f));
                    AvStrokes.Line(b, px0, py0, x, y, 1.4f, haze.WithAlpha(0.8f), 3f);
                }
                px0 = x; py0 = y;
            }
            Rgba shell = haze.WithAlpha(0.18f);
            for (int s = 0; s < Shells.Length; s++)
            {
                float lx = 0f, ly = 0f;
                for (int k = 0; k <= LimbSegments; k++)
                {
                    float x = w * k / LimbSegments, y = YOn(x, Shells[s]);
                    if (k > 0 && (k & 1) == 0) AvStrokes.Line(b, lx, ly, x, y, 1f, shell);
                    lx = x; ly = y;
                }
                Label(w - 34f, YOn(w - 34f, Shells[s]) + 2f, ShellNames[s], RoomInk.PhosphorDim);
            }
        }

        private void Sweep(AvQuadBuffer b, float t)
        {
            float f = Mathf.Repeat(t / 4.5f, 1f), x = Margin + f * (w - 2f * Margin);
            Rgba ink = RoomInk.Phosphor.ToRgba();
            float tail = Mathf.Max(Margin, x - 28f);
            b.Add(tail, GroundY - 8f, x, GroundY - 8f, x, Height - 22f, tail, Height - 22f,
                ink.WithAlpha(0f), ink.WithAlpha(0.06f), ink.WithAlpha(0.06f), ink.WithAlpha(0f));
            AvStrokes.Line(b, x, GroundY - 8f, x, Height - 22f, 1f, ink.WithAlpha(0.45f));
        }

        // ---- pads ----

        private void Pads(AvQuadBuffer b, SpaceFleet f, OpsStateData ops, MapFrame frame, float now, float t)
        {
            foreach (OpsSiteRow s in ops.Sites)
            {
                if (s.Slot >= SpaceProgression.MaxPads || f.State(s.Slot) == PadState.None) continue;
                PadState st = f.State(s.Slot);
                float x = XOf(frame.U(s.X)), y = YOn(x, 0f);
                Rgba ink = (st == PadState.Down ? AvInk.Hostile : st == PadState.Building ? RoomInk.Telemetry : RoomInk.Ice).ToRgba();
                AvStrokes.Line(b, x - 6f, y, x + 6f, y, 1.6f, ink);
                AvStrokes.Line(b, x + 3f, y, x + 3f, y + 11f, 1.2f, ink);
                AvStrokes.Line(b, x + 3f, y + 8f, x, y + 8f, 1f, ink);
                FleetPad pad = f.Pad(s.Slot);
                if (st == PadState.Building) AvStrokes.DashedRing(b, x, y + 5f, 9f, 8, 0.5f, 1f, ink.WithAlpha(0.6f));
                if (pad.Phase == PadPhase.Countdown && st != PadState.Down)
                {
                    float p = Mathf.Repeat(t, 1f);
                    AvStrokes.Fill(b, x - 1f, y, 2f, 9f, ink);
                    AvStrokes.Ring(b, x, y + 4f, 6f + 8f * p, 16, 1.2f, RoomInk.Telemetry.ToRgba().WithAlpha(1f - p));
                }
                else if (pad.Phase == PadPhase.Ascent && st != PadState.Down)
                {
                    float p = 1f - Mathf.Clamp01((pad.PhaseEnd - now) / SpaceProgression.AscentSeconds);
                    float hy = Mathf.Lerp(y + 6f, YOn(x, Shells[1]), Mathf.Sqrt(p)), hx = x + 18f * p * p;
                    Rgba fire = RoomInk.Telemetry.ToRgba();
                    b.Add(x - 1f, y + 4f, hx - 1f, hy, hx + 1f, hy, x + 1f, y + 4f, fire.WithAlpha(0.05f), fire, fire, fire.WithAlpha(0.05f));
                    AvStrokes.Fill(b, hx - 1.5f, hy - 1.5f, 3f, 3f, new Rgba(1f, 0.95f, 0.85f, 1f));
                }
                Label(x, y - 6f, SpaceProgression.PadName(s.Slot) + (st == PadState.Down ? " LOST" : ""), st == PadState.Down ? AvInk.Hostile : RoomInk.Steel);
            }
        }

        // ---- satellites ----

        private void Satellites(AvQuadBuffer b, SpaceFleet f, OpsStateData ops, MapFrame frame, float now, float t)
        {
            for (int i = 0; i < SpaceProgression.SlotCount; i++)
            {
                FleetSat s = f.Sat(i);
                if (s.Phase != SatPhase.Orbit || !s.Geo.Orbital) continue;
                s.Geo.Project(now, out float u, out _);
                bool over = u >= 0f && u <= 1f, dark = f.Dark(i, now), selected = page.Desk.Slot == i;
                float x = XOf(u), y = YOn(x, s.Geo.AltitudeKm);
                Rgba ink = (dark ? RoomInk.DarkSat : RoomInk.Ice).ToRgba().WithAlpha(over ? 1f : 0.45f);
                int home = SpaceFleet.Home(i);
                if (!dark && f.Live(home) && TryPadX(ops, frame, home, out float padX))
                {
                    float py = YOn(padX, 0f) + 11f;
                    bool handover = f.InHandover(i, now);
                    if (handover) AvStrokes.DashedLine(b, padX + 3f, py, x, y, 4f, 3f, 1f, ink.WithAlpha(0.5f));
                    else
                    {
                        b.Add(padX + 2.5f, py, x - 0.5f, y, x + 0.5f, y, padX + 3.5f, py, ink.WithAlpha(0.08f), ink.WithAlpha(selected ? 0.6f : 0.3f), ink.WithAlpha(selected ? 0.6f : 0.3f), ink.WithAlpha(0.08f));
                        float q = Mathf.Repeat(t * 0.6f + i * 0.21f, 1f);
                        AvStrokes.Fill(b, Mathf.Lerp(padX + 3f, x, q) - 1f, Mathf.Lerp(py, y, q) - 1f, 2f, 2f, ink.WithAlpha(Mathf.Sin(q * Mathf.PI)));
                    }
                }
                if (f.InGrace(i, now) && Mathf.Repeat(t * 3f, 1f) < 0.5f) ink = RoomInk.Telemetry.ToRgba();
                AvStrokes.Fill(b, x - 9f, y - 1.5f, 6f, 3f, ink.WithAlpha(ink.A * 0.6f));
                AvStrokes.Fill(b, x + 3f, y - 1.5f, 6f, 3f, ink.WithAlpha(ink.A * 0.6f));
                AvStrokes.Fill(b, x - 2.5f, y - 2.5f, 5f, 5f, ink);
                if (selected) AvStrokes.Bracket(b, x - 12f, y - 7f, 24f, 14f, 4f, 1.2f, ink);
                if (!over) AvStrokes.Chevron(b, x + (u < 0f ? -12f : 12f), y, 5f, u < 0f ? 180f : 0f, 1.2f, ink);
                Label(x, y + 14f, SpaceProgression.SatName(s.Kind, s.Serial), dark ? RoomInk.DarkSat : selected ? RoomInk.Telemetry : RoomInk.Ice);
            }
        }

        private void Hostiles(AvQuadBuffer b, OpsStateData ops, float now)
        {
            Rgba foe = AvInk.Hostile.ToRgba();
            for (int i = 0; i < SpaceProgression.SlotCount; i++)
            {
                int id = ops.EnemyTrackIds[i];
                if (id <= 0) continue;
                GeoBird g = ops.Geo[OpsWire.SlotCount + i];
                float x = XOf(g.ToU), y = YOn(x, g.AltitudeKm);
                bool live = (ops.EnemyLive & (1 << i)) != 0;
                Rgba ink = live ? foe : RoomInk.DarkSat.ToRgba();
                AvStrokes.Diamond(b, x, y, 5f, 1.4f, ink);
                AvStrokes.DashedLine(b, x, y - 5f, x, YOn(x, 0f), 2f, 3f, 1f, ink.WithAlpha(0.35f));
                Label(x + 18f, y + 6f, "T" + id, live ? AvInk.Hostile : RoomInk.DarkSat); // beside: tracks share a sector column
            }
        }

        private bool TryPadX(OpsStateData ops, MapFrame frame, int pad, out float x)
        {
            foreach (OpsSiteRow s in ops.Sites)
                if (s.Slot == pad) { x = XOf(frame.U(s.X)); return true; }
            x = 0f;
            return false;
        }

        private void Status(SpaceFleet f, OpsStateData ops, float now)
        {
            int up = 0, dark = 0, tracks = 0;
            for (int i = 0; i < SpaceProgression.SlotCount; i++)
            {
                if (f.Sat(i).Phase == SatPhase.Orbit) { up++; if (f.Dark(i, now)) dark++; }
                if (ops.EnemyTrackIds[i] > 0) tracks++;
            }
            AvText.Set(status, "LINK " + f.LivePads + "/" + SpaceProgression.MaxPads + " · " + up + " UP" + (dark > 0 ? " · " + dark + " DARK" : "") +
                (tracks > 0 ? " · " + tracks + " TRK" : ""));
        }

        private void Label(float x, float y, string text, Color ink)
        {
            if (labelCount >= Labels) return;
            int i = labelCount++;
            TMP_Text l = labels[i];
            if (!l.gameObject.activeSelf) l.gameObject.SetActive(true);
            l.rectTransform.anchoredPosition = new Vector2(x - 80f, y - 14f);
            l.color = ink;
            if (labelText[i] != text) { labelText[i] = text; AvText.Set(l, text); }
        }
    }
}
