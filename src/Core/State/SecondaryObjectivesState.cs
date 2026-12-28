using System;
using System.Collections.Generic;

namespace BoscaliSummer.Core.State;

internal enum ObjectiveFamily : byte { Unknown, Control, Strike, AirCover, Electronic, Insertion, Recovery, Reconnaissance, Logistics }
internal enum ObjectiveAsset : byte { Unknown, Base, GroundVehicle, Aircraft, Personnel, Site }
internal enum ObjectiveContact : byte { Unavailable, Fixed, Known, LastKnown, Lost }
internal enum ObjectiveLifecycle : byte { Offered, Active, Completed, Expired, Cancelled }
internal enum ObjectivePhaseStatus : byte { Pending, Current, Done }
internal enum ObjectiveAllegiance : byte { Unknown, Friendly, Hostile, Neutral }
internal enum FocusRole : byte { None = 0, Assault = 1, Defend = 2, Recon = 3 }

internal sealed class SortieLink
{
    public const int MaximumPlace = 40;

    public int OperationId { get; }
    public FocusRole Role { get; }
    public string Place { get; }
    public bool OperationLive { get; }
    public bool SiteKnown { get; }
    public float X { get; }
    public float Z { get; }
    public float Radius { get; }
    public bool WingCounts { get; }

    public SortieLink(int operationId, FocusRole role, string place, bool operationLive, bool siteKnown,
        float x, float z, float radius, bool wingCounts)
    {
        OperationId = operationId;
        Role = role;
        Place = place == null ? string.Empty : place.Length > MaximumPlace ? place.Substring(0, MaximumPlace) : place;
        OperationLive = operationLive;
        SiteKnown = siteKnown;
        X = x;
        Z = z;
        Radius = radius;
        WingCounts = wingCounts;
    }
}

internal sealed class ObjectivePhase
{
    public byte Id { get; }
    public string Title { get; }
    public string Condition { get; }
    public ObjectivePhaseStatus Status { get; }
    public float Progress { get; }

    public ObjectivePhase(byte id, string title, string condition, ObjectivePhaseStatus status, float progress = 0f)
    {
        Id = id;
        Title = title ?? string.Empty;
        Condition = condition ?? string.Empty;
        Status = status;
        Progress = progress;
    }
}

internal sealed class ObjectiveTasking
{
    public ObjectiveFamily Family { get; }
    public ObjectiveAsset Asset { get; }
    public ObjectiveContact Contact { get; }
    public float ContactAgeSeconds { get; }
    public string NextAction { get; }
    public string Blocker { get; }
    public string Effect { get; }
    public ObjectivePhase[] Phases { get; }
    public ObjectiveLifecycle Lifecycle { get; }
    public string AbortConsequence { get; }
    public ObjectiveAllegiance Allegiance { get; }
    public int SubjectId { get; }

    public int CurrentPhase
    {
        get
        {
            for (int i = 0; i < Phases.Length; i++)
                if (Phases[i].Status == ObjectivePhaseStatus.Current) return i;
            return -1;
        }
    }

    public ObjectiveTasking(ObjectiveFamily family, ObjectiveAsset asset, ObjectiveContact contact, float contactAgeSeconds,
        string nextAction, string blocker, string effect, ObjectivePhase[] phases, ObjectiveLifecycle lifecycle = ObjectiveLifecycle.Active,
        string abortConsequence = "", ObjectiveAllegiance allegiance = ObjectiveAllegiance.Unknown, int subjectId = -1)
    {
        SubjectId = subjectId;
        Family = family;
        Asset = asset;
        Contact = contact;
        ContactAgeSeconds = contactAgeSeconds;
        NextAction = nextAction ?? string.Empty;
        Blocker = blocker ?? string.Empty;
        Effect = effect ?? string.Empty;
        Phases = phases ?? Array.Empty<ObjectivePhase>();
        Lifecycle = lifecycle;
        AbortConsequence = abortConsequence ?? string.Empty;
        Allegiance = allegiance;
    }
}

/// <summary>One side task as map and HUD show it: title, target, progress, time left, money and XP reward, marker and who accepted it.</summary>
internal sealed class SecondaryObjectiveView
{
    public int Id { get; }
    public string Title { get; }
    public string Description { get; }
    public string Target { get; }
    public string Status { get; }
    public string Reward { get; }
    public float Progress { get; }
    public float SecondsRemaining { get; }
    public int Money { get; }
    public int Xp { get; }
    public bool IsComplete { get; }
    public bool IsOffered { get; }
    public bool IsActive { get; }
    public bool HasMarker { get; }
    public float X { get; }
    public float Y { get; }
    public float Z { get; }
    public float Radius { get; }
    public string AcceptedBy { get; }
    public ObjectiveTasking Tasking { get; }
    public SortieLink Link { get; }

    public SecondaryObjectiveView(int id, string title, string description, string target,
        string status, string reward, float progress, float secondsRemaining, int money, int xp, bool isComplete,
        bool isOffered = false, bool isActive = false, bool hasMarker = false, float x = 0f, float z = 0f, float radius = 0f,
        string acceptedBy = null)
        : this(id, title, description, target, status, reward, progress, secondsRemaining, money, xp, isComplete,
            isOffered, isActive, hasMarker, x, z, radius, acceptedBy, null)
    { }

    public SecondaryObjectiveView(int id, string title, string description, string target,
        string status, string reward, float progress, float secondsRemaining, int money, int xp, bool isComplete,
        bool isOffered, bool isActive, bool hasMarker, float x, float z, float radius, string acceptedBy, ObjectiveTasking tasking)
        : this(id, title, description, target, status, reward, progress, secondsRemaining, money, xp, isComplete,
            isOffered, isActive, hasMarker, x, z, radius, acceptedBy, tasking, null)
    { }

    public SecondaryObjectiveView(int id, string title, string description, string target,
        string status, string reward, float progress, float secondsRemaining, int money, int xp, bool isComplete,
        bool isOffered, bool isActive, bool hasMarker, float x, float z, float radius, string acceptedBy, ObjectiveTasking tasking,
        SortieLink link, float y = 0f)
    {
        Link = link;
        Id = id;
        Title = title;
        Description = description;
        Target = target;
        Status = status;
        Reward = reward;
        Progress = progress;
        SecondsRemaining = secondsRemaining;
        Money = money;
        Xp = xp;
        IsComplete = isComplete;
        IsOffered = isOffered;
        IsActive = isActive;
        HasMarker = hasMarker;
        X = x;
        Y = y;
        Z = z;
        Radius = radius;
        AcceptedBy = acceptedBy ?? string.Empty;
        Tasking = tasking;
    }
}

/// <summary>Gives map and HUD the list of side tasks and passes on accept, cancel and show-on-HUD requests; the Theater war contracts provide it.</summary>
internal static class SecondaryObjectivesState
{
    internal interface IView
    {
        IReadOnlyList<SecondaryObjectiveView> Objectives { get; }
        string Status { get; }
        int ActiveLimit { get; }
        bool IsFresh { get; }
        float SnapshotAgeSeconds { get; }
        int SelectedForHud { get; }
        bool IsActionPending { get; }
        string ActionResult { get; }
        void Refresh();
        void RequestAccept(int id);
        void RequestCancel(int id);
        void SelectForHud(int id);
    }

    private static IView view;

    public static bool Available => view != null;
    public static IReadOnlyList<SecondaryObjectiveView> Objectives => view?.Objectives ?? Array.Empty<SecondaryObjectiveView>();
    public static string Status => view != null ? view.Status : string.Empty;
    public static int ActiveLimit => view != null ? view.ActiveLimit : 0;
    public static bool IsFresh => view != null && view.IsFresh;
    public static float SnapshotAgeSeconds => view != null ? view.SnapshotAgeSeconds : float.MaxValue;
    public static int SelectedForHud => view != null ? view.SelectedForHud : -1;
    public static bool IsActionPending => view != null && view.IsActionPending;
    public static string ActionResult => view != null ? view.ActionResult : string.Empty;

    public static void Refresh() => view?.Refresh();
    public static void RequestAccept(int id) => view?.RequestAccept(id);
    public static void RequestCancel(int id) => view?.RequestCancel(id);
    public static void SelectForHud(int id) => view?.SelectForHud(id);

    public static void Bind(IView impl) => view = impl;
    public static void Unbind() => view = null;

    public static void ResetForScene()
    {
    }

    public static void ClearBindings() => Unbind();
}

internal readonly struct FrontlineTracePoint
{
    public readonly float X, Z;
    public FrontlineTracePoint(float x, float z) { X = x; Z = z; }
}

internal static class FrontlineTraceLimits
{
    public const int MaximumTraces = 64;
    public const int MaximumPoints = 4096 + MaximumTraces;
}
