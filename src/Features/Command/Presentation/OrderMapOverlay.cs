using System.Collections.Generic;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Command.Domain;
using BoscaliSummer.Features.Command.Presentation.MapUi;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;

namespace BoscaliSummer.Features.Command.Presentation;

/// <summary>
/// A line from each selected own vehicle or ship to where a player sent it, gone on arrival, amber once it has stopped
/// short. The game shows this only while the pointer rests on one unit.
/// </summary>
internal sealed class OrderMapOverlay : MapInkOverlay<OrderMapOverlay.OrderGraphic>
{
    private const int MaxShown = 64;
    private const float Refresh = 0.25f;

    private readonly (float X, float Z, float ToX, float ToZ, bool Stuck)[] routes =
        new (float, float, float, float, bool)[MaxShown];
    private readonly Dictionary<Unit, float> stillSince = new Dictionary<Unit, float>(MaxShown);
    private int count, asked;
    private float nextSample;

    protected override string RootName => "BoscaliOrders";

    protected override bool Wanted => dynamicMap.selectedIcons != null && dynamicMap.selectedIcons.Count > 0;

    protected override Transform Host =>
        CommandOverlayState.MapProjection.TheaterVectorHost != null ? CommandOverlayState.MapProjection.TheaterVectorHost : base.Host;

    public override void ResetForScene()
    {
        base.ResetForScene();
        stillSince.Clear();
        count = 0;
    }

    protected override void Tick()
    {
        if (Time.unscaledTime < nextSample) return;
        nextSample = Time.unscaledTime + Refresh;

        int before = count;
        count = 0;
        var selected = dynamicMap.selectedIcons;
        bool server = GameAccess.IsServer();
        if (!server) asked = (asked + 1) % Mathf.Max(1, selected.Count);
        for (int i = 0; i < selected.Count && count < MaxShown; i++)
        {
            if (!(selected[i] is UnitMapIcon icon) || icon.unit == null || icon.unit.disabled) continue;
            Unit unit = icon.unit;
            if (!(unit is GroundVehicle || unit is Ship) || !(unit is ICommandable commandable) || commandable.UnitCommand == null ||
                DynamicMap.GetFactionMode(unit.NetworkHQ, false) != FactionMode.Friendly) continue;

            // A joined player is not told the orders; ask the host, one unit a turn (the game throttles the request).
            if (!server && i == asked) commandable.UnitCommand.CmdTryGetCommand().Forget();
            UnitCommand.Command command = commandable.UnitCommand.GetCommandCached();
            if (!command.FromPlayer) continue;
            GlobalPosition to = command.position;
            if (unit is GroundVehicle vehicle)
            {
                // Held: the order is called off. The host also knows whether it still follows it, and to which dry spot.
                // shortcut: a joined player sees a line again once a hold is lifted; the host never says it was dropped.
                if (vehicle.GetHoldPosition()) continue;
                if (server)
                {
                    if (GameRefs.GroundPathingRefs.GroundVehicleCommandedDestination?.GetValue(vehicle) is false) continue;
                    to = vehicle.GetDestination();
                }
            }

            GlobalPosition at = unit.GlobalPosition();
            bool still = Mathf.Abs(unit.speed) < 0.5f;
            if (!still) stillSince.Remove(unit);
            else if (!stillSince.ContainsKey(unit)) stillSince[unit] = Time.timeSinceLevelLoad;
            OrderRoute state = OrderRouteRules.State(to.x - at.x, to.z - at.z, still ? Time.timeSinceLevelLoad - stillSince[unit] : 0f);
            if (state == OrderRoute.Arrived) continue;
            routes[count++] = (at.x, at.z, to.x, to.z, state == OrderRoute.Stuck);
        }
        if (count > 0 || before > 0) graphic.Show(this, dynamicMap);
    }

    [RequireComponent(typeof(CanvasRenderer))]
    [DefaultExecutionOrder(101)]
    internal sealed class OrderGraphic : MaskableGraphic
    {
        private OrderMapOverlay owner;
        private DynamicMap map;
        private int revision;
        private float lastScale;
        private Matrix4x4 toInk; // from the flat map picture, in whose space points come, to this layer

        internal void Show(OrderMapOverlay source, DynamicMap dynamicMap)
        {
            owner = source;
            map = dynamicMap;
            SetVerticesDirty();
        }

        private void LateUpdate()
        {
            MfdMapProjection projection = MfdMapProjection.Instance;
            int view = projection.IsActive ? projection.Revision : 0;
            float scale = transform.lossyScale.x;
            if (view == revision && scale == lastScale) return;
            revision = view;
            lastScale = scale;
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            if (owner == null || map == null || !(map.mapDisplayFactor > 0f)) return;
            float px = 1f / Mathf.Max(.001f, Mathf.Abs(transform.lossyScale.x));
            toInk = transform.worldToLocalMatrix * map.mapImage.transform.localToWorldMatrix;
            // Twice over: the stopped ones last, or the lines of the rest of a column bury them.
            for (int pass = 0; pass < 2; pass++)
            for (int i = 0; i < owner.count; i++)
            {
                var route = owner.routes[i];
                if (route.Stuck != (pass == 1)) continue;
                if (!Project(route.X, route.Z, out Vector2 from) || !Project(route.ToX, route.ToZ, out Vector2 to)) continue;
                Color ink = (route.Stuck ? AvTheme.RailCaution : AvTheme.RailInfo).WithAlpha(.9f);
                Vector2 way = to - from;
                // Starts clear of the unit's own symbol.
                if (way.magnitude > 14f * px) MapStroke.Segment(vh, from + way.normalized * (10f * px), to, .8f * px, px, ink);
                float r = 4f * px;
                MapStroke.Segment(vh, to + new Vector2(-r, -r), to + new Vector2(r, r), .9f * px, px, ink);
                MapStroke.Segment(vh, to + new Vector2(-r, r), to + new Vector2(r, -r), .9f * px, px, ink);
            }
        }

        private bool Project(float x, float z, out Vector2 point)
        {
            MfdMapProjection projection = MfdMapProjection.Instance;
            if (projection.IsActive)
            {
                bool ok = projection.TryProject(x, z, out float mx, out float my);
                point = toInk.MultiplyPoint3x4(new Vector3(mx, my));
                return ok;
            }
            point = toInk.MultiplyPoint3x4(new Vector3(x * map.mapDisplayFactor, z * map.mapDisplayFactor));
            return true;
        }
    }
}
