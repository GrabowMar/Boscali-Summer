using System;
using System.Collections.Generic;

namespace BoscaliSummer.Core.State;

public enum UnitControlKind : byte
{
    None = 0,
    GroundVehicle = 1,
    Ship = 2,
    Emplacement = 3,
    Aircraft = 4
}

public readonly struct UnitControlAction
{
    public readonly bool Available;
    public readonly bool IsRelease;
    public readonly UnitControlKind Kind;
    public readonly string Label;
    public readonly string Reason;

    public UnitControlAction(bool available, bool isRelease, UnitControlKind kind, string label, string reason = null)
    {
        Available = available;
        IsRelease = isRelease;
        Kind = kind;
        Label = label ?? string.Empty;
        Reason = reason ?? string.Empty;
    }

    public static UnitControlAction Unavailable(string reason = null) =>
        new UnitControlAction(false, false, UnitControlKind.None, string.Empty, reason);
}

internal static class UnitControlState
{
    internal interface IHandler
    {
        bool Available { get; }
        bool IsPossessing { get; }
        bool IsPossessingSurfaceUnit { get; }
        bool IsTransitioning { get; }
        bool IsFireControlMapActive { get; }
        Unit ControlledUnit { get; }
        PersistentID ControlledId { get; }
        UnitControlKind ControlledKind { get; }
        string ControlledName { get; }

        bool IsUnitPossessed(PersistentID id);
        string GetPossessorName(PersistentID id);
        bool TryGetMapAction(Unit unit, out UnitControlAction action);
        bool RequestPossess(Unit unit);
        void ReleaseControl(string reason);
        void NotifyExternalControlEntered(string owner);
        bool TryConsumeFireControlMapClick(GlobalPosition worldPos, Unit clickedUnit);
        bool IsDirectControlKeyActive();
        void HoldHomeAircraft(bool on);
        bool IsHeldBy(PersistentID id, NuclearOption.Networking.Player player);
        bool HoldsAnother(PersistentID id, NuclearOption.Networking.Player player);
        bool IsWeaponChosen(Weapon weapon);
        void ReturnHomeAircraft();
        void ShowBeast(BeastHud beast);
        UnitOrderProblem OrderProblem(UnitDefinition unit, Airbase at);
        UnitOrderProblem OrderUnit(UnitDefinition unit, Airbase at);
    }

    private static IHandler handler;
    private static bool transitioningFlag;
    private static bool fireControlMapFlag;

    public static event Action<UnitControlKind> LocalPossessionEntered;

    // The host runs the battle from a game-master view: it may take over surface units of any side, and leaving one goes back to
    // that view instead of the cockpit.
    public static bool GameMaster;

    // Units under a game master's orders. They count as possessed, so whatever else steers the AI leaves them alone.
    public static readonly HashSet<PersistentID> Commanded = new HashSet<PersistentID>();

    private static IHandler ActiveHandler()
    {
        IHandler current = handler;
        if (current == null) return null;
        if (current is UnityEngine.Object unityObj && unityObj == null) return null;
        return current;
    }

    public static bool Available
    {
        get
        {
            IHandler current = ActiveHandler();
            return current != null && current.Available;
        }
    }

    public static bool IsPossessing
    {
        get
        {
            IHandler current = ActiveHandler();
            return current != null && current.IsPossessing;
        }
    }

    public static bool IsPossessingSurfaceUnit
    {
        get
        {
            IHandler current = ActiveHandler();
            return current != null && current.IsPossessingSurfaceUnit;
        }
    }

    public static bool IsTransitioning
    {
        get
        {
            if (transitioningFlag) return true;
            IHandler current = ActiveHandler();
            return current != null && current.IsTransitioning;
        }
    }

    public static bool IsFireControlMapActive
    {
        get
        {
            if (fireControlMapFlag) return true;
            IHandler current = ActiveHandler();
            return current != null && current.IsFireControlMapActive;
        }
    }

    public static Unit ControlledUnit
    {
        get
        {
            IHandler current = ActiveHandler();
            if (current == null) return null;
            Unit unit = current.ControlledUnit;
            return unit != null ? unit : null;
        }
    }

    public static PersistentID ControlledId
    {
        get
        {
            IHandler current = ActiveHandler();
            return current != null ? current.ControlledId : PersistentID.None;
        }
    }

    public static UnitControlKind ControlledKind
    {
        get
        {
            IHandler current = ActiveHandler();
            return current != null ? current.ControlledKind : UnitControlKind.None;
        }
    }

    public static string ControlledName
    {
        get
        {
            IHandler current = ActiveHandler();
            return current != null ? (current.ControlledName ?? string.Empty) : string.Empty;
        }
    }

    public static bool ShouldSuppressWingviewAndRadial => IsPossessingSurfaceUnit || IsTransitioning;

    public static void SetTransitioning(bool active) => transitioningFlag = active;

    public static void SetFireControlMapActive(bool active) => fireControlMapFlag = active;

    public static bool IsDirectControlKeyActive()
    {
        IHandler current = ActiveHandler();
        return current != null && current.IsDirectControlKeyActive();
    }

    public static bool IsUnitPossessed(PersistentID id)
    {
        if (!id.IsValid) return false;
        if (Commanded.Contains(id)) return true;
        IHandler current = ActiveHandler();
        return current != null && current.IsUnitPossessed(id);
    }

    public static string GetPossessorName(PersistentID id)
    {
        if (!id.IsValid) return string.Empty;
        IHandler current = ActiveHandler();
        return current != null ? (current.GetPossessorName(id) ?? string.Empty) : string.Empty;
    }

    public static bool TryGetMapAction(Unit unit, out UnitControlAction action)
    {
        IHandler current = ActiveHandler();
        if (unit == null || current == null)
        {
            action = UnitControlAction.Unavailable();
            return false;
        }
        return current.TryGetMapAction(unit, out action);
    }

    public static bool RequestPossess(Unit unit)
    {
        IHandler current = ActiveHandler();
        if (unit == null || current == null) return false;
        return current.RequestPossess(unit);
    }

    /// <summary>What keeps the local player from buying this vehicle or ship at this airfield now.</summary>
    public static UnitOrderProblem OrderProblem(UnitDefinition unit, Airbase at)
    {
        IHandler current = ActiveHandler();
        return current == null ? UnitOrderProblem.SwitchedOff : current.OrderProblem(unit, at);
    }

    /// <summary>Buys it from the local player's own money and puts them in control as soon as it is there.</summary>
    public static UnitOrderProblem OrderUnit(UnitDefinition unit, Airbase at)
    {
        IHandler current = ActiveHandler();
        return current == null ? UnitOrderProblem.SwitchedOff : current.OrderUnit(unit, at);
    }

    public static void ReleaseControl(string reason = null)
    {
        IHandler current = ActiveHandler();
        if (current != null) current.ReleaseControl(reason);
    }

    // Parks the local player's own aircraft in an orbit or hover while the player looks elsewhere. Again = from where it is now.
    public static void HoldHomeAircraft(bool on)
    {
        IHandler current = ActiveHandler();
        if (current != null) current.HoldHomeAircraft(on);
    }

    // Host: this player, and no other, drives the unit.
    public static bool IsHeldBy(PersistentID id, NuclearOption.Networking.Player player)
    {
        IHandler current = ActiveHandler();
        return current != null && player != null && current.IsHeldBy(id, player);
    }

    // Host: this player drives a unit other than this one.
    public static bool HoldsAnother(PersistentID id, NuclearOption.Networking.Player player)
    {
        IHandler current = ActiveHandler();
        return current != null && player != null && current.HoldsAnother(id, player);
    }

    // The player in control of this weapon's unit has chosen it. The host and that player's machine know. Do not go by
    // Turret.manual: unit control never sets it.
    public static bool IsWeaponChosen(Weapon weapon)
    {
        IHandler current = ActiveHandler();
        return current != null && weapon != null && current.IsWeaponChosen(weapon);
    }

    // Host: hands the local player's aircraft to the AI, so that they can be given another one.
    public static void ReturnHomeAircraft()
    {
        IHandler current = ActiveHandler();
        if (current != null) current.ReturnHomeAircraft();
    }

    // Draws the unit control HUD for a beast that the local player drives; null takes it away.
    public static void ShowBeast(BeastHud beast)
    {
        IHandler current = ActiveHandler();
        if (current != null) current.ShowBeast(beast);
    }

    public static void NotifyExternalControlEntered(string owner)
    {
        IHandler current = ActiveHandler();
        if (current != null) current.NotifyExternalControlEntered(owner ?? string.Empty);
    }

    public static void NotifyLocalPossessionEntered(UnitControlKind kind) =>
        LocalPossessionEntered?.Invoke(kind);

    public static bool TryConsumeFireControlMapClick(GlobalPosition worldPos, Unit clickedUnit)
    {
        IHandler current = ActiveHandler();
        if (current == null) return false;
        Unit safeClicked = clickedUnit != null ? clickedUnit : null;
        return current.TryConsumeFireControlMapClick(worldPos, safeClicked);
    }

    public static void Bind(IHandler service)
    {
        handler = service;
    }

    public static void Unbind()
    {
        handler = null;
        Reset();
    }

    public static void Reset()
    {
        transitioningFlag = false;
        fireControlMapFlag = false;
        GameMaster = false;
        Commanded.Clear();
    }

    public static void ResetForScene() => Reset();

    public static void ClearBindings()
    {
        Unbind();
        LocalPossessionEntered = null;
    }
}
