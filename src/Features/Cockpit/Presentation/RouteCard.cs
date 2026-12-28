using System;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Cockpit.Domain;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Presentation;

/// <summary>
/// The job in hand on the left: a landing, a tanker, a drop or a contract. What to do now stands in the header. In the dial the middle is the
/// aircraft, nose up, and the bright mark is where to fly. Beside it stand the numbers, below them how far along the job is.
/// </summary>
internal sealed class RouteCard
{
    private const float Dx = 54f, Dy = 87f, R = 38f, Reach = R - 6f, X = 108f, Right = HudZones.RouteW - 14f;
    private const float HeadY = 21f, ValueY = 60f, RowY = 91f, LastY = 118f, DoneSeconds = 1.5f;

    private readonly TaskText text = new TaskText();
    private readonly char[] reading = new char[32];
    private GlassPen pen;
    private float top, k, doneUntil;
    private int contract, phase;
    private string done;

    public void Frame(bool want, AvUnits units, float now)
    {
        bool contracted = ScopeBus.TryRead(out ObjectiveScope objective) && objective.Id != 0;
        if (contracted) Follow(objective, now);
        else contract = 0;

        bool up = want && !LeftColumn.Covered && GlassPen.Ready(ref pen, HudLayer.Data, "Route");
        if (up)
        {
            HudPlan plan = HudGlass.Plan;
            top = LeftColumn.Top(LeftBlock.Route);
            k = plan.LeftK;
            pen.Place(plan.Left, top, k);
            if (ScopeBus.TryRead(out ApproachScope approach)) Approach(approach, units);
            else if (ScopeBus.TryRead(out DockScope dock)) Dock(dock, units);
            else if (ScopeBus.TryRead(out CargoScope cargo) && CargoManifestRules.Present(cargo)) Cargo(cargo, units);
            else if (contracted) Objective(objective, units, now);
            else up = false;
            if (up) pen.End();
        }
        if (pen != null && pen.Alive) pen.Show(up ? LeftColumn.BootAlpha : 0f);
        LeftColumn.Set(LeftBlock.Route, up ? top + HudZones.RouteH * k : 0f);
    }

    private void Follow(in ObjectiveScope d, float now)
    {
        if (d.Id != contract)
        {
            contract = d.Id;
            doneUntil = 0f;
        }
        else if (d.Current > phase && phase >= 0 && d.Phases != null && phase < d.Phases.Length)
        {
            done = MfdStrings.Hud.PhaseDone(d.Phases[phase].Title);
            doneUntil = now + DoneSeconds;
        }
        phase = d.Current;
    }

    private void Open(string kind, ReadOnlySpan<char> words, ScopeTone tone, int step = 0, int steps = 0)
    {
        pen.Begin();
        pen.Quiet = HudFocus.Quiet;
        pen.Glass(0f, 0f, HudZones.RouteW, HudZones.RouteH);
        float at = 12f, space = pen.Width(1, GlassType.Label);
        at += pen.Text(kind, at, HeadY, GlassType.Label, ScopeTone.Dim) + space;
        if (steps > 1)
        {
            int n = AvNumFormat.Write(reading, 0, step, 0);
            n = AvNumFormat.Write(reading, AvNumFormat.Append(reading, n, "/"), steps, 0);
            at += pen.Text(reading.AsSpan(0, n), at, HeadY, GlassType.Label, ScopeTone.Dim) + space;
        }
        pen.Fit(words, at, HeadY, Right - at, GlassType.Body, tone);
        pen.Ring(Dx, Dy, R, ScopeTone.Ink, 0.6f, GlassType.Thin);
    }

    // ---- the four jobs ----

    private void Approach(in ApproachScope d, AvUnits units)
    {
        TaskRules.Approach(d, units, text);
        Open(MfdStrings.Scope.App, text.Words, text.Tone);
        if (d.Pad)
        {
            // The pad from above, nose up: near the pad the dial covers fifty metres.
            float scale = Reach / Mathf.Max(50f, d.DistanceM);
            Aircraft();
            pen.Box(Dx + d.PadX * scale - 6f, Dy - d.PadY * scale - 6f, 12f, 12f, ScopeTone.Hi, 1f, GlassType.Line);
        }
        else
        {
            const float dot = Reach / 2.6f;
            for (int i = -2; i <= 2; i++)
            {
                if (i == 0) continue;
                pen.Fill(Dx + i * dot - 1.5f, Dy - 1.5f, 3f, 3f, ScopeTone.Dim);
                pen.Fill(Dx - 1.5f, Dy + i * dot - 1.5f, 3f, 3f, ScopeTone.Dim);
            }
            Aircraft();
            if (d.HasIls && d.Stage <= ApproachStage.Glide)
            {
                bool offSide = ApproachMath.LocCaution(d.LocDeg), offSlope = ApproachMath.GsCaution(d.GsDeg);
                float dx = -ApproachMath.LocDots(d.LocDeg) * dot, dy = ApproachMath.GsDots(d.GsDeg) * dot;
                float tall = Mathf.Sqrt(Mathf.Max(0f, Reach * Reach - dx * dx)), wide = Mathf.Sqrt(Mathf.Max(0f, Reach * Reach - dy * dy));
                pen.Line(Dx + dx, Dy - tall, Dx + dx, Dy + tall, offSide ? ScopeTone.Amber : ScopeTone.Dim, 1f, GlassType.Thin);
                pen.Line(Dx - wide, Dy + dy, Dx + wide, Dy + dy, offSlope ? ScopeTone.Amber : ScopeTone.Dim, 1f, GlassType.Thin);
                pen.Diamond(Dx + dx, Dy + dy, 6f, offSide || offSlope ? ScopeTone.Amber : ScopeTone.Hi, 1f, GlassType.Line, fill: true);
            }
        }

        bool rolling = d.Stage == ApproachStage.Rollout && !d.Pad;
        float end = Big(rolling ? ApproachMath.RemainM(d.AlongM, d.RunwayLength) : d.DistanceM, units, ScopeTone.Hi);
        if (rolling) pen.Text(MfdStrings.Glass.RunwayLeft, end, ValueY + 3f, GlassType.Label, ScopeTone.Dim);
        ScopeTone sink = d.SinkMps > ApproachMath.SinkCautionMps ? ScopeTone.Amber : ScopeTone.Ink;
        float room = PairRight(MfdStrings.Scope.Sink, AvUnitTable.ClimbRateReading(reading, 0, d.SinkMps, units), RowY, sink);
        pen.Fit(!string.IsNullOrEmpty(d.Runway) ? d.Runway : !string.IsNullOrEmpty(d.Field) ? d.Field : d.Pad ? MfdStrings.Scope.Pad : MfdStrings.Scope.Runway, X, RowY, room, GlassType.Label);
        pen.Progress(X, LastY - 2f, Right - X, ApproachMath.StageProgress(ApproachStage.Intercept, d.Pad, d.DistanceM, 0f, 0f, 0f, 0f), ScopeTone.Ink, 4f);
    }

    private void Dock(in DockScope d, AvUnits units)
    {
        TaskRules.Dock(d, text);
        Open(MfdStrings.Scope.Dock, text.Words, text.Tone);
        bool fuelling = d.Phase >= DockPhase.Transfer, wrong = !fuelling && DockMath.OffCentre(d);
        ScopeTone tone = wrong ? ScopeTone.Amber : ScopeTone.Hi;
        if (d.RangeM > DockMath.RibbonM && !fuelling) Pointer(d.TankerBearingDeg, tone);
        else
        {
            // The funnel behind the tanker, seen along the approach.
            float cone = DockMath.ConeM(d), scale = Reach / Mathf.Max(30f, cone * 1.25f);
            float dx = -d.RelX * scale, dy = d.RelY * scale, off = Mathf.Sqrt(dx * dx + dy * dy);
            if (off > Reach) { dx *= Reach / off; dy *= Reach / off; }
            Aircraft();
            pen.Ring(Dx + dx, Dy + dy, cone * scale * (off > Reach ? 0.3f : 1f), tone);
            pen.Disc(Dx + dx, Dy + dy, 3f, tone);
        }

        float end = fuelling ? X + pen.Text(ScopeStr.Pct((int)Math.Round(d.Fuel * 100f)), X, ValueY, GlassType.Value, ScopeTone.Hi) : Big(d.RangeM, units, ScopeTone.Hi);
        string name = !string.IsNullOrEmpty(d.JobName) ? d.JobName : !string.IsNullOrEmpty(d.Tanker) ? d.Tanker : MfdStrings.Scope.Skywell;
        pen.Fit(name, Right, ValueY + 3f, Right - end - 10f, GlassType.Label, ScopeTone.Ink, GlassAlign.Right);

        double closing = units == AvUnits.Imperial ? d.ClosureMps * 1.94384 : d.ClosureMps;
        int n = AvNumFormat.Write(reading, 0, closing, Math.Abs(closing) < 10.0 ? 1 : 0);
        Pair(MfdStrings.Glass.Closing, AvNumFormat.Append(reading, n, DockMath.ClosureUnit(units)), RowY, DockMath.TooFast(d) ? ScopeTone.Amber : ScopeTone.Ink);
        if (fuelling)
        {
            pen.Progress(X, LastY - 2f, Right - X, d.Fuel, ScopeTone.Hi, 4f);
            if (d.FuelTarget > 0f && d.FuelTarget < 1f) pen.Line(X + (Right - X) * d.FuelTarget, LastY - 7f, X + (Right - X) * d.FuelTarget, LastY + 7f, ScopeTone.Hi);
            return;
        }
        n = AvUnitTable.AltitudeReading(reading, AvNumFormat.Append(reading, 0, d.RelX < 0f ? MfdStrings.Scope.OffsetLeft : MfdStrings.Scope.OffsetRight), Math.Abs(d.RelX), units);
        n = AvNumFormat.Append(reading, n, d.RelY < 0f ? MfdStrings.Scope.OffsetDownSuffix : MfdStrings.Scope.OffsetUpSuffix);
        Pair(MfdStrings.Scope.Offset, AvUnitTable.AltitudeReading(reading, n, Math.Abs(d.RelY), units), LastY, wrong ? ScopeTone.Amber : ScopeTone.Ink);
    }

    private void Cargo(in CargoScope d, AvUnits units)
    {
        CargoLight light = CargoManifestRules.Light(d);
        bool near = CargoManifestRules.InRange(d);
        Open(MfdStrings.Scope.Drop, CargoManifestRules.Status(d), light == CargoLight.Green ? ScopeTone.Hi : ScopeTone.Amber);
        if (d.HasZone) Pointer(d.BearingDeg, Mathf.Abs(d.BearingDeg) > 90f ? ScopeTone.Amber : ScopeTone.Hi, 0f);
        // Go is a full diamond, wait an empty one, no a cross: readable without its colour.
        if (light == CargoLight.Red) Cross(9f, ScopeTone.Amber);
        else pen.Diamond(Dx, Dy, 10f, light == CargoLight.Green ? ScopeTone.Hi : ScopeTone.Amber, 1f, GlassType.Line, fill: light == CargoLight.Green);

        if (d.HasZone)
        {
            float end = Big(d.DistanceM, units, near ? ScopeTone.Hi : ScopeTone.Ink), window = CargoManifestRules.WindowSeconds(d);
            bool cleared = CargoManifestRules.LoadCheck(d) == CargoCheck.Pass && CargoManifestRules.SafetyCheck(d) == CargoCheck.Pass;
            if (cleared && float.IsPositiveInfinity(window)) pen.Fit(MfdStrings.Scope.NotClosing, Right, ValueY + 3f, Right - end - 8f, GlassType.Label, ScopeTone.Amber, GlassAlign.Right);
            else if (cleared && window > 0f) pen.Text(OpsScopeWords.Clock(window), Right, ValueY, GlassType.Body, ScopeTone.Hi, GlassAlign.Right);
        }
        else pen.Fit(d.Name, X, ValueY, Right - X, GlassType.Body);

        int n = AvNumFormat.Write(reading, 0, d.Ammo, 0);
        n = AvNumFormat.Write(reading, AvNumFormat.Append(reading, n, "/"), d.Max, 0);
        PairRight(CargoManifestRules.KindWord(d.Kind), n, RowY, ScopeTone.Ink);
        if (d.HasZone && d.HasReach) Pair(MfdStrings.Scope.Reach, AvUnitTable.DistanceReading(reading, 0, d.ReachM, units), RowY, near ? ScopeTone.Hi : ScopeTone.Ink);
        pen.Fit(CargoManifestRules.Hint(d), X, LastY, Right - X, GlassType.Label);
    }

    private void Objective(in ObjectiveScope d, AvUnits units, float now)
    {
        bool finished = now < doneUntil;
        Open(MfdStrings.Scope.Obj, finished ? done : d.Title, finished ? ScopeTone.White : ScopeTone.Hi, Math.Min(d.Current + 1, d.PhaseCount), d.PhaseCount);
        if (d.HasMarker)
        {
            float away = ObjectiveMath.Distance(d.OwnX, d.OwnZ, d.X, d.Z);
            bool inside = away <= d.Radius;
            if (inside) pen.Ring(Dx, Dy, R - 5f, ScopeTone.Hi, 0.7f);
            Pointer(ObjectiveMath.Relative(ObjectiveMath.Bearing(d.X - d.OwnX, d.Z - d.OwnZ), d.OwnHeading), ScopeTone.Hi);
            // To its edge from outside, to its middle from inside.
            Big(inside ? away : away - d.Radius, units, ScopeTone.Hi);
        }
        else Aircraft();
        if (d.Total > 0f && d.Left > 0f)
        {
            float w = pen.Text(OpsScopeWords.Clock(d.Left), Right, ValueY + 2f, GlassType.Body, ObjectiveMath.DeadlineLow(d.Left) ? ScopeTone.Amber : ScopeTone.Hi, GlassAlign.Right);
            pen.Text(MfdStrings.Scope.Due, Right - w - 8f, ValueY + 3f, GlassType.Label, ScopeTone.Dim, GlassAlign.Right);
        }

        if (d.Radius > 0f) PairRight(MfdStrings.Scope.Zone, AvUnitTable.DistanceReading(reading, 0, d.Radius, units), RowY, ScopeTone.Ink);
        int ring = TaskRules.NearestRing(d);
        if (ring >= 0)
        {
            SamExposure e = ObjectiveMath.Expose(d.Rings[ring], d.OwnX, d.OwnZ, d.OwnAgl);
            GlassPen.Polar(ObjectiveMath.Relative(e.BearingDeg, d.OwnHeading), R, out float ux, out float uy);
            pen.Diamond(Dx + ux, Dy + uy, 5f, e.Inside ? ScopeTone.Amber : ScopeTone.Ink, 1f, GlassType.Line, e.Inside);
            int n = AvUnitTable.DistanceReading(reading, AvNumFormat.Append(reading, AvNumFormat.Append(reading, 0, ObjectiveMath.Kind(d.Rings[ring].Kind)), " "), e.DistanceM, units);
            // Its frame says that the pilot is inside, also without the colour.
            if (e.Inside) pen.Chip(reading.AsSpan(0, n), X, RowY, ScopeTone.Amber, false);
            else pen.Text(reading.AsSpan(0, n), X, RowY, GlassType.Label);
        }

        string blocker = TaskRules.Blocker(d);
        if (blocker != null)
        {
            pen.Fit(blocker, X, LastY, Right - X, GlassType.Label, ScopeTone.Amber);
            return;
        }
        float share = ObjectiveMath.Progress(d);
        pen.Text(ScopeStr.Pct((int)Math.Round(share * 100f)), Right, LastY, GlassType.Label, ScopeTone.Hi, GlassAlign.Right);
        pen.Progress(X, LastY - 2f, Right - X - pen.Width(5, GlassType.Label), share, ScopeTone.Hi, 4f);
    }

    // ---- shared marks ----

    private void Aircraft()
    {
        for (int i = 0; i < 4; i++)
        {
            GlassPen.Polar(i * 90f, 1f, out float ux, out float uy);
            pen.Line(Dx + ux * 3f, Dy + uy * 3f, Dx + ux * 8f, Dy + uy * 8f, ScopeTone.Ink, 1f, GlassType.Thin);
        }
    }

    private void Pointer(float bearing, ScopeTone tone, float tail = 14f)
    {
        GlassPen.Polar(bearing, 1f, out float ux, out float uy);
        if (tail > 0f) pen.Line(Dx - ux * tail, Dy - uy * tail, Dx + ux * (R - 16f), Dy + uy * (R - 16f), tone, 1f, GlassType.Bold);
        pen.Arrow(Dx + ux * (R - 11f), Dy + uy * (R - 11f), bearing, 11f, tone, 1f, 0f, fill: true);
    }

    private void Cross(float r, ScopeTone tone)
    {
        pen.Line(Dx - r, Dy - r, Dx + r, Dy + r, tone, 1f, GlassType.Bold);
        pen.Line(Dx - r, Dy + r, Dx + r, Dy - r, tone, 1f, GlassType.Bold);
    }

    // ---- numbers ----

    private float Big(float metres, AvUnits units, ScopeTone tone) =>
        X + pen.Text(reading.AsSpan(0, AvUnitTable.DistanceReading(reading, 0, metres, units)), X, ValueY, GlassType.Value, tone);

    /// <summary>A dim name and its value, which waits in the reading buffer.</summary>
    private void Pair(string name, int length, float y, ScopeTone tone)
    {
        float at = X + pen.Text(name, X, y, GlassType.Label, ScopeTone.Dim) + pen.Width(1, GlassType.Label);
        pen.Text(reading.AsSpan(0, length), at, y, GlassType.Label, tone);
    }

    /// <summary>The same against the right edge. Returns the room it leaves on its left.</summary>
    private float PairRight(string name, int length, float y, ScopeTone tone)
    {
        float at = Right - pen.Text(reading.AsSpan(0, length), Right, y, GlassType.Label, tone, GlassAlign.Right) - pen.Width(1, GlassType.Label);
        at -= pen.Text(name, at, y, GlassType.Label, ScopeTone.Dim, GlassAlign.Right);
        return at - 10f - X;
    }

    public void Hide()
    {
        LeftColumn.Set(LeftBlock.Route, 0f);
        if (pen != null && pen.Alive) pen.Show(0f);
    }
}
