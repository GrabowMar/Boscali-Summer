using System.Text;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Core.Ai.Flight.Limits;

internal enum ConstraintId : byte { None, Collision, Terrain, Envelope, Gcas, Authority }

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

    public string Describe()
    {
        var sb = new StringBuilder();
        if (BankBy != ConstraintId.None) sb.Append($"BANK {BankBy} {BankAllowed:0}/{BankRequested:0} ");
        if (NzBy != ConstraintId.None) sb.Append($"NZ {NzBy} {NzAllowed:0.0}/{NzRequested:0.0} ");
        if (VerticalBy != ConstraintId.None) sb.Append($"VERT {VerticalBy} ");
        if (SpeedBy != ConstraintId.None) sb.Append($"SPD {SpeedBy} ");
        if (CollisionActive) sb.Append("COLL ");
        if (GcasActive) sb.Append("GCAS");
        return sb.ToString().TrimEnd();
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
