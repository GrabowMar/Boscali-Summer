using System;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using GlassAlign = BoscaliSummer.Core.Ui.GlassAlign;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Cockpit.Domain;
using UnityEngine;
using UnityEngine.UI;

namespace BoscaliSummer.Features.Cockpit.Presentation;

/// <summary>Top right, one dark plate with four cells: the selected weapon, the countermeasures, power and lamps, and the sky.</summary>
internal sealed class TopBar
{
    private const float H = HudZones.RowH, FiredS = 0.45f, ArtX = 116f, ArtW = 198f, LampH = 24f, LampPad = 6f;
    private const int Threats = HudLamps.Count, MaxLamps = HudLamps.Count + HudThreats.Count;

    private struct Light
    {
        public string Word;
        public LampState State;
        public bool Fresh;
    }

    private readonly Lamp[] lamps = new Lamp[HudLamps.Count], threats = new Lamp[HudThreats.Count];
    private readonly Light[] lights = new Light[MaxLamps];
    private readonly LampChange change = new LampChange();
    private readonly int[] lastAmmo = new int[HudCm.MaxStations], fired = new int[HudCm.MaxStations];
    private readonly float[] firedAt = new float[HudCm.MaxStations];
    private readonly RawImage[] pictures = new RawImage[1 + HudCm.MaxStations];

    private GlassPen pen;
    private StoresScope d;
    private float now, rangeAt = float.NaN, calledAt = float.NaN, shotAt = float.NegativeInfinity, shotFrom, lastCap, lastCapAt = float.NaN;
    private int lit;
    private bool primed;

    /// <summary>Which of the game's own flat blocks this bar stands in for right now.</summary>
    public bool WeaponDrawn { get; private set; }
    public bool CmDrawn { get; private set; }
    public bool CapDrawn { get; private set; }

    public void Frame(in BoardEffective allow, BoardFrame frame, bool dialOpen, byte call, in BoardLook look, bool shown, float time)
    {
        now = time;
        SystemsScope sky = default;
        bool stores = shown && ScopeBus.TryRead(out d), hasSky = shown && ScopeBus.TryRead(out sky);
        if (!stores) { d = default; primed = false; lastCapAt = float.NaN; }
        WeaponDrawn = stores && allow.ShowStores && StoresMath.HasHero(d);
        CmDrawn = stores && allow.ShowStores && StoresMath.HasExp(d);
        CapDrawn = stores && allow.ShowStores && d.HasCap;
        lit = 0;
        if (shown && allow.ShowLamps) Lamps(frame, hasSky ? sky.Heat : float.NaN, sky.AcesInbound, allow.ThreatLampsOnly, dialOpen);
        bool power = CapDrawn || lit > 0, info = hasSky && allow.ShowSystems;

        shown = shown && (WeaponDrawn || CmDrawn || power || info) && GlassPen.Ready(ref pen, HudLayer.Static, "Bar");
        if (pen != null && pen.Alive) pen.Show(shown ? 1f : 0f);
        if (!shown) { WeaponDrawn = CmDrawn = CapDrawn = false; return; }

        HudPlan plan = HudGlass.Plan;
        pen.Place(plan.Bar.X, plan.Bar.Y, plan.BarK);
        pen.Begin();
        for (int i = 0; i < pictures.Length; i++) if (pictures[i] != null) AvBind.Active(pictures[i], false);

        const float cm = HudZones.WeaponW, sys = cm + HudZones.DefenceW, air = sys + HudZones.SystemsW;
        // Stacked, the second pair of cells stands under the first, against the same right edge.
        float down = plan.Stack ? H + 4f : 0f, back = plan.Stack ? HudZones.StackW - HudZones.BarW : 0f;
        float first = WeaponDrawn ? 0f : cm, second = CapDrawn || lit > 0 ? sys : air;
        if (plan.Stack)
        {
            if (WeaponDrawn || CmDrawn) Plate(first, HudZones.StackW, 0f, look.Stores);
            if (power || info) Plate(second + back, HudZones.StackW, down, look.Shell);
        }
        else Plate(WeaponDrawn || CmDrawn ? first : second, HudZones.BarW, 0f, Mathf.Max(look.Stores, look.Shell));

        pen.Alpha = look.Stores;
        if (WeaponDrawn) Weapon();
        else rangeAt = float.NaN;
        if (CmDrawn) { Divide(cm, 0f, WeaponDrawn); pen.Origin(cm, 0f); Defence(call); }
        pen.Alpha = look.Shell;
        if (power) { Divide(sys + back, down, !plan.Stack && (WeaponDrawn || CmDrawn)); pen.Origin(sys + back, down); Power(); }
        if (info) { Divide(air + back, down, power || !plan.Stack && (WeaponDrawn || CmDrawn)); pen.Origin(air + back, down); pen.Alpha *= HudFocus.Quiet; Sky(sky, frame.Units); }
        pen.End();
    }

    private void Plate(float from, float to, float y, float alpha)
    {
        pen.Alpha = alpha;
        pen.Glass(from, y, to - from, H, 18f);
    }

    private void Divide(float x, float y, bool wanted)
    {
        if (!wanted) return;
        pen.Origin(0f, 0f);
        pen.Fill(x, y + 12f, GlassType.Thin, H - 24f, ScopeTone.Faint);
    }

    // ---- weapon ----

    private void Weapon()
    {
        pen.Origin(0f, 0f);
        StoreStation s = d.Stations[d.Selected];
        StoresMath.Pool(d, d.Selected, out int total, out int max);
        StoreState state = StoresMath.StateOf(d);
        bool low = StoresMath.Low(total, max), empty = total <= 0 && !s.Reloading, safe = state == StoreState.Safe, gun = s.Class == StoreClass.Gun;
        float end = Stations();
        if (gun)
        {
            float x = ArtX + ArtW;
            if (d.TurretAuto && x - pen.Width(MfdStrings.Scope.TrtAuto.Length, GlassType.Label) > end) x -= pen.Text(MfdStrings.Scope.TrtAuto, x, 16f, GlassType.Label, ScopeTone.Dim, GlassAlign.Right) + 10f;
            if (d.Link && x - pen.Width(MfdStrings.Scope.Link.Length, GlassType.Label) > end) pen.Text(MfdStrings.Scope.Link, x, 16f, GlassType.Label, ScopeTone.Dim, GlassAlign.Right);
        }

        ScopeTone rounds = empty ? ScopeTone.Red : low || s.Reloading ? ScopeTone.Amber : safe ? ScopeTone.Dim : ScopeTone.White;
        ReadOnlySpan<char> most = max > 1 ? ScopeStr.Cat("/", max) : default;
        string count = ScopeStr.Int(total);
        float w = pen.Text(count, 12f, 49f, GlassType.Hero, rounds);
        // The full load stands behind the count, or under it where four figures leave no room; a gun has no station number to lose.
        if (12f + w + 3f + pen.Width(most.Length, GlassType.Label) <= ArtX - 4f) pen.Text(most, 12f + w + 3f, 57f, GlassType.Label, ScopeTone.Dim);
        else if (gun) pen.Text(most, 12f, 77f, GlassType.Label, ScopeTone.Dim);
        if (state == StoreState.Reload && !float.IsNaN(s.ReloadLeftS)) pen.Text(ScopeStr.Cat("", Mathf.Max(0f, s.ReloadLeftS), 1, "s"), 12f, 77f, GlassType.Label, ScopeTone.Amber);
        else if (!gun) pen.Text(ScopeStr.Cat(MfdStrings.Scope.StationPrefix, s.Slot), 12f, 77f, GlassType.Label, ScopeTone.Dim);

        Art(0, s.Icon, s.Class, ArtX, 32f, ArtW - 10f, 22f, StoresMath.ArtTone(state, low));
        Rounds(s, total, max);

        float right = ArtX + ArtW, used = 0f;
        bool inRange = state == StoreState.Armed && d.InRange;
        if (!inRange) rangeAt = float.NaN;
        else if (float.IsNaN(rangeAt)) rangeAt = now;
        if (state == StoreState.Reload) used = pen.Chip(MfdStrings.Glass.Reload, right, 77f, ScopeTone.Amber, true, GlassAlign.Right, h: 20f);
        else if (empty) used = pen.Chip(MfdStrings.Glass.Empty, right, 77f, ScopeTone.Red, true, GlassAlign.Right, h: 20f);
        else if (safe) used = pen.Text(MfdStrings.Glass.Safe, right, 77f, GlassType.Label, ScopeTone.Dim, GlassAlign.Right);
        else if (inRange) used = pen.Chip(MfdStrings.Glass.InRange, right, 77f, ScopeTone.White, false, GlassAlign.Right, h: 20f, flash: HudFlash.FrameAlpha(now - rangeAt, float.PositiveInfinity));
        pen.Fit(s.Name, ArtX, 77f, ArtW - (used > 0f ? used + 8f : 0f), GlassType.Label, safe ? ScopeTone.Dim : ScopeTone.Ink);
    }

    // One tab per station: its shape and number, a dashed shape once it is empty, a frame and a bar for the selected one.
    private float Stations()
    {
        float x = 12f, pitch = Mathf.Min(98f, (ArtX + ArtW - 12f) / Mathf.Max(1, d.StationCount));
        for (int i = 0; i < d.StationCount; i++, x += pitch)
        {
            StoreStation s = d.Stations[i];
            bool on = i == d.Selected, spent = s.Ammo <= 0 && !s.Reloading;
            string number = s.Class == StoreClass.Gun ? MfdStrings.Scope.G : ScopeStr.Int(s.Slot);
            float tag = pen.Width(number.Length, GlassType.Label), shape = Mathf.Min(48f, pitch - tag - 20f);
            ScopeTone tone = s.Reloading ? ScopeTone.Amber : on ? ScopeTone.White : spent ? ScopeTone.Faint : ScopeTone.Dim;
            if (on)
            {
                pen.Box(x, 4f, pitch - 6f, 24f, tone, 1f, GlassType.Thin);
                pen.Fill(x - 0.75f, 27f, pitch - 4.5f, GlassType.Bold, tone);
            }
            float cx = x + (pitch - 6f) * 0.5f;
            if (shape < 10f) { pen.Text(number, cx, 16f, GlassType.Label, tone, GlassAlign.Center); continue; }
            StoreShapes.Draw(pen, s.Class, cx - (tag + 5f) * 0.5f, 16f, shape * 0.5f, Mathf.Min(6f, shape * 0.2f), tone);
            pen.Text(number, cx + (shape + 5f - tag) * 0.5f, 16f, GlassType.Label, tone);
            if (spent) pen.Line(cx - (tag + 5f + shape) * 0.5f, 22f, cx - (tag + 5f - shape) * 0.5f, 10f, tone);
        }
        return x;
    }

    // Rounds that go with the next press are white and taller, spent ones leave an outline; a magazine is one line that gets shorter.
    private void Rounds(in StoreStation s, int total, int max)
    {
        if (!StoresMath.ShowTargets(s.Class))
        {
            if (max > 1) pen.Progress(ArtX, 60f, ArtW, StoresMath.Fraction(total, max), StoresMath.Low(total, max) ? ScopeTone.Amber : ScopeTone.Ink, 4f);
            return;
        }
        bool pips = StoresMath.ShowPips(s.Class, max);
        int cued = StoresMath.Cued(total, d.Targets, d.Salvo);
        ReadOnlySpan<char> aim = d.Targets <= 0 ? MfdStrings.Scope.NoTgt : ScopeStr.Cat("", d.Targets, MfdStrings.Scope.TargetCountSuffix);
        float room = ArtW - pen.Text(aim, ArtX + ArtW, 59f, GlassType.Label, d.Targets > 0 ? ScopeTone.White : ScopeTone.Dim, GlassAlign.Right) - 10f, step = Mathf.Min(24f, room / Mathf.Max(1, max));
        for (int i = 0; pips && i < max; i++)
        {
            float x = ArtX + i * step, w = step - 4f;
            if (i < cued) pen.Fill(x, 54f, w, 10f, ScopeTone.White);
            else if (i < total) pen.Fill(x, 56f, w, 6f, ScopeTone.Ink);
            else pen.Box(x + 0.5f, 56.5f, w - 1f, 5f, ScopeTone.Faint, 1f, 1f);
        }
    }

    // The game's own picture in the HUD's colour, or a simple shape where it has none.
    private void Art(int slot, int icon, StoreClass cls, float x, float y, float w, float h, ScopeTone tone)
    {
        if (Picture(slot, icon, x, y, w, h, tone, GlassAlign.Left)) return;
        StoreShapes.Draw(pen, cls, x + w * 0.5f, y + h * 0.5f, w * 0.45f, 8f, tone);
    }

    private bool Picture(int slot, int icon, float x, float y, float w, float h, ScopeTone tone, GlassAlign align)
    {
        if (!StoreIcons.TryGet(icon, out Texture2D mask, out ArtBounds ink)) return false;
        ArtPlace place = StoreArt.Fit(ink, mask.width, mask.height, x, y, w, h);
        if (!(place.W > 0f)) return false;
        RawImage image = pictures[slot];
        if (image == null) pictures[slot] = image = pen.Picture("Picture");
        if (image.texture != mask) image.texture = mask;
        image.uvRect = Rect.MinMaxRect(place.U0, 1f - place.V1, place.U1, 1f - place.V0);
        pen.Put(image, align == GlassAlign.Left ? x : place.X, place.Y, place.W, place.H, pen.Paint(tone));
        AvBind.Active(image, true);
        return true;
    }

    // ---- countermeasures ----

    private void Defence(byte call)
    {
        int n = Mathf.Min(d.CmCount, HudCm.MaxStations);
        float pitch = Mathf.Min(65f, (HudZones.DefenceW - 6f) / n), x = 4f + (HudZones.DefenceW - 6f - n * pitch) * 0.5f, w = pitch - 3f;
        bool any = false;
        for (int i = 0; i < n; i++) any |= StoresMath.Called(d.Cm[i], call);
        if (!any) calledAt = float.NaN;
        else if (float.IsNaN(calledAt)) calledAt = now;
        for (int i = 0; i < n; i++, x += pitch) Station(i, x, w, StoresMath.Called(d.Cm[i], call));
        primed = true;
    }

    private void Station(int i, float x, float w, bool called)
    {
        CmStation c = d.Cm[i];
        if (primed && !c.Chargeable && c.Ammo < lastAmmo[i])
        {
            fired[i] = lastAmmo[i] - c.Ammo + (now - firedAt[i] < FiredS ? fired[i] : 0);
            firedAt[i] = now;
        }
        lastAmmo[i] = c.Ammo;
        bool out0 = primed && fired[i] > 0 && now - firedAt[i] < FiredS;
        CmLevel level = HudCm.Level(c);
        ScopeTone count = c.Chargeable ? c.Active ? ScopeTone.White : c.Charge >= 0.98f ? ScopeTone.Ink : ScopeTone.Dim : out0 || c.Selected && level == CmLevel.Ok ? ScopeTone.White : StoresMath.CountTone(level, c.Selected);
        ScopeTone label = level == CmLevel.Empty ? ScopeTone.Dim : c.Selected || called || c.Active ? ScopeTone.White : ScopeTone.Dim;
        float mid = x + w * 0.5f;

        if (called) pen.Box(x + 1f, 4f, w - 2f, H - 8f, ScopeTone.White, HudFlash.FrameAlpha(now - calledAt, float.PositiveInfinity), GlassType.Bold);
        else if (c.Selected)
        {
            pen.Box(x, 4f, w, H - 8f, ScopeTone.White, 1f, GlassType.Thin);
            pen.Fill(x - 0.75f, H - 6f, w + GlassType.Thin, GlassType.Bold, ScopeTone.White);
        }

        if (c.Tag == "IR") HudGlyphs.Flare(pen, mid, 19f, 1.7f, label);
        else if (c.Tag == "RDR") HudGlyphs.Chaff(pen, mid, 19f, 1.7f, label);
        else if (c.Tag == "JAM") HudGlyphs.Jammer(pen, mid, 18f, 1.7f, label);
        else if (c.Tag == "AEG") HudGlyphs.Darts(pen, mid, 19f, 1.7f, label);
        else if (!Picture(1 + i, c.Icon, mid - 11f, 8f, 22f, 22f, label, GlassAlign.Center)) pen.Ring(mid, 19f, 6f, label);

        ReadOnlySpan<char> value = c.Chargeable ? ScopeStr.Cat("", (int)Mathf.Round(Mathf.Clamp01(c.Charge) * 100f), "%") : ScopeStr.Int(c.Ammo);
        float size = pen.Width(value.Length, GlassType.Value) <= w - 2f ? GlassType.Value : pen.Width(value.Length, GlassType.Body) <= w - 2f ? GlassType.Body : GlassType.Label;
        pen.Fit(value, mid, 45f, w + 2f, size, count, GlassAlign.Center);

        // The word under the count: what went out just now, the order to use it, or its name.
        if (out0) pen.Text(ScopeStr.Cat("-", fired[i]), mid, 72f, GlassType.Label, ScopeTone.White, GlassAlign.Center);
        else if (called) pen.Chip(MfdStrings.Glass.Use, mid, 72f, ScopeTone.White, true, GlassAlign.Center, h: 20f);
        else pen.Text(c.Active ? MfdStrings.Glass.On : HudCm.Word(c), mid, 72f, GlassType.Label, label, GlassAlign.Center);
    }

    // ---- power and lamps ----

    private void Power()
    {
        const float left = 12f, w = HudZones.SystemsW - 24f;
        float after = left;
        if (CapDrawn)
        {
            float full = d.CapMaxKj > 0f ? d.CapMaxKj : Mathf.Max(1f, d.CapKj), share = Mathf.Clamp01(d.CapKj / full);
            bool low = StoresMath.CapLow(d.CapKj, full), jamming = false;
            for (int i = 0; i < d.CmCount; i++) jamming |= d.Cm[i].Chargeable && d.Cm[i].Active;
            if (!float.IsNaN(lastCapAt) && now > lastCapAt && StoresMath.Shot(lastCap, d.CapKj, now - lastCapAt, full, out _)) { shotAt = now; shotFrom = Mathf.Clamp01(lastCap / full); }
            if (float.IsNaN(lastCapAt) || now > lastCapAt) { lastCap = d.CapKj; lastCapAt = now; }

            ScopeTone tone = low ? ScopeTone.Amber : ScopeTone.White;
            after += pen.Text(ScopeStr.Int((int)Mathf.Round(d.CapKj)), left, 20f, GlassType.Value, tone) + 5f;
            after += pen.Text(MfdStrings.Scope.Kj, after, 24f, GlassType.Label, ScopeTone.Dim) + 14f;
            // Full is a quiet line; once power is used it becomes ten cells that can be counted.
            float glow = Mathf.Clamp01(1f - (now - shotAt) / StoresMath.ShotWordS);
            if (share >= 0.9f && glow <= 0f && !jamming) pen.Fill(left, 43f, w * share, 4f, ScopeTone.Ink);
            else
            {
                const int cells = 10;
                const float pitch = (w + 3f) / cells;
                int on = Mathf.CeilToInt(share * cells - 0.001f), spent = glow > 0f ? Mathf.CeilToInt(shotFrom * cells - 0.001f) : 0;
                for (int i = 0; i < cells; i++)
                    pen.Fill(left + i * pitch, 39f, pitch - 3f, 10f, i < on ? low ? ScopeTone.Amber : ScopeTone.Ink : i < spent ? ScopeTone.White : ScopeTone.Faint, i < on || i >= spent ? 1f : 0.6f * glow);
                if (jamming && on > 0) pen.Arrow(left + (on - 0.5f) * pitch - 1.5f, 55f + (AvMotion.ReducedMotion ? 0 : (int)(now * 4f) % 2 * 2), 0f, 5f, ScopeTone.White, 1f, 0f, fill: true);
            }
        }
        else lastCapAt = float.NaN;
        Lights(left, w, after);
    }

    // Lamps fill the lower line first; what does not fit goes up behind the power reading.
    private void Lights(float left, float w, float after)
    {
        float x = left, y = CapDrawn ? 71f : 62f, end = left + w;
        bool up = false;
        for (int i = 0; i < lit; i++)
        {
            Light l = lights[i];
            float need = pen.Width(l.Word.Length, GlassType.Label) + 2f * LampPad;
            if (x + need > end + 1f && !up) { up = true; x = CapDrawn ? after : left; y = CapDrawn ? 20f : 28f; }
            if (x + need > end + 1f) continue;
            bool bad = l.State >= LampState.Caution;
            ScopeTone tone = l.State == LampState.Warning ? ScopeTone.Red : bad ? ScopeTone.Amber : l.Fresh ? ScopeTone.White : ScopeTone.Ink;
            // Only the box flashes, and only while the news is fresh; the word stays readable.
            float flash = bad && l.Fresh && !AvMotion.ReducedMotion && !HudFlash.On(now) ? HudFlash.OffAlpha : 1f;
            if (bad) pen.Fill(x, y - LampH * 0.5f, need, LampH, tone, Mathf.Max(0.7f, flash));
            else pen.Box(x, y - LampH * 0.5f, need, LampH, tone, l.State == LampState.Dark ? 0.5f : 0.8f);
            pen.Text(l.Word, x + need * 0.5f, y, GlassType.Label, bad ? ScopeTone.Bg : l.State == LampState.Dark ? ScopeTone.Dim : tone, GlassAlign.Center);
            x += need + 6f;
        }
    }

    private void Lamps(BoardFrame frame, float heat, bool aces, bool cautionsOnly, bool dialOpen)
    {
        SystemStates s = frame.Systems;
        s.Fuel = frame.Fuel;
        s.Damage = frame.Damage;
        s.Heat = heat;
        s.AcesInbound = aces;
        HudLamps.Fill(s, lamps);
        if (LampTest.Running(frame.BootAge))
        {
            for (int i = 0, index = 0; i < lamps.Length; i++)
                if (lamps[i].Present && LampTest.Lit(index++, frame.BootAge)) lights[lit++] = new Light { Word = lamps[i].Legend, State = LampState.On, Fresh = true };
            return;
        }
        HudThreats.Fill(frame.Threat, threats);
        // Worst first, so a crowded cell loses a switch and never a fault.
        for (LampState level = LampState.Warning; level >= LampState.Dark; level--)
        {
            if (level < LampState.Caution && cautionsOnly) break;
            for (int i = threats.Length - 1; i >= 0 && !dialOpen; i--) if (threats[i].State == level && level != LampState.Dark) lights[lit++] = new Light { Word = threats[i].Legend, State = level, Fresh = threats[i].Flash };
            for (int i = 0; i < lamps.Length; i++)
            {
                Lamp lamp = lamps[i];
                if (!lamp.Present || lamp.State != level) continue;
                bool fresh = change.Recent(i, lamp.State, now);
                if (level != LampState.Dark || fresh) lights[lit++] = new Light { Word = lamp.Legend, State = level, Fresh = fresh };
            }
        }
        for (int i = 0; i < lamps.Length; i++) if (!lamps[i].Present) change.Forget(i);
    }

    // ---- sky ----

    private void Sky(in SystemsScope s, AvUnits units)
    {
        const float gx = 22f, tx = 40f, right = HudZones.InfoW - 12f, y1 = 19f, y2 = 45f, y3 = 70f;
        float end = tx;
        HudGlyphs.Clock(pen, gx, y1, 10f, s.TodH, ScopeTone.Ink);
        if (float.IsNaN(s.TodH)) end += pen.Text("--:--", tx, y1, GlassType.Body, ScopeTone.Dim);
        else
        {
            int h = (int)s.TodH, m = (int)((s.TodH - h) * 60f);
            end += pen.Text(ScopeStr.Cat(h < 10 ? "0" : "", h, m < 10 ? ":0" : ":", m, null), tx, y1, GlassType.Body, ScopeTone.White);
        }
        string pilot = CockpitState.Autopilot.Available && CockpitState.Autopilot.Engaged ? CockpitState.Autopilot.Status : null;
        if (!string.IsNullOrEmpty(pilot))
        {
            // The whole state stands in the gauges; here is room for the fact that something else flies.
            int room = pen.Cells(right - end - 8f - 12f, GlassType.Label);
            ReadOnlySpan<char> word = pilot.Length <= room ? pilot : MfdStrings.Glass.Autopilot;
            float w = pen.Width(word.Length, GlassType.Label) + 12f;
            pen.Box(right - w, y1 - 12f, w, 24f, ScopeTone.White, 0.9f);
            pen.Text(word, right - w * 0.5f, y1, GlassType.Label, ScopeTone.White, GlassAlign.Center);
        }

        if (!s.HasWind || s.WindMps < 3f)
        {
            pen.Ring(gx, y2, 10f, ScopeTone.Dim, 1f, GlassType.Thin);
            pen.Disc(gx, y2, 2f, ScopeTone.Dim);
            pen.Text(s.HasWind ? MfdStrings.Scope.Calm : "--", tx, y2, GlassType.Label, ScopeTone.Dim);
        }
        else
        {
            // The arrow is the wind over the aircraft, nose up.
            HudGlyphs.Wind(pen, gx, y2, 10f, s.WindFromDeg + 180f - s.HeadingDeg, ScopeTone.Ink);
            int from = SystemsMath.WindFromDegrees(s.WindFromDeg), speed = (int)Math.Round(AvUnitTable.Speed(s.WindMps, units));
            end = tx + pen.Text(ScopeStr.Cat(from < 10 ? "00" : from < 100 ? "0" : "", from, "/", speed, null), tx, y2, GlassType.Label);
            if (s.GustMps >= 5f) end += pen.Text(ScopeStr.Cat(MfdStrings.Scope.G, (int)Math.Round(AvUnitTable.Speed(s.WindMps + s.GustMps, units))), end, y2, GlassType.Label, ScopeTone.Amber);
            string unit = AvUnitTable.SpeedUnit(units);
            if (end + 6f + pen.Width(unit.Length, GlassType.Label) <= right) pen.Text(unit, end + 6f, y2, GlassType.Label, ScopeTone.Dim);
        }

        end = tx;
        if (!s.HasCloud) pen.Text("--", tx, y3, GlassType.Label, ScopeTone.Dim);
        else
        {
            bool open = !s.InCloud && s.Cover < 0.1f;
            HudGlyphs.Cloud(pen, gx, y3 - (s.Rain01 >= 0.15f ? 3f : 0f), 10f, s.InCloud ? 1f : s.Cover, s.Rain01 >= 0.6f ? 3 : s.Rain01 >= 0.15f ? 2 : 0, open ? ScopeTone.Dim : ScopeTone.Ink);
            if (s.InCloud) end += pen.Text(MfdStrings.Scope.Imc, tx, y3, GlassType.Label, ScopeTone.White);
            else if (open) end += pen.Text(MfdStrings.Scope.Clr, tx, y3, GlassType.Label, ScopeTone.Dim);
            else end += pen.Text(ScopeStr.Cat("", (int)Math.Round(AvUnitTable.Altitude(s.CloudBaseM, units) / 100f) * 100, units == AvUnits.Imperial ? "ft" : "m"), tx, y3, GlassType.Label);
        }
        if (s.HasWind && s.Turb01 >= 0.5f && end + 8f + pen.Width(MfdStrings.Scope.Turb.Length, GlassType.Label) <= right) pen.Text(MfdStrings.Scope.Turb, right, y3, GlassType.Label, ScopeTone.Amber, GlassAlign.Right);
    }

    public void Hide()
    {
        WeaponDrawn = CmDrawn = CapDrawn = primed = false;
        lastCapAt = float.NaN;
        if (pen != null && pen.Alive) pen.Show(0f);
    }

    public void Reset()
    {
        Hide();
        change.Reset();
        shotAt = float.NegativeInfinity;
        rangeAt = calledAt = float.NaN;
    }
}
