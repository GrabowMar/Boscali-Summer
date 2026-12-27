using System;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Cockpit.Domain;
using BoscaliSummer.Features.Cockpit.Patches;
using BoscaliSummer.Features.Cockpit.Runtime;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Presentation;

/// <summary>
/// The one urgent thing, on a dark plate under the compass: what is wrong, how long is left and what to do.
/// Around the middle, arrows show where missiles come from.
/// </summary>
internal sealed class AlertLine
{
    private const float RingR = 205f, CrossHalf = 92f, CrossGap = 26f;
    private const int Tracked = 8, Arrows = 3;

    private readonly AlertBoard board = new AlertBoard();
    private readonly char[] title = new char[32], detail = new char[96];
    private readonly Missile[] missiles = new Missile[Tracked];
    private readonly int[] numbers = new int[Tracked], sides = new int[Tracked];
    private readonly float[] ttis = new float[Tracked], arrowAt = new float[Arrows];
    private GlassPen pen;
    private AlertInputs inputs;
    private bool on;
    private AlertKind widest;
    private float widestW, lastCalled = float.PositiveInfinity;
    private int lockSide, ledgerVersion = -1;

    /// <summary>True while warnings are drawn here, so the message line does not repeat them.</summary>
    public bool Shown => on;

    /// <summary>The plate in view pixels while it is up; labels of world marks keep clear of it.</summary>
    public Rect Lane { get; private set; }

    public void Read(bool show, Aircraft aircraft, BoardFrame frame, ThreatWatch threats, float now)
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
        inputs = default;
        inputs.Missiles = frame.Threat.Missiles;
        inputs.MissileTtiS = float.NaN;
        if (frame.ContactCount > 0 && frame.Contacts[0].Kind == ThreatKind.Missile)
        {
            inputs.Seeker = frame.Contacts[0].Seeker;
            inputs.MissileTtiS = frame.Contacts[0].TtiS;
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
        bool want = on && aircraft != null && (board.Banner(now, out _) || board.Chip(now, out _) || CueFeed.Callouts.Live(now)) &&
            GlassPen.Ready(ref pen, HudLayer.Alerts, "Alerts");
        if (pen != null && pen.Alive) pen.Show(want ? 1f : 0f);
        Lane = default;
        TopCentre.LineUp = TopCentre.WarningUp = false;
        if (!want) return;
        pen.Begin();
        Plate(now);
        Callout(now);
        Bearings(view, aircraft, threats, now);
        if (board.IsUp(AlertKind.PullUp)) PullUpCross(view, aircraft);
        pen.End();
    }

    public void Hide()
    {
        on = false;
        board.Reset();
        Lane = default;
        TopCentre.LineUp = TopCentre.WarningUp = false;
        if (pen != null && pen.Alive) pen.Show(0f);
    }

    private void Plate(float now)
    {
        bool banner = board.Banner(now, out AlertKind kind);
        if (!banner && !board.Chip(now, out kind)) return;
        bool warning = AlertBoard.IsWarning(kind);
        ScopeTone tone = warning ? ScopeTone.Red : ScopeTone.Amber;
        float tti = kind == AlertKind.Missile ? inputs.MissileTtiS : kind == AlertKind.PullUp ? inputs.GroundS : float.NaN;

        float big = warning ? GlassType.Alert : banner ? GlassType.Value : GlassType.Label, small = warning ? GlassType.Body : GlassType.Label;
        int n = AvNumFormat.Append(title, 0, AlertText.Word(kind)), m = Detail(kind);
        if (float.IsFinite(tti)) n = AvNumFormat.Append(title, AvNumFormat.Write(title, AvNumFormat.Append(title, n, " "), Mathf.CeilToInt(Mathf.Clamp(tti, 0f, 99f)), 0), " s");
        string order = kind == AlertKind.Missile ? AlertText.CallWord(AlertText.MissileCall(inputs.Seeker, inputs.MissileTtiS)) : kind == AlertKind.Bingo ? MfdStrings.Hud.Rtb : "";

        const float pad = 16f;
        float headW = pen.Width(n, big), detailW = m == 0 ? 0f : pad + pen.Width(m, small), orderW = order.Length > 0 ? pad * 2f + pen.Width(order.Length, GlassType.Value) : 0f;
        float w = headW + detailW + orderW + pad * 2f, h = big * pen.K * 1.5f;
        // The plate only grows while one alert stands, so a shorter countdown does not make it twitch.
        if (kind != widest) { widest = kind; widestW = 0f; }
        w = widestW = Mathf.Max(w, widestW);
        float x = -w * 0.5f, mid = HudGlass.Zone(HudZone.Lane).MidY, top = mid - h * 0.5f;
        Lane = new Rect(x, top, w, h);
        TopCentre.LineUp = true;
        TopCentre.WarningUp = warning;
        float flash = AvMotion.ReducedMotion || AlertText.Lit(kind, now - board.Since(kind), tti) ? 1f : HudFlash.OffAlpha;

        pen.Fill(x, top, w, h, ScopeTone.Plate);
        pen.Box(x, top, w, h, tone, flash, warning ? GlassType.Bold : GlassType.Line);
        pen.Text(title.AsSpan(0, n), x + pad, mid, big, tone);
        pen.Text(detail.AsSpan(0, m), x + pad * 2f + headW, mid, small, tone);
        if (orderW > 0f)
        {
            float boxW = orderW - pad * 0.5f, right = x + w - 7f;
            pen.Box(right - boxW, top + 7f, boxW, h - 14f, ScopeTone.Hi);
            pen.Text(order, right - boxW * 0.5f, mid, GlassType.Value, ScopeTone.Hi, GlassAlign.Center);
        }
        float share = AlertText.Countdown(kind, inputs);
        if (!float.IsNaN(share)) pen.Fill(x, top + h + 4f, w * share, 5f, tone);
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

    private void Callout(float now)
    {
        ShotCallouts c = CueFeed.Callouts;
        // Kills belong to the game's own kill display.
        if (!c.Live(now) || c.Kind == CalloutKind.Destroyed) return;
        pen.Plate(ShotCallouts.Word(c.Kind), 0f, HudGlass.Zone(HudZone.Callout).MidY, GlassType.Value, c.Kind == CalloutKind.Hit ? ScopeTone.Hi : ScopeTone.Ink, GlassAlign.Center, frame: c.Kind == CalloutKind.Hit, ShotCallouts.Alpha(now - c.At));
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
        // Soonest first. A missile already inside the ring carries the game's own mark and needs no arrow.
        while (used < Arrows)
        {
            int i = -1;
            for (int j = 0; j < n; j++) if ((taken >> j & 1) == 0 && (i < 0 || float.IsNaN(ttis[i]) || ttis[j] < ttis[i])) i = j;
            if (i < 0) break;
            taken |= 1 << i;
            if (!Toward(view, missiles[i].transform.position, ref sides[i], out float deg)) continue;
            float size = ThreatRing.Size(ttis[i]) * 0.62f;
            GlassPen.Polar(deg, RingR, out float x, out float y);
            pen.Arrow(x, y, deg, size, ScopeTone.Red, 1f, GlassType.Line, fill: true);
            float r = RingR - size - 20f;
            for (int j = 0; j < used; j++) if (Mathf.Abs(Mathf.DeltaAngle(arrowAt[j], deg)) < 14f) r -= 26f;
            GlassPen.Polar(deg, r, out x, out y);
            if (float.IsFinite(ttis[i])) pen.Text(ScopeStr.Cat("", Mathf.Clamp(Mathf.CeilToInt(ttis[i]), 0, 99), " s"), x, y, GlassType.Label, ScopeTone.Red, GlassAlign.Center);
            arrowAt[used++] = deg;
        }
        Array.Clear(missiles, 0, missiles.Length);
        if (used == 0 && threats.TryLock(now, out Unit emitter, out _) && Toward(view, emitter.transform.position, ref lockSide, out float lockDeg))
        {
            GlassPen.Polar(lockDeg, RingR, out float x, out float y);
            pen.Diamond(x, y, 9f, ScopeTone.Amber, 1f, GlassType.Bold);
        }
    }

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
                if (at.sqrMagnitude <= RingR * RingR) return false;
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
            pen.Line(cx + sx * CrossGap, cy + sy * CrossGap, cx + sx * CrossHalf, cy + sy * CrossHalf, ScopeTone.Red, 1f, GlassType.Bold);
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
