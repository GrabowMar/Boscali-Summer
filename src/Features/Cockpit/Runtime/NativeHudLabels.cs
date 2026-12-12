using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Ui;
using TMPro;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Runtime;

/// <summary>Leave the game's values, colour cues and projection intact. Borrow the visor text material for the flight HUD.</summary>
internal sealed class NativeHudLabels
{
    private struct Label
    {
        public TextMeshProUGUI Text;
        public Material Original, Styled;
        public TextNoOverlap Objective;
        public Vector3 Native, Fitted;
        public bool Moved, Primary;
    }

    private readonly List<Label> labels = new List<Label>(24);
    private readonly NativeFlightMarks marks = new NativeFlightMarks();
    private HUDAppManager apps;
    private bool inCockpit;
    private HeadMountedDisplay helmet;
    private ObjectiveOverlayManager objectives;
    private Canvas flightCanvas;
    private int objectiveCount, flightCount;
    private float nextMaterialCheck;

    public void Tick(bool show, bool cockpit)
    {
        try
        {
            CombatHUD hud = SceneSingleton<CombatHUD>.i;
            if (!show || hud == null || hud.aircraft == null || hud.aircraft.disabled)
            {
                Release();
                return;
            }

            // External view supplies its own flight numbers but shares the same world captions.
            HUDAppManager manager = SceneSingleton<HUDAppManager>.i;
            HeadMountedDisplay hmd = cockpit ? SceneSingleton<HeadMountedDisplay>.i : null;
            FlightHud flight = SceneSingleton<FlightHud>.i;
            Canvas canvas = flight != null ? flight.canvas : null;
            ObjectiveOverlayManager overlay = hud.objectiveOverlay;
            List<ObjectiveOverlay> list = overlay != null ? overlay.overlays : null;
            int count = list != null ? list.Count : 0;
            marks.Tick(flight, manager, cockpit);
            if (inCockpit == cockpit && ReferenceEquals(manager, apps) && ReferenceEquals(hmd, helmet) &&
                ReferenceEquals(overlay, objectives) && objectiveCount == count && ReferenceEquals(canvas, flightCanvas) &&
                RefreshMaterials()) return;

            ReleaseLabels();
            inCockpit = cockpit;
            apps = manager;
            helmet = hmd;
            objectives = overlay;
            flightCanvas = canvas;
            objectiveCount = count;
            if (manager != null && manager.apps != null)
                foreach (HUDApp app in manager.apps)
                    if (cockpit || app is NozzleGauge) AddFlight(app);
            if (hmd != null)
            {
                AddFlight(hmd.speed);
                AddFlight(hmd.altitude);
                AddFlight(hmd.bearing);
            }
            flightCount = labels.Count;
            for (int i = 0; i < count; i++)
            {
                TextNoOverlap caption = list[i] != null ? list[i].TextNoOverlap : null;
                if (caption != null) Add(caption.Text, caption);
            }
            AirbaseOverlay airbase = canvas != null ? canvas.GetComponentInChildren<AirbaseOverlay>(true) : null;
            if (airbase != null) Add(airbase.airbaseLabel);
        }
        catch (Exception e) { Release(); PatchGuard.Report("Hud.Labels", e); }
    }

    // Tint only ordinary readings when TMP is already generating geometry. Leave the source
    // colour, warning gradients, special text and vertex opacity under the game's control.
    private static void TintPrimary(TMP_TextInfo info) => Tint(info, VanillaHudStyle.InkHi);
    private static void TintReading(TMP_TextInfo info) => Tint(info, VanillaHudStyle.Ink);

    private static void Tint(TMP_TextInfo info, Color32 ink)
    {
        Color32 source = VanillaHudStyle.Colours.NativeInk;
        for (int i = 0; i < info.materialCount; i++)
        {
            TMP_MeshInfo mesh = info.meshInfo[i];
            Color32[] vertices = mesh.colors32;
            for (int v = 0; v < mesh.vertexCount; v++)
            {
                Color32 c = vertices[v];
                if (c.r != source.r || c.g != source.g || c.b != source.b) continue;
                ink.a = c.a;
                vertices[v] = ink;
            }
        }
    }

    // The game can finish configuring the TMP materials a few frames after the HUD apps become available.
    // Rebinding all the gauges when a single label adopts a new theme dirties the entire HUD.
    private bool RefreshMaterials()
    {
        float now = Time.unscaledTime;
        if (now < nextMaterialCheck) return true;
        nextMaterialCheck = now + 0.5f;
        for (int i = 0; i < labels.Count; i++)
        {
            Label label = labels[i];
            if (label.Text == null) return false;
            Material current = label.Text.fontSharedMaterial;
            if (current == label.Styled) continue;
            label.Original = current;
            label.Styled = VanillaHudStyle.Glow(current);
            labels[i] = label;
            if (label.Styled != null && label.Styled != current) label.Text.fontSharedMaterial = label.Styled;
        }
        return true;
    }

    private void AddFlight(HUDApp app)
    {
        if (app == null) return;
        switch (app)
        {
            case SpeedGauge speed: Add(speed.airspeedDisplay, primary: true); break;
            case AoADisplay angle: AddWithCaption(angle.AoAText); break;
            case MachIndicator mach: AddWithCaption(mach.machDisplay); break;
            case GIndicators load: AddWithCaption(load.gForceLabel); Add(load.gMaxForceLabel); break;
            case Bearing heading: Add(heading.bearing, primary: true); break;
            case Climbrate climb: Add(climb.climbRate); break;
            case Altitude altitude: Add(altitude.absAlt, primary: true); Add(altitude.radarAlt); break;
            case NozzleGauge nozzle: Add(nozzle.label); break;
        }
    }

    private void AddWithCaption(TextMeshProUGUI reading)
    {
        if (reading == null) return;
        Add(reading);
        Transform caption = reading.transform.Find("Label");
        if (caption != null) Add(caption.GetComponent<TextMeshProUGUI>());
    }

    private void Add(TextMeshProUGUI text, TextNoOverlap objective = null, bool primary = false)
    {
        if (text == null) return;
        for (int i = 0; i < labels.Count; i++) if (labels[i].Text == text) return;
        Material original = text.fontSharedMaterial;
        Material styled = VanillaHudStyle.Glow(original);
        labels.Add(new Label { Text = text, Original = original, Styled = styled, Objective = objective, Primary = primary });
        if (primary) text.OnPreRenderText += TintPrimary;
        else text.OnPreRenderText += TintReading;
        text.SetVerticesDirty();
        if (styled != null && styled != original) text.fontSharedMaterial = styled;
    }

    // Runs after the native overlap solver and camera repair. Never feed an edge correction back into the solver.
    public void FitObjectives(in HudView view)
    {
        if (!view.Valid || flightCount == labels.Count) return;
        try
        {
            Rect area = view.PixelRect;
            float inset = Mathf.Max(6f, area.height / 90f);
            bool objectivesVisible = objectives != null && objectives.isActiveAndEnabled;
            for (int i = flightCount; i < labels.Count; i++)
            {
                Label label = labels[i];
                TextMeshProUGUI text = label.Text;
                if (text == null || !text.isActiveAndEnabled) continue;
                if (label.Objective != null && !objectivesVisible) continue;
                RectTransform rect = text.rectTransform;
                Bounds ink = text.textBounds;
                if (ink.size.x <= 0f || ink.size.y <= 0f) continue;
                Vector3 low = rect.TransformPoint(ink.min), high = rect.TransformPoint(ink.max);
                Vector3 position = rect.position;
                // A second camera pass can arrive after we already moved the caption this frame.
                // Airbase captions are placed directly, without TextNoOverlap.
                Vector2 native = label.Objective != null ? (Vector2)label.Objective.PreviousPosition :
                    (Vector2)(label.Moved && position == label.Fitted ? label.Native : position);
                if (!float.IsFinite(native.x) || !float.IsFinite(native.y)) continue;
                Vector2 shift = native - (Vector2)position;
                float dx = Offset(low.x + shift.x, high.x + shift.x, area.xMin + inset, area.xMax - inset);
                float dy = Offset(low.y + shift.y, high.y + shift.y, area.yMin + inset, area.yMax - inset);
                if (dx == 0f && dy == 0f && !label.Moved) continue;
                Vector3 fitted = new Vector3(native.x + dx, native.y + dy, position.z);
                label.Moved = dx != 0f || dy != 0f;
                label.Native = new Vector3(native.x, native.y, position.z);
                label.Fitted = fitted;
                labels[i] = label;
                if (position != fitted) rect.position = fitted;
            }
        }
        catch (Exception e) { Release(); PatchGuard.Report("Hud.ObjectiveFit", e); }
    }

    internal static float Offset(float min, float max, float start, float end)
    {
        if (!(max > min && end > start) || !float.IsFinite(min) || !float.IsFinite(max)) return 0f;
        if (max - min > end - start) return (start + end - min - max) * 0.5f;
        return min < start ? start - min : max > end ? end - max : 0f;
    }

    public void Release()
    {
        marks.Release();
        ReleaseLabels();
    }

    private void ReleaseLabels()
    {
        for (int i = 0; i < labels.Count; i++)
        {
            Label label = labels[i];
            if (label.Text == null) continue;
            if (label.Primary) label.Text.OnPreRenderText -= TintPrimary;
            else label.Text.OnPreRenderText -= TintReading;
            label.Text.SetVerticesDirty();
            if (label.Moved && label.Text.rectTransform.position == label.Fitted)
                label.Text.rectTransform.position = label.Native;
            if (label.Original != null && label.Styled != null && label.Text.fontSharedMaterial == label.Styled)
                label.Text.fontSharedMaterial = label.Original;
        }
        labels.Clear();
        apps = null;
        helmet = null;
        objectives = null;
        flightCanvas = null;
        objectiveCount = flightCount = 0;
    }
}
