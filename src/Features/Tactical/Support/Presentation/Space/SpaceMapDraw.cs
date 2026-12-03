using TMPro;
using UnityEngine;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Features.Support.Domain.Fronts;
using BoscaliSummer.Features.Support.Domain.Ops;
using BoscaliSummer.Features.Support.Domain.Space;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Support.Presentation.Space
{
    // The SPACE overlay layers (design §4), redrawn on each pull (4 Hz) and on zoom/projection changes.
    internal sealed partial class SpaceMapLayer
    {
        private const int MaxLabels = 24, Sectors = 8;
        private const float MaxDashes = 48f;

        // Overlay text: a pool of map-space labels; a label's string is rebuilt only when its (tag, key) changes.
        private readonly TMP_Text[] notes = new TMP_Text[MaxLabels];
        private readonly AvVector[] notePlates = new AvVector[MaxLabels];
        private readonly Color[] noteInk = new Color[MaxLabels];
        private readonly bool[] notePlateDirty = new bool[MaxLabels];
        private readonly object[] noteTag = new object[MaxLabels];
        private readonly int[] noteKey = new int[MaxLabels];
        private readonly bool[] noteShown = new bool[MaxLabels];
        private readonly float[] notePosX = new float[MaxLabels], notePosY = new float[MaxLabels];
        private int noteCount;
        private int lastMapKillSeq;
        private float killRingX, killRingZ, killRingBorn = -1e9f;

        private readonly float[] tx = new float[SpaceMarks.TrackSamples + 1], tz = new float[SpaceMarks.TrackSamples + 1];
        private readonly bool[] tLink = new bool[SpaceMarks.TrackSamples + 1];
        private readonly float[] rx = new float[RingPoints], rz = new float[RingPoints];

        // label tags (any stable object; the text is keyed per tag)
        private static readonly object PadTag = new object(), EnemyTag = new object(), AimTag = new object(), MoveTag = new object(),
            AsatTag = new object(), LauncherTag = new object();

        private void BuildLabels()
        {
            for (int i = 0; i < MaxLabels; i++)
            {
                RectTransform m = AvLay.Child(root, "Note " + i);
                m.anchorMin = m.anchorMax = m.pivot = new Vector2(.5f, .5f);
                m.sizeDelta = Vector2.zero;
                notePlates[i] = AvVector.Create(m, "Plate", 8);
                notes[i] = MapLabel(m, "Text", FocusInk);
                m.gameObject.SetActive(false);
            }
            ClearLabels();
        }

        private void ClearLabels()
        {
            for (int i = 0; i < MaxLabels; i++) { noteTag[i] = null; noteKey[i] = int.MinValue; noteShown[i] = false; notePlateDirty[i] = false; }
            noteCount = 0;
        }

        /// <summary>Places the next pool label at (mx, my + dyPx); true when its text must be (re)written.</summary>
        private bool Note(float mx, float my, float dyPx, float px, Color ink, object tag, int key, out TMP_Text text)
        {
            text = null;
            if (noteCount >= MaxLabels || notes[0] == null) return false;
            int i = noteCount++;
            text = notes[i];
            RectTransform m = (RectTransform)text.transform.parent;
            if (!noteShown[i]) { noteShown[i] = true; m.gameObject.SetActive(true); }
            float nx = mx, ny = my + dyPx * px;
            for (int iter = 0; iter < 3; iter++)
            {
                bool clash = false;
                for (int j = 0; j < i && !clash; j++)
                    if (Mathf.Abs(nx - notePosX[j]) < 84f * px && Mathf.Abs(ny - notePosY[j]) < 16f * px) clash = true;
                for (int k = 0; k < Marks && !clash; k++)
                    if (markShown[k] && Mathf.Abs(nx - markX[k]) < 72f * px && Mathf.Abs(ny - (markY[k] - 18f * px)) < 16f * px) clash = true;
                if (!clash) break;
                ny -= 17f * px;
            }
            notePosX[i] = nx; notePosY[i] = ny;
            m.anchoredPosition = new Vector2(nx, ny);
            m.localScale = new Vector3(px, px, 1f);
            if (noteInk[i] != ink) { noteInk[i] = ink; notePlateDirty[i] = true; }
            text.color = ink;
            if (ReferenceEquals(noteTag[i], tag) && noteKey[i] == key) return false;
            noteTag[i] = tag; noteKey[i] = key;
            notePlateDirty[i] = true;
            return true;
        }

        private void HideUnusedNotes()
        {
            for (int i = 0; i < noteCount; i++)
            {
                if (!notePlateDirty[i] || notes[i] == null || notePlates[i] == null) continue;
                notePlateDirty[i] = false;
                float tw = Mathf.Clamp(AvText.Width(notes[i]), 18f, 220f);
                float left = -tw * 0.5f - 6f;
                float w = tw + 12f;
                AvQuadBuffer pb = notePlates[i].Buffer;
                pb.Clear();
                Rgba accent = noteInk[i].ToRgba();
                AvStrokes.Fill(pb, left, -15.5f, w, 16f, PlotPlate.ToRgba());
                AvStrokes.Line(pb, left, -15.5f, left + w, -15.5f, 1f, accent.WithAlpha(0.6f));
                AvStrokes.Line(pb, left, -15.5f, left, -10.5f, 1f, accent);
                notePlates[i].Commit();
            }
            for (int i = noteCount; i < MaxLabels; i++)
            {
                if (!noteShown[i] || notes[i] == null) continue;
                noteShown[i] = false;
                notes[i].transform.parent.gameObject.SetActive(false);
            }
        }

        // Dashes stretch on long lines so one line stays within ~MaxDashes quads: zoomed in, a sector edge or link runs
        // thousands of px (off-screen included) and would overflow the shared overlay buffer, dropping the layers drawn after it.
        private static void Dashed(AvQuadBuffer b, float ax, float ay, float bx, float by, float dash, float gap, float w, Rgba ink)
        {
            float k = Mathf.Max(1f, Mathf.Sqrt(Sq(bx - ax, by - ay)) / (MaxDashes * (dash + gap)));
            AvStrokes.DashedLine(b, ax, ay, bx, by, dash * k, gap * k, w, ink);
        }

        private static int Secs(float seconds) => Mathf.CeilToInt(Mathf.Clamp(seconds, 0f, 1e6f));

        private void DrawOverlay(float factor, float scale, IMapProjection projection)
        {
            AvQuadBuffer b = overlay.Buffer;
            b.Clear();
            noteCount = 0;
            for (int p = 0; p < Pads; p++) padShown[p] = false;
            if (active && ops != null)
            {
                float px = 1f / scale;
                if (ring) PadRing(b, factor, projection, px);
                OwnPads(b, factor, projection, px);
                EnemyPads(b, factor, projection, px);
                Ghosts(b, factor, projection, px);
                Satellites(b, factor, projection, px);
                Aims(b, factor, projection, px);
                Hostiles(b, factor, projection, px);
                Asat(b, factor, projection, px);
                if (look) DrawLook(b, factor, projection, px, FocusInk.ToRgba());
            }
            HideUnusedNotes();
            overlay.Commit();
        }

        // ---- pad placement: teal around held airbases, red around existing pads ----

        private void PadRing(AvQuadBuffer b, float factor, IMapProjection projection, float px)
        {
            Rgba ok = Own.ToRgba().WithAlpha(0.62f), no = Foe.ToRgba().WithAlpha(0.62f);
            for (int i = 0; i < baseCount; i++)
            {
                SpaceMarks.Circle(baseX[i], baseZ[i], SpaceMarks.PadRingMetres, rx, rz);
                PolyRing(b, factor, projection, 1.25f * px, ok);
            }
            for (int p = 0; p < Pads; p++)
            {
                if ((padsPlaced & (1 << p)) == 0) continue;
                SpaceMarks.Circle(pads[p].X, pads[p].Z, SpaceMarks.KeepOutMetres, rx, rz);
                PolyRing(b, factor, projection, 1.25f * px, no);
            }
        }

        // ---- own pads: marker, 3 capacity pips, health bar, phase clock, build pie; build ghosts at picked spots ----

        private void OwnPads(AvQuadBuffer b, float factor, IMapProjection projection, float px)
        {
            for (int p = 0; p < Pads; p++)
            {
                if ((padsPlaced & (1 << p)) == 0 || !Project(pads[p].X, pads[p].Z, factor, projection, out float mx, out float my)) continue;
                padShown[p] = true; padMx[p] = mx; padMy[p] = my;
                OpsSiteRow s = pads[p];
                bool down = s.State == SiteState.Down, rebuilding = s.State == SiteState.Rebuilding;
                int tier = Mathf.Clamp(s.Tier > 0 ? s.Tier : (down ? 1 : 1), 1, SpaceProgression.MaxPadTier);
                Rgba ink = (down || rebuilding ? MutedInk : Own).ToRgba();
                if (desk.Pad == p) AvStrokes.Bracket(b, mx - 16f * px, my - 14f * px, 32f * px, 31f * px, 6f * px, 1.7f * px, FocusInk.ToRgba());
                LaunchComplex(b, mx, my, px, ink, s.Phase == PadPhase.Countdown && !down && !rebuilding, down, tier);
                if (rebuilding || s.Upgrading || padShare[p] > 0f) Pie(b, mx, my + 26f * px, 6f * px, padShare[p], px, FocusInk.ToRgba());
                int cap = SpaceProgression.SatsForTier(tier, SpaceMarks.PerPad);
                for (int k = 0; k < cap; k++)
                    Pip(b, mx + (k - (cap - 1) * 0.5f) * 9f * px, my - 10f * px, px, SpaceMarks.Pip(p * SpaceMarks.PerPad + k, alive, dark, launching));
                if (!down && !rebuilding)
                {
                    float w = 26f * px, health = s.Health / 100f;
                    AvStrokes.Line(b, mx - w * 0.5f, my - 17f * px, mx + w * 0.5f, my - 17f * px, 2f * px, AvInk.Hairline.ToRgba());
                    if (health > 0f)
                        AvStrokes.Line(b, mx - w * 0.5f, my - 17f * px, mx - w * 0.5f + w * health, my - 17f * px, 2f * px,
                            AvInk.State(s.State == SiteState.Damaged || health <= 0.5f ? AvState.Caution : AvState.Ready).ToRgba());
                }
                PadNote(p, s, mx, my, px);
            }
            for (int g = 0; g < ghostCount; g++)
            {
                if (!Project(ghostX[g], ghostZ[g], factor, projection, out float mx, out float my)) continue;
                Rgba ink = FocusInk.ToRgba();
                AvStrokes.DashedRing(b, mx, my, 10f * px, 10, 0.55f, 1.4f * px, ink);
                Pie(b, mx, my, 6f * px, ghostShare[g], px, ink);
                if (Note(mx, my, -14f, px, FocusInk, PadTag, 1000 + ghostPad[g] * 1000 + Mathf.RoundToInt(ghostShare[g] * 100f), out TMP_Text t))
                    AvText.Set(t, SpaceProgression.PadName(ghostPad[g]) + " " + Mathf.RoundToInt(ghostShare[g] * 100f) + "%");
            }
        }

        private void PadNote(int p, in OpsSiteRow s, float mx, float my, float px)
        {
            float left = s.State == SiteState.Down ? s.CoolingEnd - now : s.PhaseEnd - now;
            int phase = s.State == SiteState.Down ? (left > 0f ? 5 : 4) : s.State == SiteState.Rebuilding ? 6 : (int)s.Phase;
            int secs = phase == 4 || phase == 6 || phase == (int)PadPhase.Idle ? 0 : Secs(left);
            int tier = Mathf.Clamp(s.Tier > 0 ? s.Tier : 1, 1, SpaceProgression.MaxPadTier);
            int key = (p << 28) | (phase << 24) | (tier << 20) | (s.Upgrading ? (1 << 19) : 0) | (secs & 0x7FFFF);
            Color ink = phase >= 4 ? MutedInk : phase == (int)PadPhase.Idle ? Own : FocusInk;
            if (!Note(mx, my, -21f, px, ink, PadTag, key, out TMP_Text t)) return;
            string name = SpaceProgression.PadName(p) + " T" + tier + (s.Upgrading ? " UPGR" : ""), clock = FrontRules.Clock(secs);
            AvText.Set(t, phase switch
            {
                (int)PadPhase.Countdown => name + " · T-" + clock,
                (int)PadPhase.Ascent => name + " · ASCENT " + clock,
                (int)PadPhase.Turnaround => name + " · TURN " + clock,
                4 => name + " · DOWN",
                5 => name + " · DOWN · COOL " + clock,
                6 => name + " · REBUILD",
                _ => name
            });
        }

        // Launch pad symbol adds Tier 1/2/3 stacked chevrons, a vehicle stem during countdown, and a cross when down.
        private static void LaunchComplex(AvQuadBuffer b, float x, float y, float px, Rgba ink, bool vehicle, bool down, int tier)
        {
            AvStrokes.Line(b, x - 10f * px, y - 4f * px, x + 10f * px, y - 4f * px, 1.4f * px, ink);
            AvStrokes.Line(b, x - 7f * px, y - 1f * px, x, y + 9f * px, 1.6f * px, ink);
            AvStrokes.Line(b, x, y + 9f * px, x + 7f * px, y - 1f * px, 1.6f * px, ink);
            if (!down)
                for (int c = 0; c < tier; c++)
                    AvStrokes.Chevron(b, x, y + (11f + c * 4.5f) * px, 3.2f * px, 90f, 1.1f * px, c > 0 ? FocusInk.ToRgba() : ink);
            if (vehicle)
            {
                Rgba ready = FocusInk.ToRgba();
                AvStrokes.Line(b, x, y - 1f * px, x, y + 13f * px, 1.6f * px, ready);
                AvStrokes.Chevron(b, x, y + 15f * px, 3f * px, 90f, 1.3f * px, ready);
            }
            if (!down) return;
            Rgba red = Foe.ToRgba();
            AvStrokes.Line(b, x - 9f * px, y - 3f * px, x + 9f * px, y + 15f * px, 1.8f * px, red);
            AvStrokes.Line(b, x - 9f * px, y + 15f * px, x + 9f * px, y - 3f * px, 1.8f * px, red);
        }

        private static void Pip(AvQuadBuffer b, float x, float y, float px, PadPip pip)
        {
            float r = 3.2f * px;
            Rgba ink = (pip == PadPip.Dark ? MutedInk : Own).ToRgba();
            AvStrokes.Ring(b, x, y, r, 10, 1.1f * px, ink);
            if (pip == PadPip.Orbit || pip == PadPip.Dark) AvStrokes.Arc(b, x, y, r * 0.5f, 0f, 360f, 10, r, ink);
            else if (pip == PadPip.Launching) AvStrokes.Arc(b, x, y, r * 0.5f, 90f, 270f, 5, r, ink);
        }

        // A filled pie of `share` (clockwise from 12 o'clock) inside a thin ring.
        private static void Pie(AvQuadBuffer b, float x, float y, float r, float share, float px, Rgba ink)
        {
            AvStrokes.Ring(b, x, y, r, 16, 1f * px, ink.WithAlpha(0.5f));
            if (share > 0.01f) AvStrokes.Arc(b, x, y, r * 0.5f, 90f - 360f * Mathf.Clamp01(share), 90f, Mathf.Max(2, (int)(share * 16f)), r, ink);
        }

        // ---- enemy pads: a 2 km fuzz circle, or an exact bracket while launching (LAUNCH DETECTED pulse) ----

        private void EnemyPads(AvQuadBuffer b, float factor, IMapProjection projection, float px)
        {
            for (int i = 0; i < enemyPadCount; i++)
            {
                OpsSiteRow s = enemyPads[i];
                Rgba ink = (s.State == SiteState.Down ? MutedInk : Foe).ToRgba();
                if (!s.Exact)
                {
                    SpaceMarks.Circle(s.X, s.Z, SpaceMarks.EnemyFuzzMetres * 0.71f, rx, rz);
                    PolyRing(b, factor, projection, 1.3f * px, ink.WithAlpha(0.6f));
                }
                if (!Project(s.X, s.Z, factor, projection, out float mx, out float my)) continue;
                if (s.Exact) AvStrokes.Bracket(b, mx - 8f * px, my - 8f * px, 16f * px, 16f * px, 4f * px, 1.6f * px, ink);
                AvStrokes.Diamond(b, mx, my, 3.5f * px, 1.2f * px, ink);
                bool launch = s.Phase == PadPhase.Countdown || s.Phase == PadPhase.Ascent;
                int state = launch ? 1 : s.State == SiteState.Down ? 2 : s.State == SiteState.Damaged ? 3 : 0;
                if (Note(mx, my, -12f, px, launch ? Foe : MutedInk, EnemyTag, (i << 4) | state, out TMP_Text t))
                    AvText.Set(t, state switch { 1 => "LAUNCH DETECTED", 2 => "PAD DOWN", 3 => "PAD DAMAGED", _ => "PAD" });
            }
        }

        // ---- ghosts: launch draft insertion + footprint, MOVE track + cost, station pick ----

        private void Ghosts(AvQuadBuffer b, float factor, IMapProjection projection, float px)
        {
            Rgba ink = FocusInk.ToRgba();
            if (desk.HasDraft && DraftNode(out float du, out float dv))
            {
                GeoBird g = SpaceMarks.DraftOrbit(desk.DraftKind, desk.DraftBus, du, dv, now);
                Track(b, g, factor, projection, 1.3f * px, ink.WithAlpha(0.7f), ink.WithAlpha(0.25f), dashed: true);
                float nx = SpaceMarks.X(GeoBird.ClampStation(du), width), nz = SpaceMarks.Z(GeoBird.ClampStation(dv), height);
                SpaceMarks.Ring(nx, nz, desk.DraftKind, desk.DraftBus, width, rx, rz);
                PolyRing(b, factor, projection, 1.2f * px, ink.WithAlpha(0.45f));
            }
            if (desk.HasStation && Project(SpaceMarks.X(desk.StationU, width), SpaceMarks.Z(desk.StationV, height), factor, projection, out float lx, out float ly))
            {
                AvStrokes.Diamond(b, lx, ly, 11f * px, 1.6f * px, ink);
                AvStrokes.Cross(b, lx, ly, 6f * px, 1f * px, ink);
            }
            int slot = desk.Slot;
            if (!desk.HasMove || slot < 0 || slot >= Slots || (alive & (1 << slot)) == 0) return;
            if (!Project(SpaceMarks.X(desk.MoveU, width), SpaceMarks.Z(desk.MoveV, height), factor, projection, out float qx, out float qy)) return;
            GeoSpace.Refusal why = SpaceMarks.MovePlan(geo[slot], now, desk.MoveU, desk.MoveV, out GeoBird after, out float pct, out float secs);
            if (why == GeoSpace.Refusal.None) Track(b, after, factor, projection, 1.5f * px, ink.WithAlpha(0.8f), ink.WithAlpha(0.25f), dashed: true);
            AvStrokes.Ring(b, qx, qy, 9f * px, 20, 1.6f * px, why == GeoSpace.Refusal.None ? ink : Foe.ToRgba());
            AvStrokes.Cross(b, qx, qy, 13f * px, 1f * px, ink);
            int key = why == GeoSpace.Refusal.None ? (Mathf.Max(1, Mathf.CeilToInt(pct)) << 16) | Secs(secs) : -(int)why - 1;
            if (Note(qx, qy, -14f, px, why == GeoSpace.Refusal.None ? FocusInk : Foe, MoveTag, key, out TMP_Text t))
                AvText.Set(t, why == GeoSpace.Refusal.None ? SpaceMarks.MoveLabel(pct, secs) : SpaceMarks.MoveRefusal(why));
        }

        // Insertion node of the draft: the picked station, else the chosen (or AUTO) pad.
        // shortcut: without a station the host inserts over the payload's faction home (not mirrored); the pad is a stand-in until it is.
        private bool DraftNode(out float u, out float v)
        {
            u = v = 0f;
            if (desk.HasStation) { u = desk.StationU; v = desk.StationV; return true; }
            int pad = desk.DraftPad >= 0 && desk.DraftPad < Pads ? desk.DraftPad : SpaceMarks.AutoPad(padsLive, padsUp, alive | launching);
            if (pad < 0 || (padsPlaced & (1 << pad)) == 0) return false;
            u = GeoSpace.U(pads[pad].X, width); v = GeoSpace.V(pads[pad].Z, height);
            return true;
        }

        // ---- own satellites: track one period, footprint (bright ready, dim recharging), queued collections ----

        private void Satellites(AvQuadBuffer b, float factor, IMapProjection projection, float px)
        {
            for (int k = 0; k < Slots; k++)
            {
                if (!present[k] || !geo[k].Orbital) continue;
                bool selected = desk.Slot == k, unlit = darkMark[k];
                OpsSlotRow row = ops.Slots[k];
                Rgba ink = (unlit ? MutedInk : selected ? FocusInk : Own).ToRgba();
                Track(b, geo[k], factor, projection, 0.9f * px, ink.WithAlpha(selected ? 0.58f : 0.27f), ink.WithAlpha(0.12f), dashed: true);
                float lift = LiftOf(geo[k]) * px;
                Ribbon(b, geo[k], factor, projection, lift, selected, ink, px);

                // +30s and +60s forward orbital prediction ticks along the active track.
                for (int step = 1; step <= 2; step++)
                {
                    if (!SpaceMarks.SubPoint(geo[k], now + step * 30f, width, height, out float pu, out float pz)) continue;
                    if (!Project(pu, pz, factor, projection, out float pmx, out float pmy)) continue;
                    pmy += lift;
                    float tick = (step == 1 ? 3.5f : 2.5f) * px;
                    AvStrokes.Diamond(b, pmx, pmy, tick, 1.1f * px, ink.WithAlpha(selected ? 0.85f : 0.34f));
                }

                if (!unlit && SpaceMarks.SubPoint(geo[k], now, width, height, out float sx, out float sz) &&
                    Project(sx, sz, factor, projection, out float cx, out float cy))
                {
                    bool ready = row.RechargeEnd <= now && row.BusyUntil <= now;
                    SpaceMarks.Ring(sx, sz, row.Kind, geo[k].Bus, width, rx, rz);
                    if (selected && ready) Fan(b, cx, cy, factor, projection, ink.WithAlpha(0.015f), ink.WithAlpha(0.1f));
                    PolyRing(b, factor, projection, (selected ? 1.5f : 1f) * px, ink.WithAlpha(ready ? (selected ? 0.85f : 0.43f) : 0.2f));
                }
                OrbitCollection c = row.Pass;
                if (c.Status == OrbitCollection.Queued && c.At >= now &&
                    Project(SpaceMarks.X(c.U, width), SpaceMarks.Z(c.V, height), factor, projection, out float mx, out float my))
                    AvStrokes.Diamond(b, mx, my, 7f * px, 1.6f * px, FocusInk.ToRgba());
            }
        }

        // ---- per-slot aims with "NEXT PASS 0:48" ----

        private void Aims(AvQuadBuffer b, float factor, IMapProjection projection, float px)
        {
            for (int k = 0; k < Slots; k++)
            {
                if (!desk.HasAim[k] || (alive & (1 << k)) == 0) continue;
                if (!Project(SpaceMarks.X(desk.AimU[k], width), SpaceMarks.Z(desk.AimV[k], height), factor, projection, out float ax, out float ay)) continue;
                bool selected = desk.Slot == k;
                Rgba ink = FocusInk.ToRgba().WithAlpha(selected ? 1f : 0.5f);
                AvStrokes.DashedRing(b, ax, ay, 14f * px, 12, 0.6f, 1.6f * px, ink);
                AvStrokes.Cross(b, ax, ay, 4f * px, 1.2f * px, ink);
                bool has = geo[k].NextPass(now, desk.AimU[k], desk.AimV[k], SpaceProgression.Footprint(ops.Slots[k].Kind), out OrbitPass pass);
                int key = (k << 24) | (!has ? 0xFFFFFF : pass.StartAt <= now ? 0xFFFFFE : Secs(pass.StartAt - now));
                if (Note(ax, ay, -16f, px, selected ? FocusInk : MutedInk, AimTag, key, out TMP_Text t))
                    AvText.Set(t, SpaceMarks.PassLabel(has, pass, now));
            }
        }

        // ---- hostile satellites: the 8x8 sector they are in ----

        private void Hostiles(AvQuadBuffer b, float factor, IMapProjection projection, float px)
        {
            const float half = 0.5f / Sectors;
            for (int i = 0; i < Slots; i++)
            {
                if (!present[Slots + i]) continue;
                bool selected = desk.Hostile != 0 && desk.Hostile == trackIds[i];
                Rgba ink = (darkMark[Slots + i] ? MutedInk : Foe).ToRgba().WithAlpha(selected ? 0.9f : 0.35f);
                float u = geo[Slots + i].ToU, v = geo[Slots + i].ToV;
                if (!Project(SpaceMarks.X(u - half, width), SpaceMarks.Z(v - half, height), factor, projection, out float ax, out float ay) ||
                    !Project(SpaceMarks.X(u + half, width), SpaceMarks.Z(v - half, height), factor, projection, out float bx, out float by) ||
                    !Project(SpaceMarks.X(u + half, width), SpaceMarks.Z(v + half, height), factor, projection, out float cx, out float cy) ||
                    !Project(SpaceMarks.X(u - half, width), SpaceMarks.Z(v + half, height), factor, projection, out float dx, out float dy)) continue;
                Rgba wash = ink.WithAlpha(selected ? 0.075f : 0.025f);
                b.Add(ax, ay, bx, by, cx, cy, dx, dy, wash, wash, wash, wash);
                float dash = 6f * px, gap = 5f * px, w = (selected ? 1.5f : 1f) * px;
                Dashed(b, ax, ay, bx, by, dash, gap, w, ink);
                Dashed(b, bx, by, cx, cy, dash, gap, w, ink);
                Dashed(b, cx, cy, dx, dy, dash, gap, w, ink);
                Dashed(b, dx, dy, ax, ay, dash, gap, w, ink);
                if (selected)
                {
                    SectorCorner(b, ax, ay, bx, by, dx, dy, px, ink);
                    SectorCorner(b, bx, by, cx, cy, ax, ay, px, ink);
                    SectorCorner(b, cx, cy, dx, dy, bx, by, px, ink);
                    SectorCorner(b, dx, dy, ax, ay, cx, cy, px, ink);
                    // 55 km Air-Launched ASAT (ASAT-79 Apogee) engagement corridor ring.
                    float hx = SpaceMarks.X(u, width), hz = SpaceMarks.Z(v, height);
                    SpaceMarks.Circle(hx, hz, AsatAirEnvelope.MaxRangeM, rx, rz);
                    Rgba corr = CorridorInk.ToRgba().WithAlpha(0.72f);
                    for (int k = 0; k < RingPoints; k += 2)
                    {
                        int k2 = (k + 1) % RingPoints;
                        if (Project(rx[k], rz[k], factor, projection, out float p0x, out float p0y) &&
                            Project(rx[k2], rz[k2], factor, projection, out float p1x, out float p1y))
                            AvStrokes.Line(b, p0x, p0y, p1x, p1y, 1.5f * px, corr);
                    }
                }
            }
        }

        private static void SectorCorner(AvQuadBuffer b, float x, float y, float ax, float ay, float bx, float by, float px, Rgba ink)
        {
            var origin = new Vector2(x, y);
            Vector2 a = Vector2.ClampMagnitude(new Vector2(ax, ay) - origin, 16f * px);
            Vector2 c = Vector2.ClampMagnitude(new Vector2(bx, by) - origin, 16f * px);
            AvStrokes.Line(b, x + a.x, y + a.y, x, y, 2f * px, ink);
            AvStrokes.Line(b, x, y, x + c.x, y + c.y, 2f * px, ink);
        }

        // ---- ASAT: conjunction X over our threatened satellite, launcher countdown, parabolic flight arcs, kill pings ----

        private void Asat(AvQuadBuffer b, float factor, IMapProjection projection, float px)
        {
            Rgba foe = Foe.ToRgba();
            foreach (OpsPingRow ping in ops.Pings)
            {
                if (ping.Kind != OpKind.Asat || ping.Phase != OpPingPhase.Loss || ping.Until <= now || ping.Seq <= lastMapKillSeq) continue;
                lastMapKillSeq = ping.Seq;
                killRingBorn = Time.unscaledTime;
                if (ops.OutgoingTrackId > 0)
                {
                    for (int i = 0; i < Slots; i++)
                        if (trackIds[i] == ops.OutgoingTrackId)
                        {
                            killRingX = SpaceMarks.X(geo[Slots + i].ToU, width);
                            killRingZ = SpaceMarks.Z(geo[Slots + i].ToV, height);
                            break;
                        }
                }
            }

            int victim = ops.IncomingBird;
            if (victim >= 0 && victim < Slots && present[victim])
            {
                geo[victim].Project(ops.IncomingConjunctionAt, out float u, out float v);
                if (SpaceMarks.Over(u, v) && Project(SpaceMarks.X(u, width), SpaceMarks.Z(v, height), factor, projection, out float mx, out float my))
                {
                    float r = 9f * px;
                    AvStrokes.Line(b, mx - r, my - r, mx + r, my + r, 2f * px, foe);
                    AvStrokes.Line(b, mx - r, my + r, mx + r, my - r, 2f * px, foe);
                    int mode = ops.IncomingClear ? 2 : ops.IncomingLaunched ? 1 : 0;
                    float left = mode == 0 ? ops.IncomingDeadline - now : ops.IncomingConjunctionAt - now;
                    if (Note(mx, my, -13f, px, Foe, AsatTag, (mode << 24) | (mode == 2 ? 0 : Secs(left)), out TMP_Text t))
                        AvText.Set(t, mode == 2 ? "ASAT · CLEAR" : mode == 1 ? "ASAT · CONJ " + FrontRules.Clock(left) : "ASAT LAUNCH " + FrontRules.Clock(left));
                }
            }
            if (ops.OutgoingTrackId > 0)
            {
                // Our launcher sits at a live pad until it fires; then the clock rides the target's sector.
                float left = ops.OutgoingDeadline - now, mx = 0f, my = 0f;
                bool at = false;
                if (!ops.OutgoingLaunched)
                    for (int p = 0; p < Pads && !at; p++) if (padShown[p] && (padsLive & (1 << p)) != 0) { mx = padMx[p]; my = padMy[p]; at = true; }
                for (int i = 0; i < Slots && !at; i++)
                    if (trackIds[i] == ops.OutgoingTrackId && markShown[Slots + i]) { mx = markX[Slots + i]; my = markY[Slots + i]; at = true; }
                int mode = ops.OutgoingLaunched ? 1 : 0;
                if (at && Note(mx, my, 22f, px, FocusInk, LauncherTag, (mode << 24) | Secs(left), out TMP_Text t))
                    AvText.Set(t, (mode == 1 ? "INTERCEPT " : "ASAT T-") + FrontRules.Clock(left));
            }
            for (int i = 0; i < ops.Flights.Count; i++)
            {
                OpsFlightRow f = ops.Flights[i];
                if (f.EndsAt <= now || !Project(f.X, f.Z, factor, projection, out float sx, out float sy)) continue;
                float dur = Mathf.Max(5f, f.Seconds);
                float prog = Mathf.Clamp01(1f - (f.EndsAt - now) / dur);

                float tx = sx, ty = sy + 90f * px;
                if (f.Kind == OpsFlightKind.GroundAsat || f.Kind == OpsFlightKind.AirAsat)
                {
                    if (victim >= 0 && victim < Slots && markShown[victim]) { tx = markX[victim]; ty = markY[victim]; }
                    else if (ops.OutgoingTrackId > 0)
                    {
                        for (int s = 0; s < Slots; s++)
                            if (trackIds[s] == ops.OutgoingTrackId && markShown[Slots + s])
                            { tx = markX[Slots + s]; ty = markY[Slots + s]; break; }
                    }
                }
                else
                {
                    tx = sx + 22f * px;
                    ty = sy + 85f * px;
                }

                Rgba arcInk = (f.Kind == OpsFlightKind.GroundAsat ? Foe
                    : f.Kind == OpsFlightKind.AirAsat ? CorridorInk
                    : Own).ToRgba();
                const int Segs = 10;
                float lx = sx, ly = sy;
                for (int k = 1; k <= Segs; k++)
                {
                    float u = (float)k / Segs;
                    float arcLift = Mathf.Sin(u * Mathf.PI) * 34f * px;
                    float kx = Mathf.Lerp(sx, tx, u);
                    float ky = Mathf.Lerp(sy, ty, u) + arcLift;
                    if (u <= prog + 0.08f) AvStrokes.Line(b, lx, ly, kx, ky, 1.7f * px, arcInk.WithAlpha(0.9f));
                    else if ((k & 1) == 0) AvStrokes.Line(b, lx, ly, kx, ky, 1.1f * px, arcInk.WithAlpha(0.35f));
                    lx = kx; ly = ky;
                }
                float hx = Mathf.Lerp(sx, tx, prog);
                float hy = Mathf.Lerp(sy, ty, prog) + Mathf.Sin(prog * Mathf.PI) * 34f * px;
                AvStrokes.Chevron(b, hx, hy, 5.5f * px, Mathf.Atan2(ty - sy, tx - sx) * Mathf.Rad2Deg, 1.6f * px, new Rgba(1f, 0.94f, 0.8f, 1f));
                AvStrokes.Ring(b, hx, hy, 7.5f * px, 12, 1.1f * px, arcInk.WithAlpha(0.8f));
            }
        }

        // The orbit itself, lifted to the bird's height: brightest at the bird, fading both ways, chevrons ahead of it.
        private void Ribbon(AvQuadBuffer b, in GeoBird g, float factor, IMapProjection projection, float lift, bool selected, Rgba ink, float px)
        {
            int n = SpaceMarks.Track(g, now, width, height, tx, tz, tLink), at = SpaceMarks.PastSamples;
            float pmx = 0f, pmy = 0f;
            bool prevOk = false;
            for (int i = 0; i < n; i++)
            {
                bool ok = Project(tx[i], tz[i], factor, projection, out float mx, out float my);
                my += lift;
                if (ok && prevOk && tLink[i])
                {
                    float d = i <= at ? (at - i) / (float)Mathf.Max(1, at) : (i - at) / (float)Mathf.Max(1, n - 1 - at);
                    float a = (selected ? 0.96f : 0.44f) * Mathf.Max(0.12f, (1f - d) * (1f - d));
                    if (i > at || (i & 1) == 0)
                        AvStrokes.Line(b, pmx, pmy, mx, my, (selected ? 1.7f : 1f) * px, ink.WithAlpha(a), selected ? 0.7f * px : 0f);
                    if (selected && i > at && (i - at) % 10 == 0)
                        AvStrokes.Chevron(b, mx, my, 6f * px, Mathf.Atan2(my - pmy, mx - pmx) * Mathf.Rad2Deg, 1.2f * px, ink.WithAlpha(a));
                }
                pmx = mx; pmy = my; prevOk = ok;
            }
        }

        private void Track(AvQuadBuffer b, in GeoBird g, float factor, IMapProjection projection, float w, Rgba near, Rgba past, bool dashed)
        {
            int n = SpaceMarks.Track(g, now, width, height, tx, tz, tLink);
            float pmx = 0f, pmy = 0f;
            bool prevOk = false;
            for (int i = 0; i < n; i++)
            {
                bool ok = Project(tx[i], tz[i], factor, projection, out float mx, out float my);
                if (ok && prevOk && tLink[i] && (!dashed || (i & 1) == 0))
                    AvStrokes.Line(b, pmx, pmy, mx, my, w, i <= SpaceMarks.PastSamples ? past : near);
                pmx = mx; pmy = my; prevOk = ok;
            }
        }

        private void DrawLook(AvQuadBuffer b, float factor, IMapProjection projection, float px, Rgba ink)
        {
            float cx = SpaceMarks.X(lookU, width), cz = SpaceMarks.Z(lookV, height);
            float hw = lookKm * 500f, hh = lookKm * 500f / lookAspect;
            rx[0] = cx - hw; rz[0] = cz - hh; rx[1] = cx + hw; rz[1] = cz - hh;
            rx[2] = cx + hw; rz[2] = cz + hh; rx[3] = cx - hw; rz[3] = cz + hh;
            float lx = 0f, ly = 0f;
            for (int i = 0; i <= 4; i++)
            {
                if (!Project(rx[i % 4], rz[i % 4], factor, projection, out float mx, out float my)) return;
                if (i > 0) AvStrokes.Line(b, lx, ly, mx, my, 1.8f * px, ink);
                lx = mx; ly = my;
            }
            if (Project(cx, cz, factor, projection, out float ox, out float oy)) AvStrokes.Cross(b, ox, oy, 4f * px, 1f * px, ink.WithAlpha(0.6f));
        }

        private void PolyRing(AvQuadBuffer b, float factor, IMapProjection projection, float w, Rgba ink)
        {
            float fx = 0f, fy = 0f, lx = 0f, ly = 0f;
            bool first = false, last = false;
            for (int i = 0; i < RingPoints; i++)
            {
                bool ok = Project(rx[i], rz[i], factor, projection, out float mx, out float my);
                if (i == 0) { first = ok; fx = mx; fy = my; }
                else if (ok && last) AvStrokes.Line(b, lx, ly, mx, my, w, ink);
                lx = mx; ly = my; last = ok;
            }
            if (first && last) AvStrokes.Line(b, lx, ly, fx, fy, w, ink);
        }
    }
}
