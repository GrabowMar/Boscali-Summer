using UnityEngine;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Command.Domain;
using BoscaliSummer.Features.Command.Presentation;

namespace BoscaliSummer.Features.Command.Runtime;

// The mouse on the quick map. The game's own map reads the mouse through Rewired, which the window input turns off
// (so it cannot move the camera or fire); clicks go to the game's icons from here.
internal sealed partial class MapHoldKey
{
    internal struct MapPointer
    {
        public Vector2 Position;
        public bool Down, Held, Up, Middle;
        public float Wheel;
    }

    private Vector2 pressAt, lastPointer, lastHoverScanPos = new Vector2(-1e6f, -1e6f);
    private Vector2? hoverAt;
    private MapIcon hovered;
    private UnitMapIcon cachedHoverUnit;
    private AirbaseMapIcon cachedHoverField;
    private float nextHoverText, nextHoverScan;
    private bool pressed, dragging, overWindow;

    /// <summary>Where the pointer is, instead of the mouse (tests).</summary>
    internal Vector2? PointerAt { get; set; }

    private MapPointer ReadPointer() => new MapPointer
    {
        Position = PointerAt ?? (Vector2)Input.mousePosition,
        Down = Input.GetMouseButtonDown(0),
        Held = Input.GetMouseButton(0),
        Up = Input.GetMouseButtonUp(0),
        Middle = Input.GetMouseButtonDown(2),
        Wheel = Input.mouseScrollDelta.y
    };

    /// <summary>One frame of the pointer: drag moves the map, a click selects, the wheel zooms where it points.</summary>
    internal void Feed(in MapPointer p)
    {
        DynamicMap map = shown;
        if (map == null) return;
        // A window that this very click closes is gone by now, so where it stood last frame counts too.
        bool wasOverWindow = overWindow;
        overWindow = MapControlRects.OverRects(p.Position);
        bool over = OnMap(p.Position);
        if (p.Down)
        {
            pressed = over && !wasOverWindow;
            dragging = false;
            pressAt = lastPointer = p.Position;
        }
        if (pressed && (p.Held || p.Up))
        {
            dragging |= !MapTool.IsClick(pressAt, p.Position);
            if (dragging && p.Position != lastPointer)
            {
                Vector2 from = Ground(map, lastPointer), to = Ground(map, p.Position);
                view.Drag(to.x - from.x, to.y - from.y);
                lastPointer = p.Position;
                Aim(map, Flown()); // never drawn past the edge, not even for this frame
            }
        }
        if (p.Up)
        {
            bool click = pressed && !dragging;
            pressed = dragging = false;
            if (click) Click(map, p.Position);
            if (shown == null) return;
        }
        else if (!p.Held) pressed = dragging = false;

        if (over && p.Middle) Recentre();
        if (over && Mathf.Abs(p.Wheel) > .01f)
        {
            Vector2 at = Ground(map, p.Position);
            view.ZoomAt(at.x, at.y, Mathf.Max(WholeZoom(map), QuickMapMath.StepZoom(view.Zoom, p.Wheel)));
            Aim(map, Flown());
        }
        hoverAt = over && !dragging ? p.Position : (Vector2?)null;
        Hover(map);
    }

    private bool OnMap(Vector2 point) =>
        RectTransformUtility.RectangleContainsScreenPoint(screen.MapHost, point, null) && !screen.Covers(point) &&
        !MapControlRects.OverRects(point);

    private void Hover(DynamicMap map)
    {
        UnitMapIcon unit = null;
        AirbaseMapIcon field = null;
        if (hoverAt.HasValue)
        {
            Vector2 pos = hoverAt.Value;
            float now = Time.unscaledTime;
            if ((pos - lastHoverScanPos).sqrMagnitude >= 4f || now >= nextHoverScan)
            {
                lastHoverScanPos = pos;
                nextHoverScan = now + 0.1f;
                Under(map, pos, out cachedHoverUnit, out cachedHoverField);
            }
            unit = cachedHoverUnit != null && cachedHoverUnit.unit != null && !cachedHoverUnit.unit.disabled &&
                   cachedHoverUnit.iconImage != null && cachedHoverUnit.iconImage.isActiveAndEnabled ? cachedHoverUnit : null;
            field = unit == null && cachedHoverField != null && cachedHoverField.airbase != null ? cachedHoverField : null;
        }
        else
        {
            cachedHoverUnit = null;
            cachedHoverField = null;
            lastHoverScanPos = new Vector2(-1e6f, -1e6f);
            nextHoverScan = 0f;
        }
        MapIcon icon = unit != null ? (MapIcon)unit : field;
        if (icon == null)
        {
            hovered = null;
            screen.HideHover();
            return;
        }
        if (icon != hovered || Time.unscaledTime >= nextHoverText)
        {
            hovered = icon;
            nextHoverText = Time.unscaledTime + StatusInterval;
            Describe(map, unit, field, out string name, out string line, out string more, out Color tone);
            screen.ShowHover(name, line, more, tone);
        }
        screen.MoveHover(hoverAt.Value);
    }

    /// <summary>The contact or airfield under a screen point. While choosing where to spawn the airfield wins.</summary>
    internal void Under(DynamicMap map, Vector2 at, out UnitMapIcon unit, out AirbaseMapIcon field)
    {
        unit = null;
        field = null;
        if (!OnMap(at)) return;
        if (ShowAirfields) field = airfields.At(at, null);
        if (field != null && Choosing(map)) return;

        float reach = 14f * screen.Scale, best = reach * reach;
        foreach (UnitMapIcon icon in map.iconLookup.Values)
        {
            if (icon == null || icon.unit == null || icon.unit.disabled || icon.iconImage == null ||
                !icon.iconImage.isActiveAndEnabled) continue;
            Vector3 p = icon.iconImage.transform.position;
            float dx = p.x - at.x, dy = p.y - at.y, distance = dx * dx + dy * dy;
            if (distance >= best) continue;
            best = distance;
            unit = icon;
        }
        if (unit != null) field = null;
    }

    private void Click(DynamicMap map, Vector2 at)
    {
        Under(map, at, out UnitMapIcon unit, out AirbaseMapIcon field);
        Aircraft own = Flown();
        if (unit != null)
        {
            if (own != null && unit.unit == own) Recentre();
            // Spectating or choosing a spawn: the game's own click, which follows the unit with the camera.
            else if (own == null) unit.ClickIcon(MapIcon.ClickSource.Mouse);
            else MfdMapInteractions.ClickSelect(map, unit);
        }
        else if (field != null && field.airbase != null)
        {
            if (Choosing(map))
            {
                field.ClickIcon(MapIcon.ClickSource.Mouse);
                SceneSingleton<GameplayUI>.i.HideSelectAirbase(); // the game's own bar with the same button showed through behind this map's
            }
            else if (own != null && field.airbase.CurrentHQ == own.NetworkHQ)
                PinReturnField(field.airbase == returnField ? null : field.airbase);
        }
        nextStatus = 0f;
        nextHoverText = 0f;
        nextHoverScan = 0f;
    }

    internal void ClearTargets()
    {
        if (shown == null) return;
        MfdMapInteractions.ClearSelection(shown);
        nextStatus = 0f;
    }

    internal void ChooseAircraft()
    {
        GameplayUI ui = SceneSingleton<GameplayUI>.i;
        if (ui == null || ui.homeAirbase == null) return;
        Close(); // the game's spawn map returns underneath its aircraft menu
        if (ui.homeAirbase != null) ui.SelectAircraft(); // that map drops a field with nothing left to offer
    }
}
