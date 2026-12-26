using System;
using System.Collections.Generic;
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
    public readonly Unit Aboard;        // the ship walked on, which is not offered for boarding; null ashore
    public readonly float Step;         // metres the walker steps up; it lifts itself by as much at every move, so a low lintel wants a small one

    public OnFootStart(Vector3 position, float yaw, Transform parent, string leaveLabel, Action leave, Unit aboard = null, float step = .45f)
    {
        Position = position;
        Yaw = yaw;
        Parent = parent;
        LeaveLabel = leaveLabel ?? string.Empty;
        Leave = leave;
        Aboard = aboard;
        Step = step;
    }
}

// Something the use key works on foot: a door, a switch, a cockpit to climb into.
internal sealed class OnFootThing
{
    public readonly Transform At;
    public readonly float Reach;        // metres from the eye
    public readonly Func<string> Label; // shown behind the use key; more than one line is something to read; null = nothing to do with it now
    public readonly Action Use;

    public OnFootThing(Transform at, float reach, Func<string> label, Action use)
    {
        At = at;
        Reach = reach;
        Label = label;
        Use = use;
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

    // What can be used; owners add theirs and take them out again.
    internal static readonly List<OnFootThing> Things = new List<OnFootThing>();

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

    public static void ResetForScene()
    {
        End();
        Things.Clear();
    }

    public static void ClearBindings()
    {
        handler = null;
        Things.Clear();
    }
}
