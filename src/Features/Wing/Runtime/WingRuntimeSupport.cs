using System;
using System.Collections.Generic;
using System.IO;
using BepInEx.Logging;
using UnityEngine;
using BoscaliSummer.Core.Ai.Flight.Game;
using BoscaliSummer.Core.Ai.Flight.Control;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Wing.Configuration;

using BoscaliSummer.Core.Ai.Tactical;
using BoscaliSummer.Core.Game;

namespace BoscaliSummer.Features.Wing.Runtime;

internal static class WingLog
{
    internal static ManualLogSource Logger { get; private set; }

    internal static void Init(ManualLogSource logger) => Logger = logger;

    internal static void Verbose(string message)
    {
        WingSettings settings = WingSettings.Instance;
        if (Logger == null || settings == null || !settings.VerboseLogging.Value) return;
        Logger.LogInfo($"[frame={Time.frameCount}] {message}");
    }

    internal const string FullVersion = "1.0.0";
}

internal static class WingData
{
    public static List<FormationDefinition> Formations { get; private set; } = new List<FormationDefinition>();

    public static void Load()
    {
        string root = WingSettings.DataRoot;
        var errors = new List<string>();
        List<FormationDefinition> builtIns = FormationCatalog.Parse(Embedded("WingCommand.formations.json"), errors);
        foreach (string e in errors) WingLog.Logger?.LogError("[Data] built-in formations: " + e);
        errors.Clear();
        string user = ReadIfExists(Path.Combine(root, "formations.user.json"));
        List<FormationDefinition> custom = user == null ? new List<FormationDefinition>() : FormationCatalog.Parse(user, errors);
        foreach (string e in errors) WingLog.Logger?.LogWarning("[Data] formations.user.json: " + e);
        Formations = FormationCatalog.Merge(builtIns, custom);

        AirframeProfiles.Reload(WingLog.Logger);
        WingLog.Logger?.LogInfo($"[Data] {Formations.Count} formations ({custom.Count} user); airframes from {root}");
    }

    private static string Embedded(string name)
    {
        using (Stream s = typeof(WingData).Assembly.GetManifestResourceStream(name))
        {
            if (s == null) return "";
            using (var reader = new StreamReader(s)) return reader.ReadToEnd();
        }
    }

    private static string ReadIfExists(string path)
    {
        try { return File.Exists(path) ? File.ReadAllText(path) : null; }
        catch (IOException e)
        {
            WingLog.Logger?.LogWarning($"[Data] could not read {path}: {e.Message}");
            return null;
        }
    }
}

internal enum WingDiagnosticEvent
{
    PluginReady,
    PatchesInstalled,
    MissionStarted,
    WingReset,
    VerboseLoggingChanged,
}

internal sealed class WingDiagnostic
{
    internal WingDiagnostic(WingDiagnosticEvent kind, int value)
    {
        Kind = kind;
        Value = value;
    }

    internal WingDiagnosticEvent Kind { get; }
    internal int Value { get; }

    public override string ToString()
    {
        switch (Kind)
        {
            case WingDiagnosticEvent.PluginReady: return "Plugin ready";
            case WingDiagnosticEvent.PatchesInstalled: return $"Harmony patches installed: count={Value}";
            case WingDiagnosticEvent.MissionStarted: return "Mission started";
            case WingDiagnosticEvent.WingReset: return $"Wing reset: previousMemberCount={Value}";
            case WingDiagnosticEvent.VerboseLoggingChanged: return $"Verbose logging enabled={Value != 0}";
            default: return "Unknown mod diagnostic";
        }
    }
}

internal interface IWingService
{
    string Name { get; }
    void Activate();
    void Deactivate();
    void Tick(float dt);
    void FixedTick(float dt);
}

[Flags]
internal enum WingUpdates { None = 0, Frame = 1, Physics = 2 }
internal enum WingMissionRole { Inactive, Client, Host }

internal sealed class WingMission
{
    private enum Phase { Activate, Frame, Physics, Late }

    private sealed class Service
    {
        public IWingService Value;
        public WingUpdates Updates;
        public bool HostOnly, Running, Faulted;
        public Action Late, Release;
    }

    private readonly List<Service> services = new List<Service>();
    private readonly List<Service> lateServices = new List<Service>();
    private readonly Action<string, Exception> report;
    public WingMissionRole Role { get; private set; }

    public WingMission(Action<string, Exception> report) => this.report = report;

    public void Register(IWingService service, WingUpdates updates, bool hostOnly = false,
        Action release = null, Action late = null)
    {
        var entry = new Service { Value = service, Updates = updates, HostOnly = hostOnly, Release = release, Late = late };
        services.Add(entry);
        if (late != null) lateServices.Add(entry);
        StartIfEligible(entry);
    }

    public void ChangeRole(WingMissionRole next)
    {
        if (Role == next) return;
        Role = next;
        for (int i = services.Count - 1; i >= 0; i--)
        {
            Service s = services[i];
            if (next == WingMissionRole.Inactive || (s.HostOnly && next != WingMissionRole.Host)) Stop(s);
            if (next == WingMissionRole.Inactive) s.Faulted = false;
        }
        if (next != WingMissionRole.Inactive)
            foreach (Service s in services) StartIfEligible(s);
    }

    private void StartIfEligible(Service s)
    {
        if (Role == WingMissionRole.Inactive || s.Running || s.Faulted || (s.HostOnly && Role != WingMissionRole.Host)) return;
        s.Running = true;
        Run(s, Phase.Activate, 0f);
    }

    public void Tick(float dt) => Dispatch(WingUpdates.Frame, Phase.Frame, dt);
    public void FixedTick(float dt) => Dispatch(WingUpdates.Physics, Phase.Physics, dt);

    public void LateTick()
    {
        foreach (Service s in lateServices)
            if (s.Running) Run(s, Phase.Late, 0f);
    }

    private void Dispatch(WingUpdates updates, Phase phase, float dt)
    {
        if (Role == WingMissionRole.Inactive) return;
        foreach (Service s in services)
            if (s.Running && (s.Updates & updates) != 0) Run(s, phase, dt);
    }

    private void Run(Service s, Phase phase, float dt)
    {
        try
        {
            switch (phase)
            {
                case Phase.Activate: s.Value.Activate(); break;
                case Phase.Frame: s.Value.Tick(dt); break;
                case Phase.Physics: s.Value.FixedTick(dt); break;
                case Phase.Late: s.Late(); break;
            }
        }
        catch (Exception e)
        {
            s.Faulted = true;
            report(s.Value.Name + " failed during " + phase, e);
            Stop(s);
        }
    }

    private void Stop(Service s)
    {
        if (!s.Running) return;
        s.Running = false;
        try { s.Value.Deactivate(); }
        catch (Exception e) { report(s.Value.Name + " failed during deactivation", e); }
    }

    public void Release()
    {
        ChangeRole(WingMissionRole.Inactive);
        for (int i = services.Count - 1; i >= 0; i--)
        {
            Service s = services[i];
            try { s.Release?.Invoke(); }
            catch (Exception e) { report(s.Value.Name + " failed during release", e); }
        }
        services.Clear();
        lateServices.Clear();
    }
}

internal static class WingPresence
{
    internal const string Guid = "com.marci.wingcommand";
}

internal static class WingMembership
{
    internal static void Publish(List<WingMember> members)
    {
        if (!MissionProfile.AllowsModule("wing"))
        {
            WingRosterState.ResetForScene();
            return;
        }
        int n = members?.Count ?? 0;
        var snapshot = new int[n];
        for (int i = 0; i < n; i++)
        {
            Aircraft aircraft = members[i].Aircraft;
            snapshot[i] = aircraft == null ? 0 : aircraft.persistentID.GetHashCode();
        }
        WingRosterState.WingGuid = WingPresence.Guid;
        WingRosterState.PublishMembers(snapshot);
    }
}
