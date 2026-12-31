using System;
using System.Collections.Generic;
using BepInEx.Logging;
using UnityEngine;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Mission.Domain;

namespace BoscaliSummer.Features.Mission.Runtime;

/// <summary>
/// The core part of ARES: checks that only the host may use it, shows or removes its tabs, arms a tool and turns the click
/// on the map into a place and heading, and resets per mission.
/// </summary>
internal sealed partial class AresHost : MonoBehaviour, ISceneService
{
    internal const string PickOwner = "boscali.ares";
    internal static AresHost Active { get; private set; }

    private ManualLogSource log;

    private IMiscTab tabs;
    private bool available;
    public string Result { get; private set; } = "";
    internal bool CanUse => Host(out _);

    public void Configure(ManualLogSource logger, IMiscTab provider)
    {
        log = logger;
        tabs = provider;
    }

    private void OnEnable() => Active = this;

    internal string Say(string line)
    {
        Result = line ?? "";
        return Result;
    }

    private bool Host(out string refusal)
    {
        refusal = null;
        if (this == null || !ReferenceEquals(Active, this) || !isActiveAndEnabled || !GameAccess.IsServer())
            refusal = "ARES runs on the host only.";
        else if (!MissionProfile.AllowsModule("ares")) refusal = "ARES is switched off for this mission.";
        else if (NetworkSceneSingleton<Spawner>.i == null) refusal = "No mission is running.";
        return refusal == null;
    }

    // Installation precedes network startup. Register only for a live host session so
    // the MFD and the standalone window both rebuild on a change of authority.
    internal bool RefreshAccess()
    {
        bool allowed = CanUse;
        if (allowed == available) return allowed;
        if (allowed)
        {
            available = true;
            MiscTabRegistry.Add(tabs);
        }
        else ResetForScene();
        return allowed;
    }

    public void ResetForScene()
    {
        available = false;
        MiscTabRegistry.Remove(tabs);
        StopAllCoroutines();
        Disarm();
        Result = "";
        confirmClearUntil = 0f;
        lastHeading = 0f;
        copies.Clear();
        ForgetOrders();
        batches.Clear();
        edits.Clear();
        catalogs.Clear();
        allCatalog = null;
        munitions = null;
        recentPicks.Clear();
        ResetCheats();
    }

    private void OnDisable()
    {
        if (ReferenceEquals(Active, this)) Active = null;
        ResetForScene();
    }

    private void OnDestroy()
    {
        tabs = null;
        log = null;
    }

    private void Update()
    {
        if (!RefreshAccess()) return;
        if (confirmClearUntil > 0f && (!ConfirmingClear || MapTool.CancelPressed())) CancelPick();
        TickPick();
        TickOrders();
        TickCheats();
    }

    private void FixedUpdate()
    {
        if (AresCheats.Boost && CanUse) FixedCheats();
    }

    // The tool a button arms and the one it shows as armed are compared by these names; players never read them translated.
    internal const string PickPlace = "PLACE", PickStrike = "STRIKE", PickFire = "FIRE", PickLevel = "LEVEL", PickCast = "CAST",
        PickTeleport = "TELEPORT ME", PickSa74 = "SA74 LAUNCH",
        PickRepairArea = "REPAIR AREA", PickRearmArea = "REARM AREA", PickDestroyArea = "DESTROY AREA", PickDeleteArea = "DELETE AREA";

    private Action<GlobalPosition, float> onPick;
    private bool pickRepeat, pickDown;
    private int armedFrame;
    private Vector2 downScreen;
    private GlobalPosition downWorld;
    private float lastHeading;
    public string PickLabel { get; private set; }

    public bool Armed => onPick != null;
    internal float Heading => lastHeading;

    // The live editor is open. Over the world it resolves the clicks itself; with the map up, the map path below runs.
    internal bool EditorOpen;
    internal bool InWorld => EditorOpen && !DynamicMap.mapMaximized;

    private string Arm(string label, string prompt, bool repeat, Action<GlobalPosition, float> pick)
    {
        if (!Host(out string refusal)) return Say(refusal);
        if (InWorld) prompt = prompt.Replace("Right-click", "Click").Replace("right-drag", "drag");
        else
        {
            var map = SceneSingleton<DynamicMap>.i;
            if (map == null) return Say("No map.");
            if (!MapPicker.TryArm(PickOwner, MapPicker.GestureRight, prompt)) return Say("The map is busy with another pick. Finish or cancel it first.");
            if (!DynamicMap.mapMaximized) map.Maximize();
        }
        confirmClearUntil = 0f;
        onPick = pick;
        pickRepeat = repeat;
        pickDown = false;
        armedFrame = Time.frameCount;
        PickLabel = label;
        return Say(prompt);
    }

    public void CancelPick()
    {
        if (confirmClearUntil > 0f)
        {
            confirmClearUntil = 0f;
            Say("Clear cancelled.");
            return;
        }
        if (!Armed) return;
        Disarm();
        Say("Map action cancelled.");
    }

    private void Disarm()
    {
        onPick = null;
        pickRepeat = false;
        pickDown = false;
        PickLabel = null;
        MapPicker.Disarm(PickOwner);
    }

    private void TickPick()
    {
        if (onPick == null) return;
        if (InWorld)
        {
            MapPicker.Disarm(PickOwner);
            return;
        }
        // The map came up over the editor: the armed tool goes on there.
        if (EditorOpen && !MapPicker.IsOwner(PickOwner)) MapPicker.TryArm(PickOwner, MapPicker.GestureRight, Result);
        var map = SceneSingleton<DynamicMap>.i;
        if (map == null || !DynamicMap.mapMaximized || !MapPicker.IsOwner(PickOwner) || MapTool.CancelPressed())
        {
            CancelPick();
            return;
        }
        if (Time.frameCount <= armedFrame + 1) return;
        if (Input.GetMouseButtonDown(MapTool.Button) && !MapControlRects.OverRects(Input.mousePosition) &&
            map.TryGetCursorCoordinates(out GlobalPosition at))
        {
            pickDown = true;
            downScreen = Input.mousePosition;
            downWorld = at;
        }
        if (!Input.GetMouseButtonUp(MapTool.Button) || !pickDown) return;
        pickDown = false;
        if (MapControlRects.OverRects(Input.mousePosition)) return;
        float heading = lastHeading;
        if (Placing && !MapTool.IsClick(downScreen, Input.mousePosition) && map.TryGetCursorCoordinates(out GlobalPosition up))
            heading = AresMath.HeadingFromDrag(up.x - downWorld.x, up.z - downWorld.z, lastHeading);
        Resolve(downWorld, heading, pickRepeat);
    }

    // Runs the armed tool at a point. "keep" leaves it armed for the next one.
    internal void Resolve(GlobalPosition at, float heading, bool keep)
    {
        if (onPick == null) return;
        lastHeading = heading;
        Action<GlobalPosition, float> pick = onPick;
        if (!keep) Disarm();
        try { pick(at, heading); }
        catch (Exception error)
        {
            Say("Failed: " + error.Message);
            log?.LogWarning("[Ares] pick action failed: " + error);
        }
    }

    internal static Vector3 Ground(GlobalPosition at, out bool water)
    {
        Vector3 local = at.ToLocalPosition();
        var origin = new Vector3(local.x, Mathf.Max(local.y, Datum.LocalSeaY) + 9000f, local.z);
        if (Physics.Raycast(origin, Vector3.down, out RaycastHit hit, origin.y - Datum.LocalSeaY, PhysicsLayers.StaticsMask) && hit.point.y > Datum.LocalSeaY + 0.5f)
        {
            water = false;
            return hit.point;
        }
        water = true;
        return new Vector3(local.x, Datum.LocalSeaY, local.z);
    }

    internal static float GroundY(Vector3 local) => Ground(local.ToGlobalPosition(), out _).y;

    internal static FactionHQ SideHq(int side)
    {
        switch (side)
        {
            case 0:
            case 1:
                foreach (FactionHQ hq in FactionRegistry.GetAllHQs())
                    if (PortraitFactions.Of(hq) == side) return hq;
                return null;
            case 2: return FactionRegistry.HqFromName(SideNames.Pmc);
            case 3: return FactionRegistry.HqFromName(SideNames.Pirates);
            default: return null;
        }
    }

    internal static bool LocalAircraft(out Aircraft aircraft) => GameManager.GetLocalAircraft(out aircraft) && aircraft != null;

    private static void Remove(Unit unit) => MissionUnitOps.DespawnUnit(unit);
}
