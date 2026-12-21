using System;
using UnityEngine;

namespace BoscaliSummer.Core.State;

// Where a walk starts and what leaving it means: the owner (a mission set piece today) decides both.
internal readonly struct OnFootStart
{
    public readonly Vector3 Position;   // feet, world space
    public readonly float Yaw;          // degrees
    public readonly Transform Parent;   // carries the walker through origin shifts; null = the world origin
    public readonly string LeaveLabel;  // what the release key does on foot, for the key hints
    public readonly Action Leave;       // the release key on foot; null = the key does nothing

    public OnFootStart(Vector3 position, float yaw, Transform parent, string leaveLabel, Action leave)
    {
        Position = position;
        Yaw = yaw;
        Parent = parent;
        LeaveLabel = leaveLabel ?? string.Empty;
        Leave = leave;
    }
}

// The pilot on foot, in first person. Unit control runs it (Features/Wing): a unit it can take over is boarded with the
// use key, and releasing a unit boarded on foot puts the pilot back on foot beside it.
internal static class OnFootState
{
    internal interface IHandler
    {
        bool Active { get; }
        bool Walking { get; }
        Vector3 Feet { get; }
        bool Begin(in OnFootStart start);
        void End();
    }

    private static IHandler handler;

    internal static void Bind(IHandler service) => handler = service;

    internal static void Unbind(IHandler service)
    {
        if (ReferenceEquals(handler, service)) handler = null;
    }

    // A walk is on: the pilot is on foot, or aboard a unit boarded on foot.
    internal static bool Active => handler != null && handler.Active;

    // On foot right now, with the camera on the walker.
    internal static bool Walking => handler != null && handler.Walking;

    internal static Vector3 Feet => handler != null ? handler.Feet : Vector3.zero;

    // False when nothing runs walks (the Wing module is off) or the scene has no camera yet.
    internal static bool Begin(in OnFootStart start) => handler != null && handler.Begin(start);

    // Drops the walk; the caller puts the camera back where it wants it.
    internal static void End() => handler?.End();
}
