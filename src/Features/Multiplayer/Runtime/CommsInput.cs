using System;
using System.Collections.Generic;
using NuclearOption.Networking;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Multiplayer.Runtime;

internal static class CommsIdentity
{
    private static string hashedFaction;
    private static int factionHash;

    public static int Faction(Player player)
    {
        string name = player != null && player.HQ != null && player.HQ.faction != null
            ? player.HQ.faction.factionName
            : null;
        if (string.IsNullOrEmpty(name)) return 0;
        if (!string.Equals(name, hashedFaction, StringComparison.Ordinal))
        {
            hashedFaction = name;
            factionHash = unchecked((int)Deterministic.HashString(name));
        }
        return factionHash;
    }

    public static string Name(Player player) =>
        player != null ? player.GetDisplayName(PlayerNameContext.Other) ?? "" : "";

    public static bool TryLocal(out Player player) =>
        GameManager.GetLocalPlayer<Player>(out player) && player != null;

    public static bool TryAircraft(ulong id, out Aircraft aircraft)
    {
        aircraft = null;
        if (id == PlayerIdentity.None || UnitRegistry.playerLookup == null) return false;
        foreach (Player player in UnitRegistry.playerLookup.Values)
        {
            if (player == null || PlayerIdentity.Of(player) != id) continue;
            aircraft = player.Aircraft;
            return aircraft != null && !aircraft.disabled;
        }
        return false;
    }
}

/// <summary>
/// Decides who owns the mouse on the open map: stops map panning while the player draws, and notices typing in chat or a
/// text field and a cursor over other panels.
/// </summary>
internal static class CommsInput
{
    internal static KeyCode DrawHoldKey = KeyCode.None;
    internal static bool GestureActive;

    private static readonly List<RaycastResult> hits = new List<RaycastResult>(16);
    private static PointerEventData pointer;
    private static EventSystem pointerSystem;
    private static GameObject cachedSelected;
    private static bool cachedSelectedIsInput;

    public static void Reset()
    {
        GestureActive = false;
        cachedSelected = null;
        cachedSelectedIsInput = false;
        pointer = null;
        pointerSystem = null;
        hits.Clear();
    }

    public static bool HoldMapPan()
    {
        if (!DynamicMap.mapMaximized || !MissionProfile.AllowsModule("comms")) return false;
        if (GestureActive) return true;
        if (!Input.GetMouseButton(0) && !Input.GetMouseButtonDown(0)) return false;

        return DrawHoldKey != KeyCode.None && Input.GetKey(DrawHoldKey);
    }

    public static bool Typing()
    {
        EventSystem events = EventSystem.current;
        GameObject selected = events != null ? events.currentSelectedGameObject : null;
        if (selected != cachedSelected)
        {
            cachedSelected = selected;
            cachedSelectedIsInput = selected != null && selected.TryGetComponent<TMP_InputField>(out _);
        }
        if (cachedSelectedIsInput && selected != null) return true;
        return ChatOpen();
    }

    public static bool OverForeignUi(DynamicMap map)
    {
        EventSystem events = EventSystem.current;
        if (events == null || map == null) return false;
        if (pointer == null || pointerSystem != events)
        {
            pointer = new PointerEventData(events);
            pointerSystem = events;
        }
        pointer.position = Input.mousePosition;
        hits.Clear();
        try
        {
            events.RaycastAll(pointer, hits);
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("CommsInput.RaycastAll", ex);
            return false;
        }
        if (hits.Count == 0) return false;
        GameObject top = hits[0].gameObject;
        if (top == null) return false;
        Transform mapImage = map.mapImage != null ? map.mapImage.transform : null;
        if (top == map.gameObject) return false;
        return mapImage == null || !top.transform.IsChildOf(mapImage);
    }

    private static bool ChatOpen() => CursorManager.GetFlag(CursorFlags.Chat);
}
