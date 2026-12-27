using System;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Cockpit.Domain;
using NuclearOption.PhysicalHUD;
using UnityEngine;
using UnityEngine.UI;

namespace BoscaliSummer.Features.Cockpit.Presentation;

/// <summary>
/// Weapons outside the game's throttle arc, countermeasures outside its fuel arc, drawn as the same kind of arc. Every station is one
/// cell that empties with its rounds, with its number and kind beside it; the selected weapon and its state always stand at the same place.
/// </summary>
internal sealed class NoseStores
{
    // The game's own arcs turn around (-48, 0) and (48, 0); these are one step further out.
    private const float ArcX = 48f, R = 446f, Half = 19.5f, Gap = 1.2f, Depth = 5f;
    private const float LeaderX = 534f, TextX = LeaderX + 12f, CountermeasureX = 522f, BlockW = 200f, FiredS = 0.45f;

    private readonly int[] lastAmmo = new int[HudCm.MaxStations], fired = new int[HudCm.MaxStations];
    private readonly float[] firedAt = new float[HudCm.MaxStations];
    private GlassPen right, left;
    private RawImage art, artSpent;
    private float calledAt = float.NaN, rangeAt = float.NaN, shotAt = float.NegativeInfinity, shotFrom, lastCap, lastCapAt = float.NaN;
    private bool primed;

    /// <summary>True while the weapon block is up, so the game's flat panel can go.</summary>
    public bool Shown { get; private set; }

    public void Frame(bool want, byte call, float now)
    {
        StoresScope d = default;
        bool live = want && ScopeBus.TryRead(out d);
        Shown = live && GlassMount.Ready(GlassMount.Weapons, ref right, "Weapon") & GlassMount.Ready(GlassMount.Countermeasures, ref left, "Countermeasure");
        if (right != null && right.Alive) right.Show(Shown ? 1f : 0f);
        if (left != null && left.Alive) left.Show(Shown ? 1f : 0f);
        if (!Shown)
        {
            primed = false;
            lastCapAt = float.NaN;
            return;
        }

        right.Begin();
        PaintWeapons(right, d, now);
        right.End();
        left.Begin();
        PaintDefence(left, d, call, now);
        left.End();
    }

    // Degrees are measured up from the horizon; side is 1 on the right and -1 on the left.
    private static float Deg(float side, float up) => side * (90f - up);

    // A spent station is a dashed outline: empty reads as empty without its colour.
    private static void Cell(GlassPen g, float side, float top, float bottom, float fill, ScopeTone tone, float w, bool spent = false)
    {
        float cx = side * ArcX;
        for (float at = top; at > bottom; at -= spent ? 1.3f : float.PositiveInfinity)
        {
            float a = Deg(side, at), b = Deg(side, spent ? Mathf.Max(bottom, at - 0.75f) : bottom);
            g.Arc(cx, 0f, R - Depth, a, b, tone, 1f, w);
            g.Arc(cx, 0f, R + Depth, a, b, tone, 1f, w);
        }
        Cap(g, cx, Deg(side, top), tone, 1f, w);
        Cap(g, cx, Deg(side, bottom), tone, 1f, w);
        const float inset = 0.3f;
        if (fill > 0.001f) g.Arc(cx, 0f, R, Deg(side, bottom + inset), Deg(side, bottom + inset + (top - bottom - 2f * inset) * Mathf.Min(1f, fill)), tone, 1f, Depth);
    }

    private static void Cap(GlassPen g, float cx, float deg, ScopeTone tone, float alpha, float w)
    {
        GlassPen.Polar(deg, R - Depth, out float x0, out float y0);
        GlassPen.Polar(deg, R + Depth, out float x1, out float y1);
        g.Line(cx + x0, y0, cx + x1, y1, tone, alpha, w);
    }

    private static void Span(int i, int n, out float top, out float bottom)
    {
        float step = 2f * Half / n;
        top = Half - i * step - Gap * 0.5f;
        bottom = Half - (i + 1) * step + Gap * 0.5f;
    }

    private void PaintWeapons(GlassPen g, in StoresScope d, float now)
    {
        string selectedName = d.Selected >= 0 ? d.Stations[d.Selected].Name : null;
        // Many small stations at a large text size have no room for their numbers; the cells still show the rounds.
        bool named = d.StationCount > 0 && 2f * Half * Mathf.Deg2Rad * R / d.StationCount >= GlassType.Label * g.K;
        for (int i = 0; i < d.StationCount; i++)
        {
            StoreStation s = d.Stations[i];
            bool selected = i == d.Selected, same = s.Name == selectedName;
            bool spent = s.Ammo <= 0 && !s.Reloading;
            Span(i, d.StationCount, out float top, out float bottom);
            float fill = s.Reloading ? s.ReloadElapsed : StoresMath.Fraction(s.Ammo, s.Max);
            ScopeTone tone = s.Reloading ? ScopeTone.Amber : selected ? ScopeTone.Hi : same ? ScopeTone.Ink : ScopeTone.Dim;
            Cell(g, 1f, top, bottom, float.IsNaN(fill) ? 0f : fill, tone, selected ? GlassType.Line : GlassType.Thin, spent);
            if (selected || !named) continue;
            GlassPen.Polar(Deg(1f, (top + bottom) * 0.5f), R + Depth + 7f, out float x0, out float y0);
            float w = g.Text(s.Class == StoreClass.Gun ? MfdStrings.Scope.G : ScopeStr.Int(s.Slot), ArcX + x0, y0, GlassType.Label, tone);
            StoreShapes.Draw(g, s.Class, ArcX + x0 + w + 13f, y0, 10f, 4.5f, tone);
        }
        if (d.Selected < 0) { Art(g, default, 0f, 0f, 0f, 0f, ScopeTone.Dim); return; }

        StoreStation sel = d.Stations[d.Selected];
        StoresMath.Pool(d, d.Selected, out int total, out int max);
        StoreState state = StoresMath.StateOf(d);
        bool low = StoresMath.Low(total, max), empty = total <= 0 && !sel.Reloading, safe = state == StoreState.Safe;
        float k = g.K, x = TextX, rule = -22f * k, room = GlassMount.RightEdge - x;
        ReadOnlySpan<char> name = sel.Name.AsSpan(0, Mathf.Clamp((int)(room / g.Width(1, GlassType.Value)), 0, sel.Name.Length));

        // The leader ties the fixed text to the selected cell.
        Span(d.Selected, d.StationCount, out float selTop, out float selBottom);
        GlassPen.Polar(Deg(1f, (selTop + selBottom) * 0.5f), R + Depth, out float tipX, out float tipY);
        float width = Mathf.Min(room, Mathf.Max(BlockW * k, g.Width(name.Length, GlassType.Value)));
        g.Line(ArcX + tipX, tipY, LeaderX, tipY, ScopeTone.Ink, 1f, GlassType.Thin);
        g.Line(LeaderX, tipY, LeaderX, rule, ScopeTone.Ink, 1f, GlassType.Thin);
        g.Line(LeaderX, rule, x + width, rule, ScopeTone.Ink, 1f, GlassType.Thin);

        Art(g, sel, x, rule - 65f * k, Mathf.Min(width, 240f * k), StoresMath.Magazine(sel.Class, max) ? StoresMath.Fraction(total, max) : 1f, StoresMath.ArtTone(state, low));
        g.Text(name, x, rule - 20f * k, GlassType.Value, safe ? ScopeTone.Dim : ScopeTone.Hi);

        float row = rule + 34f * k;
        ScopeTone rounds = empty ? ScopeTone.Red : low || sel.Reloading ? ScopeTone.Amber : safe ? ScopeTone.Dim : ScopeTone.Hi;
        float w = g.Text(ScopeStr.Int(total), x, row, GlassType.Hero, rounds);
        if (max > 1) w += g.Text(ScopeStr.Cat("/", max), x + w + 4f, row + 9f * k, GlassType.Label, ScopeTone.Dim) + 4f;
        if (StoresMath.ShowPips(sel.Class, max)) Pips(g, x + w + 18f * k, row + 9f * k, total, max, StoresMath.Cued(total, d.Targets, d.Salvo));

        row += 38f * k;
        State(g, d, sel, state, x, row, now);
        if (sel.Class != StoreClass.Gun)
        {
            w = g.Text(StoresMath.ClassWord(sel.Class), x + width, row, GlassType.Label, ScopeTone.Dim, GlassAlign.Right);
            g.Text(ScopeStr.Int(sel.Slot), x + width - w - 8f, row, GlassType.Label, ScopeTone.Dim, GlassAlign.Right);
        }
        if (d.HasCap) Capacitor(g, d, x, row + 30f * k, now);
        else lastCapAt = float.NaN;
    }

    // One mark per round: bright ones go with the next press, a spent round leaves a faint outline.
    private static void Pips(GlassPen g, float x, float y, int total, int max, int cued)
    {
        for (int i = 0; i < max; i++)
        {
            bool loaded = i < total;
            g.Diamond(x + i * 13f * g.K, y, i < cued ? 6f : 4.5f, i < cued ? ScopeTone.Hi : loaded ? ScopeTone.Ink : ScopeTone.Faint, 1f, GlassType.Thin, loaded);
        }
    }

    private void Capacitor(GlassPen g, in StoresScope d, float x, float y, float now)
    {
        float full = d.CapMaxKj > 0f ? d.CapMaxKj : Mathf.Max(1f, d.CapKj), share = Mathf.Clamp01(d.CapKj / full), w = 120f * g.K, inner = w - 6f;
        bool low = StoresMath.CapLow(d.CapKj, full), jamming = false;
        for (int i = 0; i < d.CmCount; i++) jamming |= d.Cm[i].Chargeable && d.Cm[i].Active;
        if (!float.IsNaN(lastCapAt) && now > lastCapAt && StoresMath.Shot(lastCap, d.CapKj, now - lastCapAt, full, out _)) { shotAt = now; shotFrom = Mathf.Clamp01(lastCap / full); }
        if (float.IsNaN(lastCapAt) || now > lastCapAt) { lastCap = d.CapKj; lastCapAt = now; }

        ScopeTone tone = low ? ScopeTone.Amber : jamming ? ScopeTone.Hi : ScopeTone.Ink;
        g.Bar(x, y - 6f, w, 12f, share, tone);
        // What a shot has just taken glows and fades.
        if (now - shotAt < StoresMath.ShotWordS) g.Fill(x + 3f + inner * share, y - 3f, inner * Mathf.Max(0f, shotFrom - share), 6f, ScopeTone.Hi, 0.6f * (1f - (now - shotAt) / StoresMath.ShotWordS));
        if (jamming) g.Arrow(x + 3f + inner * share, y + 14f + (AvMotion.ReducedMotion ? 0 : (int)(now * 4f) % 2 * 2), 0f, 6f, ScopeTone.Hi, 1f, GlassType.Thin, fill: true);
        g.Text(ScopeStr.Cat("", (int)Mathf.Round(d.CapKj), " kJ"), x + w + 10f, y, GlassType.Label, tone);
    }

    private void State(GlassPen g, in StoresScope d, in StoreStation s, StoreState state, float x, float y, float now)
    {
        float size = GlassType.Label;
        bool inRange = state == StoreState.Armed && d.InRange;
        if (!inRange) rangeAt = float.NaN;
        else if (float.IsNaN(rangeAt)) rangeAt = now;

        if (state == StoreState.Reload)
            g.Text(float.IsNaN(s.ReloadLeftS) ? MfdStrings.Glass.Reload : ScopeStr.Cat(MfdStrings.Glass.Reload + " ", Mathf.Max(0f, s.ReloadLeftS), 1, " s"), x, y, size, ScopeTone.Amber);
        else if (state == StoreState.Empty) g.Text(MfdStrings.Glass.Empty, x, y, size, ScopeTone.Red);
        else if (state == StoreState.Safe) g.Text(MfdStrings.Glass.Safe, x, y, size, ScopeTone.Dim);
        else if (inRange)
        {
            float w = g.Text(MfdStrings.Glass.InRange, x + 8f, y, size, ScopeTone.Hi), h = 26f * g.K;
            g.Box(x, y - h * 0.5f, w + 16f, h, ScopeTone.Hi, HudFlash.FrameAlpha(now - rangeAt, float.PositiveInfinity), GlassType.Line);
            if (d.Targets > 1) g.Text(ScopeStr.Cat("x", d.Targets), x + w + 28f, y, size, ScopeTone.Ink);
        }
        else if (StoresMath.ShowTargets(s.Class))
            g.Text(d.Targets <= 0 ? MfdStrings.Glass.NoTarget : d.Targets == 1 ? MfdStrings.Glass.OneTarget : ScopeStr.Cat("", d.Targets, MfdStrings.Glass.Targets), x, y, size, d.Targets > 0 ? ScopeTone.Ink : ScopeTone.Dim);
        else if (d.TurretAuto) g.Text(MfdStrings.Glass.TurretAuto, x, y, size, ScopeTone.Dim);
        else if (d.Link) g.Text(MfdStrings.Glass.GunsLinked, x, y, size, ScopeTone.Dim);
    }

    // The weapon's own picture from the game, above its name; a magazine empties from the right.
    private void Art(GlassPen g, in StoreStation s, float x, float y, float w, float fill, ScopeTone tone)
    {
        if (art == null)
        {
            artSpent = NewArt(g.Root, "ArtSpent");
            art = NewArt(g.Root, "Art");
        }
        bool picture = StoreIcons.TryGet(s.Icon, out Texture2D mask, out ArtBounds ink);
        float h = 48f * g.K;
        ArtPlace place = picture ? StoreArt.Fit(ink, mask.width, mask.height, 0f, 0f, w, h) : default;
        picture &= place.W > 0f;
        AvBind.Active(art, picture);
        AvBind.Active(artSpent, picture && fill < 0.999f);
        if (!picture)
        {
            if (w > 0f) StoreShapes.Draw(g, s.Class, x + 70f, y, 70f, 10f, tone);
            return;
        }
        Place(art, mask, place.Slice(0f, fill), g, x - place.X, y, tone, 1f);
        Place(artSpent, mask, place.Slice(fill, 1f), g, x - place.X, y, ScopeTone.Ink, StoresMath.SpentArtAlpha);
    }

    private static void Place(RawImage image, Texture2D mask, in ArtPlace place, GlassPen g, float x, float y, ScopeTone tone, float alpha)
    {
        if (image.texture != mask) image.texture = mask;
        image.uvRect = Rect.MinMaxRect(place.U0, 1f - place.V1, place.U1, 1f - place.V0);
        image.rectTransform.anchoredPosition = g.Local(x + place.X, y);
        image.rectTransform.sizeDelta = new Vector2(place.W, place.H);
        AvBind.Color(image, g.Paint(tone, alpha));
    }

    private static RawImage NewArt(RectTransform parent, string name)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(RawImage)) { layer = parent.gameObject.layer };
        var rect = (RectTransform)go.transform;
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0f, 0.5f);
        RawImage image = go.GetComponent<RawImage>();
        image.raycastTarget = false;
        return image;
    }

    private void PaintDefence(GlassPen g, in StoresScope d, byte call, float now)
    {
        int n = Mathf.Min(d.CmCount, HudCm.MaxStations);
        float k = g.K, x = -CountermeasureX;
        bool any = false;
        for (int i = 0; i < n; i++) any |= StoresMath.Called(d.Cm[i], call);
        if (!any) calledAt = float.NaN;
        else if (float.IsNaN(calledAt)) calledAt = now;

        for (int i = 0; i < n; i++)
        {
            CmStation c = d.Cm[i];
            if (primed && !c.Chargeable && c.Ammo < lastAmmo[i])
            {
                fired[i] = lastAmmo[i] - c.Ammo + (now - firedAt[i] < FiredS ? fired[i] : 0);
                firedAt[i] = now;
            }
            lastAmmo[i] = c.Ammo;
            bool called = StoresMath.Called(c, call), justFired = primed && now - firedAt[i] < FiredS && fired[i] > 0;
            CmLevel level = HudCm.Level(c);
            float share = c.Chargeable ? c.Charge : StoresMath.Fraction(c.Ammo, c.Max);
            ScopeTone tone = called || level == CmLevel.Low ? ScopeTone.Amber : level == CmLevel.Empty ? ScopeTone.Red : c.Selected || justFired || c.Active ? ScopeTone.Hi : ScopeTone.Dim;

            Span(i, n, out float top, out float bottom);
            Cell(g, -1f, top, bottom, share, tone, c.Selected ? GlassType.Line : GlassType.Thin, level == CmLevel.Empty);
            GlassPen.Polar(Deg(-1f, (top + bottom) * 0.5f), R + Depth, out float tipX, out float y);
            g.Line(-ArcX + tipX, y, x + 4f, y, tone, c.Selected ? 1f : 0.6f, GlassType.Thin);

            string count = c.Chargeable ? ScopeStr.Pct((int)Mathf.Round(c.Charge * 100f)) : ScopeStr.Int(c.Ammo);
            float size = c.Selected ? GlassType.Value : GlassType.Body;
            float w = g.Text(count, x - 4f, y, size, tone, GlassAlign.Right);
            // For a moment after each release the word is how many went out.
            w += 12f + g.Text(justFired ? ScopeStr.Cat("-", fired[i]) : Word(c), x - 16f - w, y, GlassType.Label, tone, GlassAlign.Right);
            if (c.Active) w += 10f + g.Text(MfdStrings.Glass.On, x - 26f - w + 12f, y, GlassType.Label, ScopeTone.Hi, GlassAlign.Right);
            // Amber alone is not the signal: the one to use now is boxed as well.
            if (called) g.Box(x - w - 14f, y - 17f * k, w + 20f, 34f * k, ScopeTone.Amber, HudFlash.FrameAlpha(now - calledAt, float.PositiveInfinity), GlassType.Line);
        }
        primed = true;
    }

    private static string Word(in CmStation c)
    {
        switch (c.Tag)
        {
            case "IR": return MfdStrings.Glass.Flares;
            case "RDR": return MfdStrings.Glass.Chaff;
            case "JAM": return MfdStrings.Glass.Jammer;
            case "AEG": return MfdStrings.Glass.Aegis;
            case "SMK": return MfdStrings.Glass.Veil;
            default: return c.Tag ?? MfdStrings.Scope.Cm;
        }
    }
}
