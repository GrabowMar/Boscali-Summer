namespace BoscaliSummer.Core.State;

internal static class Ex3ControlState
{
    internal static readonly StateSlot<IEx3ControlPort> Slot = new StateSlot<IEx3ControlPort>("Aircraft.Ex3Control");

    public static bool IsEx3(uint unitId)
    {
        IEx3ControlPort port = Slot.Current;
        return port != null && unitId != 0 && port.IsEx3(unitId);
    }

    public static void OnPossess(uint unitId)
    {
        IEx3ControlPort port = Slot.Current;
        if (port != null && unitId != 0) port.OnPossess(unitId);
    }

    public static void OnRelease(uint unitId)
    {
        IEx3ControlPort port = Slot.Current;
        if (port != null && unitId != 0) port.OnRelease(unitId);
    }

    public static void SetControllerPeer(uint unitId, ulong peerKey)
    {
        IEx3ControlPort port = Slot.Current;
        if (port != null && unitId != 0) port.SetControllerPeer(unitId, peerKey);
    }

    public static bool IsAuthorizedPeer(uint unitId, ulong peerKey)
    {
        IEx3ControlPort port = Slot.Current;
        return port != null && unitId != 0 && peerKey != 0 && port.IsAuthorizedPeer(unitId, peerKey);
    }

    public static void SubmitInput(uint unitId, in Ex3AbilityInput input)
    {
        IEx3ControlPort port = Slot.Current;
        if (port != null && unitId != 0) port.SubmitInput(unitId, in input);
    }

    public static bool TryGetTelemetry(uint unitId, out Ex3Telemetry telemetry)
    {
        IEx3ControlPort port = Slot.Current;
        if (port != null && unitId != 0) return port.TryGetTelemetry(unitId, out telemetry);
        telemetry = default;
        return false;
    }

    public static bool TryGetDriveOverride(uint unitId, out Ex3DriveOverride driveOverride)
    {
        IEx3ControlPort port = Slot.Current;
        if (port != null && unitId != 0) return port.TryGetDriveOverride(unitId, out driveOverride);
        driveOverride = default;
        return false;
    }

    public static void ResetForScene() { }

    public static void ClearBindings() => Slot.Unbind();
}
