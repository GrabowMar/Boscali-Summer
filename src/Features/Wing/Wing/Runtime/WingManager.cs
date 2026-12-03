using System;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Features.Wing.Configuration;
using BoscaliSummer.Features.Wing.Networking;
using BoscaliSummer.Features.Wing.Patches;
using BoscaliSummer.Features.Wing.Runtime.Personnel;

namespace BoscaliSummer.Features.Wing.Runtime
{
    [DefaultExecutionOrder(10000)]
    internal sealed class WingManager : MonoBehaviour, ISceneService
    {
        internal readonly WingMission Mission = new WingMission(Report);
        internal static WingManager Instance { get; private set; }
        private WingConfig settings;

        internal static bool InPlayableState =>
            GameManager.gameState == GameState.SinglePlayer || GameManager.gameState == GameState.Multiplayer;

        internal void Configure(WingConfig config)
        {
            settings = config;
            settings.VerboseLogging.SettingChanged += OnLoggingChanged;
        }

        private void Awake() => Instance = this;

        // Start runs after installation has registered the module's Harmony patches.
        private void Start() => PatchManifest.Verify();

        private static void Report(string message, Exception e) => WingLog.Logger.LogError($"[Wing] {message}: {e}");

        private void OnLoggingChanged(object sender, EventArgs e) =>
            WingLog.Logger.LogInfo(new WingDiagnostic(WingDiagnosticEvent.VerboseLoggingChanged,
                settings.VerboseLogging.Value ? 1 : 0));

        private static WingMissionRole CurrentRole()
        {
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
            // Physics can precede the first rendered frame after a mission load or disconnect.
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
                WingLog.Logger.LogInfo(new WingDiagnostic(WingDiagnosticEvent.WingReset, members));
            else if (previous == WingMissionRole.Inactive)
                WingLog.Logger.LogInfo(new WingDiagnostic(WingDiagnosticEvent.MissionStarted, 0));
        }

        private void OnDestroy()
        {
            ResetForScene();
            Mission.Release();
            if (settings != null) settings.VerboseLogging.SettingChanged -= OnLoggingChanged;
            settings = null;
            if (ReferenceEquals(Instance, this))
            {
                Instance = null;
                WingSettings.Instance = null;
                WingSavedPilots.Me = null;
                WingNet.Release();
            }
        }
    }
}
