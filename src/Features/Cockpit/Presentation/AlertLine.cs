using System;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Cockpit.Domain;
using BoscaliSummer.Features.Cockpit.Patches;
using BoscaliSummer.Features.Cockpit.Runtime;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Presentation;

/// <summary>
/// The one urgent thing, in the lane over the compass: what is wrong, how long is left and what to do. A warning takes the whole lane,
/// a caution a slim line that shrinks to a tag. Around the middle of the view, arrows show where missiles come from.
/// </summary>
internal sealed class AlertLine
{
    private const float W = HudZones.LaneW, H = HudZones.LaneH, Cell = 84f, WordsX = 100f, OrderW = 100f;
    private const float CautionH = 56f, CautionCell = 52f, TagY = 62f;
    private const float EnterS = 0.08f, LeaveS = 0.15f;
    private const float CrossHalf = 92f, CrossGap = 26f, CalloutY = 121f;
    private const int Tracked = 8, Arrows = 3;

    // The red cell keeps the cut corner of the plate it stands in.
    private static readonly float[] CellShape = { 0f, 0f, Cell, 0f, Cell, H, 16f, H, 0f, H - 16f };

    private readonly AlertBoard board = new AlertBoard();
    private readonly char[] detail = new char[96];
    private readonly Missile[] missiles = new Missile[Tracked];
    private readonly int[] numbers = new int[Tracked], sides = new int[Tracked];
    private readonly float[] ttis = new float[Tracked], arrowAt = new float[Arrows];
    private GlassPen banner, pen;
    private AlertInputs inputs;
    private ThreatCue order;
    private bool on, orderReady;
    private float bearing, up, lastCalled = float.PositiveInfinity;
    private int lockSide, ledgerVersion = -1;

    /// <summary>True while warnings are drawn here, so the message line does not repeat them.</summary>
    public bool Shown => on;

    /// <summary>What the lane covers, in pixels from the middle of the view; labels of world marks keep clear of it.</summary>
    public ZoneRect Lane { get; private set; }

    public void Read(bool show, Aircraft aircraft, BoardFrame frame, ThreatWatch threats, BoardCalls calls, float now)
    {
        if (!show || aircraft == null)
        {
            if (on) board.Reset();
            on = false;
            return;
        }
        if (!on)
        {
            on = true;
            lastCalled = now;
            ledgerVersion = -1;
        }
        order = calls.Cue;
        orderReady = calls.CallReady;
        inputs = default;
        inputs.Missiles = frame.Threat.Missiles;
        inputs.MissileTtiS = float.NaN;
        if (frame.ContactCount > 0 && frame.Contacts[0].Kind == ThreatKind.Missile)
        {
            inputs.Seeker = frame.Contacts[0].Seeker;
            inputs.MissileTtiS = frame.Contacts[0].TtiS;
            bearing = frame.Contacts[0].BearingDeg;
        }
        float radarAlt = aircraft.radarAlt, climb = aircraft.rb != null ? aircraft.rb.linearVelocity.y : 0f;
        inputs.PullUp = AlertBoard.PullUp(HudCues.Terrain(radarAlt, climb), climb, aircraft.gearState == LandingGear.GearState.LockedExtended);
        inputs.GroundS = climb < 0f ? radarAlt / -climb : float.NaN;
        inputs.Fire = (frame.Damage.Flags & DamageFlags.Fire) != 0;
        inputs.Engines = frame.Damage.Engines;
        inputs.EnginesOut = frame.Damage.EnginesOut;
        inputs.Locked = threats.TryLock(now, out _, out inputs.LockName);
        inputs.Bingo = frame.Fuel.Valid && frame.Fuel.Bingo;
        board.Update(inputs.Raised, now);
        WatchShots(now);
    }

    public void Paint(in HudView view, Aircraft aircraft, ThreatWatch threats, float now)
    {
        bool live = on && aircraft != null;
        PaintLane(live, now);

        bool marks = live && (board.IsUp(AlertKind.Missile) || board.IsUp(AlertKind.Locked) || board.IsUp(AlertKind.PullUp) || CueFeed.Callouts.Live(now)) &&
            GlassPen.Ready(ref pen, HudLayer.Alerts, "Bearings");
        if (pen != null && pen.Alive) pen.Show(marks ? 1f : 0f);
        if (!marks) return;
        pen.Begin();
        Callout(now);
        Bearings(view, aircraft, threats, now);
        if (board.IsUp(AlertKind.PullUp)) PullUpCross(view, aircraft);
        pen.End();
    }

    public void Hide()
    {
        on = false;
        up = 0f;
        board.Reset();
        Lane = default;
        TopCentre.LineUp = TopCentre.WarningUp = false;
        if (banner != null && banner.Alive) banner.Show(0f);
        if (pen != null && pen.Alive) pen.Show(0f);
    }

    // ---- the lane ----

    private void PaintLane(bool live, float now)
    {
        AlertKind kind = default;
        bool full = live && board.Banner(now, out kind), warning = full && AlertBoard.IsWarning(kind);
        TopCentre.LineUp = full;
        TopCentre.WarningUp = warning;
        // The ace card keeps the lane from a tag, not from a banner.
        bool want = (full || live && !TopCentre.CardUp && board.Chip(now, out kind)) && GlassPen.Ready(ref banner, HudLayer.Alerts, "Banner");
        up = AvMotion.ReducedMotion ? want ? 1f : 0f : Mathf.MoveTowards(up, want ? 1f : 0f, Time.unscaledDeltaTime / (want ? EnterS : LeaveS));
        if (banner != null && banner.Alive) banner.Show(up);
        Lane = default;
        if (!want) return;

        HudPlan plan = HudGlass.Plan;
        float k = plan.LaneK * (1.06f - 0.06f * up), x = plan.Lane.MidX - W * 0.5f * k, y = plan.Lane.MidY - H * 0.5f * k;
        banner.Place(x, y, k);
        banner.Begin();
        ZoneRect used = warning ? Warning(kind, now) : full ? Caution(kind) : Tag(kind);
        banner.End();
        Vector2 view = HudGlass.View;
        Lane = new ZoneRect(x + used.X * k - view.x * 0.5f, y + used.Y * k - view.y * 0.5f, used.W * k, used.H * k);
    }

    private ZoneRect Warning(AlertKind kind, float now)
    {
        float tti = kind == AlertKind.Missile ? inputs.MissileTtiS : kind == AlertKind.PullUp ? inputs.GroundS : float.NaN;
        const float rim = HudZones.LaneRim - 1f;
        // A black rim with a pale line round it: the plate must stand out from a bright sky without its colour.
        banner.Glass(-rim, -rim, W + 2f * rim, H + 2f * rim, 18f, 2f, ScopeTone.White, 0.85f);
        banner.Glass(0f, 0f, W, H, 16f, 0f, ScopeTone.Red, HudFlash.FrameAlpha(now - board.Since(kind), tti));
        banner.Shape(CellShape, 0f, 0f, 1f, 1f, 0f, ScopeTone.Red, 1f, 0f, fill: true);
        if (kind == AlertKind.Missile || kind == AlertKind.PullUp) banner.Arrow(Cell * 0.5f, H * 0.5f, kind == AlertKind.PullUp ? 0f : bearing, 27f, ScopeTone.White, 1f, 0f, fill: true);
        else Danger(Cell * 0.5f, H * 0.5f + 3f, 22f, ScopeTone.White);

        float right = W - 12f;
        string call = kind == AlertKind.Missile ? AlertText.CallWord(order) : "";
        if (call.Length > 0)
        {
            right = W - 10f - OrderW;
            banner.Fill(right, 8f, OrderW, H - 16f, ScopeTone.White);
            string small = order == ThreatCue.Beam ? MfdStrings.Glass.Turn : orderReady ? MfdStrings.Glass.Use : MfdStrings.Glass.Select;
            banner.Text(small, right + OrderW * 0.5f, 24f, GlassType.Label, ScopeTone.Bg, GlassAlign.Center);
            banner.Text(call, right + OrderW * 0.5f, 50f, GlassType.Value, ScopeTone.Bg, GlassAlign.Center);
            right -= 12f;
        }

        float x = WordsX + banner.Text(AlertText.Word(kind), WordsX, 27f, GlassType.Title, ScopeTone.White) + 14f;
        if (float.IsFinite(tti))
        {
            x += banner.Text(ScopeStr.Int(Mathf.CeilToInt(Mathf.Clamp(tti, 0f, 99f))), x, 28f, GlassType.Alert, ScopeTone.White) + 2f;
            banner.Text(MfdStrings.Glass.Seconds, x, 36f, GlassType.Body, ScopeTone.White);
        }
        float share = AlertText.Countdown(kind, inputs), rowY = float.IsNaN(share) ? 60f : 57f;
        banner.Fit(detail.AsSpan(0, Detail(kind)), WordsX, rowY, right - WordsX, GlassType.Body, ScopeTone.White, GlassAlign.Left, 0.85f);
        if (!float.IsNaN(share)) banner.Progress(WordsX, 70f, right - WordsX, share, ScopeTone.White, 5f);
        return new ZoneRect(-HudZones.LaneRim, -HudZones.LaneRim, W + 2f * HudZones.LaneRim, H + 2f * HudZones.LaneRim);
    }

    private ZoneRect Caution(AlertKind kind)
    {
        const float pad = 14f, y0 = H - CautionH;
        string word = AlertText.Word(kind), call = kind == AlertKind.Bingo ? MfdStrings.Hud.Rtb : "";
        int n = Detail(kind);
        float mid = y0 + CautionH * 0.5f, wordW = banner.Width(word.Length, GlassType.Value), callW = call.Length > 0 ? banner.ChipWidth(call.Length, GlassType.Body) + pad : 0f;
        float room = W - CautionCell - pad * 3f - wordW - callW, detailW = n == 0 ? 0f : Mathf.Min(room, banner.Width(n, GlassType.Body)) + pad;
        float w = CautionCell + pad + wordW + pad + detailW + callW, x = (W - w) * 0.5f;
        banner.Glass(x, y0, w, CautionH, 14f, 1.2f, ScopeTone.Amber);
        banner.Fill(x, y0, CautionCell, CautionH - 14f, ScopeTone.Amber);
        banner.Fill(x + 14f, y0 + CautionH - 14f, CautionCell - 14f, 14f, ScopeTone.Amber);
        if (kind == AlertKind.Locked) banner.Diamond(x + CautionCell * 0.5f, mid, 13f, ScopeTone.Bg, 1f, GlassType.Bold);
        else Danger(x + CautionCell * 0.5f, mid + 2f, 15f, ScopeTone.Bg);
        float at = x + CautionCell + pad;
        at += banner.Text(word, at, mid, GlassType.Value, ScopeTone.Amber) + pad;
        banner.Fit(detail.AsSpan(0, n), at, mid + 1f, room, GlassType.Body, ScopeTone.Hi);
        if (call.Length > 0) banner.Chip(call, x + w - pad, mid, ScopeTone.White, true, GlassAlign.Right, GlassType.Body, 32f);
        return new ZoneRect(x, y0, w, CautionH);
    }

    private ZoneRect Tag(AlertKind kind)
    {
        string word = AlertText.Word(kind);
        float w = banner.ChipWidth(word.Length);
        banner.Strip(W * 0.5f - w * 0.5f, TagY - 13f, w, 26f, 1.1f);
        banner.Halo = false;
        banner.Chip(word, W * 0.5f, TagY, ScopeTone.Amber, false, GlassAlign.Center, GlassType.Label, 26f);
        return new ZoneRect(W * 0.5f - w * 0.5f, TagY - 13f, w, 26f);
    }

    private void Danger(float x, float y, float r, ScopeTone tone)
    {
        banner.Shape(GlassShapes.Triangle, x, y, r, r, 0f, tone, 1f, GlassType.Bold);
        banner.Line(x, y - r * 0.42f, x, y + r * 0.12f, tone, 1f, GlassType.Bold);
        banner.Fill(x - 1.5f, y + r * 0.26f, 3f, 3f, tone);
    }

    // What the alert is about, then every other alert that is up.
    private int Detail(AlertKind kind)
    {
        int n = AlertText.Detail(detail, kind, inputs);
        for (int k = 0; k < AlertBoard.Count; k++)
        {
            if (k == (int)kind || !board.IsUp((AlertKind)k)) continue;
            if (n > 0) n = AvNumFormat.Append(detail, n, ", ");
            n = AvNumFormat.Append(detail, n, AlertText.Word((AlertKind)k));
        }
        return n;
    }

    // ---- round the middle of the view ----

    // Its own mark for each result, so that the word is not the only difference.
    private void Callout(float now)
    {
        ShotCallouts c = CueFeed.Callouts;
        // Kills belong to the game's own kill display.
        if (!c.Live(now) || c.Kind == CalloutKind.Destroyed) return;
        float age = now - c.At, k = pen.K, size = GlassType.Value * (AvMotion.ReducedMotion ? 1f : ShotCallouts.Scale(age));
        bool hit = c.Kind == CalloutKind.Hit;
        ScopeTone tone = hit ? ScopeTone.Hi : ScopeTone.Ink;
        string word = ShotCallouts.Word(c.Kind);
        float w = pen.Width(word.Length, size) + 56f * k, x = -w * 0.5f, icon = x + 22f * k;
        pen.Alpha = ShotCallouts.Alpha(age);
        pen.Strip(x, CalloutY - 19f * k, w, 38f * k, 0.8f);
        if (hit) pen.Diamond(icon, CalloutY, 9f * k, tone, 1f, 0f, fill: true);
        else pen.Ring(icon, CalloutY, 8f * k, tone);
        if (c.Kind == CalloutKind.Decoyed) pen.Line(icon - 9f * k, CalloutY + 9f * k, icon + 9f * k, CalloutY - 9f * k, tone);
        pen.Text(word, x + 42f * k, CalloutY, size, tone);
        pen.Alpha = 1f;
    }

    private void Bearings(in HudView view, Aircraft aircraft, ThreatWatch threats, float now)
    {
        Vector3 own = aircraft.transform.position, ownVelocity = aircraft.rb != null ? aircraft.rb.linearVelocity : Vector3.zero;
        int n = threats.LiveMissiles(missiles, numbers), taken = 0, used = 0;
        for (int i = 0; i < n; i++)
        {
            Vector3 rel = missiles[i].transform.position - own, velocity = missiles[i].rb != null ? missiles[i].rb.linearVelocity : Vector3.zero;
            float range = rel.magnitude;
            ttis[i] = ThreatWatch.Tti(range, range > 1f ? -Vector3.Dot(velocity - ownVelocity, rel / range) : float.NaN, velocity.magnitude);
        }
        // Soonest first. A missile already inside the ring carries a mark of its own and needs no arrow.
        while (used < Arrows)
        {
            int i = -1;
            for (int j = 0; j < n; j++) if ((taken >> j & 1) == 0 && (i < 0 || float.IsNaN(ttis[i]) || ttis[j] < ttis[i])) i = j;
            if (i < 0) break;
            taken |= 1 << i;
            if (!Toward(view, missiles[i].transform.position, ref sides[i], out float deg)) continue;
            float half = ThreatRing.Size(ttis[i]), r = Reach(view, deg);
            for (int j = 0; j < used; j++) if (Mathf.Abs(Mathf.DeltaAngle(arrowAt[j], deg)) < 12f) r -= 90f;
            GlassPen.Polar(deg, r, out float x, out float y);
            // The black rim and the pale line inside keep the arrow visible where red and sky are equally light.
            pen.Shape(GlassShapes.Pointer, x, y, half + 3.5f, half + 3.5f, deg, ScopeTone.Bg, 1f, 0f, fill: true);
            pen.Shape(GlassShapes.Pointer, x, y, half, half, deg, ScopeTone.Red, 1f, 0f, fill: true);
            pen.Shape(GlassShapes.Pointer, x, y, half - 5f, half - 5f, deg, ScopeTone.White, 0.85f);
            if (float.IsFinite(ttis[i]))
            {
                int seconds = Mathf.Clamp(Mathf.CeilToInt(ttis[i]), 0, 99);
                pen.Text(n > 1 ? ScopeStr.Cat(MfdStrings.Glass.MissileNumber, numbers[i], " ", seconds, MfdStrings.Glass.Seconds) : ScopeStr.Cat("", seconds, MfdStrings.Glass.Seconds),
                    x, y + half + 20f, GlassType.Value, ScopeTone.White, GlassAlign.Center);
            }
            arrowAt[used++] = deg;
        }
        Array.Clear(missiles, 0, missiles.Length);
        if (used == 0 && threats.TryLock(now, out Unit emitter, out _) && Toward(view, emitter.transform.position, ref lockSide, out float lockDeg))
        {
            GlassPen.Polar(lockDeg, Reach(view, lockDeg), out float x, out float y);
            pen.Diamond(x, y, 13f, ScopeTone.Amber, 1f, GlassType.Bold);
            pen.Diamond(x, y, 4f, ScopeTone.Amber, 1f, 0f, fill: true);
        }
    }

    private static float Reach(in HudView view, float deg) =>
        ThreatRing.Reach(90f - deg, view.CanvasSize.x * ThreatRing.WidthShare, view.CanvasSize.y * ThreatRing.HeightShare);

    /// <summary>True for a point ahead that lies inside the ring of the arrows.</summary>
    internal static bool Inside(in HudView view, Vector2 at) =>
        !ThreatRing.Place(at.x, at.y, 1f, at.x, at.y, view.CanvasSize.x * ThreatRing.WidthShare, view.CanvasSize.y * ThreatRing.HeightShare, view.CanvasSize.x * 0.5f, view.CanvasSize.y * 0.5f, out _);

    // False while the target is inside the ring. Behind the pilot, the arrow stays on one side until the target clearly crosses the tail.
    private static bool Toward(in HudView view, Vector3 world, ref int side, out float deg)
    {
        Vector3 local = view.Cam.transform.InverseTransformPoint(world);
        float x = local.x, y = local.y;
        if (local.z > 0f)
        {
            side = x >= 0f ? 1 : -1;
            if (view.Project(world, out Vector2 at))
            {
                deg = 0f;
                if (Inside(view, at)) return false;
                x = at.x;
                y = at.y;
            }
        }
        else
        {
            side = ArHmdDomain.RearHysteresisSide(local.x, local.z, side);
            x = side * Mathf.Sqrt(local.x * local.x + local.z * local.z);
        }
        deg = Mathf.Atan2(x, y) * Mathf.Rad2Deg;
        return true;
    }

    private void PullUpCross(in HudView view, Aircraft aircraft)
    {
        float cx = 0f, cy = 0f;
        if (view.Project(aircraft.transform.position + aircraft.transform.forward * 4000f, out Vector2 nose))
            HudCues.ClampBreakXCenter(nose.x, -nose.y, view.CanvasSize.x * 0.28f, HudGlass.Height * 0.25f, out cx, out cy);
        for (int i = 0; i < 4; i++)
        {
            float sx = (i & 1) == 0 ? 1f : -1f, sy = (i & 2) == 0 ? 1f : -1f;
            pen.Line(cx + sx * CrossGap, cy + sy * CrossGap, cx + sx * CrossHalf, cy + sy * CrossHalf, ScopeTone.Red, 1f, 5f);
        }
    }

    private void WatchShots(float now)
    {
        ShotLedger ledger = ShotFeed.Ledger;
        if (ledger.Version == ledgerVersion) return;
        ledgerVersion = ledger.Version;
        float newest = lastCalled;
        for (int i = 0; i < ShotLedger.Capacity; i++)
        {
            CalloutKind kind = ShotCallouts.Of(ledger.State(i));
            float at = ledger.Time(i);
            if (kind == CalloutKind.None || !(at > lastCalled) || at > now + 1f) continue;
            CueFeed.Callouts.Push(kind, ledger.Name(i), at);
            if (at > newest) newest = at;
        }
        lastCalled = newest;
    }
}
