using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Mission.Domain;
using BoscaliSummer.Features.Mission.Runtime;

namespace BoscaliSummer.Features.Mission.Presentation;

// What the live editor draws over the world: unit icons and names, routes, the placement preview, drags and the hint strip.
internal sealed class AresMarks
{
    private const int Order = 240, MaxNames = 16, CircleSides = 40;
    private const float Stroke = 1.6f, IconSize = 26f, BuildingSize = 16f;

    private readonly AresEditor editor;
    private readonly AresHost host;
    private readonly AvHudHost layer;
    private readonly AvVector lines;
    private readonly AvFrame strip;
    private readonly TMP_Text result, hint;
    private readonly List<Image> icons = new List<Image>(128);
    private readonly List<TMP_Text> names = new List<TMP_Text>(MaxNames);
    private readonly Rect[] taken = new Rect[MaxNames];
    private readonly List<Vector3> slots = new List<Vector3>(16);
    private HudView view;
    private Vector2 half;
    private int named;

    internal AresMarks(AresEditor editor, AresHost host, Transform parent)
    {
        this.editor = editor;
        this.host = host;
        layer = AvHudHost.Create("AresMarks", parent, Order);
        lines = AvVector.Create(layer.Static, "Lines", 8192);
        lines.Buffer.Grows = true;
        lines.Buffer.Hashing = false;   // redrawn every frame anyway
        strip = AvLay.Framed(layer.Motion, "Strip", default, Color.clear, Color.clear);
        result = AvText.Make(layer.Motion, "Result", AvTextRole.Head, "", TextAlignmentOptions.Center);
        hint = AvText.Make(layer.Motion, "Hint", AvTextRole.ProseSmall, "", TextAlignmentOptions.Center);
    }

    internal void SetVisible(bool on) => layer.SetVisible(on);
    internal void Destroy() => layer.Destroy();

    internal void Paint(Camera camera)
    {
        layer.Refresh(1f);
        view = new HudView(camera, new Vector2(Screen.width, Screen.height) / layer.ScaleFactor, layer.ScaleFactor);
        half = view.CanvasSize * 0.5f;
        lines.Buffer.Clear();
        named = 0;
        Units(camera);
        if (editor.ShowRoutes)
            foreach (Unit unit in editor.Selection)
                if (unit != null) Route(unit);
        if (host.Armed && editor.HasCursor) Tool();
        if (editor.Moved && editor.Dragging == AresDrag.Box) Box();
        else if (editor.Moved && editor.Dragging != AresDrag.None && editor.Dragging != AresDrag.Place) Ghosts();
        Strip();
        for (int i = named; i < names.Count; i++) AvLay.Show(names[i], false);
        lines.Commit(force: true);
    }

    private void Units(Camera camera)
    {
        int used = 0;
        Rgba select = AvInk.Select.ToRgba();
        Rgba backing = AvInk.Ground.WithAlpha(0.78f).ToRgba();
        Rgba gold = AvTheme.Picked.ToRgba();
        float camYaw = camera.transform.eulerAngles.y;
        AresIconMode mode = editor.IconMode;
        bool nameSelected = editor.Selection.Count <= MaxNames / 2;
        foreach (AresEditor.Mark mark in editor.Marks)
        {
            Unit unit = mark.Unit;
            if (unit == null) continue;
            bool hover = unit == editor.Hover, selected = editor.Selection.Contains(unit);
            bool player = unit is Aircraft aircraft && aircraft.Player != null;
            bool isBuilding = unit is Building;
            bool keep = hover || selected || player;

            if (mode == AresIconMode.Minimal)
            {
                if (!keep && mark.Distance > 3000f) continue;
            }
            else if (mode == AresIconMode.Tactical)
            {
                if (isBuilding && !hover && !selected) continue;
            }
            else if (isBuilding && mark.Distance > 5000f && !hover && !selected)
            {
                continue;
            }

            Vector2 at = mark.Screen / layer.ScaleFactor;
            Color ink = SideInk(unit);
            if (!hover && !selected) ink = ink.WithAlpha(Mathf.Lerp(0.95f, 0.4f, mark.Distance / 30000f));
            bool invuln = AresCheats.IsInvulnerable(unit);
            Sprite sprite = unit.definition != null ? unit.definition.mapIcon : null;
            bool pip = sprite == null || (!keep && mark.Distance > 14000f);

            float size, r;
            if (pip)
            {
                size = 8f;
                r = 6f;
                AvStrokes.Fill(lines.Buffer, at.x - 4f, at.y - 4f, 8f, 8f, backing);
                AvStrokes.Fill(lines.Buffer, at.x - 2.5f, at.y - 2.5f, 5f, 5f, ink.ToRgba());
            }
            else
            {
                size = isBuilding ? BuildingSize : IconSize * Mathf.Lerp(1f, 0.7f, mark.Distance / 20000f);
                r = size * 0.5f + 5f;
                float backHalf = size * 0.5f + 2f;
                if (isBuilding)
                {
                    AvStrokes.Fill(lines.Buffer, at.x - backHalf, at.y - backHalf, backHalf * 2f, backHalf * 2f, backing);
                    AvStrokes.Bracket(lines.Buffer, at.x - backHalf, at.y - backHalf, backHalf * 2f, backHalf * 2f, float.MaxValue, 1f, ink.WithAlpha(hover || selected ? 0.8f : 0.35f).ToRgba());
                }
                else
                {
                    AvStrokes.Arc(lines.Buffer, at.x, at.y, backHalf * 0.5f, 0f, 360f, 12, backHalf, backing);
                    AvStrokes.Ring(lines.Buffer, at.x, at.y, backHalf, 14, 1f, ink.WithAlpha(hover || selected ? 0.8f : 0.35f).ToRgba());
                }

                if (used == icons.Count)
                {
                    Image created = AvLay.Solid(layer.Data, "Unit", Color.clear);
                    created.preserveAspect = true;
                    icons.Add(created);
                }
                Image icon = icons[used++];
                icon.sprite = sprite;
                icon.color = ink;
                float rotZ = unit.definition != null && unit.definition.mapOrient
                    ? Mathf.DeltaAngle(unit.transform.eulerAngles.y, camYaw)
                    : 0f;
                AvLay.Show(icon, true);
                RectTransform iconRt = icon.rectTransform;
                iconRt.anchorMin = Vector2.zero;
                iconRt.anchorMax = Vector2.zero;
                iconRt.pivot = new Vector2(0.5f, 0.5f);
                iconRt.anchoredPosition = at;
                iconRt.sizeDelta = new Vector2(size, size);
                iconRt.localRotation = rotZ != 0f ? Quaternion.Euler(0f, 0f, rotZ) : Quaternion.identity;
            }

            if (selected) AvStrokes.Bracket(lines.Buffer, at.x - r, at.y - r, 2f * r, 2f * r, 7f, 2f, select);
            else if (hover) AvStrokes.Ring(lines.Buffer, at.x, at.y, r, 24, Stroke, ink.ToRgba());

            float hp = AresHost.Health01(unit);
            if (hover || selected || (!pip && hp < 0.95f && mark.Distance <= 8000f))
            {
                float barW = Mathf.Max(size + 4f, 24f), barH = 3f;
                float bx = at.x - barW * 0.5f;
                float by = at.y - r - (selected || hover ? 6f : 4f);
                Rgba barInk = (hp > 0.6f ? AvInk.Friendly : hp > 0.3f ? AvInk.State(AvState.Caution) : AvInk.State(AvState.Danger)).ToRgba();
                AvStrokes.Fill(lines.Buffer, bx - 1f, by - 1f, barW + 2f, barH + 2f, backing);
                AvStrokes.Fill(lines.Buffer, bx, by, barW * Mathf.Clamp01(hp), barH, barInk);
            }

            if (invuln)
            {
                float sx = at.x + r + (pip ? 4f : 2f), sy = at.y + r * (pip ? 0.25f : 0.65f);
                AvStrokes.Fill(lines.Buffer, sx - 5f, sy - 5f, 10f, 10f, backing);
                AvStrokes.Diamond(lines.Buffer, sx, sy, 4f, 1.6f, gold);
                AvStrokes.Fill(lines.Buffer, sx - 1.5f, sy - 1.5f, 3f, 3f, gold);
            }

            if ((hover || selected) && AresHost.Airborne(unit)) Stalk(unit.transform.position, ink.WithAlpha(0.55f).ToRgba());
            if (hover || player || (selected && nameSelected))
                Name(at + new Vector2(r + (invuln ? 12f : 6f), 0f), Caption(unit), hover || selected ? AvInk.Ink : ink);
        }
        for (int i = used; i < icons.Count; i++) AvLay.Show(icons[i], false);
    }

    private static Color SideInk(Unit unit) =>
        unit.NetworkHQ != null && unit.NetworkHQ.faction != null ? Color.Lerp(unit.NetworkHQ.faction.color, Color.white, 0.2f) : AvInk.Dim;

    private static string Caption(Unit unit) => !AresHost.Airborne(unit) ? AresHost.NameOf(unit)
        : AresHost.NameOf(unit) + "  " + Mathf.RoundToInt(AresHost.Agl(unit) / 10f) * 10 + " m";

    private void Route(Unit unit)
    {
        AresRoute<AresHost.Leg> route = AresHost.RouteOf(unit);
        if (route == null || route.Done) return;
        Vector3 from = unit.transform.position;
        int left = route.Cycles ? route.Count + 1 : route.Count - route.Index;
        for (int i = 0; i < left; i++)
        {
            AresHost.Leg leg = route[(route.Index + i) % route.Count];
            Vector3 to = leg.Target != null ? leg.Target.transform.position + leg.Offset : leg.At.ToLocalPosition();
            Rgba ink = (leg.Attack ? AvInk.Hostile : AvInk.Select).WithAlpha(i == 0 ? 0.9f : 0.5f).ToRgba();
            Segment(from, to, ink);
            if (At(to, out Vector2 p))
            {
                if (leg.Attack) AvStrokes.Cross(lines.Buffer, p.x, p.y, 9f, 2f, ink);
                else AvStrokes.Diamond(lines.Buffer, p.x, p.y, 7f, 2f, ink);
            }
            from = to;
        }
    }

    // Where a click puts things, and for units which way they face.
    private void Tool()
    {
        Rgba ink = ToolColor();
        Vector3 at = editor.PlaceAt.ToLocalPosition();
        if (host.ToolRadius > 0f)
        {
            Circle(at, host.ToolRadius, ink);
            if (At(at, out Vector2 center)) AvStrokes.Cross(lines.Buffer, center.x, center.y, 7f, Stroke, ink);
        }
        if (At(at, out Vector2 p)) AvStrokes.Ring(lines.Buffer, p.x, p.y, 11f, 20, Stroke, ink);
        if (!host.Placing) return;
        Arrow(at, editor.PlaceHeading, ink);
        host.Slots(editor.PlaceHeading, slots);
        if (slots.Count < 2) return;
        foreach (Vector3 slot in slots)
        {
            Vector3 spot = at + slot;
            spot.y = AresHost.GroundY(spot);
            if (At(spot, out p)) AvStrokes.Diamond(lines.Buffer, p.x, p.y, 6f, Stroke, ink);
        }
    }

    private Rgba ToolColor()
    {
        string pick = host.PickLabel;
        if (pick == AresHost.PickRepairArea || pick == AresHost.PickRearmArea) return AvInk.Friendly.ToRgba();
        if (pick == AresHost.PickDestroyArea || pick == AresHost.PickDeleteArea || pick == AresHost.PickLevel)
            return AvInk.State(AvState.Danger).ToRgba();
        return AvInk.State(AvState.Caution).ToRgba();
    }

    private void Box()
    {
        Vector2 a = editor.PressedAt / layer.ScaleFactor, b = (Vector2)Input.mousePosition / layer.ScaleFactor;
        Vector2 min = Vector2.Min(a, b), size = Vector2.Max(a, b) - min;
        AvStrokes.Fill(lines.Buffer, min.x, min.y, size.x, size.y, AvInk.Select.WithAlpha(0.1f).ToRgba());
        AvStrokes.Bracket(lines.Buffer, min.x, min.y, size.x, size.y, float.MaxValue, Stroke, AvInk.Select.ToRgba());
    }

    // Where the selected units go when the button is let go.
    private void Ghosts()
    {
        Rgba ink = AvInk.Select.ToRgba(), faint = AvInk.Select.WithAlpha(0.45f).ToRgba();
        Vector3 centre = AresHost.Centre(editor.Selection);
        foreach (Unit unit in editor.Selection)
        {
            if (unit == null) continue;
            Vector3 from = unit.transform.position, to = AresHost.Moved(from, centre, editor.ShiftBy, editor.TurnBy);
            to.y = AresHost.HeightAt(unit, to, editor.LiftBy);
            Segment(from, to, faint);
            if (AresHost.Airborne(unit)) Stalk(to, faint);
            if (At(to, out Vector2 p)) AvStrokes.Diamond(lines.Buffer, p.x, p.y, 9f, 2f, ink);
            if (editor.Dragging == AresDrag.Turn) Arrow(to, unit.transform.eulerAngles.y + editor.TurnBy, ink);
        }
        string by = editor.Dragging == AresDrag.Turn ? Signed(editor.TurnBy) + "°"
            : editor.Dragging == AresDrag.Lift ? Signed(editor.LiftBy) + " m" : Mathf.RoundToInt(editor.ShiftBy.magnitude) + " m";
        Name((Vector2)Input.mousePosition / layer.ScaleFactor + new Vector2(20f, -22f), by, AvInk.Ink);
    }

    private static string Signed(float value) => (value > 0f ? "+" : "") + Mathf.RoundToInt(value);

    private void Strip()
    {
        bool armed = host.Armed || host.ConfirmingClear;
        AvText.Set(result, host.Result.Length > 0 ? host.Result : "LIVE EDITOR");
        AvText.Set(hint, Hint());
        result.color = armed ? AvInk.State(AvState.Caution) : AvInk.Ink;
        hint.color = AvInk.Dim;
        strip.Paint(AvInk.Ground.WithAlpha(0.85f), AvInk.Hairline.WithAlpha(0.6f));
        float w = Mathf.Max(AvText.Width(result), AvText.Width(hint)) + 32f;
        Bottom(strip.rectTransform, 12f, w, 52f);
        Bottom(result.rectTransform, 36f, w, 24f);
        Bottom(hint.rectTransform, 16f, w, 20f);
    }

    private string Hint()
    {
        if (editor.Dragging != AresDrag.None && editor.Dragging != AresDrag.Place) return "Let go to apply  ·  Esc cancels";
        if (host.Armed && host.Placing) return "Click places  ·  Drag to face  ·  Ctrl keeps the tool  ·  Right-click or Esc cancels";
        if (host.Armed) return "Click a point  ·  Ctrl keeps the tool  ·  Right-click or Esc cancels";
        if (editor.Selection.Count > 0)
            return "Right-click ground orders  ·  Right-click unit for menu / possess  ·  Ctrl adds waypoint  ·  Alt patrols  ·  Alt+Right-drag orbits  ·  Del delete";
        return "WASD fly  ·  Q/E up, Z/C down  ·  Shift faster  ·  Right-click unit for menu / possess  ·  Right-drag look  ·  M map  ·  N NVG  ·  Backspace hide  ·  Esc close";
    }

    private static void Bottom(RectTransform rt, float y, float w, float h)
    {
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0f);
        rt.anchoredPosition = new Vector2(0f, y);
        rt.sizeDelta = new Vector2(w, h);
    }

    private void Name(Vector2 at, string text, Color ink)
    {
        if (named == names.Count)
        {
            if (named == MaxNames) return;
            names.Add(AvText.Make(layer.Motion, "Name", AvTextRole.Label));
        }
        TMP_Text label = names[named++];
        AvLay.Show(label, true);
        AvText.Set(label, text);
        label.color = ink;
        float w = AvText.Width(label);
        var box = new Rect(at.x - 5f, at.y - 10f, w + 10f, 20f);
        // Units that stand close together get their names stacked, not printed over each other.
        for (int i = 0; i < named - 1; i++)
            if (taken[i].Overlaps(box))
            {
                box.y = taken[i].y - 21f;
                i = -1;
            }
        taken[named - 1] = box;
        AvHudHost.Place(label.rectTransform, box.x + 5f, box.y, w, 20f);
        AvStrokes.Fill(lines.Buffer, box.x, box.y, box.width, box.height, AvInk.Ground.WithAlpha(0.7f).ToRgba());
    }

    private bool At(Vector3 world, out Vector2 p)
    {
        bool ahead = view.Project(world, out p);
        p += half;
        return ahead;
    }

    private void Segment(Vector3 from, Vector3 to, Rgba ink)
    {
        if (!view.Clip(from, to, out Vector2 a, out Vector2 b)) return;
        a += half;
        b += half;
        AvStrokes.Line(lines.Buffer, a.x, a.y, b.x, b.y, Stroke, ink);
    }

    // From something in the air straight down to the ground.
    private void Stalk(Vector3 top, Rgba ink)
    {
        var foot = new Vector3(top.x, AresHost.GroundY(top), top.z);
        Segment(top, foot, ink);
        if (At(foot, out Vector2 p)) AvStrokes.Cross(lines.Buffer, p.x, p.y, 5f, Stroke, ink);
    }

    private void Circle(Vector3 centre, float radius, Rgba ink)
    {
        Vector3 last = centre + Vector3.forward * radius;
        for (int i = 1; i <= CircleSides; i++)
        {
            Vector3 next = centre + Quaternion.Euler(0f, 360f * i / CircleSides, 0f) * Vector3.forward * radius;
            Segment(last, next, ink);
            last = next;
        }
    }

    // As long as it looks on screen, whatever the distance.
    private void Arrow(Vector3 from, float heading, Rgba ink)
    {
        float length = Vector3.Distance(view.Eye, from) * 0.09f;
        Vector3 tip = from + Quaternion.Euler(0f, heading, 0f) * Vector3.forward * length;
        Segment(from, tip, ink);
        for (int side = -1; side <= 1; side += 2)
            Segment(tip, tip + Quaternion.Euler(0f, heading + 180f + 28f * side, 0f) * Vector3.forward * length * 0.28f, ink);
    }
}
