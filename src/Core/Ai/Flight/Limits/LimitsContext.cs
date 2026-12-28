using System.Text;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Core.Ai.Flight.Limits;

internal enum ConstraintId : byte { None, Collision, Terrain, Envelope, Gcas, Authority }

/// <summary>
/// Says which safety limit cut the autopilot's bank, G, speed or climb this step; for bank and G it keeps the first limit
/// that acted, with the asked and allowed values.
/// </summary>
internal struct BindingReport
{
    public ConstraintId BankBy, NzBy, SpeedBy, VerticalBy;
    public float BankRequested, BankAllowed, NzRequested, NzAllowed;
    public bool GcasActive, CollisionActive;

    public void BindBank(ConstraintId by, float requested, float allowed)
    {
        if (BankBy != ConstraintId.None) return;
        BankBy = by;
        BankRequested = requested;
        BankAllowed = allowed;
    }

    public void BindNz(ConstraintId by, float requested, float allowed)
    {
        if (NzBy != ConstraintId.None) return;
        NzBy = by;
        NzRequested = requested;
        NzAllowed = allowed;
    }
}

internal struct LimitContext
{
    public float FloorY;
    public float NearFloorY;
    public bool HasNearFloor;
    public float Clearance;
    public float Aggression;
    public Vec3 CollisionBias;
}

internal sealed class TerrainFloor
{
    public static float FallRate = 15f;

    public float Value { get; private set; } = float.NaN;

    public float Update(float raw, float dt)
    {
        if (float.IsNaN(raw)) return Value;
        if (float.IsNaN(Value) || raw >= Value) Value = raw;
        else Value = System.Math.Max(raw, Value - FallRate * System.Math.Max(0f, dt));
        return Value;
    }
}
