using System;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Cockpit.Domain;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Presentation;

/// <summary>
/// The twin of the threat dial, right of the compass: where to steer for the job in hand. The middle is the aircraft, nose up, and the bright
/// mark is always where to fly. The rim fills up as the job gets done; two readings stand below.
/// </summary>
internal sealed class SteerDial
{
    private const float R = HudZones.DialR, Reach = R - 10f;

    private readonly char[] reading = new char[32];
    private GlassPen pen;
    private ZoneRect zone;
    private float x, y;
    private int rows;

    private bool Open()
    {
        bool up = GlassPen.Ready(ref pen, HudLayer.Data, "Steer");
        if (!up) return false;
        pen.Show(1f);
        pen.Begin();
        zone = HudGlass.Zone(HudZone.Steer);
        x = zone.MidX;
        y = zone.Y + R;
        rows = 0;
        pen.Fill(x - R - 8f, y - R - 2f, 2f * R + 16f, 2f * R + 4f, ScopeTone.Plate, 0.55f);
        pen.Ring(x, y, R, ScopeTone.Dim, 1f, GlassType.Thin);
        pen.Line(x, y - R - 5f, x, y - R + 9f);
        return true;
    }

    private bool Close()
    {
        pen.End();
        return true;
    }

    // ---- the four jobs ----

    public bool Approach(in ApproachScope d, AvUnits units)
    {
        if (d.Stage > ApproachStage.Glide && !d.Pad || !d.Pad && !d.HasIls) return false;
        if (!Open()) return false;
        Filled(ApproachMath.StageProgress(ApproachStage.Intercept, d.Pad, d.DistanceM, 0f, 0f, 0f, 0f));
        Aircraft();
        if (d.Pad)
        {
            // The pad from above, nose up: near the pad the dial covers fifty metres.
            float scale = Reach / Mathf.Max(50f, d.DistanceM);
            pen.Box(x + d.PadX * scale - 8f, y - d.PadY * scale - 8f, 16f, 16f, ScopeTone.Hi, 1f, GlassType.Line);
        }
        else
        {
            for (int dot = -2; dot <= 2; dot++)
            {
                if (dot == 0) continue;
                pen.Fill(x + dot * Reach / 2.6f - 1.5f, y - 1.5f, 3f, 3f, ScopeTone.Dim);
                pen.Fill(x - 1.5f, y + dot * Reach / 2.6f - 1.5f, 3f, 3f, ScopeTone.Dim);
            }
            bool offSide = ApproachMath.LocCaution(d.LocDeg), offSlope = ApproachMath.GsCaution(d.GsDeg);
            float dx = -ApproachMath.LocDots(d.LocDeg) / 2.6f * Reach, dy = ApproachMath.GsDots(d.GsDeg) / 2.6f * Reach;
            float tall = Mathf.Sqrt(Mathf.Max(0f, Reach * Reach - dx * dx)), wide = Mathf.Sqrt(Mathf.Max(0f, Reach * Reach - dy * dy));
            pen.Line(x + dx, y - tall, x + dx, y + tall, offSide ? ScopeTone.Amber : ScopeTone.Dim, 1f, GlassType.Thin);
            pen.Line(x - wide, y + dy, x + wide, y + dy, offSlope ? ScopeTone.Amber : ScopeTone.Dim, 1f, GlassType.Thin);
            pen.Diamond(x + dx, y + dy, 9f, offSide || offSlope ? ScopeTone.Amber : ScopeTone.Hi, 1f, GlassType.Bold);
        }
        Row(MfdStrings.Glass.Sink, AvUnitTable.ClimbRateReading(reading, 0, d.SinkMps, units), d.SinkMps > ApproachMath.SinkCautionMps ? ScopeTone.Amber : ScopeTone.Ink);
        if (d.HasTarget) Row(MfdStrings.Glass.Speed, AvUnitTable.SpeedReading(reading, 0, d.TargetMps, units), ScopeTone.Ink);
        else if (d.HasWind) Row(MfdStrings.Glass.Crosswind, AvUnitTable.SpeedReading(reading, 0, Mathf.Abs(d.CrosswindMps), units), ScopeTone.Ink);
        return Close();
    }

    public bool Dock(in DockScope d, AvUnits units)
    {
        if (!Open()) return false;
        bool fuelling = d.Phase >= DockPhase.Transfer, wrong = !fuelling && DockMath.OffCentre(d), fast = DockMath.TooFast(d);
        if (fuelling) Filled(d.Fuel, d.FuelTarget);
        Aircraft();
        ScopeTone tone = wrong ? ScopeTone.Amber : ScopeTone.Hi;
        if (d.RangeM > DockMath.RibbonM && !fuelling) Pointer(d.TankerBearingDeg, tone);
        else
        {
            // The funnel behind the tanker, seen along the approach.
            float cone = DockMath.ConeM(d), scale = Reach / Mathf.Max(30f, cone * 1.25f);
            float dx = -d.RelX * scale, dy = d.RelY * scale, off = Mathf.Sqrt(dx * dx + dy * dy);
            if (off > Reach) { dx *= Reach / off; dy *= Reach / off; }
            pen.Ring(x + dx, y + dy, cone * scale * (off > Reach ? 0.3f : 1f), tone);
            pen.Diamond(x + dx, y + dy, 4f, tone, 1f, GlassType.Line, fill: true);
        }
        int n = AvNumFormat.Write(reading, 0, DockMath.Closure(d.ClosureMps, units), 0);
        if (d.MaxClosingMps > 0f) n = AvNumFormat.Write(reading, AvNumFormat.Append(reading, n, " / "), DockMath.Closure(d.MaxClosingMps, units), 0);
        Row(MfdStrings.Glass.Closing, AvNumFormat.Append(reading, AvNumFormat.Append(reading, n, " "), DockMath.ClosureUnit(units)), fast ? ScopeTone.Amber : ScopeTone.Ink);
        if (fuelling) Row(MfdStrings.Hud.Fuel, AvNumFormat.Append(reading, 0, ScopeStr.Pct((int)Math.Round(d.Fuel * 100f))), ScopeTone.Hi);
        else
        {
            n = AvNumFormat.Append(reading, 0, d.RelX < 0f ? MfdStrings.Scope.OffsetLeft : MfdStrings.Scope.OffsetRight);
            n = AvUnitTable.AltitudeReading(reading, AvNumFormat.Append(reading, n, " "), Math.Abs(d.RelX), units);
            n = AvNumFormat.Append(reading, n, d.RelY < 0f ? MfdStrings.Scope.OffsetDownSuffix : MfdStrings.Scope.OffsetUpSuffix);
            Row(MfdStrings.Glass.Off, AvUnitTable.AltitudeReading(reading, AvNumFormat.Append(reading, n, " "), Math.Abs(d.RelY), units), tone == ScopeTone.Hi ? ScopeTone.Ink : tone);
        }
        return Close();
    }

    public bool Cargo(in CargoScope d, AvUnits units)
    {
        if (!Open()) return false;
        CargoLight light = CargoManifestRules.Light(d);
        bool near = CargoManifestRules.InRange(d);
        // The rim closes on the way to the zone and is whole inside the drop window.
        if (d.HasZone && d.HasReach) Filled(near ? 1f : d.ReachM / Mathf.Max(1f, d.DistanceM));
        if (d.HasZone) Pointer(d.BearingDeg, Mathf.Abs(d.BearingDeg) > 90f ? ScopeTone.Amber : ScopeTone.Hi);
        // Go is a full disc, wait an empty one, no a cross: readable without its colour.
        if (light == CargoLight.Green) pen.Diamond(x, y, 16f, ScopeTone.Hi, 1f, GlassType.Line, fill: true);
        else if (light == CargoLight.Amber) pen.Diamond(x, y, 16f, ScopeTone.Amber, 1f, GlassType.Bold);
        else Cross(x, y, 13f, ScopeTone.Amber);
        Row(CargoManifestRules.KindWord(d.Kind), Count(d.Ammo, d.Max), ScopeTone.Ink);
        if (d.HasZone && d.HasReach) Row(MfdStrings.Scope.Reach, AvUnitTable.DistanceReading(reading, 0, d.ReachM, units), near ? ScopeTone.Hi : ScopeTone.Ink);
        return Close();
    }

    public bool Objective(in ObjectiveScope d, AvUnits units)
    {
        if (!d.HasMarker || !Open()) return false;
        bool inside = ObjectiveMath.Distance(d.OwnX, d.OwnZ, d.X, d.Z) <= d.Radius;
        bool working = ObjectiveMath.Line(d) == ObjectiveLine.Progress;
        if (working) Filled(ObjectiveMath.Progress(d));
        if (inside) pen.Ring(x, y, R - 12f, ScopeTone.Hi);
        Pointer(ObjectiveMath.Relative(ObjectiveMath.Bearing(d.X - d.OwnX, d.Z - d.OwnZ), d.OwnHeading), ScopeTone.Hi);
        if (working) pen.Text(ScopeStr.Pct((int)Math.Round(ObjectiveMath.Progress(d) * 100f)), x, y, GlassType.Body, ScopeTone.Hi, GlassAlign.Center);
        else Aircraft();

        int ring = TaskRules.NearestRing(d);
        if (ring >= 0)
        {
            SamExposure e = ObjectiveMath.Expose(d.Rings[ring], d.OwnX, d.OwnZ, d.OwnAgl);
            ScopeTone tone = e.Inside ? ScopeTone.Amber : ScopeTone.Ink;
            GlassPen.Polar(ObjectiveMath.Relative(e.BearingDeg, d.OwnHeading), R - 26f, out float ux, out float uy);
            pen.Diamond(x + ux, y + uy, 7f, tone, 1f, GlassType.Line, e.Inside);
            Row(ObjectiveMath.Kind(d.Rings[ring].Kind), AvUnitTable.DistanceReading(reading, 0, e.DistanceM, units), tone);
        }
        if (d.Radius > 0f) Row(MfdStrings.Scope.Zone, AvUnitTable.DistanceReading(reading, 0, d.Radius, units), ScopeTone.Ink);
        return Close();
    }

    // ---- shared marks ----

    private void Aircraft()
    {
        for (int i = 0; i < 4; i++)
        {
            GlassPen.Polar(i * 90f, 1f, out float ux, out float uy);
            pen.Line(x + ux * 4f, y + uy * 4f, x + ux * 13f, y + uy * 13f);
        }
    }

    private void Pointer(float bearing, ScopeTone tone)
    {
        GlassPen.Polar(bearing, 1f, out float ux, out float uy);
        pen.Line(x + ux * 24f, y + uy * 24f, x + ux * (R - 22f), y + uy * (R - 22f), tone, 0.6f);
        pen.Arrow(x + ux * (R - 14f), y + uy * (R - 14f), bearing, 13f, tone, 1f, GlassType.Line, fill: true);
    }

    private void Filled(float share, float target = float.NaN)
    {
        share = Mathf.Clamp01(share);
        if (share > 0.004f) pen.Arc(x, y, R, 0f, 360f * share, ScopeTone.Ink, 1f, 5f);
        if (!(target > 0f && target < 1f)) return;
        GlassPen.Polar(360f * target, 1f, out float ux, out float uy);
        pen.Line(x + ux * (R - 8f), y + uy * (R - 8f), x + ux * (R + 8f), y + uy * (R + 8f), ScopeTone.Hi);
    }

    private void Cross(float cx, float cy, float r, ScopeTone tone)
    {
        pen.Line(cx - r, cy - r, cx + r, cy + r, tone, 1f, GlassType.Bold);
        pen.Line(cx - r, cy + r, cx + r, cy - r, tone, 1f, GlassType.Bold);
    }

    private int Count(int ammo, int max)
    {
        int n = AvNumFormat.Write(reading, 0, ammo, 0);
        return max > 1 ? AvNumFormat.Write(reading, AvNumFormat.Append(reading, n, "/"), max, 0) : n;
    }

    // A dim name on the left, its value on the right.
    private void Row(string name, int length, ScopeTone tone)
    {
        float at = zone.Y + 2f * R + 6f + (rows++ + 0.5f) * HudZones.KeyRow * pen.K;
        pen.Fill(zone.X, at - HudZones.KeyRow * pen.K * 0.5f, zone.W, HudZones.KeyRow * pen.K, ScopeTone.Plate, 0.55f);
        pen.Text(name, zone.X + 6f, at, GlassType.Label, ScopeTone.Dim);
        pen.Text(reading.AsSpan(0, length), zone.Right - 6f, at, GlassType.Label, tone, GlassAlign.Right);
    }

    public void Hide()
    {
        if (pen != null && pen.Alive) pen.Show(0f);
    }
}
