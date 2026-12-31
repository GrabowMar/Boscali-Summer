using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Cockpit.Domain;
using NuclearOption.PhysicalHUD;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Presentation;

/// <summary>Two ticks on the game's fuel arc: the fuel the way home takes, and the reserve above it. The game shows how much there is, not how much is needed.</summary>
internal sealed class FuelMarks
{
    // The game turns its fuel pointer from 14 degrees down (empty) to 14 degrees up (full) round this pivot.
    private const float HalfSweepDeg = 14f, R = 420f;

    private PhysicalFuelGauge gauge;
    private Canvas canvas;
    private GlassPen pen;
    private float nextFind;

    public void Frame(bool want, in FuelState fuel, float now)
    {
        bool show = want && fuel.Valid && fuel.HasNeed && PlayerSettings.gauges && Ready(now);
        if (pen != null && pen.Alive) pen.Show(show ? 1f : 0f);
        if (!show) return;
        pen.Begin();
        // The canvas must not turn with the pointer.
        canvas.transform.rotation = gauge.transform.rotation;
        Tick(fuel.Need + FuelEndurance.JokerMargin, 10f, fuel.Joker || fuel.Bingo);
        Tick(fuel.Need, 16f, fuel.Bingo);
        pen.End();
    }

    private void Tick(float fraction, float length, bool reached)
    {
        GlassPen.Polar(270f + (Mathf.Clamp01(fraction) * 2f - 1f) * HalfSweepDeg, 1f, out float x, out float y);
        pen.Line(x * (R - 4f), y * (R - 4f), x * (R + length), y * (R + length), reached ? ScopeTone.Amber : ScopeTone.Hi, reached ? 1f : 0.8f, reached ? GlassType.Bold : GlassType.Line);
    }

    private bool Ready(float now)
    {
        if (pen != null && pen.Alive && gauge != null) return gauge.isActiveAndEnabled;
        PhysicalHUDRoot glass = SceneSingleton<PhysicalHUDRoot>.i;
        PhysicalHUDAppManager manager = SceneSingleton<PhysicalHUDAppManager>.i;
        if (glass == null || manager == null || manager.apps == null || now < nextFind) return false;
        nextFind = now + 1f;
        foreach (PhysicalHUDApp app in manager.apps) if (app is PhysicalFuelGauge found) gauge = found;
        if (gauge == null || gauge.fuelReadingPivot == null) return false;
        if (canvas != null) Object.Destroy(canvas.gameObject);
        canvas = HudGlass.Create(glass, gauge.transform, "BoscaliFuel", Vector2.zero);
        canvas.transform.position = gauge.fuelReadingPivot.position;
        return GlassPen.Ready(ref pen, (RectTransform)canvas.transform, "Marks");
    }

    public void Hide()
    {
        if (pen != null && pen.Alive) pen.Show(0f);
    }

    public void Destroy()
    {
        if (canvas != null) Object.Destroy(canvas.gameObject);
        canvas = null;
        gauge = null;
        nextFind = 0f;
    }
}
