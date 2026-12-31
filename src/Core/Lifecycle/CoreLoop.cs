using System;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;

namespace BoscaliSummer.Core.Lifecycle;

internal readonly struct CoreLoopJobSnapshot
{
    public readonly string ModuleId;
    public readonly string Subsystem;
    public readonly string ReportKey;
    public readonly TickMask Mask;
    public readonly NetRole Role;
    public readonly float Interval;
    public readonly bool Allowed;
    public readonly long Calls;
    public readonly double TotalMs;
    public readonly double MaxMs;
    public readonly int Faults;
    public readonly double EmaMs;

    public CoreLoopJobSnapshot(
        string moduleId,
        string subsystem,
        string reportKey,
        TickMask mask,
        NetRole role,
        float interval,
        bool allowed,
        long calls,
        double totalMs,
        double maxMs,
        int faults,
        double emaMs = 0.0)
    {
        ModuleId = moduleId;
        Subsystem = subsystem;
        ReportKey = reportKey;
        Mask = mask;
        Role = role;
        Interval = interval;
        Allowed = allowed;
        Calls = calls;
        TotalMs = totalMs;
        MaxMs = maxMs;
        Faults = faults;
        EmaMs = emaMs;
    }
}

/// <summary>
/// Single root MonoBehaviour driving extension tick runners and periodic interval jobs across Update, LateUpdate,
/// and FixedUpdate with zero per-frame allocations, NetRole and MissionProfile gating, and fault isolation.
/// </summary>
internal sealed class CoreLoop : MonoBehaviour, ISceneService
{
    private sealed class Job
    {
        public string ModuleId;
        public string Subsystem;
        public string ReportKey;
        public TickMask Mask;
        public NetRole Role;
        public bool Unscaled;
        public float Interval;
        public float NextAt;
        public bool Allowed;
        public bool Retired;
        public long Calls;
        public long TotalTicks;
        public long MaxTicks;
        public double EmaTicks;
        public int Faults;
        public bool FaultLogged;
        public ITickRunner FrameRunner;
        public ILateTickRunner LateRunner;
        public IFixedTickRunner FixedRunner;
        public Action SimpleTick;
        public Action<float> DeltaTick;
    }

    private const double EmaAlpha = 0.1;

    private readonly List<Job> jobs = new List<Job>(32);
    private Job[] frameJobs = Array.Empty<Job>();
    private Job[] lateJobs = Array.Empty<Job>();
    private Job[] fixedJobs = Array.Empty<Job>();
    private bool dirty;
    private bool isServerCached;
    private bool cachedIsServer;
    private bool subscribedProfile;
    private float lastUnscaledTime = -1f;
    private float lastScaledTime = -1f;
    private float lastFrameDt;

    public static CoreLoop Live { get; private set; }
    public int JobCount => jobs.Count;
    internal bool ProfileTicks { get; set; }

    private void Awake()
    {
        Live = this;
        EnsureProfileSubscription();
    }

    private void OnEnable() => EnsureProfileSubscription();

    private void OnDisable() => RemoveProfileSubscription();

    private void OnDestroy()
    {
        RemoveProfileSubscription();
        ClearAll();
        if (ReferenceEquals(Live, this)) Live = null;
    }

    public void ResetForScene()
    {
        lastUnscaledTime = -1f;
        lastScaledTime = -1f;
        lastFrameDt = 0f;
        isServerCached = false;
        for (int i = 0; i < jobs.Count; i++)
        {
            Job job = jobs[i];
            job.NextAt = 0f;
            ResetJobStats(job, resetFaultLogged: true);
        }
    }

    internal CoreLoopJobSnapshot[] SnapshotJobs(bool resetStats = false)
    {
        int count = jobs.Count;
        if (count == 0) return Array.Empty<CoreLoopJobSnapshot>();

        double ticksToMs = 1000.0 / Stopwatch.Frequency;
        var result = new CoreLoopJobSnapshot[count];
        for (int i = 0; i < count; i++)
        {
            Job job = jobs[i];
            result[i] = BuildSnapshot(job, ticksToMs);
            if (resetStats)
                ResetJobStats(job, resetFaultLogged: false);
        }
        return result;
    }

    internal void SnapshotJobs(List<CoreLoopJobSnapshot> dest, bool resetStats = false)
    {
        if (dest == null) throw new ArgumentNullException(nameof(dest));
        dest.Clear();
        int count = jobs.Count;
        if (count == 0) return;

        double ticksToMs = 1000.0 / Stopwatch.Frequency;
        if (dest.Capacity < count) dest.Capacity = count;
        for (int i = 0; i < count; i++)
        {
            Job job = jobs[i];
            dest.Add(BuildSnapshot(job, ticksToMs));
            if (resetStats)
                ResetJobStats(job, resetFaultLogged: false);
        }
    }

    private static CoreLoopJobSnapshot BuildSnapshot(Job job, double ticksToMs) =>
        new CoreLoopJobSnapshot(
            job.ModuleId,
            job.Subsystem,
            job.ReportKey,
            job.Mask,
            job.Role,
            job.Interval,
            job.Allowed,
            job.Calls,
            job.TotalTicks * ticksToMs,
            job.MaxTicks * ticksToMs,
            job.Faults,
            job.EmaTicks * ticksToMs);

    private void Update()
    {
        float unscaledNow = Time.unscaledTime;
        float scaledNow = Time.timeSinceLevelLoad;
        float dt = lastScaledTime >= 0f && scaledNow >= lastScaledTime
            ? scaledNow - lastScaledTime
            : lastUnscaledTime >= 0f && unscaledNow >= lastUnscaledTime
                ? unscaledNow - lastUnscaledTime
                : 0f;
        lastUnscaledTime = unscaledNow;
        lastScaledTime = scaledNow;
        lastFrameDt = dt;
        StepUpdate(dt, unscaledNow, scaledNow);
    }

    private void LateUpdate() => StepLateUpdate(lastFrameDt);

    private void FixedUpdate() => StepFixedUpdate(Time.fixedDeltaTime);

    internal void StepUpdate(float dt, float unscaledNow, float scaledNow)
    {
        EnsureSchedules();
        if (jobs.Count == 0) return;
        bool isServer = RefreshIsServer();
        Job[] active = frameJobs;
        if (active.Length == 0) return;
        bool profile = ProfileTicks;

        for (int i = 0; i < active.Length; i++)
        {
            Job job = active[i];
            if (job.Retired || !job.Allowed || !MatchesRole(job.Role, isServer))
                continue;

            if (job.Interval > 0f)
            {
                float clock = job.Unscaled ? unscaledNow : scaledNow;
                if (clock < job.NextAt) continue;
                job.NextAt = clock + job.Interval;
            }

            RunFrameJob(job, dt, profile);
        }
    }

    internal void StepLateUpdate(float dt)
    {
        EnsureSchedules();
        Job[] active = lateJobs;
        if (active.Length == 0) return;
        bool isServer = isServerCached ? cachedIsServer : RefreshIsServer();
        bool profile = ProfileTicks;

        for (int i = 0; i < active.Length; i++)
        {
            Job job = active[i];
            if (job.Retired || !job.Allowed || !MatchesRole(job.Role, isServer))
                continue;

            RunFrameJob(job, dt, profile, TickPhase.LateUpdate);
        }
    }

    internal void StepFixedUpdate(float fixedDt)
    {
        EnsureSchedules();
        Job[] active = fixedJobs;
        if (active.Length == 0) return;
        bool isServer = isServerCached ? cachedIsServer : RefreshIsServer();
        bool profile = ProfileTicks;

        for (int i = 0; i < active.Length; i++)
        {
            Job job = active[i];
            if (job.Retired || !job.Allowed || !MatchesRole(job.Role, isServer))
                continue;

            RunFrameJob(job, fixedDt, profile, TickPhase.FixedUpdate);
        }
    }

    private void RunFrameJob(Job job, float dt, bool profile, TickPhase phase = TickPhase.Update)
    {
        long startTicks = profile ? Stopwatch.GetTimestamp() : 0L;
        try
        {
            switch (phase)
            {
                case TickPhase.LateUpdate:
                    if (job.LateRunner != null) job.LateRunner.LateTick(dt);
                    else if (job.DeltaTick != null) job.DeltaTick(dt);
                    else job.SimpleTick?.Invoke();
                    break;
                case TickPhase.FixedUpdate:
                    if (job.FixedRunner != null) job.FixedRunner.FixedTick(dt);
                    else if (job.DeltaTick != null) job.DeltaTick(dt);
                    else job.SimpleTick?.Invoke();
                    break;
                default:
                    if (job.FrameRunner != null) job.FrameRunner.Tick(dt);
                    else if (job.DeltaTick != null) job.DeltaTick(dt);
                    else job.SimpleTick?.Invoke();
                    break;
            }
        }
        catch (Exception ex)
        {
            HandleJobFault(job, ex);
        }
        if (profile) RecordJobTicks(job, startTicks);
    }

    private static void HandleJobFault(Job job, Exception ex)
    {
        job.Faults++;
        if (!job.FaultLogged)
        {
            job.FaultLogged = true;
            DiagnosticTimeline.Record(DiagnosticEventKind.JobFault, job.ReportKey, ex.GetType().Name);
        }
        PatchGuard.Report(job.ReportKey, ex);
    }

    private static void RecordJobTicks(Job job, long startTicks)
    {
        long elapsed = Stopwatch.GetTimestamp() - startTicks;
        if (elapsed < 0) elapsed = 0;
        job.Calls++;
        job.TotalTicks += elapsed;
        if (elapsed > job.MaxTicks) job.MaxTicks = elapsed;
        job.EmaTicks = job.Calls == 1
            ? elapsed
            : job.EmaTicks + (elapsed - job.EmaTicks) * EmaAlpha;
    }

    private static void ResetJobStats(Job job, bool resetFaultLogged)
    {
        job.Calls = 0;
        job.TotalTicks = 0;
        job.MaxTicks = 0;
        job.EmaTicks = 0.0;
        job.Faults = 0;
        if (resetFaultLogged) job.FaultLogged = false;
    }

    internal Action RegisterRunner(
        string moduleId,
        object runner,
        TickMask ticks = TickMask.Frame,
        NetRole role = NetRole.Any,
        string subsystem = null)
    {
        if (runner == null) throw new ArgumentNullException(nameof(runner));
        EnsureProfileSubscription();

        var frame = (ticks & TickMask.Frame) != 0 ? runner as ITickRunner : null;
        var late = (ticks & TickMask.Late) != 0 ? runner as ILateTickRunner : null;
        var physics = (ticks & TickMask.Physics) != 0 ? runner as IFixedTickRunner : null;

        TickMask effective = TickMask.None;
        if (frame != null) effective |= TickMask.Frame;
        if (late != null) effective |= TickMask.Late;
        if (physics != null) effective |= TickMask.Physics;
        if (effective == TickMask.None) return () => { };

        var job = new Job
        {
            ModuleId = moduleId ?? "core",
            Subsystem = subsystem,
            ReportKey = "CoreLoop." + (moduleId ?? "core") + "." + runner.GetType().Name,
            Mask = effective,
            Role = role,
            Allowed = IsSubsystemAllowed(subsystem),
            FrameRunner = frame,
            LateRunner = late,
            FixedRunner = physics,
        };
        return AddJob(job);
    }

    internal Action RegisterEveryFrame(
        string moduleId,
        Action tick,
        TickPhase phase = TickPhase.Update,
        NetRole role = NetRole.Any,
        string subsystem = null,
        string label = null)
    {
        if (tick == null) throw new ArgumentNullException(nameof(tick));
        EnsureProfileSubscription();
        var job = new Job
        {
            ModuleId = moduleId ?? "core",
            Subsystem = subsystem,
            ReportKey = "CoreLoop." + (moduleId ?? "core") + "." + (label ?? phase.ToString()),
            Mask = PhaseToMask(phase),
            Role = role,
            Allowed = IsSubsystemAllowed(subsystem),
            SimpleTick = tick,
        };
        return AddJob(job);
    }

    internal Action RegisterEveryFrame(
        string moduleId,
        Action<float> tick,
        TickPhase phase = TickPhase.Update,
        NetRole role = NetRole.Any,
        string subsystem = null,
        string label = null)
    {
        if (tick == null) throw new ArgumentNullException(nameof(tick));
        EnsureProfileSubscription();
        var job = new Job
        {
            ModuleId = moduleId ?? "core",
            Subsystem = subsystem,
            ReportKey = "CoreLoop." + (moduleId ?? "core") + "." + (label ?? phase.ToString()),
            Mask = PhaseToMask(phase),
            Role = role,
            Allowed = IsSubsystemAllowed(subsystem),
            DeltaTick = tick,
        };
        return AddJob(job);
    }

    internal Action RegisterEvery(
        string moduleId,
        float intervalS,
        Action tick,
        NetRole role = NetRole.Any,
        string subsystem = null,
        bool unscaled = true,
        string label = null)
    {
        if (tick == null) throw new ArgumentNullException(nameof(tick));
        EnsureProfileSubscription();
        var job = new Job
        {
            ModuleId = moduleId ?? "core",
            Subsystem = subsystem,
            ReportKey = "CoreLoop." + (moduleId ?? "core") + "." + (label ?? "Interval"),
            Mask = TickMask.Frame,
            Role = role,
            Unscaled = unscaled,
            Interval = intervalS > 0f ? intervalS : 0f,
            NextAt = 0f,
            Allowed = IsSubsystemAllowed(subsystem),
            SimpleTick = tick,
        };
        return AddJob(job);
    }

    internal void UnregisterModule(string moduleId)
    {
        if (string.IsNullOrEmpty(moduleId)) return;
        for (int i = jobs.Count - 1; i >= 0; i--)
        {
            if (!string.Equals(jobs[i].ModuleId, moduleId, StringComparison.Ordinal)) continue;
            jobs[i].Retired = true;
            jobs.RemoveAt(i);
            dirty = true;
        }
    }

    internal void ClearAll()
    {
        for (int i = 0; i < jobs.Count; i++) jobs[i].Retired = true;
        jobs.Clear();
        frameJobs = Array.Empty<Job>();
        lateJobs = Array.Empty<Job>();
        fixedJobs = Array.Empty<Job>();
        dirty = false;
        isServerCached = false;
    }

    private Action AddJob(Job job)
    {
        jobs.Add(job);
        dirty = true;
        return () =>
        {
            if (job.Retired) return;
            job.Retired = true;
            if (jobs.Remove(job)) dirty = true;
        };
    }

    private void EnsureSchedules()
    {
        if (!dirty) return;
        dirty = false;
        isServerCached = false;

        int frameCount = 0;
        int lateCount = 0;
        int fixedCount = 0;
        for (int i = 0; i < jobs.Count; i++)
        {
            Job job = jobs[i];
            if (job.Retired || !job.Allowed) continue;
            if ((job.Mask & TickMask.Frame) != 0) frameCount++;
            if ((job.Mask & TickMask.Late) != 0) lateCount++;
            if ((job.Mask & TickMask.Physics) != 0) fixedCount++;
        }

        frameJobs = frameCount == 0 ? Array.Empty<Job>() : new Job[frameCount];
        lateJobs = lateCount == 0 ? Array.Empty<Job>() : new Job[lateCount];
        fixedJobs = fixedCount == 0 ? Array.Empty<Job>() : new Job[fixedCount];

        int fi = 0, li = 0, pi = 0;
        for (int i = 0; i < jobs.Count; i++)
        {
            Job job = jobs[i];
            if (job.Retired || !job.Allowed) continue;
            if ((job.Mask & TickMask.Frame) != 0) frameJobs[fi++] = job;
            if ((job.Mask & TickMask.Late) != 0) lateJobs[li++] = job;
            if ((job.Mask & TickMask.Physics) != 0) fixedJobs[pi++] = job;
        }
    }

    private bool RefreshIsServer()
    {
        cachedIsServer = IsServerSafe();
        isServerCached = true;
        return cachedIsServer;
    }

    private void RefreshSubsystemGates()
    {
        bool changed = false;
        for (int i = 0; i < jobs.Count; i++)
        {
            Job job = jobs[i];
            bool allowed = IsSubsystemAllowed(job.Subsystem);
            if (job.Allowed != allowed)
            {
                job.Allowed = allowed;
                changed = true;
            }
        }
        if (changed) dirty = true;
    }

    private void EnsureProfileSubscription()
    {
        if (subscribedProfile) return;
        MissionProfile.Changed += RefreshSubsystemGates;
        subscribedProfile = true;
        RefreshSubsystemGates();
    }

    private void RemoveProfileSubscription()
    {
        if (!subscribedProfile) return;
        MissionProfile.Changed -= RefreshSubsystemGates;
        subscribedProfile = false;
    }

    private static bool IsSubsystemAllowed(string subsystem) =>
        string.IsNullOrEmpty(subsystem) || MissionProfile.AllowsModule(subsystem);

    private static bool MatchesRole(NetRole role, bool isServer) =>
        role == NetRole.Any || (role == NetRole.Server ? isServer : !isServer);

    private static TickMask PhaseToMask(TickPhase phase) => phase switch
    {
        TickPhase.LateUpdate => TickMask.Late,
        TickPhase.FixedUpdate => TickMask.Physics,
        _ => TickMask.Frame,
    };

    private static bool IsServerSafe()
    {
        try { return GameAccess.IsServer(); }
        catch (Exception ex)
        {
            PatchGuard.Report("CoreLoop.IsServer", ex);
            return false;
        }
    }
}
