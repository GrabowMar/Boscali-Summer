using System;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Cockpit.Domain;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Presentation;

/// <summary>
/// The job in hand on the left, drawn as a small map: the aircraft in the middle, nose up, the place of the job and the reach of the air
/// defences to scale. Beside it the distance, the time left and the steps. Words come only with news and with trouble.
/// </summary>
internal sealed class RouteCard
{
    private const float HeadY = 18f, DoneSeconds = 1.5f, NewsS = 6f;
    // The large dial is the radar warning's twin; a narrow screen has room for the small one only.
    private float Dx, Dy, R, X, Right, ValueY, RowY, LastY, height;
    private bool wide;
    private float Reach => R - 6f;

    private void Measure(in HudPlan plan)
    {
        wide = plan.RouteW > HudZones.RouteW;
        Right = plan.RouteW - 14f;
        (Dx, Dy, R, X, ValueY, RowY, LastY, height) = wide
            ? (HudZones.AxisX, HudZones.DialY, HudZones.DialR, HudZones.FigureX, 92f, 142f, 194f, HudZones.ThreatH)
            : (54f, 87f, 38f, 108f, 60f, 91f, 118f, HudZones.RouteH);
    }

    private readonly TaskText text = new TaskText();
    private readonly char[] reading = new char[32];
    private GlassPen pen;
    private float top, k, doneUntil, newsUntil, clock, rangeKm = 1.2f;
    private int job;
    private int contract, phase;
    private bool caution;
    private string done;

    public void Frame(bool want, AvUnits units, float now)
    {
        bool contracted = ScopeBus.TryRead(out ObjectiveScope objective) && objective.Id != 0;
        if (contracted) Follow(objective, now);
        else contract = 0;

        bool up = want && GlassPen.Ready(ref pen, HudLayer.Data, "Route");
        if (up)
        {
            HudPlan plan = HudGlass.Plan;
            top = LeftColumn.Top(LeftBlock.Route);
            k = plan.LeftK;
            Measure(plan);
            clock = now;
            pen.Place(plan.Left, top, k);
            if (ScopeBus.TryRead(out ApproachScope approach)) Approach(approach, units);
            else if (ScopeBus.TryRead(out DockScope dock)) Dock(dock, units);
            else if (ScopeBus.TryRead(out CargoScope cargo) && CargoManifestRules.Present(cargo)) Cargo(cargo, units);
            else if (contracted) Objective(objective, units, now);
            else up = false;
            if (up)
            {
                pen.Quiet = 1f;
                pen.Rail(0f, 0f, height, caution ? ScopeTone.Amber : ScopeTone.Ink);
                pen.End();
            }
        }
        if (pen != null && pen.Alive) pen.Show(up ? LeftColumn.BootAlpha : 0f);
        LeftColumn.Set(LeftBlock.Route, up ? top + height * k : 0f);
    }

    private int Sam(BoscaliSummer.Core.Ai.Strategic.AirDefenceKind kind, float metres, AvUnits units) =>
        AvUnitTable.DistanceReading(reading, AvNumFormat.Append(reading, AvNumFormat.Append(reading, 0, ObjectiveMath.Kind(kind)), " "), metres, units);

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
            newsUntil = now + NewsS;
        }
        phase = d.Current;
    }

    // The icon says what kind of job it is; its words stay for some seconds, a caution as long as it lasts.
    private void Open(int id, AvIcon icon, ReadOnlySpan<char> words, ScopeTone tone, bool news = false)
    {
        if (id != job)
        {
            job = id;
            newsUntil = clock + NewsS;
        }
        pen.Begin();
        pen.Quiet = HudFocus.Quiet;
        caution = tone == ScopeTone.Amber;
        if (caution) pen.Quiet = 1f;
        pen.Icon(icon, HudZones.SignX, HeadY, 22f, caution ? ScopeTone.Amber : ScopeTone.Ink);
        if (caution || news || News) pen.Fit(words, HudZones.TextX, HeadY, Right - HudZones.TextX, GlassType.Body, tone);
        pen.Quiet = HudFocus.Quiet;
        HudGlyphs.Dial(pen, Dx, Dy, R);
    }

    private bool News => clock < newsUntil;

    // Distance, time and progress stand together beside the dial; only words may run on to the right.
    private float Figures => Mathf.Min(Right - X, 192f);

    // ---- the four jobs ----

    private void Approach(in ApproachScope d, AvUnits units)
    {
        TaskRules.Approach(d, units, text);
        Open(-1, AvIcon.Runway, text.Words, text.Tone);
        if (d.Pad)
        {
            // The pad from above, nose up: near the pad the dial covers fifty metres.
            float scale = Reach / Mathf.Max(50f, d.DistanceM);
            Aircraft();
            pen.Box(Dx + d.PadX * scale - 6f, Dy - d.PadY * scale - 6f, 12f, 12f, ScopeTone.Hi, 1f, GlassType.Line);
        }
        else
        {
            float dot = Reach / 2.6f;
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
        if (rolling) pen.Icon(AvIcon.Runway, end + 18f, ValueY, 22f, ScopeTone.Dim);
        pen.Fit(!string.IsNullOrEmpty(d.Runway) ? d.Runway : !string.IsNullOrEmpty(d.Field) ? d.Field : d.Pad ? MfdStrings.Scope.Pad : MfdStrings.Scope.Runway, X, RowY, Right - X - 110f, GlassType.Label);
        // The game shows the climb already; here it only stands while it is too fast to land and nothing else is wrong.
        if (text.Tone != ScopeTone.Amber && d.SinkMps > ApproachMath.SinkCautionMps)
        {
            float w = pen.Text(reading.AsSpan(0, AvUnitTable.ClimbRateReading(reading, 0, -d.SinkMps, units)), Right, RowY, GlassType.Label, ScopeTone.Amber, HudAlign.Right);
            pen.Arrow(Right - w - 14f, RowY, 180f, 8f, ScopeTone.Amber, 1f, 0f, fill: true);
        }
        HudGlyphs.Steps(pen, X, LastY, Figures, 4, (int)d.Stage, d.Stage == ApproachStage.Intercept ? ApproachMath.StageProgress(ApproachStage.Intercept, d.Pad, d.DistanceM, 0f, 0f, 0f, 0f) : 0.5f, text.Tone);
    }

    private void Dock(in DockScope d, AvUnits units)
    {
        TaskRules.Dock(d, text);
        Open(-2, AvIcon.Fuel, text.Words, text.Tone);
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

        float end = fuelling ? X + pen.Text(ScopeStr.Pct((int)Math.Round(d.Fuel * 100f)), X, ValueY, wide ? GlassType.Hero : GlassType.Value, ScopeTone.Hi) : Big(d.RangeM, units, ScopeTone.Hi);
        string name = !string.IsNullOrEmpty(d.JobName) ? d.JobName : !string.IsNullOrEmpty(d.Tanker) ? d.Tanker : MfdStrings.Scope.Skywell;
        if (News) pen.Fit(name, Right, ValueY + 3f, Right - end - 10f, GlassType.Label, ScopeTone.Ink, HudAlign.Right);

        double closing = units == AvUnits.Imperial ? d.ClosureMps * 1.94384 : d.ClosureMps;
        int n = AvNumFormat.Write(reading, 0, closing, Math.Abs(closing) < 10.0 ? 1 : 0);
        ScopeTone pace = DockMath.TooFast(d) ? ScopeTone.Amber : ScopeTone.Ink;
        pen.Arrow(X + 7f, RowY, closing < 0.0 ? 270f : 90f, 8f, pace, 1f, 0f, fill: true);
        pen.Text(reading.AsSpan(0, AvNumFormat.Append(reading, n, DockMath.ClosureUnit(units))), X + 22f, RowY, GlassType.Label, pace);
        if (fuelling)
        {
            pen.Progress(X, LastY - 2f, Right - X, d.Fuel, ScopeTone.Hi, 4f);
            if (d.FuelTarget > 0f && d.FuelTarget < 1f) pen.Line(X + (Right - X) * d.FuelTarget, LastY - 7f, X + (Right - X) * d.FuelTarget, LastY + 7f, ScopeTone.Hi);
            return;
        }
        HudGlyphs.Steps(pen, X, LastY, Figures, 5, (int)d.Phase, 0f, text.Tone);
        // The ring in the dial shows the way; the figures come once it is wrong.
        if (!wrong) return;
        n = AvUnitTable.AltitudeReading(reading, AvNumFormat.Append(reading, 0, d.RelX < 0f ? MfdStrings.Scope.OffsetLeft : MfdStrings.Scope.OffsetRight), Math.Abs(d.RelX), units);
        n = AvNumFormat.Append(reading, n, d.RelY < 0f ? MfdStrings.Scope.OffsetDownSuffix : MfdStrings.Scope.OffsetUpSuffix);
        pen.Text(reading.AsSpan(0, AvUnitTable.AltitudeReading(reading, n, Math.Abs(d.RelY), units)), Right, RowY, GlassType.Label, ScopeTone.Amber, HudAlign.Right);
    }

    private void Cargo(in CargoScope d, AvUnits units)
    {
        CargoLight light = CargoManifestRules.Light(d);
        bool near = CargoManifestRules.InRange(d);
        Open(-3, AvIcon.Parachute, CargoManifestRules.Status(d), light == CargoLight.Green ? ScopeTone.Hi : ScopeTone.Amber);
        if (d.HasZone) Pointer(d.BearingDeg, Mathf.Abs(d.BearingDeg) > 90f ? ScopeTone.Amber : ScopeTone.Hi, 0f);
        // Go is a full diamond, wait an empty one, no a cross: readable without its colour.
        if (light == CargoLight.Red) Cross(9f, ScopeTone.Amber);
        else pen.Diamond(Dx, Dy, 10f, light == CargoLight.Green ? ScopeTone.Hi : ScopeTone.Amber, 1f, GlassType.Line, fill: light == CargoLight.Green);

        if (d.HasZone)
        {
            float end = Big(d.DistanceM, units, near ? ScopeTone.Hi : ScopeTone.Ink), window = CargoManifestRules.WindowSeconds(d);
            bool cleared = CargoManifestRules.LoadCheck(d) == CargoCheck.Pass && CargoManifestRules.SafetyCheck(d) == CargoCheck.Pass;
            if (cleared && float.IsPositiveInfinity(window)) pen.Fit(MfdStrings.Scope.NotClosing, Right, ValueY + 3f, Right - end - 8f, GlassType.Label, ScopeTone.Amber, HudAlign.Right);
            else if (cleared && window > 0f) pen.Text(OpsScopeWords.Clock(window), Right, ValueY, GlassType.Body, ScopeTone.Hi, HudAlign.Right);
        }
        else pen.Fit(d.Name, X, ValueY, Right - X, GlassType.Body);

        int n = AvNumFormat.Write(reading, 0, d.Ammo, 0);
        n = AvNumFormat.Write(reading, AvNumFormat.Append(reading, n, "/"), d.Max, 0);
        // One box per load, full until it is dropped.
        if (d.Max is > 0 and <= 8) for (int i = 0; i < d.Max; i++) { float bx = Right - (d.Max - i) * 14f; if (i < d.Ammo) pen.Fill(bx, RowY - 5f, 10f, 10f); else pen.Box(bx, RowY - 5f, 10f, 10f, ScopeTone.Dim); }
        else pen.Text(reading.AsSpan(0, n), Right, RowY, GlassType.Label, ScopeTone.Ink, HudAlign.Right);
        if (d.HasZone && d.HasReach)
        {
            float w = pen.Text(reading.AsSpan(0, AvUnitTable.DistanceReading(reading, 0, d.ReachM, units)), X, RowY, GlassType.Label, near ? ScopeTone.Hi : ScopeTone.Dim);
            // Full once the load would reach the zone.
            pen.Progress(X, RowY + 14f, w, d.DistanceM > 1f ? d.ReachM / d.DistanceM : 1f, near ? ScopeTone.Hi : ScopeTone.Ink, 4f);
        }
        if (light != CargoLight.Green || News) pen.Fit(CargoManifestRules.Hint(d), X, LastY, Right - X, GlassType.Label);
    }

    private void Objective(in ObjectiveScope d, AvUnits units, float now)
    {
        bool finished = now < doneUntil;
        string blocker = TaskRules.Blocker(d);
        Open(d.Id, AvIcon.Target, finished ? done : blocker ?? d.Title, finished ? ScopeTone.White : blocker != null ? ScopeTone.Amber : ScopeTone.Hi, finished);

        int nearest = TaskRules.NearestRing(d);
        SamExposure e = nearest >= 0 ? ObjectiveMath.Expose(d.Rings[nearest], d.OwnX, d.OwnZ, d.OwnAgl) : default;
        if (e.Inside) caution = true;
        float away = d.HasMarker ? ObjectiveMath.Distance(d.OwnX, d.OwnZ, d.X, d.Z) : e.DistanceM;
        rangeKm = ObjectiveMath.Range(rangeKm, ObjectiveMath.Need(d.Radius / 1000f, away / 1000f));
        float scale = R / (rangeKm * 1000f);

        // How far each air defence reaches at this height. Broken lines are theirs, the whole one is the zone.
        for (int i = 0; d.Rings != null && i < d.RingCount && i < d.Rings.Length; i++)
        {
            float reach = d.Rings[i].EffectiveRadius(d.OwnAgl);
            On(d.Rings[i].X, d.Rings[i].Z, d, scale, out float sx, out float sy, out bool seen);
            bool under = ObjectiveMath.Distance(d.OwnX, d.OwnZ, d.Rings[i].X, d.Rings[i].Z) < reach;
            ScopeTone tone = under ? ScopeTone.Amber : ScopeTone.Ink;
            HudGlyphs.Within(pen, Dx, Dy, R - 1f, sx, sy, reach * scale, tone, under ? 1f : 0.7f, under ? GlassType.Line : GlassType.Thin, true);
            if (seen) pen.Shape(GlassShapes.Triangle, sx, sy, 6f, 6f, 0f, tone, 1f, GlassType.Thin, under);
        }
        if (d.HasMarker)
        {
            bool inside = away <= d.Radius;
            On(d.X, d.Z, d, scale, out float x, out float y, out _);
            HudGlyphs.Within(pen, Dx, Dy, R - 1f, x, y, d.Radius * scale, ScopeTone.Hi, inside ? 1f : 0.8f, inside ? GlassType.Bold : GlassType.Line, false);
            pen.Line(Dx, Dy, x, y, ScopeTone.Hi, 0.5f, GlassType.Thin);
            pen.Diamond(x, y, 6f, ScopeTone.Hi, 1f, 0f, fill: true);
            GlassPen.Polar(ObjectiveMath.Relative(ObjectiveMath.Bearing(d.X - d.OwnX, d.Z - d.OwnZ), d.OwnHeading), R, out float ux, out float uy);
            pen.Arrow(Dx + ux, Dy + uy, ObjectiveMath.Relative(ObjectiveMath.Bearing(d.X - d.OwnX, d.Z - d.OwnZ), d.OwnHeading), 10f, ScopeTone.Hi, 1f, 0f, fill: true);
            // To its edge from outside, to its middle from inside.
            Big(inside ? away : away - d.Radius, units, ScopeTone.Hi);
        }
        HudGlyphs.Jet(pen, Dx, Dy, wide ? 12f : 8f, 0f, ScopeTone.White);

        if (d.Total > 0f && d.Left > 0f)
        {
            ScopeTone tone = ObjectiveMath.DeadlineLow(d.Left) ? ScopeTone.Amber : ScopeTone.Hi;
            // Under the distance; beside the warning while that needs the place.
            bool under = wide && !e.Inside;
            string left = OpsScopeWords.Clock(d.Left);
            float w = pen.Width(left.Length, GlassType.Body), at = under ? X + 28f : X + Figures - w, y = wide ? RowY : ValueY;
            pen.Text(left, at, y, GlassType.Body, tone);
            HudGlyphs.Countdown(pen, at - 16f, y, 11f, d.Left / d.Total, tone);
        }
        // Only a pilot inside the reach needs to read whose it is and how far.
        if (e.Inside)
        {
            pen.Quiet = 1f;
            pen.Chip(reading.AsSpan(0, Sam(d.Rings[nearest].Kind, e.DistanceM, units)), X, RowY, ScopeTone.Amber, false, HudAlign.Left, GlassType.Body, 28f);
            pen.Quiet = HudFocus.Quiet;
        }
        HudGlyphs.Steps(pen, X, LastY, Figures, d.PhaseCount, d.Current, ObjectiveMath.Progress(d), ScopeTone.Hi);
    }

    // A place on the ground, seen from above with the nose up.
    private void On(float px, float pz, in ObjectiveScope d, float scale, out float x, out float y, out bool seen)
    {
        float r = ObjectiveMath.Distance(d.OwnX, d.OwnZ, px, pz) * scale;
        seen = r < R - 6f;
        GlassPen.Polar(ObjectiveMath.Relative(ObjectiveMath.Bearing(px - d.OwnX, pz - d.OwnZ), d.OwnHeading), r, out x, out y);
        x += Dx;
        y += Dy;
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
        X + pen.Text(reading.AsSpan(0, AvUnitTable.DistanceReading(reading, 0, metres, units)), X, ValueY, wide ? GlassType.Hero : GlassType.Value, tone);

    public void Hide()
    {
        LeftColumn.Set(LeftBlock.Route, 0f);
        if (pen != null && pen.Alive) pen.Show(0f);
    }
}
