using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Cockpit.Domain;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Presentation;

/// <summary>
/// The top centre: the state of the match, or a strike that comes down close, above; the job in hand below. The dial on the right of the
/// compass shows where to steer for it.
/// </summary>
internal sealed class TaskLine
{
    private readonly TaskText news = new TaskText(), job = new TaskText();
    private readonly SteerDial dial = new SteerDial();
    private GlassPen pen;

    public void Frame(bool want, BoardDeclutter level, AvUnits units)
    {
        bool above = false, below = false, calm = level == BoardDeclutter.Minimal, quiet = false, steer = false;
        if (want)
        {
            above = ScopeBus.TryRead(out StrikeScope strike) && TaskRules.Danger(strike, news) ||
                level == BoardDeclutter.Full && MissionState.TryReadDashboard(out MissionDashboardStatus mode) && TaskRules.Mode(mode, news);
            if (ScopeBus.TryRead(out ApproachScope approach)) { TaskRules.Approach(approach, units, job); below = true; steer = !calm && dial.Approach(approach, units); }
            else if (ScopeBus.TryRead(out DockScope dock)) { TaskRules.Dock(dock, units, job); below = true; steer = !calm && dial.Dock(dock, units); }
            else if (ScopeBus.TryRead(out CargoScope cargo) && TaskRules.Cargo(cargo, units, job)) { below = true; steer = !calm && dial.Cargo(cargo, units); }
            else if (!calm && ScopeBus.TryRead(out ObjectiveScope objective) && TaskRules.Objective(objective, units, job)) { below = quiet = true; steer = dial.Objective(objective, units); }
        }
        if (!steer) dial.Hide();
        bool show = (above || below) && GlassPen.Ready(ref pen, HudLayer.Data, "Task");
        if (pen != null && pen.Alive) pen.Show(show ? 1f : 0f);
        if (!show) return;

        pen.Begin();
        if (above) Row(news, HudGlass.Zone(HudZone.News), GlassType.Label, GlassType.Label);
        // A contract is there for the whole flight, so it stays quiet; a landing or a drop is what the pilot does now.
        if (below) Row(job, HudGlass.Zone(HudZone.Task), quiet ? GlassType.Body : GlassType.Value, quiet ? GlassType.Label : GlassType.Body);
        pen.End();
    }

    private void Row(TaskText t, in ZoneRect zone, float big, float small)
    {
        const float pad = 12f;
        float room = zone.W - 2f * pad, y = zone.MidY;
        t.Fit((int)(room / pen.Width(1, big)), (int)((room - pen.Width(t.Head.Length, big)) / pen.Width(1, small)) - 2);
        float head = pen.Width(t.Head.Length, big), detail = t.Detail.IsEmpty ? 0f : pen.Width(t.Detail.Length + 2, small);
        float w = head + detail + 2f * pad, x = zone.MidX - w * 0.5f, h = big * pen.K * 1.3f;
        pen.Fill(x, y - h * 0.5f, w, h, ScopeTone.Plate);
        pen.Text(t.Head, x + pad, y, big, t.Tone);
        pen.Text(t.Detail, x + w - pad, y, small, ScopeTone.Ink, GlassAlign.Right);
    }

    public void Hide()
    {
        dial.Hide();
        if (pen != null && pen.Alive) pen.Show(0f);
    }
}
