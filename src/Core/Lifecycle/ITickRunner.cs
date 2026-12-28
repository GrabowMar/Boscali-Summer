using System;

namespace BoscaliSummer.Core.Lifecycle;

[Flags]
internal enum TickMask : byte
{
    None = 0,
    Frame = 1 << 0,
    Late = 1 << 1,
    Physics = 1 << 2,
    All = Frame | Late | Physics,
}

internal enum TickPhase : byte
{
    Update = 0,
    LateUpdate = 1,
    FixedUpdate = 2,
}

internal enum NetRole : byte
{
    Any = 0,
    Server = 1,
    Client = 2,
}

/// <summary>Contract for a plain C# service whose Tick the core loop calls every Update frame, without a MonoBehaviour of its own.</summary>
internal interface ITickRunner
{
    void Tick(float dt);
}

internal interface ILateTickRunner
{
    void LateTick(float dt);
}

internal interface IFixedTickRunner
{
    void FixedTick(float fixedDt);
}

/// <summary>
/// Optional convenience base for plain C# services scheduled on <see cref="CoreLoop"/> without per-service MonoBehaviours.
/// </summary>
internal abstract class TickRunner : ITickRunner, ILateTickRunner, IFixedTickRunner, ISceneService
{
    public virtual void Tick(float dt) { }
    public virtual void LateTick(float dt) { }
    public virtual void FixedTick(float fixedDt) { }
    public virtual void ResetForScene() { }
}
