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
    public readonly Func<string> Detail; // lines under the label, as a gauge or a screen has them; null = none

    public OnFootThing(Transform at, float reach, Func<string> label, Action use, Func<string> detail = null)
    {
        At = at;
        Reach = reach;
        Label = label;
        Use = use;
        Detail = detail;
    }
}

// Keeps the walker in one place: on a chair, in a bunk, behind an eyepiece. Any step ends it, and they stand where they stood before.
internal readonly struct OnFootHold
{
    public readonly Vector3 Eye;    // world space
    public readonly float Yaw;      // degrees to look at first; NaN = as they looked
    public readonly float Fov;      // degrees of view; 0 = the usual ones, a few = an eyepiece
    public readonly string Rise;    // what the use key does with nothing else in reach

    public OnFootHold(Vector3 eye, float yaw = float.NaN, string rise = "STAND UP", float fov = 0f)
    {
        Eye = eye;
        Yaw = yaw;
        Rise = rise;
        Fov = fov;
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
        bool Held { get; }
        bool Begin(in OnFootStart start);
        void Hold(in OnFootHold hold);
        void Blink(float seconds);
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

    // Sitting, lying or behind an eyepiece.
    internal static bool Held => handler != null && handler.Held;

    internal static void Hold(in OnFootHold hold) => handler?.Hold(hold);

    // Shuts the walker's eyes for so long, to cover a cut or time that passes.
    internal static void Blink(float seconds) => handler?.Blink(seconds);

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
