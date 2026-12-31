using System;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Cockpit.Domain;
using BoscaliSummer.Features.Cockpit.Patches;
using BoscaliSummer.Features.Cockpit.Runtime;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Presentation;

/// <summary>
/// Everything urgent. A missile has the ring round the aiming point (<see cref="MissileRing"/>). Any other warning stands over the compass, one row on a line:
/// a sign, what is wrong and the details, red or, for a caution, amber; a caution then shrinks to a tag.
/// </summary>
internal sealed class AlertLine
{
    private const float W = HudZones.LaneW, H = HudZones.LaneH, Mid = W * 0.5f;
    private const float TagY = 62f;
    private const float EnterS = 0.08f, LeaveS = 0.15f;
    private const float CrossHalf = 92f, CrossGap = 26f, CalloutY = 121f;
    private readonly AlertBoard board = new AlertBoard();
    private readonly char[] detail = new char[96];
    private readonly MissileRing ring = new MissileRing();
    public Transform Parent;
    private AvHudHost host;
    private bool inFront;
    private GlassPen banner, circle, pen;
    private AlertInputs inputs;
    private AvUnits units;
    private bool on, fuelSaid, wasFull;
    private float up, lastCalled = float.PositiveInfinity;
    private int ledgerVersion = -1;

    /// <summary>True while warnings are drawn here, so the message line does not repeat them.</summary>
    public bool Shown => on;

    /// <summary>What the lane covers, in pixels from the middle of the view; labels of world marks keep clear of it.</summary>
    public ZoneRect Lane { get; private set; }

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
        units = frame.Units;
        inputs = default;
        inputs.Missiles = frame.Threat.Missiles;
        float radarAlt = aircraft.radarAlt, climb = aircraft.rb != null ? aircraft.rb.linearVelocity.y : 0f;
        inputs.PullUp = AlertBoard.PullUp(HudCues.Terrain(radarAlt, climb), climb, aircraft.gearState == LandingGear.GearState.LockedExtended);
        inputs.GroundS = climb < 0f ? radarAlt / -climb : float.NaN;
        inputs.Fire = (frame.Damage.Flags & DamageFlags.Fire) != 0;
        inputs.Engines = frame.Damage.Engines;
        inputs.EnginesOut = frame.Damage.EnginesOut;
        inputs.Locked = threats.TryLock(now, out _, out inputs.LockName);
        fuelSaid = frame.FuelSaid;
        inputs.Bingo = frame.Fuel.Valid && frame.Fuel.Bingo;
        board.Update(inputs.Raised, now);
        // The other alerts have a voice or a tone already.
        if (board.Since(AlertKind.Fire) == now) VisorSound.Play(VisorClip.Caution, 0);
        else if (board.Since(AlertKind.EngineOut) == now) VisorSound.Play(VisorClip.Caution, 1);
        WatchShots(now);
    }

    public void Paint(in HudView view, Aircraft aircraft, float now)
    {
        bool live = on && aircraft != null;
        Surface();
        bool missile = PaintRing(live);
        PaintLane(live, missile, now);

        bool marks = live && (board.IsUp(AlertKind.PullUp) || CueFeed.Callouts.Live(now)) &&
            GlassPen.Ready(ref pen, HudLayer.Alerts, "Bearings");
        if (pen != null && pen.Alive) pen.Show(marks ? 1f : 0f);
        if (!marks) return;
        pen.Begin();
        Callout(now);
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
        if (circle != null && circle.Alive) circle.Show(0f);
        if (pen != null && pen.Alive) pen.Show(0f);
    }

    // True while a missile flies. The ring takes its missiles as they are now, and keeps its amber gauge for a lock.
    private bool PaintRing(bool live)
    {
        ThreatScope d = default;
        bool want = live && ScopeBus.TryRead(out d) && (d.MissileCount > 0 || board.IsUp(AlertKind.Locked)) && Ready(ref circle, "Missiles");
        if (circle != null && circle.Alive) circle.Show(want ? 1f : 0f);
        if (!want) return false;
        circle.Begin();
        ring.Paint(circle, d, units, inFront);
        circle.End();
        return ThreatMath.Nearest(d.Missiles, d.MissileCount) >= 0;
    }

    // ---- the lane ----

    private void PaintLane(bool live, bool missile, float now)
    {
        AlertKind kind = default;
        bool full = live && board.Banner(now, out kind, missile: false), warning = full && AlertBoard.IsWarning(kind);
        TopCentre.LineUp = full || missile;
        TopCentre.WarningUp = warning || missile;
        // The ace card keeps the lane from a tag, not from a banner.
        bool want = (full || live && !TopCentre.CardUp && board.Chip(now, out kind) && !(kind == AlertKind.Bingo && fuelSaid)) && Ready(ref banner, "Banner");
        // The banner does not jump into its tag: the tag comes in by itself.
        if (wasFull && !full) up = 0f;
        wasFull = full;
        up = AvMotion.ReducedMotion ? want ? 1f : 0f : Mathf.MoveTowards(up, want ? 1f : 0f, Time.unscaledDeltaTime / (want ? EnterS : LeaveS));
        if (banner != null && banner.Alive) banner.Show(up);
        Lane = default;
        if (!want) return;

        HudPlan plan = HudGlass.Plan;
        float k = plan.LaneK * (1.06f - 0.06f * up), x = plan.Lane.MidX - W * 0.5f * k, y = plan.Lane.MidY - H * 0.5f * k;
        banner.Place(x, y, k);
        banner.Begin();
        ZoneRect used = full ? Notice(kind, warning ? ScopeTone.Red : ScopeTone.Amber, now) : Tag(kind);
        banner.End();
        Vector2 view = HudGlass.View;
        Lane = new ZoneRect(x + used.X * k - view.x * 0.5f, y + used.Y * k - view.y * 0.5f, used.W * k, used.H * k);
    }

    // Behind an open menu the glass turns grey and soft, so warnings move to a flat canvas over it. Both are 1080 units high.
    private void Surface()
    {
        bool front = MenuBackdrop.Amount > 0f;
        if (front != inFront)
        {
            inFront = front;
            banner?.Destroy();
            circle?.Destroy();
            banner = circle = null;
        }
        if (!front) return;
        if (host == null || host.Root == null) host = AvHudHost.Create("Boscali / Warning", Parent, 5);
        host.RefreshLikeGlass();
    }

    private bool Ready(ref GlassPen into, string name) => GlassPen.Ready(ref into, inFront ? host.Data : HudLayer.Alerts, name, flat: inFront);

    // The sign, what is wrong and the details in one row on a line closed by a tick.
    private ZoneRect Notice(AlertKind kind, ScopeTone tone, float now)
    {
        const float r = 13f, gap = 12f, mid = 46f;
        bool red = tone == ScopeTone.Red;
        string word = AlertText.Word(kind), call = kind == AlertKind.Bingo ? MfdStrings.Hud.Rtb : "";
        int n = Detail(kind);
        float size = kind == AlertKind.PullUp ? GlassType.Title : GlassType.Value, k = banner.K;
        float wordW = banner.Width(word.Length, size) / k, callW = call.Length > 0 ? banner.ChipWidth(call.Length, GlassType.Body) / k : 0f;
        float detailW = Mathf.Min(W - 2f * r - wordW - callW - 4f * gap, banner.Width(n, GlassType.Label) / k);
        float all = 2f * r + gap + wordW + (n > 0 ? gap + detailW : 0f) + (callW > 0f ? gap + callW : 0f), x = Mid - all * 0.5f, foot = mid + 23f;
        float beat = red ? HudFlash.FrameAlpha(now - board.Since(kind), kind == AlertKind.PullUp ? inputs.GroundS : float.NaN) : 1f, line = red ? GlassType.Bold : GlassType.Line;
        banner.Soft(x - 12f, mid - 22f, all + 24f, 48f, 0.6f);
        banner.Line(x - 6f, foot, x + all + 6f, foot, tone, beat, line);
        banner.Line(x - 6f, foot, x - 6f, foot - 8f, tone, beat, line);
        x += r;
        if (kind == AlertKind.Locked) { banner.Ring(x, mid, r, tone); banner.Diamond(x, mid, 6f, tone); }
        else if (kind == AlertKind.PullUp) banner.Arrow(x, mid, 0f, 16f, tone, 1f, 0f, fill: true);
        else Danger(x, mid + 1f, r, tone);
        x += r + gap;
        banner.Text(word, x, mid, size, red ? ScopeTone.White : tone);
        x += wordW + gap;
        if (n > 0) { banner.Fit(detail.AsSpan(0, n), x, mid + 2f, detailW + 1f, GlassType.Label, ScopeTone.White); x += detailW + gap; }
        if (callW > 0f) banner.Chip(call, x, mid, ScopeTone.White, true, HudAlign.Left, GlassType.Body, 30f);
        return new ZoneRect(Mid - all * 0.5f - 12f, mid - 22f, all + 24f, 48f);
    }

    private ZoneRect Tag(AlertKind kind)
    {
        string word = AlertText.Word(kind);
        float w = banner.ChipWidth(word.Length) / banner.K;
        banner.Soft(Mid - w * 0.5f, TagY - 13f, w, 26f, 0.6f);
        banner.Chip(word, Mid, TagY, ScopeTone.Amber, false, HudAlign.Center);
        return new ZoneRect(Mid - w * 0.5f, TagY - 13f, w, 26f);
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
            if (k == (int)kind || k == (int)AlertKind.Missile || !board.IsUp((AlertKind)k)) continue;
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
        pen.Soft(x, CalloutY - 19f * k, w, 38f * k, 0.8f);
        if (hit) pen.Diamond(icon, CalloutY, 9f * k, tone, 1f, 0f, fill: true);
        else pen.Ring(icon, CalloutY, 8f * k, tone);
        if (c.Kind == CalloutKind.Decoyed) pen.Line(icon - 9f * k, CalloutY + 9f * k, icon + 9f * k, CalloutY - 9f * k, tone);
        pen.Text(word, x + 42f * k, CalloutY, size, tone);
        pen.Alpha = 1f;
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
            // Told at the target itself, where the pilot looks.
            if (!ShotFeed.Groups.Knows(ledger.Id(i))) CueFeed.Callouts.Push(kind, ledger.Name(i), at);
            if (at > newest) newest = at;
        }
        lastCalled = newest;
    }
}
