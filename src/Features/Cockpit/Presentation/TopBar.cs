using System;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Cockpit.Domain;
using UnityEngine;
using UnityEngine.UI;

namespace BoscaliSummer.Features.Cockpit.Presentation;

/// <summary>Top right, four cells of light, from the corner inward: the selected weapon, the countermeasures, power and lamps, and the sky.</summary>
internal sealed class TopBar
{
    private const float H = HudZones.RowH, FiredS = 0.45f, ArtX = 24f, ArtW = 272f, CountX = 374f, CmW = HudZones.DefenceW - HudZones.PlateGap, LampH = 24f, LampPad = 3f, GaugeY = 63f;
    private const int MaxLamps = HudLamps.Count + HudThreats.Count + 1;

    private struct Light
    {
        public string Word;
        public AvIcon Icon;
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
    private float weaponX, cmX, powerX, skyX;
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
        bool power = CapDrawn || lit > 0, info = hasSky && allow.ShowSystems && !allow.ThreatLampsOnly;

        shown = shown && (WeaponDrawn || CmDrawn || power || info) && GlassPen.Ready(ref pen, HudLayer.Static, "Bar");
        if (pen != null && pen.Alive) pen.Show(shown ? 1f : 0f);
        if (!shown) { WeaponDrawn = CmDrawn = CapDrawn = false; return; }

        HudPlan plan = HudGlass.Plan;
        pen.Place(plan.Bar.X, plan.Bar.Y, plan.BarK);
        pen.Begin();
        for (int i = 0; i < pictures.Length; i++) if (pictures[i] != null) AvBind.Active(pictures[i], false);

        // The weapon has the corner of the screen; what matters less stands further in. Stacked, power and sky go under it, against the same edge.
        float down = plan.Stack ? H + 4f : 0f, wide = plan.Stack ? HudZones.StackW : HudZones.BarW;
        weaponX = wide - HudZones.WeaponW;
        cmX = weaponX - HudZones.DefenceW;
        powerX = (plan.Stack ? wide : cmX) - HudZones.SystemsW;
        skyX = powerX - HudZones.InfoW;
        pen.Alpha = look.Stores;
        pen.Draw = look.StoresDraw;
        if (WeaponDrawn) Weapon(frame.StoresOnPanel);
        else rangeAt = float.NaN;
        if (CmDrawn) { pen.Origin(cmX, 0f); Defence(call); }
        pen.Alpha = look.Shell;
        pen.Draw = look.ShellDraw;
        if (power) { pen.Origin(powerX, down); Power(); }
        if (info) { pen.Origin(skyX, down); pen.Alpha *= Mathf.Min(0.8f, HudFocus.Quiet); Sky(sky, frame.Units); }
        pen.Alpha = look.Shell;
        Edges(plan.Stack, power, info, call);
        pen.End();
    }

    // One stretch of light per cell along the top of the screen, and the bar's own piece of the right edge.
    private void Edges(bool stack, bool power, bool info, byte call)
    {
        const float gap = 8f;
        pen.Origin(0f, 0f);
        bool bad = false, called = false;
        for (int i = 0; i < lit; i++) bad |= lights[i].State >= LampState.Caution;
        for (int i = 0; CmDrawn && i < Mathf.Min(d.CmCount, HudCm.MaxStations); i++) called |= StoresMath.Called(d.Cm[i], call);
        if (WeaponDrawn) { pen.Cap(weaponX + 8f, HudZones.WeaponW - 8f); pen.Rail(stack ? HudZones.StackW : HudZones.BarW, 0f, H, right: true); }
        if (CmDrawn) pen.Cap(cmX, CmW, called ? ScopeTone.White : ScopeTone.Ink);
        if (!stack && power) pen.Cap(powerX, HudZones.SystemsW - gap, bad ? ScopeTone.Amber : ScopeTone.Ink);
        if (!stack && info) pen.Cap(skyX, HudZones.InfoW - gap);
        if (stack && (power || info)) pen.Rail(HudZones.StackW, H + 4f, HudZones.LowRowH, right: true);
    }

    // ---- weapon ----

    // In the corner how much is left: the one large thing. Beside it from the top: which weapon and whether it can be used, what it looks like, its rounds, and everything else on board.
    private void Weapon(bool emptyOnPanel)
    {
        pen.Origin(weaponX, 0f);
        const float right = ArtX + ArtW, nameY = 19f, artY = 31f, artH = 23f, lineY = 74f;
        StoreStation s = d.Stations[d.Selected];
        StoresMath.Pool(d, d.Selected, out int total, out int max);
        StoreState state = StoresMath.StateOf(d);
        bool counted = max > 0, low = StoresMath.Low(total, max), empty = StoresMath.Empty(total, max) && !s.Reloading, safe = state == StoreState.Safe, reload = state == StoreState.Reload;

        ScopeTone rounds = empty || low || s.Reloading ? ScopeTone.Amber : safe ? ScopeTone.Dim : ScopeTone.White;
        if (!counted) pen.Icon(AvIcon.Bolt, CountX, 38f, 48f, rounds);
        else
        {
            string count = ScopeStr.Int(total);
            pen.Text(count, CountX, 40f, GlassType.Alert, rounds, HudAlign.Center);
            if (reload && !float.IsNaN(s.ReloadLeftS)) pen.Text(ScopeStr.Cat("", Mathf.Max(0f, s.ReloadLeftS), 1, "s"), CountX, 90f, GlassType.Name, ScopeTone.Amber, HudAlign.Center);
            else if (max > 1 && total < max) pen.Text(ScopeStr.Cat("/", max), CountX, 90f, GlassType.Body, ScopeTone.Dim, HudAlign.Center);
        }

        // The count stands on the line that leads to its gauge.
        ScopeTone lead = rounds == ScopeTone.Amber ? ScopeTone.Amber : ScopeTone.Ink;
        pen.Line(right, GaugeY, right + 8f, GaugeY, lead);
        pen.Line(right + 8f, GaugeY, right + 18f, lineY, lead);
        pen.Line(right + 18f, lineY, HudZones.WeaponW + 16f, lineY, lead);

        // One word for what the weapon can do now, at the end of its name.
        float used = 0f;
        bool inRange = state == StoreState.Armed && d.InRange;
        if (!inRange) rangeAt = float.NaN;
        else if (float.IsNaN(rangeAt)) rangeAt = now;
        if (reload) used = pen.Chip(MfdStrings.Glass.Reload, right, nameY, ScopeTone.Amber, false, HudAlign.Right);
        else if (empty && !emptyOnPanel) used = pen.Chip(MfdStrings.Glass.Empty, right, nameY, ScopeTone.Amber, false, HudAlign.Right);
        else if (safe) used = pen.Chip(MfdStrings.Glass.Safe, right, nameY, ScopeTone.Dim, false, HudAlign.Right);
        else if (inRange) used = pen.Chip(MfdStrings.Glass.InRange, right, nameY, ScopeTone.White, false, HudAlign.Right, flash: HudFlash.FrameAlpha(now - rangeAt, float.PositiveInfinity));
        float room = ArtW - (used > 0f ? used + 10f : 0f);
        pen.Fit(s.Name, ArtX, nameY, room, pen.Width(s.Name?.Length ?? 0, GlassType.Name) <= room ? GlassType.Name : GlassType.Body, safe || empty ? ScopeTone.Dim : ScopeTone.White);

        // At the end of the picture what goes with it: the gun's switches, or the number of targets in hand.
        float tail = right;
        if (s.Class == StoreClass.Gun)
        {
            if (d.TurretAuto) tail -= pen.Text(MfdStrings.Scope.TrtAuto, tail, artY + artH * 0.5f, GlassType.Label, ScopeTone.Ink, HudAlign.Right) + 12f;
            if (d.Link) tail -= pen.Text(MfdStrings.Scope.Link, tail, artY + artH * 0.5f, GlassType.Label, ScopeTone.Ink, HudAlign.Right) + 12f;
        }
        else if (StoresMath.ShowTargets(s.Class) && d.Targets > 0)
        {
            tail -= pen.Text(ScopeStr.Int(d.Targets), tail, artY + artH * 0.5f, GlassType.Name, ScopeTone.White, HudAlign.Right) + 6f;
            pen.Icon(AvIcon.Crosshair, tail - 11f, artY + artH * 0.5f, 22f, ScopeTone.White);
            tail -= 34f;
        }
        Art(0, s.Icon, s.Class, ArtX, artY, tail - ArtX, artH, empty ? ScopeTone.Faint : safe ? ScopeTone.Dim : low ? ScopeTone.Amber : ScopeTone.White);
        Rounds(s, total, max);
        Stations();
    }

    // Everything on board, one tab each with its shape and what is left on it. The selected one stands in brackets, an empty one is struck out.
    private void Stations()
    {
        const float y = 87f, high = 24f;
        float x = ArtX, pitch = Mathf.Min(74f, (ArtW + 6f) / Mathf.Max(1, d.StationCount));
        // Many stations leave no room for both: then the shape stays, its rounds are in the count once it is selected.
        int digits = 0;
        for (int i = 0; i < d.StationCount; i++) if (d.Stations[i].Max > 0) digits = Mathf.Max(digits, ScopeStr.Int(d.Stations[i].Ammo).Length);
        bool numbers = pitch - 10f - pen.Width(digits, GlassType.Body) >= 18f;
        for (int i = 0; i < d.StationCount; i++, x += pitch)
        {
            StoreStation s = d.Stations[i];
            bool on = i == d.Selected, spent = StoresMath.Empty(s.Ammo, s.Max) && !s.Reloading;
            string left = numbers && !spent && !on && s.Max > 0 ? ScopeStr.Int(s.Ammo) : "";
            float w = pitch - 6f, tag = left.Length > 0 ? pen.Width(left.Length, GlassType.Body) + 6f : 0f, shape = Mathf.Min(30f, w - tag - 6f), from = x + (w - shape - tag) * 0.5f;
            ScopeTone tone = s.Reloading || on && spent ? ScopeTone.Amber : spent ? ScopeTone.Dim : on ? ScopeTone.White : ScopeTone.Ink;
            if (on) Held(x, y, w, high, tone);
            StoreShapes.Draw(pen, s.Class, from + shape * 0.5f, y, shape * 0.5f, 5f, tone);
            if (spent) pen.Line(from, y + 8f, from + shape, y - 8f, tone, 1f, GlassType.Bold);
            else if (tag > 0f) pen.Text(left, from + shape + 6f, y, GlassType.Body, tone);
        }
    }

    // The square brackets the game's own HUD puts round a set value: this one is in hand.
    private void Held(float x, float y, float w, float h, ScopeTone tone)
    {
        const float arm = 5f;
        float top = y - h * 0.5f, low = y + h * 0.5f;
        for (int side = 0; side < 2; side++)
        {
            float at = x + side * w, into = side == 0 ? arm : -arm;
            pen.Line(at, top, at, low, tone); pen.Line(at, top, at + into, top, tone); pen.Line(at, low, at + into, low, tone);
        }
    }

    // The rounds as the fuel gauge lying down: a thin line closed at both ends, over it one piece per round and a white tick at the last one.
    // Those that go with the next press are white; a magazine is one long bar.
    private void Rounds(in StoreStation s, int total, int max)
    {
        const float top = GaugeY - 5f, h = 6f, low = GaugeY + 5f;
        ScopeTone rim = StoresMath.Low(total, max) ? ScopeTone.Amber : ScopeTone.Ink;
        pen.Line(ArtX, low, ArtX + ArtW, low, rim, 0.8f, GlassType.Thin);
        pen.Line(ArtX, top - 1f, ArtX, low, rim, 0.8f, GlassType.Thin);
        pen.Line(ArtX + ArtW, top - 1f, ArtX + ArtW, low, rim, 0.8f, GlassType.Thin);
        if (max <= 0) return;
        float end = ArtX + 4f, room = ArtW - 8f;
        if (!StoresMath.ShowTargets(s.Class) || !StoresMath.ShowPips(s.Class, max))
        {
            float full = room * StoresMath.Fraction(total, max);
            pen.Fill(end, top, full, h, rim);
            end += full;
        }
        else
        {
            int cued = StoresMath.Cued(total, d.Targets, d.Salvo);
            float step = (room + 3f) / max;
            for (int i = 0; i < Mathf.Min(total, max); i++) pen.Fill(end + i * step, top, step - 3f, h, i < cued ? ScopeTone.White : rim);
            end += Mathf.Min(total, max) * step - 3f;
        }
        if (total > 0) pen.Fill(end - 1.5f, top - 3f, 3f, h + 5f, ScopeTone.White);
    }

    // The game's own picture in the HUD's colour, or a simple shape where it has none.
    private bool Art(int slot, int icon, StoreClass cls, float x, float y, float w, float h, ScopeTone tone)
    {
        if (Picture(slot, icon, x, y, w, h, tone, HudAlign.Left)) return true;
        StoreShapes.Draw(pen, cls, x + w * 0.5f, y + h * 0.5f, w * 0.45f, 8f, tone);
        return false;
    }

    private bool Picture(int slot, int icon, float x, float y, float w, float h, ScopeTone tone, HudAlign align)
    {
        if (!StoreIcons.TryGet(icon, out Texture2D mask, out ArtBounds ink)) return false;
        ArtPlace place = StoreArt.Fit(ink, mask.width, mask.height, x, y, w, h);
        if (!(place.W > 0f)) return false;
        RawImage image = pictures[slot];
        if (image == null) pictures[slot] = image = pen.Picture("Picture");
        if (image.texture != mask) image.texture = mask;
        image.uvRect = Rect.MinMaxRect(place.U0, 1f - place.V1, place.U1, 1f - place.V0);
        pen.Put(image, align == HudAlign.Left ? x : place.X, place.Y, place.W, place.H, pen.Paint(tone));
        AvBind.Active(image, true);
        return true;
    }

    // ---- countermeasures ----

    private void Defence(byte call)
    {
        int n = Mathf.Min(d.CmCount, HudCm.MaxStations);
        float pitch = (CmW - 8f) / n, x = 6f, w = pitch - 4f;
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

        if (c.Tag == "IR") HudGlyphs.Flare(pen, mid, 21f, 1.7f, label);
        else if (c.Tag == "RDR") HudGlyphs.Chaff(pen, mid, 21f, 1.7f, label);
        else if (c.Tag == "JAM") HudGlyphs.Jammer(pen, mid, 20f, 1.7f, label);
        else if (c.Tag == "AEG") HudGlyphs.Darts(pen, mid, 21f, 1.7f, label);
        else if (!Picture(1 + i, c.Icon, mid - 11f, 10f, 22f, 22f, label, HudAlign.Center)) pen.Ring(mid, 21f, 6f, label);

        ReadOnlySpan<char> value = c.Chargeable ? ScopeStr.Cat("", (int)Mathf.Round(Mathf.Clamp01(c.Charge) * 100f), "%") : ScopeStr.Int(c.Ammo);
        float size = pen.Width(value.Length, GlassType.Value) <= w - 2f ? GlassType.Value : pen.Width(value.Length, GlassType.Body) <= w - 2f ? GlassType.Body : GlassType.Label;
        pen.Fit(value, mid, 51f, w + 2f, size, count, HudAlign.Center);

        // Under the count its name, in brackets while it is the one in hand; for a moment what went out just now, or the order to use it.
        const float wordY = 82f;
        string word = HudCm.Word(c);
        if (out0) pen.Text(ScopeStr.Cat("-", fired[i]), mid, wordY, GlassType.Body, ScopeTone.White, HudAlign.Center);
        else if (called) pen.Chip(MfdStrings.Glass.Use, mid, wordY, ScopeTone.White, false, HudAlign.Center, flash: HudFlash.FrameAlpha(now - calledAt, float.PositiveInfinity));
        else
        {
            pen.Fit(c.Active ? MfdStrings.Glass.On : word, mid, wordY, w - 14f, GlassType.Label, label, HudAlign.Center);
            // As far from the word with two stations as with four.
            float held = Mathf.Min(w - 2f, pen.Width((c.Active ? MfdStrings.Glass.On : word).Length, GlassType.Label) + 28f);
            if (c.Selected || c.Active) Held(mid - held * 0.5f, wordY, held, 22f, label);
        }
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

            ScopeTone tone = low ? ScopeTone.Amber : ScopeTone.Ink;
            pen.Icon(AvIcon.Bolt, left + 9f, 18f, 22f, tone);
            after += 24f + pen.Text(ScopeStr.Int((int)Mathf.Round(d.CapKj)), left + 24f, 18f, GlassType.Value, tone) + 14f;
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
        float x = left, y = CapDrawn ? 72f : 62f, end = left + w + 8f;
        bool up = false;
        for (int i = 0; i < lit; i++)
        {
            Light l = lights[i];
            bool bad = l.State >= LampState.Caution;
            // A switch that is on is a sign; a fault is always spelled out.
            bool sign = !bad && l.Icon != AvIcon.None;
            float need = sign ? 22f : pen.Width(l.Word.Length, GlassType.Label) + (bad ? 2f * LampPad : 0f);
            if (x + need > end + 1f && !up) { up = true; x = CapDrawn ? after : left; y = CapDrawn ? 18f : 28f; }
            if (x + need > end + 1f) continue;
            ScopeTone tone = l.State == LampState.Warning ? ScopeTone.Red : bad ? ScopeTone.Amber : l.Fresh ? ScopeTone.White : ScopeTone.Ink;
            // Only the box flashes, and only while the news is fresh; the word stays readable.
            float flash = bad && l.Fresh && !AvMotion.ReducedMotion && !HudFlash.On(now) ? HudFlash.OffAlpha : 1f;
            if (bad) pen.Line(x, y + LampH * 0.5f, x + need, y + LampH * 0.5f, tone, flash, GlassType.Bold);
            if (sign) pen.Icon(l.Icon, x + 11f, y, 20f, l.State == LampState.Dark ? ScopeTone.Dim : tone);
            else pen.Text(l.Word, x + (bad ? LampPad : 0f), y, GlassType.Label, bad ? tone : l.State == LampState.Dark ? ScopeTone.Dim : tone);
            x += need + (bad ? 4f : 10f);
        }
    }

    private void Lamps(BoardFrame frame, float heat, bool aces, bool cautionsOnly, bool dialOpen)
    {
        SystemStates s = frame.Systems;
        s.Fuel = frame.Fuel;
        // The cockpit panel says it already.
        if (frame.FuelOnPanel) s.Fuel.Bingo = s.Fuel.Joker = false;
        s.Damage = frame.Damage;
        s.Heat = heat;
        s.AcesInbound = aces;
        HudLamps.Fill(s, lamps);
        if (LampTest.Running(frame.BootAge))
        {
            for (int i = 0, index = 0; i < lamps.Length; i++)
                if (lamps[i].Present && LampTest.Lit(index++, frame.BootAge)) lights[lit++] = new Light { Word = lamps[i].Legend, Icon = SignOf(i, lamps[i].State), State = LampState.On, Fresh = true };
            return;
        }
        HudThreats.Fill(frame.Threat, threats);
        if (Around(frame.Threat.Missiles > 0) is string around) lights[lit++] = new Light { Word = around, State = LampState.Caution, Fresh = true };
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
                if (level != LampState.Dark || fresh) lights[lit++] = new Light { Word = lamp.Legend, Icon = SignOf(i, level), State = level, Fresh = fresh };
            }
        }
        for (int i = 0; i < lamps.Length; i++) if (!lamps[i].Present) change.Forget(i);
    }

    private static AvIcon SignOf(int lamp, LampState state) => lamp switch
    {
        HudLamps.Fuel => AvIcon.Designator, // the same lamp shows the laser while fuel is fine
        HudLamps.Ace => AvIcon.Star,
        HudLamps.Rdr when state != LampState.Dark => AvIcon.RadarDish,
        HudLamps.Nvg when state != LampState.Dark => AvIcon.Eye,
        HudLamps.Hovr when state != LampState.Dark => AvIcon.Helicopter,
        _ => AvIcon.None,
    };

    private static readonly string[] MateMissiles = { null, MfdStrings.Scope.Msl1, MfdStrings.Scope.Msl2, MfdStrings.Scope.Msl3 };

    // Danger near the pilot but not at him: a strike coming down close by, or missiles at the wingmen.
    private static string Around(bool own)
    {
        if (own) return null;
        if (ScopeBus.TryRead(out StrikeScope strikes))
            for (int i = 0; i < strikes.TrackCount; i++) if (StrikeMath.Close(strikes.Tracks[i])) return MfdStrings.Scope.Dngr;
        int mates = 0;
        if (ScopeBus.TryRead(out WingBoardScope wing) && wing.Members != null)
            for (int i = 0; i < Mathf.Min(wing.Count, wing.Members.Length); i++) if (wing.Members[i].State == WingState.Defend) mates++;
        return MateMissiles[Mathf.Min(mates, MateMissiles.Length - 1)];
    }

    // ---- sky ----

    private void Sky(in SystemsScope s, AvUnits units)
    {
        const float gx = 22f, tx = 40f, right = HudZones.InfoW - 12f, y1 = 18f, y2 = 45f;
        // No wind worth a line: the clouds move up.
        bool wind = s.HasWind && s.WindMps >= 3f;
        float y3 = wind ? 72f : y2;
        float end = tx;
        HudGlyphs.Clock(pen, gx, y1, 10f, s.TodH, ScopeTone.Ink);
        if (float.IsNaN(s.TodH)) end += pen.Text("--:--", tx, y1, GlassType.Body, ScopeTone.Dim);
        else
        {
            int h = (int)s.TodH, m = (int)((s.TodH - h) * 60f);
            end += pen.Text(ScopeStr.Cat(h < 10 ? "0" : "", h, m < 10 ? ":0" : ":", m, null), tx, y1, GlassType.Body);
        }
        // The whole state stands in the gauges; here only the fact that something else flies.
        if (CockpitState.Autopilot.Available && CockpitState.Autopilot.Engaged) pen.Icon(AvIcon.Joystick, right - 10f, y1, 20f, ScopeTone.White);

        if (wind)
        {
            // The arrow is the wind over the aircraft, nose up.
            HudGlyphs.Wind(pen, gx, y2, 10f, s.WindFromDeg + 180f - s.HeadingDeg, ScopeTone.Ink);
            int from = SystemsMath.WindFromDegrees(s.WindFromDeg), speed = (int)Math.Round(AvUnitTable.Speed(s.WindMps, units));
            end = tx + pen.Text(ScopeStr.Cat(from < 10 ? "00" : from < 100 ? "0" : "", from, "/", speed, null), tx, y2, GlassType.Label);
            if (s.GustMps >= 5f) end += pen.Text(ScopeStr.Cat(MfdStrings.Scope.G, (int)Math.Round(AvUnitTable.Speed(s.WindMps + s.GustMps, units))), end, y2, GlassType.Label, ScopeTone.Amber);
        }

        end = tx;
        if (s.HasCloud)
        {
            bool open = !s.InCloud && s.Cover < 0.1f;
            HudGlyphs.Cloud(pen, gx, y3 - (s.Rain01 >= 0.15f ? 3f : 0f), 10f, s.InCloud ? 1f : s.Cover, s.Rain01 >= 0.6f ? 3 : s.Rain01 >= 0.15f ? 2 : 0, open ? ScopeTone.Dim : ScopeTone.Ink);
            if (s.InCloud) end += pen.Text(MfdStrings.Scope.Imc, tx, y3, GlassType.Label, ScopeTone.White);
            else if (open) end += pen.Text(MfdStrings.Scope.Clr, tx, y3, GlassType.Label, ScopeTone.Dim);
            else end += pen.Text(ScopeStr.Cat("", (int)Math.Round(AvUnitTable.Altitude(s.CloudBaseM, units) / 100f) * 100, units == AvUnits.Imperial ? "ft" : "m"), tx, y3, GlassType.Label);
        }
        if (s.HasWind && s.Turb01 >= 0.5f && end + 28f <= right) pen.Icon(AvIcon.WaveSine, right - 10f, y3, 20f, ScopeTone.Amber);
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
