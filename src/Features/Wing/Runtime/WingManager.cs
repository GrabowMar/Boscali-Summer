using System;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Features.Wing.Patches;

namespace BoscaliSummer.Features.Wing.Runtime;

/// <summary>
/// Drives all wing services from Unity's update loops and decides whether this machine is host, client or inactive, so
/// services start and stop with the mission.
/// </summary>
[DefaultExecutionOrder(10000)]
internal sealed class WingManager : MonoBehaviour, ISceneService
{
    internal readonly WingMission Mission = new WingMission(Report);
    internal static WingManager Instance { get; private set; }
    private WingSettings settings;

    internal static bool InPlayableState =>
        GameManager.gameState == GameState.SinglePlayer || GameManager.gameState == GameState.Multiplayer;

    internal void Configure(WingSettings config)
    {
        settings = config;
        settings.VerboseLogging.SettingChanged += OnLoggingChanged;
    }

    private void Awake() => Instance = this;

    private void Start() => PatchManifest.Verify();

    private static void Report(string message, Exception e) => WingLog.Logger?.LogError($"[Wing] {message}: {e}");

    private void OnLoggingChanged(object sender, EventArgs e) =>
        WingLog.Logger?.LogInfo($"Verbose logging enabled={settings.VerboseLogging.Value}");

    private static WingMissionRole CurrentRole()
    {
        if (!MissionProfile.AllowsModule("wing")) return WingMissionRole.Inactive;
        switch (GameManager.gameState)
        {
            case GameState.SinglePlayer: return WingMissionRole.Host;
            case GameState.Multiplayer: return GameAccess.IsServer() ? WingMissionRole.Host : WingMissionRole.Client;
            default: return WingMissionRole.Inactive;
        }
    }

    private void Update()
    {
        try { WingNet.Tick(Time.unscaledDeltaTime); }
        catch (Exception e) { WingNet.Fail(e); }
        ChangeRole(CurrentRole());
        Mission.Tick(Time.deltaTime);
    }

    private void FixedUpdate()
    {
        ChangeRole(CurrentRole());
        Mission.FixedTick(Time.fixedDeltaTime);
    }

    private void LateUpdate() => Mission.LateTick();

    public void ResetForScene() => ChangeRole(WingMissionRole.Inactive);

    private void ChangeRole(WingMissionRole next)
    {
        WingMissionRole previous = Mission.Role;
        if (next == previous) return;
        int members = WingService.Instance?.Members.Count ?? 0;
        if (previous == WingMissionRole.Host) StopAllCoroutines();
        Mission.ChangeRole(next);
        if (next == WingMissionRole.Inactive)
            WingLog.Logger?.LogInfo($"Wing reset: previousMemberCount={members}");
        else if (previous == WingMissionRole.Inactive)
            WingLog.Logger?.LogInfo("Mission started");
    }

    internal void ReleaseInstance()
    {
        ResetForScene();
        Mission.Release();
        if (settings != null) settings.VerboseLogging.SettingChanged -= OnLoggingChanged;
        settings = null;
        if (ReferenceEquals(Instance, this))
        {
            Instance = null;
            WingSavedPilots.Me = null;
            WingNet.Release();
        }
    }

    private void OnDestroy() => ReleaseInstance();
}
