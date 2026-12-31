using System;
using Unity.Collections;
using Unity.Jobs;
using UnityEngine;

namespace BoscaliSummer.Core.Game;

/// <summary>Single raycast specification for <see cref="BatchRaycastService"/>.</summary>
public readonly struct RaycastRequest
{
    public readonly Vector3 Origin;
    public readonly Vector3 Direction;
    public readonly float MaxDistance;
    public readonly int LayerMask;
    public readonly QueryTriggerInteraction TriggerInteraction;
    public readonly bool HitBackfaces;

    public RaycastRequest(
        Vector3 origin,
        Vector3 direction,
        float maxDistance,
        int layerMask,
        QueryTriggerInteraction triggerInteraction = QueryTriggerInteraction.Ignore,
        bool hitBackfaces = false)
    {
        Origin = origin;
        Direction = direction;
        MaxDistance = maxDistance;
        LayerMask = layerMask;
        TriggerInteraction = triggerInteraction;
        HitBackfaces = hitBackfaces;
    }

    internal RaycastCommand ToCommand()
    {
        float distance = float.IsFinite(MaxDistance) && MaxDistance > 0f ? MaxDistance : 0f;
        Vector3 origin = Origin;
        Vector3 direction = Direction;
        if (!float.IsFinite(origin.x) || !float.IsFinite(origin.y) || !float.IsFinite(origin.z))
        {
            origin = Vector3.zero;
            distance = 0f;
        }
        if (!float.IsFinite(direction.x) || !float.IsFinite(direction.y) || !float.IsFinite(direction.z) ||
            direction.sqrMagnitude <= 1e-12f)
        {
            direction = Vector3.down;
            distance = 0f;
        }
        var parameters = new QueryParameters(LayerMask, false, TriggerInteraction, HitBackfaces);
        return new RaycastCommand(origin, direction, parameters, distance);
    }
}

/// <summary>
/// Pools persistent <see cref="NativeArray{T}"/> buffers for Unity 6 <see cref="RaycastCommand.ScheduleBatch"/>
/// using the non-obsolete <see cref="QueryParameters"/> overload. Main thread only.
/// </summary>
public static class BatchRaycastService
{
    public const int MaxBatchSize = 2048;
    private const int InitialCapacity = 64;

    private static NativeArray<RaycastCommand> commands;
    private static NativeArray<RaycastHit> results;
    private static JobHandle pendingHandle;
    private static bool hasPending;
    private static int pendingCount;

    static BatchRaycastService()
    {
        Application.quitting += DisposeAll;
    }

    public static bool IsPending => hasPending;

    /// <summary>
    /// Executes a batch of raycasts synchronously on worker threads (chunked at <see cref="MaxBatchSize"/>)
    /// and copies results into <paramref name="hits"/>. Returns the number of hits written.
    /// </summary>
    public static int ExecuteBatch(ReadOnlySpan<RaycastRequest> requests, Span<RaycastHit> hits, int minPerJob = 16)
    {
        int total = System.Math.Min(requests.Length, hits.Length);
        if (total <= 0) return 0;

        CompletePending();
        int batchMin = System.Math.Max(1, minPerJob);
        int written = 0;
        while (written < total)
        {
            int count = System.Math.Min(MaxBatchSize, total - written);
            ScheduleInternal(requests.Slice(written, count), batchMin);
            written += CompleteInternal(hits.Slice(written, count));
        }
        return written;
    }

    /// <summary>
    /// Schedules up to <see cref="MaxBatchSize"/> raycasts asynchronously. Any prior in-flight batch is completed
    /// first so pooled native buffers remain race-free.
    /// </summary>
    public static JobHandle Schedule(ReadOnlySpan<RaycastRequest> requests, int minPerJob = 16)
    {
        CompletePending();
        int count = System.Math.Min(MaxBatchSize, requests.Length);
        if (count <= 0) return default;
        return ScheduleInternal(requests.Slice(0, count), System.Math.Max(1, minPerJob));
    }

    /// <summary>Completes any scheduled batch and copies hits into <paramref name="hits"/>.</summary>
    public static int Complete(Span<RaycastHit> hits)
    {
        if (!hasPending) return 0;
        return CompleteInternal(hits);
    }

    /// <summary>Completes any in-flight job and disposes all pooled native buffers.</summary>
    public static void DisposeAll()
    {
        CompletePending();
        if (commands.IsCreated) commands.Dispose();
        if (results.IsCreated) results.Dispose();
        commands = default;
        results = default;
    }

    private static JobHandle ScheduleInternal(ReadOnlySpan<RaycastRequest> requests, int minPerJob)
    {
        int count = requests.Length;
        EnsureCapacity(count);
        for (int i = 0; i < count; i++)
            commands[i] = requests[i].ToCommand();

        NativeArray<RaycastCommand> cmdView = commands.GetSubArray(0, count);
        NativeArray<RaycastHit> hitView = results.GetSubArray(0, count);
        pendingHandle = RaycastCommand.ScheduleBatch(cmdView, hitView, minPerJob, 1, default);
        pendingCount = count;
        hasPending = true;
        return pendingHandle;
    }

    private static int CompleteInternal(Span<RaycastHit> hits)
    {
        int count = System.Math.Min(pendingCount, hits.Length);
        try
        {
            pendingHandle.Complete();
            for (int i = 0; i < count; i++)
                hits[i] = results[i];
            return count;
        }
        finally
        {
            hasPending = false;
            pendingCount = 0;
        }
    }

    private static void CompletePending()
    {
        if (!hasPending) return;
        try
        {
            pendingHandle.Complete();
        }
        finally
        {
            hasPending = false;
            pendingCount = 0;
        }
    }

    private static void EnsureCapacity(int needed)
    {
        if (commands.IsCreated && results.IsCreated && commands.Length >= needed && results.Length >= needed)
            return;

        CompletePending();
        int capacity = InitialCapacity;
        while (capacity < needed && capacity < MaxBatchSize) capacity <<= 1;
        if (capacity > MaxBatchSize) capacity = MaxBatchSize;

        if (commands.IsCreated) commands.Dispose();
        if (results.IsCreated) results.Dispose();
        commands = new NativeArray<RaycastCommand>(capacity, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
        results = new NativeArray<RaycastHit>(capacity, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
    }
}
