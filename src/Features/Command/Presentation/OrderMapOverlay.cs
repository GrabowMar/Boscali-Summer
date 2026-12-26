using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Command.Domain;

namespace BoscaliSummer.Features.Command.Presentation;

/// <summary>
/// A line from each selected own vehicle or ship to where a player sent it, gone on arrival, yellow while it does not get
/// on. The game shows this only while the pointer rests on one unit.
/// </summary>
internal sealed class OrderMapOverlay : TacticalMapLayerBase, ISceneService
{
    private const int MaxShown = 64;
    private const float Refresh = 0.25f;

    private readonly (float X, float Z, float ToX, float ToZ, bool Stuck)[] routes =
        new (float, float, float, float, bool)[MaxShown];
    private readonly Dictionary<Unit, OrderProgress> progress = new Dictionary<Unit, OrderProgress>(MaxShown);
    private readonly List<Unit> staleUnits = new List<Unit>(16);
    private CommandSettings settings;
    private int count, asked;
    private float nextSample;
    private int routeHash;

    protected override string LayerObjectName => "BoscaliOrders";
    protected override int VectorCapacity => 256;
    protected override bool FirstSibling => false;
    protected override bool LastSibling => false;
    protected override bool AllowInReliefProjection => true;
    protected override int MaxCallouts => 0;
    protected override int DataRevision => routeHash;

    public void Configure(CommandSettings config) => settings = config;

    public override void ResetForScene()
    {
        base.ResetForScene();
        progress.Clear();
        staleUnits.Clear();
        count = 0;
        asked = 0;
        nextSample = 0f;
        routeHash = 0;
    }

    protected override bool ShouldDisplay(in TacticalMapViewport viewport)
    {
        if (settings == null || !settings.Enabled.Value || !MissionProfile.AllowsModule("command"))
        {
            count = 0;
            return false;
        }

        DynamicMap map = SceneSingleton<DynamicMap>.i;
        if (map == null || map.selectedIcons == null || map.selectedIcons.Count == 0)
        {
            count = 0;
            if (progress.Count > 0) progress.Clear();
            return false;
        }

        Sample(map);
        return count > 0;
    }

    protected override void LateUpdate()
    {
        base.LateUpdate();
        DynamicMap map = SceneSingleton<DynamicMap>.i;
        if (MapRoot != null && map != null && map.mapImage != null &&
            MapRoot.parent == map.mapImage.transform && map.mapImage.transform.childCount > 1 &&
            MapRoot.GetSiblingIndex() != 1)
        {
            MapRoot.SetSiblingIndex(1);
        }
    }

    private void Sample(DynamicMap dynamicMap)
    {
        if (Time.unscaledTime < nextSample) return;
        nextSample = Time.unscaledTime + Refresh;

        if (progress.Count > MaxShown)
        {
            staleUnits.Clear();
            foreach (Unit tracked in progress.Keys)
                if (tracked == null || tracked.disabled) staleUnits.Add(tracked);
            for (int i = 0; i < staleUnits.Count; i++) progress.Remove(staleUnits[i]);
            staleUnits.Clear();
        }

        count = 0;
        ulong hash = 14695981039346656037UL;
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
                    if (GameRefs.GroundPathingRefs.GroundVehicleCommandedDestinationRef != null &&
                        !GameRefs.GroundPathingRefs.GroundVehicleCommandedDestinationRef(vehicle))
                        continue;
                    to = vehicle.GetDestination();
                }
            }

            GlobalPosition at = unit.GlobalPosition();
            progress.TryGetValue(unit, out OrderProgress way);
            OrderRoute state = way.Step(at.x, at.z, to.x, to.z, Time.timeSinceLevelLoad);
            progress[unit] = way;
            if (state == OrderRoute.Arrived) continue;
            bool stuck = state == OrderRoute.Stuck;
            routes[count++] = (at.x, at.z, to.x, to.z, stuck);
            hash = Mix(hash, (ulong)(uint)Mathf.RoundToInt(at.x));
            hash = Mix(hash, (ulong)(uint)Mathf.RoundToInt(at.z));
            hash = Mix(hash, (ulong)(uint)Mathf.RoundToInt(to.x));
            hash = Mix(hash, (ulong)(uint)Mathf.RoundToInt(to.z));
            hash = Mix(hash, stuck ? 1UL : 0UL);
        }
        routeHash = (int)(hash ^ (hash >> 32));
    }

    protected override void Populate(in TacticalMapViewport viewport, AvQuadBuffer buf, float px)
    {
        Rgba info = ToRgba(AvTheme.RailInfo, 0.9f);
        Rgba caution = ToRgba(AvTheme.RailCaution, 0.9f);
        float lineW = 1.6f * px;
        float crossW = 1.8f * px;
        float r = 4f * px;

        // Twice over: the stopped ones last, or the lines of the rest of a column bury them.
        for (int pass = 0; pass < 2; pass++)
        {
            for (int i = 0; i < count; i++)
            {
                var route = routes[i];
                if (route.Stuck != (pass == 1)) continue;
                if (!viewport.TryProject(route.X, route.Z, out float fx, out float fy) ||
                    !viewport.TryProject(route.ToX, route.ToZ, out float tx, out float ty))
                    continue;

                Rgba ink = route.Stuck ? caution : info;
                float dx = tx - fx, dy = ty - fy;
                float dist = Mathf.Sqrt(dx * dx + dy * dy);
                if (dist > 14f * px)
                {
                    float inv = 1f / dist;
                    AvStrokes.Line(buf, fx + dx * inv * (10f * px), fy + dy * inv * (10f * px), tx, ty, lineW, ink);
                }
                AvStrokes.Line(buf, tx - r, ty - r, tx + r, ty + r, crossW, ink);
                AvStrokes.Line(buf, tx - r, ty + r, tx + r, ty - r, crossW, ink);
            }
        }
    }

    private static Rgba ToRgba(Color c, float alpha) => new Rgba(c.r, c.g, c.b, alpha);

    private static ulong Mix(ulong h, ulong v) => (h ^ v) * 1099511628211UL;
}
