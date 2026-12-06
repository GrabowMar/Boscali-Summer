using TMPro;
using UnityEngine;
using BoscaliSummer.Features.Support.Domain.Fronts;
using BoscaliSummer.Features.Support.Domain.Ops;
using BoscaliSummer.Features.Support.Domain.Space;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Support.Runtime;

namespace BoscaliSummer.Features.Support.Presentation.Space;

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

    private void DrawOverlay(float factor, float scale, bool projected)
    {
        AvQuadBuffer b = overlay.Buffer;
        b.Clear();
        noteCount = 0;
        for (int p = 0; p < Pads; p++) padShown[p] = false;
        if (active && ops != null)
        {
            float px = 1f / scale;
            if (ring) PadRing(b, factor, projected, px);
            OwnPads(b, factor, projected, px);
            EnemyPads(b, factor, projected, px);
            Ghosts(b, factor, projected, px);
            Satellites(b, factor, projected, px);
            Aims(b, factor, projected, px);
            Hostiles(b, factor, projected, px);
            Asat(b, factor, projected, px);
            if (look) DrawLook(b, factor, projected, px, FocusInk.ToRgba());
        }
        HideUnusedNotes();
        overlay.Commit();
    }

    // ---- pad placement: teal around held airbases, red around existing pads ----

    private void PadRing(AvQuadBuffer b, float factor, bool projected, float px)
    {
        Rgba ok = Own.ToRgba().WithAlpha(0.62f), no = Foe.ToRgba().WithAlpha(0.62f);
        for (int i = 0; i < baseCount; i++)
        {
            SpaceMarks.Circle(baseX[i], baseZ[i], SpaceMarks.PadRingMetres, rx, rz);
            PolyRing(b, factor, projected, 1.25f * px, ok);
        }
        for (int p = 0; p < Pads; p++)
        {
            if ((padsPlaced & (1 << p)) == 0) continue;
            SpaceMarks.Circle(pads[p].X, pads[p].Z, SpaceMarks.KeepOutMetres, rx, rz);
            PolyRing(b, factor, projected, 1.25f * px, no);
        }
    }

    // ---- own pads: marker, 3 capacity pips, health bar, phase clock, build pie; build ghosts at picked spots ----

    private void OwnPads(AvQuadBuffer b, float factor, bool projected, float px)
    {
        for (int p = 0; p < Pads; p++)
        {
            if ((padsPlaced & (1 << p)) == 0 || !Project(pads[p].X, pads[p].Z, factor, projected, out float mx, out float my)) continue;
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
            if (!Project(ghostX[g], ghostZ[g], factor, projected, out float mx, out float my)) continue;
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

    private void EnemyPads(AvQuadBuffer b, float factor, bool projected, float px)
    {
        for (int i = 0; i < enemyPadCount; i++)
        {
            OpsSiteRow s = enemyPads[i];
            Rgba ink = (s.State == SiteState.Down ? MutedInk : Foe).ToRgba();
            if (!s.Exact)
            {
                SpaceMarks.Circle(s.X, s.Z, SpaceMarks.EnemyFuzzMetres * 0.71f, rx, rz);
                PolyRing(b, factor, projected, 1.3f * px, ink.WithAlpha(0.6f));
            }
            if (!Project(s.X, s.Z, factor, projected, out float mx, out float my)) continue;
            if (s.Exact) AvStrokes.Bracket(b, mx - 8f * px, my - 8f * px, 16f * px, 16f * px, 4f * px, 1.6f * px, ink);
            AvStrokes.Diamond(b, mx, my, 3.5f * px, 1.2f * px, ink);
            bool launch = s.Phase == PadPhase.Countdown || s.Phase == PadPhase.Ascent;
            int state = launch ? 1 : s.State == SiteState.Down ? 2 : s.State == SiteState.Damaged ? 3 : 0;
            if (Note(mx, my, -12f, px, launch ? Foe : MutedInk, EnemyTag, (i << 4) | state, out TMP_Text t))
                AvText.Set(t, state switch { 1 => "LAUNCH DETECTED", 2 => "PAD DOWN", 3 => "PAD DAMAGED", _ => "PAD" });
        }
    }

    // ---- ghosts: launch draft insertion + footprint, MOVE track + cost, station pick ----

    private void Ghosts(AvQuadBuffer b, float factor, bool projected, float px)
    {
        Rgba ink = FocusInk.ToRgba();
        if (desk.HasDraft && DraftNode(out float du, out float dv))
        {
            GeoBird g = SpaceMarks.DraftOrbit(desk.DraftKind, desk.DraftBus, du, dv, now);
            Track(b, g, factor, projected, 1.3f * px, ink.WithAlpha(0.7f), ink.WithAlpha(0.25f), dashed: true);
            float nx = SpaceMarks.X(GeoBird.ClampStation(du), width), nz = SpaceMarks.Z(GeoBird.ClampStation(dv), height);
            SpaceMarks.Ring(nx, nz, desk.DraftKind, desk.DraftBus, width, rx, rz);
            PolyRing(b, factor, projected, 1.2f * px, ink.WithAlpha(0.45f));
        }
        if (desk.HasStation && Project(SpaceMarks.X(desk.StationU, width), SpaceMarks.Z(desk.StationV, height), factor, projected, out float lx, out float ly))
        {
            AvStrokes.Diamond(b, lx, ly, 11f * px, 1.6f * px, ink);
            AvStrokes.Cross(b, lx, ly, 6f * px, 1f * px, ink);
        }
        int slot = desk.Slot;
        if (!desk.HasMove || slot < 0 || slot >= Slots || (alive & (1 << slot)) == 0) return;
        if (!Project(SpaceMarks.X(desk.MoveU, width), SpaceMarks.Z(desk.MoveV, height), factor, projected, out float qx, out float qy)) return;
        GeoSpace.Refusal why = SpaceMarks.MovePlan(geo[slot], now, desk.MoveU, desk.MoveV, out GeoBird after, out float pct, out float secs);
        if (why == GeoSpace.Refusal.None) Track(b, after, factor, projected, 1.5f * px, ink.WithAlpha(0.8f), ink.WithAlpha(0.25f), dashed: true);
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

    private void Satellites(AvQuadBuffer b, float factor, bool projected, float px)
    {
        for (int k = 0; k < Slots; k++)
        {
            if (!present[k] || !geo[k].Orbital) continue;
            bool selected = desk.Slot == k, unlit = darkMark[k];
            OpsSlotRow row = ops.Slots[k];
            Rgba ink = (unlit ? MutedInk : selected ? FocusInk : Own).ToRgba();
            Track(b, geo[k], factor, projected, 0.9f * px, ink.WithAlpha(selected ? 0.58f : 0.27f), ink.WithAlpha(0.12f), dashed: true);
            float lift = LiftOf(geo[k]) * px;
            Ribbon(b, geo[k], factor, projected, lift, selected, ink, px);

            // +30s and +60s forward orbital prediction ticks along the active track.
            for (int step = 1; step <= 2; step++)
            {
                if (!SpaceMarks.SubPoint(geo[k], now + step * 30f, width, height, out float pu, out float pz)) continue;
                if (!Project(pu, pz, factor, projected, out float pmx, out float pmy)) continue;
                pmy += lift;
                float tick = (step == 1 ? 3.5f : 2.5f) * px;
                AvStrokes.Diamond(b, pmx, pmy, tick, 1.1f * px, ink.WithAlpha(selected ? 0.85f : 0.34f));
            }

            if (!unlit && SpaceMarks.SubPoint(geo[k], now, width, height, out float sx, out float sz) &&
                Project(sx, sz, factor, projected, out float cx, out float cy))
            {
                bool ready = row.RechargeEnd <= now && row.BusyUntil <= now;
                SpaceMarks.Ring(sx, sz, row.Kind, geo[k].Bus, width, rx, rz);
                if (selected && ready) Fan(b, cx, cy, factor, projected, ink.WithAlpha(0.015f), ink.WithAlpha(0.1f));
                PolyRing(b, factor, projected, (selected ? 1.5f : 1f) * px, ink.WithAlpha(ready ? (selected ? 0.85f : 0.43f) : 0.2f));
            }
            OrbitCollection c = row.Pass;
            if (c.Status == OrbitCollection.Queued && c.At >= now &&
                Project(SpaceMarks.X(c.U, width), SpaceMarks.Z(c.V, height), factor, projected, out float mx, out float my))
                AvStrokes.Diamond(b, mx, my, 7f * px, 1.6f * px, FocusInk.ToRgba());
        }
    }

    // ---- per-slot aims with "NEXT PASS 0:48" ----

    private void Aims(AvQuadBuffer b, float factor, bool projected, float px)
    {
        for (int k = 0; k < Slots; k++)
        {
            if (!desk.HasAim[k] || (alive & (1 << k)) == 0) continue;
            if (!Project(SpaceMarks.X(desk.AimU[k], width), SpaceMarks.Z(desk.AimV[k], height), factor, projected, out float ax, out float ay)) continue;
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

    private void Hostiles(AvQuadBuffer b, float factor, bool projected, float px)
    {
        const float half = 0.5f / Sectors;
        for (int i = 0; i < Slots; i++)
        {
            if (!present[Slots + i]) continue;
            bool selected = desk.Hostile != 0 && desk.Hostile == trackIds[i];
            Rgba ink = (darkMark[Slots + i] ? MutedInk : Foe).ToRgba().WithAlpha(selected ? 0.9f : 0.35f);
            float u = geo[Slots + i].ToU, v = geo[Slots + i].ToV;
            if (!Project(SpaceMarks.X(u - half, width), SpaceMarks.Z(v - half, height), factor, projected, out float ax, out float ay) ||
                !Project(SpaceMarks.X(u + half, width), SpaceMarks.Z(v - half, height), factor, projected, out float bx, out float by) ||
                !Project(SpaceMarks.X(u + half, width), SpaceMarks.Z(v + half, height), factor, projected, out float cx, out float cy) ||
                !Project(SpaceMarks.X(u - half, width), SpaceMarks.Z(v + half, height), factor, projected, out float dx, out float dy)) continue;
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
                    if (Project(rx[k], rz[k], factor, projected, out float p0x, out float p0y) &&
                        Project(rx[k2], rz[k2], factor, projected, out float p1x, out float p1y))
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

    private void Asat(AvQuadBuffer b, float factor, bool projected, float px)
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
            if (SpaceMarks.Over(u, v) && Project(SpaceMarks.X(u, width), SpaceMarks.Z(v, height), factor, projected, out float mx, out float my))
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
            if (f.EndsAt <= now || !Project(f.X, f.Z, factor, projected, out float sx, out float sy)) continue;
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
    private void Ribbon(AvQuadBuffer b, in GeoBird g, float factor, bool projected, float lift, bool selected, Rgba ink, float px)
    {
        int n = SpaceMarks.Track(g, now, width, height, tx, tz, tLink), at = SpaceMarks.PastSamples;
        float pmx = 0f, pmy = 0f;
        bool prevOk = false;
        for (int i = 0; i < n; i++)
        {
            bool ok = Project(tx[i], tz[i], factor, projected, out float mx, out float my);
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

    private void Track(AvQuadBuffer b, in GeoBird g, float factor, bool projected, float w, Rgba near, Rgba past, bool dashed)
    {
        int n = SpaceMarks.Track(g, now, width, height, tx, tz, tLink);
        float pmx = 0f, pmy = 0f;
        bool prevOk = false;
        for (int i = 0; i < n; i++)
        {
            bool ok = Project(tx[i], tz[i], factor, projected, out float mx, out float my);
            if (ok && prevOk && tLink[i] && (!dashed || (i & 1) == 0))
                AvStrokes.Line(b, pmx, pmy, mx, my, w, i <= SpaceMarks.PastSamples ? past : near);
            pmx = mx; pmy = my; prevOk = ok;
        }
    }

    private void DrawLook(AvQuadBuffer b, float factor, bool projected, float px, Rgba ink)
    {
        float cx = SpaceMarks.X(lookU, width), cz = SpaceMarks.Z(lookV, height);
        float hw = lookKm * 500f, hh = lookKm * 500f / lookAspect;
        rx[0] = cx - hw; rz[0] = cz - hh; rx[1] = cx + hw; rz[1] = cz - hh;
        rx[2] = cx + hw; rz[2] = cz + hh; rx[3] = cx - hw; rz[3] = cz + hh;
        float lx = 0f, ly = 0f;
        for (int i = 0; i <= 4; i++)
        {
            if (!Project(rx[i % 4], rz[i % 4], factor, projected, out float mx, out float my)) return;
            if (i > 0) AvStrokes.Line(b, lx, ly, mx, my, 1.8f * px, ink);
            lx = mx; ly = my;
        }
        if (Project(cx, cz, factor, projected, out float ox, out float oy)) AvStrokes.Cross(b, ox, oy, 4f * px, 1f * px, ink.WithAlpha(0.6f));
    }

    private void PolyRing(AvQuadBuffer b, float factor, bool projected, float w, Rgba ink)
    {
        float fx = 0f, fy = 0f, lx = 0f, ly = 0f;
        bool first = false, last = false;
        for (int i = 0; i < RingPoints; i++)
        {
            bool ok = Project(rx[i], rz[i], factor, projected, out float mx, out float my);
            if (i == 0) { first = ok; fx = mx; fy = my; }
            else if (ok && last) AvStrokes.Line(b, lx, ly, mx, my, w, ink);
            lx = mx; ly = my; last = ok;
        }
        if (first && last) AvStrokes.Line(b, lx, ly, fx, fy, w, ink);
    }
}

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

    private void DrawFx(float factor, float scale, bool projected)
    {
        AvQuadBuffer b = fx.Buffer;
        b.Clear();
        if (ops != null)
        {
            float px = 1f / scale, t = Time.unscaledTime, live = SupportManager.MissionNow();
            for (int i = 0; i < Marks; i++) if (markShown[i]) Tether(b, i, px, t);
            for (int i = 0; i < Slots; i++) if (markShown[i] && !darkMark[i]) Sensor(b, i, factor, projected, px, t, live);
            if (active)
            {
                Beams(b, px, t);
                PadFx(b, px, t, live);
                EnemyFx(b, factor, projected, px, t);
                KillRingFx(b, factor, projected, px, t);
                CursorReticleFx(b, factor, projected, px, t);
            }
        }
        fx.Commit();
    }

    private void CursorReticleFx(AvQuadBuffer b, float factor, bool projected, float px, float t)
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
            float rPx = Project(groundWX[slot] + rMetres, groundWZ[slot], factor, projected, out float ex, out float ey)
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

    private void KillRingFx(AvQuadBuffer b, float factor, bool projected, float px, float t)
    {
        float age = t - killRingBorn;
        if (age < 0f || age > 20f) return;
        if (!Project(killRingX, killRingZ, factor, projected, out float kx, out float ky)) return;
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

    private void Sensor(AvQuadBuffer b, int i, float factor, bool projected, float px, float t, float live)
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
                    if (Project(cx + Mathf.Cos(a) * r, cz + Mathf.Sin(a) * r, factor, projected, out float ex, out float ey))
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
                    if (Project(cx + Mathf.Cos(a) * r, cz + Mathf.Sin(a) * r, factor, projected, out float ox, out float oy) &&
                        Project(cx + Mathf.Cos(a) * r * 0.8f, cz + Mathf.Sin(a) * r * 0.8f, factor, projected, out float ix, out float iy))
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
                    bool ok = Project(sx[k], sz[k], factor, projected, out float mx, out float my);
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

    private void EnemyFx(AvQuadBuffer b, float factor, bool projected, float px, float t)
    {
        float f = Mathf.Repeat(t, 1f);
        for (int i = 0; i < enemyPadCount; i++)
        {
            OpsSiteRow s = enemyPads[i];
            if (s.Phase != PadPhase.Countdown && s.Phase != PadPhase.Ascent) continue;
            if (!Project(s.X, s.Z, factor, projected, out float x, out float y)) continue;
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
    private void Fan(AvQuadBuffer b, float cx, float cy, float factor, bool projected, Rgba centre, Rgba rim)
    {
        float lx = 0f, ly = 0f, fx0 = 0f, fy0 = 0f;
        bool last = false, first = false;
        for (int i = 0; i < RingPoints; i++)
        {
            bool ok = Project(rx[i], rz[i], factor, projected, out float mx, out float my);
            if (i == 0) { first = ok; fx0 = mx; fy0 = my; }
            else if (ok && last) b.Add(cx, cy, lx, ly, mx, my, cx, cy, centre, rim, rim, centre);
            lx = mx; ly = my; last = ok;
        }
        if (first && last) b.Add(cx, cy, lx, ly, fx0, fy0, cx, cy, centre, rim, rim, centre);
    }
}
