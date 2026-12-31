using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Core.State;

internal enum Ex3FlightMode : byte
{
    Walk = 0,
    Hover = 1,
    Cruise = 2,
    Jump = 3,
    Dash = 4,
    Slide = 5,
    Slam = 6,
    Overheated = 7,
}

[Flags]
internal enum Ex3ActionFlags : ushort
{
    None = 0,
    JumpHeld = 1 << 0,
    JumpPressed = 1 << 1,
    DashPressed = 1 << 2,
    BoostHeld = 1 << 3,
    CrouchHeld = 1 << 4,
    SlamPressed = 1 << 5,
    DeflectorPressed = 1 << 6,
    HoverTogglePressed = 1 << 7,
    CruiseTogglePressed = 1 << 8,
}

internal struct Ex3AbilityInput
{
    public float MoveForward;
    public float MoveRight;
    public float LookYawDeg;
    public float LookPitchDeg;
    public Vec3 AimDir;
    public Ex3ActionFlags Flags;
    public uint Seq;
}

internal struct Ex3Telemetry
{
    public bool Valid;
    public bool Overheated;
    public bool DeflectorActive;
    public bool Grounded;
    public Ex3FlightMode Mode;
    public float Fuel01;
    public float Heat01;
    public float DashCooldown01;
    public float DeflectorCooldown01;
    public float AglMeters;
    public float SpeedMps;
    public float FovKickDeg;
    public float ShakeStrength;
    public byte DashCharges;
    public byte MaxDashCharges;
    public uint ShakeSeq;
}

internal struct Ex3DriveOverride
{
    public bool SuppressGroundDrive;
    public bool SuppressStationarySleep;
    public bool SkipUprightTorque;
    public bool ForceWake;
    public bool ClearSuspensionRay;
    public float PivotHeightOffsetM;
}

internal interface IEx3ControlPort
{
    bool IsEx3(uint unitId);
    void OnPossess(uint unitId);
    void OnRelease(uint unitId);
    void SetControllerPeer(uint unitId, ulong peerKey);
    bool IsAuthorizedPeer(uint unitId, ulong peerKey);
    void SubmitInput(uint unitId, in Ex3AbilityInput input);
    bool TryGetTelemetry(uint unitId, out Ex3Telemetry telemetry);
    bool TryGetDriveOverride(uint unitId, out Ex3DriveOverride driveOverride);
}
