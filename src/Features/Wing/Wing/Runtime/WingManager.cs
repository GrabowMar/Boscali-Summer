using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Features.Wing.Configuration;
using BoscaliSummer.Features.Wing.Domain;
using BoscaliSummer.Features.Wing.Domain.Ai;
using BoscaliSummer.Features.Wing.Domain.Chatter;
using BoscaliSummer.Features.Wing.Domain.Combat;
using BoscaliSummer.Features.Wing.Domain.Diagnostics;
using BoscaliSummer.Features.Wing.Domain.Economy;
using BoscaliSummer.Features.Wing.Domain.Flight;
using BoscaliSummer.Features.Wing.Domain.Formation;
using BoscaliSummer.Features.Wing.Domain.Ground;
using BoscaliSummer.Features.Wing.Domain.Orders;
using BoscaliSummer.Features.Wing.Domain.Personnel;
using BoscaliSummer.Features.Wing.Domain.Plans;
using BoscaliSummer.Features.Wing.Domain.Tasks;
using BoscaliSummer.Features.Wing.Domain.Ui;
using BoscaliSummer.Features.Wing.Domain.Ui.Wmc;
using BoscaliSummer.Features.Wing.Networking;
using BoscaliSummer.Features.Wing.Patches;
using BoscaliSummer.Features.Wing.Presentation;
using BoscaliSummer.Features.Wing.Presentation.Wmc;
using BoscaliSummer.Features.Wing.Runtime.Chatter;


#pragma warning disable IDE0051

namespace BoscaliSummer.Features.Wing.Runtime
{
    internal interface IWingService
    {
        string Name { get; }
        void Activate();
        void Deactivate();
        void Tick(float dt);
        void FixedTick(float dt);
    }

    [DefaultExecutionOrder(10000)]
    internal sealed class WingManager : MonoBehaviour, ISceneService
    {
        private readonly List<IWingService> services = new List<IWingService>();
        private readonly HashSet<IWingService> faulted = new HashSet<IWingService>();
        private WingConfig settings;
        private bool active;
        private bool patchCheckDone;

        internal static WingManager Instance { get; private set; }

        internal static bool InPlayableState
        {
            get
            {
                GameState s = GameManager.gameState;
                return s == GameState.SinglePlayer || s == GameState.Multiplayer;
            }
        }

        internal void Configure(WingConfig wingSettings)
        {
            settings = wingSettings;
            if (settings != null)
                settings.VerboseLogging.SettingChanged += OnLoggingChanged;
        }

        internal void Register(IWingService service)
        {
            services.Add(service);
            if (active) Run(service, Phase.Activate, 0f);
        }

        public void ResetForScene()
        {
            faulted.Clear();
            if (active) EndMission();
        }

        private void Awake() => Instance = this;

        private void OnDestroy()
        {
            ResetForScene();
            if (settings != null)
                settings.VerboseLogging.SettingChanged -= OnLoggingChanged;
            settings = null;
            if (WingLog.Logger != null)
                WingLogExport.Stop();
            if (ReferenceEquals(Instance, this))
            {
                WingNet.Release();
                ReleaseServiceInstances();
                Instance = null;
            }
        }

        private void ReleaseServiceInstances()
        {
            for (int i = 0; i < services.Count; i++)
            {
                switch (services[i])
                {
                    case WingService s: s.ReleaseInstance(); break;
                    case WingPlans s: s.ReleaseInstance(); break;
                    case WingChatter s: s.ReleaseInstance(); break;
                    case SpawnService s: s.ReleaseInstance(); break;
                    case WmcPanel s: s.ReleaseInstance(); break;
                }
            }
        }

        private void OnLoggingChanged(object sender, EventArgs e)
        {
            WingLog.Logger.LogInfo(new WingDiagnostic(WingDiagnosticEvent.VerboseLoggingChanged,
                settings != null && settings.VerboseLogging.Value ? 1 : 0));
        }

        private void Update()
        {
            if (!patchCheckDone)
            {
                patchCheckDone = true;
                PatchManifest.Verify();
            }

            try
            {
                WingNet.Tick(Time.unscaledDeltaTime);
            }
            catch (Exception e)
            {
                WingNet.Fail(e);
            }
            bool playable = InPlayableState;
            if (playable != active)
            {
                if (playable) BeginMission();
                else EndMission();
            }
            if (!active) return;

            WingFrameGate.NoteFrame(Time.unscaledDeltaTime);
            float dt = Time.deltaTime;
            for (int i = 0; i < services.Count; i++) Run(services[i], Phase.Tick, dt);
        }

        private void LateUpdate()
        {
            WmcPanel panel = WmcPanel.Instance;
            if (active && panel != null && !faulted.Contains(panel)) panel.Overlay.LateTick();
        }

        private void FixedUpdate()
        {
            if (!active) return;
            float dt = Time.fixedDeltaTime;
            for (int i = 0; i < services.Count; i++) Run(services[i], Phase.FixedTick, dt);
        }

        private void BeginMission()
        {
            active = true;
            faulted.Clear();

            WingFidelity.Begin(WingSettings.Instance.Mode.Value);
            WingLog.Logger.LogInfo(new WingDiagnostic(WingDiagnosticEvent.MissionStarted,
                WingFidelity.Mode == WingMode.Performance ? 1 : 0));
            for (int i = 0; i < services.Count; i++) Run(services[i], Phase.Activate, 0f);
        }

        private void EndMission()
        {
            for (int i = services.Count - 1; i >= 0; i--) Run(services[i], Phase.Deactivate, 0f);
            active = false;
            WingLog.Logger.LogInfo(new WingDiagnostic(WingDiagnosticEvent.WingReset, 0));
        }

        private enum Phase { Activate, Deactivate, Tick, FixedTick }

        private void Run(IWingService service, Phase phase, float dt)
        {
            if (phase != Phase.Deactivate && faulted.Contains(service)) return;
            try
            {
                switch (phase)
                {
                    case Phase.Activate: service.Activate(); break;
                    case Phase.Deactivate: service.Deactivate(); break;
                    case Phase.Tick: service.Tick(dt); break;
                    case Phase.FixedTick: service.FixedTick(dt); break;
                }
            }
            catch (Exception e)
            {
                faulted.Add(service);
                WingLog.Logger.LogError($"[Runtime] service '{service.Name}' failed in {phase} and is disabled " +
                    $"until the next mission: {e}");
            }
        }
    }
}
