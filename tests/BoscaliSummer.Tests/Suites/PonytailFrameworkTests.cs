using System;
using System.Collections.Generic;
using System.IO;
using BepInEx.Configuration;
using BepInEx.Logging;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Modules;
using BoscaliSummer.Core.Net;
using BoscaliSummer.Core.Settings;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using Mirage;
using Mirage.Serialization;
using NuclearOption.Networking;
using UnityEngine;

namespace BoscaliSummer.Tests.Suites;

internal static class PonytailFrameworkTests
{
    private sealed class SampleExtension : BoscaliExtension
    {
        public int ConfigureCalls;
        public int InstallCalls;
        public ConfigEntry<bool> GateEntry;

        public override string Id => "sample-ext";
        public override string DisplayName => "Sample Extension";
        public override string Summary => "Sample summary";
        public override string Description => "Sample description";
        public override bool AffectsBattlefield => true;

        protected override void ConfigureSettings(SettingsRegistry settings)
        {
            ConfigureCalls++;
            GateEntry = settings.File.Bind("SampleSection", "Enabled", true, "Enable sample extension");
        }

        protected override bool IsEnabled(SettingsRegistry settings) =>
            GateEntry != null && GateEntry.Value;

        public override void Install(ModuleContext ctx)
        {
            InstallCalls++;
        }
    }

    private sealed class RecordingSceneComponent : MonoBehaviour, ISceneService
    {
        public static List<string> Events;

        public void ResetForScene()
        {
            Events?.Add(enabled ? "reset-while-enabled" : "component-reset");
        }
    }

    private sealed class SampleEffect : IClientEffect
    {
        private readonly List<string> events;
        public SampleEffect(List<string> events) => this.events = events;
        public string EffectId => "sample-fx";
        public void ReleaseFx() => events.Add("fx-release");
    }

    private sealed class SampleMfdPage : MfdPage
    {
        private readonly List<string> events;
        public SampleMfdPage(List<string> events) => this.events = events;
        public override void Reset()
        {
            base.Reset();
            events.Add("mfd-reset");
        }
    }

    private sealed class SampleMiscTab : IMiscTab { }
    private sealed class SampleRadialPage : IRadialMenuPage { }
    private interface ISampleContract { }
    private sealed class SampleContractImpl : ISampleContract { }

    private sealed class MultiPhaseRunner : TickRunner
    {
        public int FrameCount;
        public int LateCount;
        public int FixedCount;
        public int ResetCount;
        public float LastDt;
        public float LastFixedDt;

        public override void Tick(float dt)
        {
            FrameCount++;
            LastDt = dt;
        }

        public override void LateTick(float dt) => LateCount++;

        public override void FixedTick(float fixedDt)
        {
            FixedCount++;
            LastFixedDt = fixedDt;
        }

        public override void ResetForScene() => ResetCount++;
    }

    private sealed class RegistryEntry
    {
        public readonly string Key;
        public readonly int Order;
        public RegistryEntry(string key, int order) { Key = key; Order = order; }
    }

    private sealed class FakeNetworkPlayer : INetworkPlayer
    {
        public bool IsHost { get; set; }
        public bool IsConnected { get; set; } = true;
        public bool IsAuthenticated { get; set; } = true;
        public bool SceneIsReady { get; set; } = true;
        public bool HasCharacter { get; set; } = true;
        public readonly List<object> Sent = new List<object>();
        public void Send<T>(T message) => Sent.Add(message);
    }

    private struct SampleHostCmd
    {
        public byte Action;
        public uint TargetId;
    }

    private struct SampleBroadcast
    {
        public uint Code;
    }

    public static void Run()
    {
        TestRunner.BeginSuite("86. Ponytail Core Framework (BoscaliExtension, ModuleContext, CoreLoop, Registries, StateHub, NetChannels)");

        TestRunner.Run("BoscaliExtension configures settings idempotently before IsEnabled and exposes module metadata", () =>
        {
            string cfgPath = Path.Combine(Path.GetTempPath(), "boscali_ext_" + Guid.NewGuid().ToString("N") + ".cfg");
            BoscaliMod mod = null;
            try
            {
                var config = new ConfigFile(cfgPath, true);
                var settings = new SettingsRegistry(config);
                var log = new ManualLogSource("ExtTest");

                var enabledExt = new SampleExtension();
                enabledExt.EnsureSettings(settings);
                enabledExt.EnsureSettings(settings);
                TestRunner.AssertEqual(1, enabledExt.ConfigureCalls, "EnsureSettings is idempotent");
                TestRunner.Assert(enabledExt.IsAvailable(settings), "IsAvailable honors default enabled config");
                TestRunner.AssertEqual(1, enabledExt.ConfigureCalls, "IsAvailable does not re-run ConfigureSettings");

                Application.isBatchMode = false;
                mod = BoscaliMod.Start(log, settings, _ => new FeatureModule[] { enabledExt });
                TestRunner.AssertEqual(1, enabledExt.InstallCalls, "enabled BoscaliExtension installs");
                TestRunner.AssertEqual(1, enabledExt.ConfigureCalls, "BoscaliMod.ComposeAll preserves idempotence");

                ModuleMetadata offered = null;
                foreach (ModuleMetadata item in MissionPrompt.LastCreated.Offered)
                {
                    if (item.Id == "sample-ext") offered = item;
                }
                TestRunner.Assert(offered != null, "top-level FeatureModule.Metadata offered to MissionPrompt");
                TestRunner.AssertEqual("Sample summary", offered.Summary, "Summary forwarded to MissionPrompt");
                TestRunner.AssertEqual("Sample description", offered.Description, "Description forwarded to MissionPrompt");
                TestRunner.Assert(offered.AffectsBattlefield, "AffectsBattlefield forwarded to MissionPrompt");
                TestRunner.AssertEqual(1, MissionPrompt.LastCreated.Offered.Length, "no SubSystems expansion in MissionPrompt.Offered");
                mod.Dispose();
                mod = null;

                var disabledExt = new SampleExtension();
                config.Bind("SampleSection", "Enabled", true, "Enable sample extension").Value = false;
                mod = BoscaliMod.Start(log, settings, _ => new FeatureModule[] { disabledExt });
                TestRunner.AssertEqual(1, disabledExt.ConfigureCalls, "ConfigureSettings still binds entry when disabled");
                TestRunner.AssertEqual(0, disabledExt.InstallCalls, "IsEnabled=false prevents installation");
            }
            finally
            {
                mod?.Dispose();
                MissionProfile.SetDisabled(null);
                if (File.Exists(cfgPath)) File.Delete(cfgPath);
            }
        });

        TestRunner.Run("ModuleContext unified LIFO rollback disables components first, isolates faults, resets services, and destroys", () =>
        {
            string cfgPath = Path.Combine(Path.GetTempPath(), "boscali_ctx_" + Guid.NewGuid().ToString("N") + ".cfg");
            var events = new List<string>();
            RecordingSceneComponent.Events = events;
            try
            {
                var config = new ConfigFile(cfgPath, true);
                var settings = new SettingsRegistry(config);
                var root = new GameObject("CtxRoot");
                var lifecycle = root.AddComponent<SceneLifecycle>();
                var loop = root.AddComponent<CoreLoop>();
                var net = root.AddComponent<NetHub>();
                var services = new ServiceRegistry();
                var hostBoard = new HostSettingsBoard();
                var clientBoard = new ClientSettingsBoard();
                var log = new ManualLogSource("CtxRollbackTest");

                var ctx = new ModuleContext("ctx-mod", root, lifecycle, log, settings, services, hostBoard, clientBoard, net, loop);

                RecordingSceneComponent comp = ctx.AddSceneService<RecordingSceneComponent>(25);
                var missionProfileMod = new MissionProfileModule();
                missionProfileMod.Install(ctx);
                int beforeClearCount = MfdAirbaseFormatter.ClearCacheCount;
                lifecycle.ResetAll();
                TestRunner.AssertEqual(beforeClearCount + 1, MfdAirbaseFormatter.ClearCacheCount, "MissionProfileModule scene reset clears MfdAirbaseFormatter cache");
                events.Clear();

                ctx.OnTeardown(() => events.Add("teardown-1"));
                ctx.BindState(() => events.Add("bind-now"), () => events.Add("unbind-2"));
                TestRunner.AssertEqual(1, events.Count, "BindState runs bind action immediately");
                events.Clear();

                ctx.AddService<ISampleContract>(new SampleContractImpl());
                var mfd = ctx.AddMfdPage(new SampleMfdPage(events));
                var tab = new SampleMiscTab();
                var radial = new SampleRadialPage();
                var hangar = new HangarPageEntry();
                ctx.AddMiscTab(tab);
                ctx.AddRadialPage(radial);
                ctx.AddHangarPage(hangar);
                ctx.AddClientEffect(new SampleEffect(events));
                ctx.OnTeardown(() =>
                {
                    events.Add("throwing-teardown");
                    throw new InvalidOperationException("simulated teardown failure");
                });
                ctx.EveryFrame(() => { });
                ctx.OnTeardown(() => events.Add(comp.enabled ? "teardown-last-enabled" : "teardown-last-disabled"));

                TestRunner.AssertEqual(1, loop.JobCount, "CoreLoop job registered before rollback");
                TestRunner.Assert(services.TryGet(out ISampleContract _), "service present before rollback");
                TestRunner.Assert(MfdPages.Items.Contains(mfd), "MFD page present before rollback");
                TestRunner.Assert(MiscTabRegistry.Items.Contains(tab), "MiscTab present before rollback");
                TestRunner.Assert(RadialPageRegistry.Items.Contains(radial), "RadialPage present before rollback");
                TestRunner.Assert(HangarPageRegistry.Items.Contains(hangar), "HangarPage present before rollback");
                TestRunner.AssertEqual(1, FxBus.Registered.Count, "FX registered before rollback");

                ctx.Rollback();

                TestRunner.AssertEqual(0, loop.JobCount, "CoreLoop jobs unregistered on rollback");
                TestRunner.Assert(!services.TryGet(out ISampleContract _), "service removed on rollback");
                TestRunner.Assert(!MfdPages.Items.Contains(mfd), "MFD page removed on rollback");
                TestRunner.Assert(!MiscTabRegistry.Items.Contains(tab), "MiscTab removed on rollback");
                TestRunner.Assert(!RadialPageRegistry.Items.Contains(radial), "RadialPage removed on rollback");
                TestRunner.Assert(!HangarPageRegistry.Items.Contains(hangar), "HangarPage removed on rollback");
                TestRunner.AssertEqual(0, FxBus.Registered.Count, "FX unregistered on rollback");
                TestRunner.Assert(comp.Destroyed, "component destroyed after rollback");

                string joined = string.Join(" -> ", events);
                TestRunner.AssertEqual(
                    "teardown-last-disabled -> throwing-teardown -> fx-release -> mfd-reset -> unbind-2 -> teardown-1 -> component-reset",
                    joined,
                    "exact LIFO rollback order with disable-first, fault isolation, and post-teardown service reset");
            }
            finally
            {
                RecordingSceneComponent.Events = null;
                MiscTabRegistry.Clear();
                RadialPageRegistry.Clear();
                HangarPageRegistry.Clear();
                MfdPages.Items.Clear();
                FxBus.Shutdown();
                if (File.Exists(cfgPath)) File.Delete(cfgPath);
            }
        });

        TestRunner.Run("CoreLoop schedules runners, EveryFrame, Every(interval), filters NetRole & MissionProfile, isolates faults, and resets clocks", () =>
        {
            var root = new GameObject("LoopRoot");
            var loop = root.AddComponent<CoreLoop>();
            var lifecycle = root.AddComponent<SceneLifecycle>();
            string cfgPath = Path.Combine(Path.GetTempPath(), "boscali_loop_" + Guid.NewGuid().ToString("N") + ".cfg");
            try
            {
                MissionProfile.SetDisabled(null);
                GameAccess.ServerActiveOverride = false;

                var config = new ConfigFile(cfgPath, true);
                var settings = new SettingsRegistry(config);
                var ctx = new ModuleContext(
                    "loop-mod", root, lifecycle, new ManualLogSource("LoopTest"),
                    settings, new ServiceRegistry(), new HostSettingsBoard(), new ClientSettingsBoard(), null, loop);

                var runner = ctx.AddRunner(new MultiPhaseRunner(), TickMask.All, NetRole.Any, subsystem: "living-war");
                int serverTicks = 0;
                int clientTicks = 0;
                int afterFaultTicks = 0;
                int intervalTicks = 0;

                ctx.EveryFrame(() => serverTicks++, TickPhase.Update, NetRole.Server);
                ctx.EveryFrame(_ => clientTicks++, TickPhase.Update, NetRole.Client);
                ctx.EveryFrame(() => throw new InvalidOperationException("boom"), TickPhase.Update, NetRole.Any, label: "Faulty");
                ctx.EveryFrame(() => afterFaultTicks++, TickPhase.Update, NetRole.Any, label: "HealthyAfterFault");
                ctx.Every(0.5f, () => intervalTicks++, NetRole.Any, unscaled: true, label: "HalfSec");

                // Client mode (ServerActiveOverride == false)
                loop.StepUpdate(0.016f, unscaledNow: 1.0f, scaledNow: 1.0f);
                loop.StepLateUpdate(0.016f);
                loop.StepFixedUpdate(0.02f);

                TestRunner.AssertEqual(1, runner.FrameCount, "runner ticked in Update");
                TestRunner.AssertNear(0.016f, runner.LastDt, 1e-5f, "runner received dt");
                TestRunner.AssertEqual(1, runner.LateCount, "runner ticked in LateUpdate");
                TestRunner.AssertEqual(1, runner.FixedCount, "runner ticked in FixedUpdate");
                TestRunner.AssertNear(0.02f, runner.LastFixedDt, 1e-5f, "runner received fixedDt");
                TestRunner.AssertEqual(0, serverTicks, "Server job skipped on client");
                TestRunner.AssertEqual(1, clientTicks, "Client job ran on client");
                TestRunner.AssertEqual(1, afterFaultTicks, "throwing job isolated without skipping subsequent jobs");
                TestRunner.AssertEqual(1, intervalTicks, "interval job fires immediately at NextAt=0");

                // Before interval expiry (1.2 < 1.5)
                loop.StepUpdate(0.2f, unscaledNow: 1.2f, scaledNow: 1.2f);
                TestRunner.AssertEqual(1, intervalTicks, "interval job gated before 1.5s");

                // Switch to Server mode & cross interval threshold (1.5 >= 1.5)
                GameAccess.ServerActiveOverride = true;
                loop.StepUpdate(0.3f, unscaledNow: 1.5f, scaledNow: 1.5f);
                TestRunner.AssertEqual(1, serverTicks, "Server job runs when host active");
                TestRunner.AssertEqual(2, clientTicks, "Client job skipped when host active");
                TestRunner.AssertEqual(2, intervalTicks, "interval job fires at 1.5s (NextAt becomes 2.0s)");

                // Disable subsystem "living-war": runner pauses across all phases
                MissionProfile.SetDisabled(new[] { "living-war" });
                int pausedFrames = runner.FrameCount;
                loop.StepUpdate(0.1f, unscaledNow: 1.6f, scaledNow: 1.6f);
                loop.StepLateUpdate(0.1f);
                loop.StepFixedUpdate(0.02f);
                TestRunner.AssertEqual(pausedFrames, runner.FrameCount, "disabled subsystem pauses Update runner");
                TestRunner.AssertEqual(1, runner.LateCount, "disabled subsystem pauses LateUpdate runner");
                TestRunner.AssertEqual(1, runner.FixedCount, "disabled subsystem pauses FixedUpdate runner");

                // Re-enable subsystem & test ResetForScene resetting interval NextAt back to 0
                MissionProfile.SetDisabled(null);
                loop.ResetForScene();
                loop.StepUpdate(0.016f, unscaledNow: 0.05f, scaledNow: 0.05f);
                TestRunner.AssertEqual(pausedFrames + 1, runner.FrameCount, "re-enabled subsystem resumes runner");
                TestRunner.AssertEqual(3, intervalTicks, "ResetForScene resets NextAt so interval job fires in new scene at t=0.05s");

                ctx.Rollback();
                TestRunner.AssertEqual(0, loop.JobCount, "Rollback clears module jobs");
            }
            finally
            {
                GameAccess.ServerActiveOverride = false;
                MissionProfile.SetDisabled(null);
                loop.ClearAll();
                if (File.Exists(cfgPath)) File.Delete(cfgPath);
            }
        });

        TestRunner.Run("ExtensionRegistry enforces key uniqueness, custom sort ordering, revision tracking, and Register undo", () =>
        {
            var reg = new ExtensionRegistry<RegistryEntry>(
                sameKey: (a, b) => string.Equals(a.Key, b.Key, StringComparison.Ordinal),
                order: (a, b) => a.Order.CompareTo(b.Order));

            TestRunner.AssertEqual(0, reg.Revision, "initial revision is 0");
            reg.Clear();
            TestRunner.AssertEqual(0, reg.Revision, "Clear on empty registry does not bump revision");

            var e20 = new RegistryEntry("beta", 20);
            var e10 = new RegistryEntry("alpha", 10);
            var e30 = new RegistryEntry("gamma", 30);
            var dupAlpha = new RegistryEntry("alpha", 5);

            TestRunner.Assert(reg.Add(e20), "add beta");
            TestRunner.Assert(reg.Add(e10), "add alpha sorted before beta");
            Action undoGamma = reg.Register(e30);
            TestRunner.Assert(!reg.Add(null), "null rejected");
            TestRunner.Assert(!reg.Add(dupAlpha), "duplicate key rejected");

            TestRunner.AssertEqual(3, reg.Items.Count, "3 unique items");
            TestRunner.AssertEqual(3, reg.Revision, "3 successful additions -> revision 3");
            TestRunner.AssertEqual("alpha", reg.Items[0].Key, "sorted[0] == alpha");
            TestRunner.AssertEqual("beta", reg.Items[1].Key, "sorted[1] == beta");
            TestRunner.AssertEqual("gamma", reg.Items[2].Key, "sorted[2] == gamma");

            undoGamma();
            TestRunner.AssertEqual(2, reg.Items.Count, "Register undo removes item");
            TestRunner.AssertEqual(4, reg.Revision, "Remove bumps revision");
            undoGamma();
            TestRunner.AssertEqual(4, reg.Revision, "idempotent second undo does not bump revision");

            reg.Clear();
            TestRunner.AssertEqual(0, reg.Items.Count, "Clear empties items");
            TestRunner.AssertEqual(5, reg.Revision, "non-empty Clear bumps revision");
        });

        TestRunner.Run("StateHub & StateSlot pair scene resets with teardown unbinds and isolate throwing channels", () =>
        {
            const string hubA = "Test.Ponytail.HubA";
            const string hubFault = "Test.Ponytail.HubFault";
            const string slotName = "Test.Ponytail.Slot";
            try
            {
                int resets = 0;
                int clears = 0;
                int slotResets = 0;

                Action unregisterFault = StateHub.Register(
                    hubFault,
                    () => throw new InvalidOperationException("reset fault"),
                    () => throw new InvalidOperationException("clear fault"));
                Action unregisterA = StateHub.Register(hubA, () => resets++, () => clears++);
                var slot = new StateSlot<SampleContractImpl>(slotName, () => slotResets++);

                var first = new SampleContractImpl();
                var second = new SampleContractImpl();
                Action unbindFirst = slot.Bind(first);
                TestRunner.Assert(slot.Available && ReferenceEquals(first, slot.Current), "slot bound to first");

                slot.Bind(second);
                unbindFirst();
                TestRunner.Assert(ReferenceEquals(second, slot.Current), "stale unbind closure does not clobber newer provider");

                StateHub.ResetAll();
                TestRunner.AssertEqual(1, resets, "HubA reset ran despite throwing sibling channel");
                TestRunner.AssertEqual(1, slotResets, "StateSlot onResetScene ran on ResetAll");
                TestRunner.Assert(slot.Available, "ResetAll preserves active provider binding");

                StateHub.ClearAllBindings();
                TestRunner.AssertEqual(1, clears, "HubA clear ran despite throwing sibling channel");
                TestRunner.Assert(!slot.Available && slot.Current == null, "ClearAllBindings unbinds StateSlot");

                unregisterFault();
                unregisterA();
                TestRunner.Assert(!StateHub.IsRegistered(hubA) && !StateHub.IsRegistered(hubFault), "Unregister removes test hubs");
            }
            finally
            {
                StateHub.Unregister(hubA);
                StateHub.Unregister(hubFault);
                StateHub.Unregister(slotName);
            }
        });

        TestRunner.Run("SenderThrottle prefix/predicate removal & NetChannels host-command authority, throttling, disconnect eviction, and client broadcast", () =>
        {
            var throttle = new SenderThrottle(capacity: 8);
            TestRunner.Assert(throttle.Allow((10UL << 8) | 1UL, 1f, 5f), "unit 10 action 1");
            TestRunner.Assert(throttle.Allow((10UL << 8) | 2UL, 1f, 5f), "unit 10 action 2");
            TestRunner.Assert(throttle.Allow((20UL << 8) | 1UL, 1f, 5f), "unit 20 action 1");
            TestRunner.AssertEqual(3, throttle.Count, "3 active keys");
            TestRunner.AssertEqual(2, throttle.RemovePrefix(10UL, 8), "RemovePrefix removes both unit 10 entries");
            TestRunner.AssertEqual(1, throttle.Count, "1 entry remains");
            TestRunner.AssertEqual(1, throttle.RemoveWhere(k => (k >> 8) == 20UL), "RemoveWhere removes unit 20");
            TestRunner.AssertEqual(0, throttle.Count, "0 entries remain");

            var root = new GameObject("NetChannelsRoot");
            var net = root.AddComponent<NetHub>();
            float savedTime = Time.unscaledTime;
            try
            {
                var serverHandler = new MessageHandler();
                var clientHandler = new MessageHandler();
                var server = new NetworkServer { Active = true, MessageHandler = serverHandler };
                var clientPeer = new FakeNetworkPlayer();
                var client = new NetworkClient { Active = true, IsConnected = true, Player = clientPeer, MessageHandler = clientHandler };
                GameAccess.NetworkManagerOverride = new NetworkManagerNuclearOption { Server = server, Client = client };

                var playerA = new Player();
                var peerA = new FakeNetworkPlayer();
                var unauthPeer = new FakeNetworkPlayer { IsAuthenticated = false };
                NetworkPlayerStubExtensions.Resolver = p => ReferenceEquals(p, peerA) ? playerA : null;
                PlayerIdentity.Resolver = p => ReferenceEquals(p, playerA) ? 777UL : 0UL;
                MissionProfile.SetDisabled(null);

                int hostReceived = 0;
                uint lastTarget = 0;
                Action unregHost = NetChannels.RegisterHostCommand<SampleHostCmd>(
                    net,
                    "test.cmd",
                    minIntervalS: 0.5f,
                    write: (w, m) => { w.WriteByte(m.Action); w.WritePackedUInt32(m.TargetId); },
                    read: r => new SampleHostCmd { Action = r.ReadByte(), TargetId = r.ReadPackedUInt32() },
                    onHost: (player, msg) =>
                    {
                        if (msg.Action == 99) throw new InvalidOperationException("handler fault");
                        hostReceived++;
                        lastTarget = msg.TargetId;
                    },
                    subsystem: "support");

                Time.unscaledTime = 10f;

                // 1. Unauthenticated sender rejected
                serverHandler.Dispatch(unauthPeer, new SampleHostCmd { Action = 1, TargetId = 10 });
                TestRunner.AssertEqual(0, hostReceived, "unauthenticated peer rejected");

                // 2. Non-server rejected
                server.Active = false;
                GameAccess.ServerActiveOverride = false;
                serverHandler.Dispatch(peerA, new SampleHostCmd { Action = 1, TargetId = 11 });
                TestRunner.AssertEqual(0, hostReceived, "rejected when Server.Active is false");
                server.Active = true;

                // 3. Subsystem disabled rejected
                MissionProfile.SetDisabled(new[] { "support" });
                serverHandler.Dispatch(peerA, new SampleHostCmd { Action = 1, TargetId = 12 });
                TestRunner.AssertEqual(0, hostReceived, "rejected when subsystem disabled by MissionProfile");
                MissionProfile.SetDisabled(null);

                // 4. Valid host command accepted, then throttled within 0.5s window
                serverHandler.Dispatch(peerA, new SampleHostCmd { Action = 1, TargetId = 42 });
                TestRunner.AssertEqual(1, hostReceived, "authenticated host command accepted");
                TestRunner.AssertEqual(42u, lastTarget, "payload delivered");

                Time.unscaledTime = 10.2f;
                serverHandler.Dispatch(peerA, new SampleHostCmd { Action = 1, TargetId = 43 });
                TestRunner.AssertEqual(1, hostReceived, "burst within 0.5s rate-limited");

                // 5. Advancing past window allows command & isolates handler fault
                Time.unscaledTime = 10.6f;
                serverHandler.Dispatch(peerA, new SampleHostCmd { Action = 99, TargetId = 44 });
                TestRunner.AssertEqual(1, hostReceived, "throwing command caught by PatchGuard without crashing");

                // 6. Peer disconnect evicts sender throttle immediately
                net.MarkModded(peerA);
                peerA.IsConnected = false;
                net.Poll(); // triggers PruneDisconnectedPeers -> PeerDisconnected -> throttle.Remove(777UL)
                peerA.IsConnected = true;
                Time.unscaledTime = 10.7f; // still inside 10.6 + 0.5 = 11.1 window, but disconnect evicted 777UL!
                serverHandler.Dispatch(peerA, new SampleHostCmd { Action = 1, TargetId = 55 });
                TestRunner.AssertEqual(2, hostReceived, "PeerDisconnected evicts sender throttle entry");
                TestRunner.AssertEqual(55u, lastTarget, "post-reconnect command delivered");

                unregHost();
                TestRunner.Assert(!serverHandler.HasHandler<SampleHostCmd>(), "unregister detaches server handler");

                // 7. Server broadcast checks: ignored on host, spoofed peer rejected, real server peer accepted
                uint broadcastCode = 0;
                Action unregBroadcast = NetChannels.RegisterServerBroadcast<SampleBroadcast>(
                    net,
                    "test.bcast",
                    write: (w, m) => w.WritePackedUInt32(m.Code),
                    read: r => new SampleBroadcast { Code = r.ReadPackedUInt32() },
                    onClient: m => broadcastCode = m.Code,
                    subsystem: "support");

                // While server.Active == true (host), client handler skips broadcast
                clientHandler.Dispatch(clientPeer, new SampleBroadcast { Code = 111 });
                TestRunner.AssertEqual(0u, broadcastCode, "RegisterServerBroadcast skipped when GameAccess.IsServer() is true");

                // Pure client mode
                server.Active = false;
                clientHandler.Dispatch(peerA, new SampleBroadcast { Code = 222 });
                TestRunner.AssertEqual(0u, broadcastCode, "spoofed non-server peer rejected by IsCurrentServerPeer");

                clientHandler.Dispatch(clientPeer, new SampleBroadcast { Code = 333 });
                TestRunner.AssertEqual(333u, broadcastCode, "authentic server broadcast delivered on client");

                unregBroadcast();
                TestRunner.Assert(!clientHandler.HasHandler<SampleBroadcast>(), "unregister detaches client handler");
            }
            finally
            {
                Time.unscaledTime = savedTime;
                GameAccess.ServerActiveOverride = false;
                GameAccess.NetworkManagerOverride = null;
                NetworkPlayerStubExtensions.Resolver = null;
                PlayerIdentity.Resolver = null;
                MissionProfile.SetDisabled(null);
            }
        });

        TestRunner.Run("ModuleContext.BindPeerDisconnect, NetHub.ScheduleJoinReplay, and NetChannels handler delegates enforce replay delays, disconnect cancellation, and rollback cleanup", () =>
        {
            string cfgPath = Path.Combine(Path.GetTempPath(), "boscali_r2net_" + Guid.NewGuid().ToString("N") + ".cfg");
            var root = new GameObject("Round2NetRoot");
            var net = root.AddComponent<NetHub>();
            var lifecycle = root.AddComponent<SceneLifecycle>();
            var loop = root.AddComponent<CoreLoop>();
            float savedTime = Time.unscaledTime;
            try
            {
                var config = new ConfigFile(cfgPath, true);
                var settings = new SettingsRegistry(config);
                var ctx = new ModuleContext(
                    "r2-net", root, lifecycle, new ManualLogSource("R2NetTest"),
                    settings, new ServiceRegistry(), new HostSettingsBoard(), new ClientSettingsBoard(), net, loop);

                var serverHandler = new MessageHandler();
                var clientHandler = new MessageHandler();
                var server = new NetworkServer { Active = true, MessageHandler = serverHandler };
                var hostLocalPeer = new FakeNetworkPlayer { IsHost = true };
                var client = new NetworkClient { Active = true, IsConnected = true, Player = hostLocalPeer, MessageHandler = clientHandler };
                GameAccess.NetworkManagerOverride = new NetworkManagerNuclearOption { Server = server, Client = client };

                var playerA = new Player();
                var peerA = new FakeNetworkPlayer();
                var peerB = new FakeNetworkPlayer();
                NetworkPlayerStubExtensions.Resolver = p => ReferenceEquals(p, peerA) ? playerA : null;
                PlayerIdentity.Resolver = p => ReferenceEquals(p, playerA) ? 901UL : 0UL;
                MissionProfile.SetDisabled(null);

                // 1. ModuleContext.BindPeerDisconnect delivers disconnected peers & unsubscribes on Rollback
                var disconnected = new List<INetworkPlayer>();
                ctx.BindPeerDisconnect(p => disconnected.Add(p));

                // 2. Tripwire-safe NetChannels.HostCommandHandler & ServerBroadcastHandler wired into ctx.AddNetMessage<TMsg>
                int cmdCount = 0;
                uint lastCmdTarget = 0;
                ctx.AddNetMessage<SampleHostCmd>(
                    write: (w, m) => { w.WriteByte(m.Action); w.WritePackedUInt32(m.TargetId); },
                    read: r => new SampleHostCmd { Action = r.ReadByte(), TargetId = r.ReadPackedUInt32() },
                    onServer: NetChannels.HostCommandHandler<SampleHostCmd>(
                        ctx,
                        minIntervalS: 1.0f,
                        onHost: (_, msg) => { cmdCount++; lastCmdTarget = msg.TargetId; },
                        subsystem: "wing"));

                uint bcastValue = 0;
                ctx.AddNetMessage<SampleBroadcast>(
                    write: (w, m) => w.WritePackedUInt32(m.Code),
                    read: r => new SampleBroadcast { Code = r.ReadPackedUInt32() },
                    onClient: NetChannels.ServerBroadcastHandler<SampleBroadcast>(
                        "r2.bcast",
                        msg => bcastValue = msg.Code,
                        subsystem: "wing"));

                Time.unscaledTime = 100f;
                serverHandler.Dispatch(peerA, new SampleHostCmd { Action = 1, TargetId = 77 });
                TestRunner.AssertEqual(1, cmdCount, "HostCommandHandler accepted first command");
                TestRunner.AssertEqual(77u, lastCmdTarget, "HostCommandHandler target delivered");

                Time.unscaledTime = 100.3f;
                serverHandler.Dispatch(peerA, new SampleHostCmd { Action = 1, TargetId = 78 });
                TestRunner.AssertEqual(1, cmdCount, "HostCommandHandler rate-limited within 1.0s");

                // 3. ScheduleJoinReplay: skips local host peer, fires at t+3s & t+9s for peerA, and auto-cancels peerB on disconnect
                var updateMethod = typeof(NetHub).GetMethod(
                    "Update",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                TestRunner.Assert(updateMethod != null, "NetHub non-public Update method exists");

                int hostSelfReplays = 0;
                int peerAReplays = 0;
                int peerBReplays = 0;
                Time.unscaledTime = 200f;
                net.ScheduleJoinReplay(hostLocalPeer, _ => hostSelfReplays++, firstDelayS: 1f, secondDelayS: 2f);
                net.ScheduleJoinReplay(peerA, _ => peerAReplays++, firstDelayS: 3f, secondDelayS: 9f);
                net.ScheduleJoinReplay(peerB, _ => peerBReplays++, new float[] { 2f, 6f });

                Time.unscaledTime = 202.1f;
                updateMethod.Invoke(net, null);
                TestRunner.AssertEqual(0, hostSelfReplays, "ScheduleJoinReplay skips local host client.Player");
                TestRunner.AssertEqual(0, peerAReplays, "peerA replay not due before t=203");
                TestRunner.AssertEqual(1, peerBReplays, "peerB first span replay fired at t=202.1");

                // Disconnect peerB before its 6s second replay -> BindPeerDisconnect fires AND second replay is cancelled
                net.MarkModded(peerB);
                peerB.IsConnected = false;
                Time.unscaledTime = 203.1f;
                updateMethod.Invoke(net, null);
                TestRunner.AssertEqual(1, disconnected.Count, "BindPeerDisconnect notified on peerB disconnect");
                TestRunner.Assert(ReferenceEquals(peerB, disconnected[0]), "BindPeerDisconnect passed peerB");
                TestRunner.AssertEqual(1, peerAReplays, "peerA first replay fired at t=203.1");

                Time.unscaledTime = 209.5f;
                updateMethod.Invoke(net, null);
                TestRunner.AssertEqual(2, peerAReplays, "peerA second replay fired at t=209.5");
                TestRunner.AssertEqual(1, peerBReplays, "peerB second replay cancelled after disconnect");

                // ServerBroadcastHandler on client mode rejects spoofed peer & subsystem-disabled messages
                server.Active = false;
                clientHandler.Dispatch(peerA, new SampleBroadcast { Code = 500 });
                TestRunner.AssertEqual(0u, bcastValue, "ServerBroadcastHandler rejects spoofed peer");
                MissionProfile.SetDisabled(new[] { "wing" });
                clientHandler.Dispatch(hostLocalPeer, new SampleBroadcast { Code = 501 });
                TestRunner.AssertEqual(0u, bcastValue, "ServerBroadcastHandler honors subsystem disable");
                MissionProfile.SetDisabled(null);
                clientHandler.Dispatch(hostLocalPeer, new SampleBroadcast { Code = 502 });
                TestRunner.AssertEqual(502u, bcastValue, "ServerBroadcastHandler delivers authentic broadcast");

                // Rollback unregisters messages and detaches BindPeerDisconnect
                server.Active = true;
                ctx.Rollback();
                TestRunner.Assert(!serverHandler.HasHandler<SampleHostCmd>(), "Rollback detaches HostCommandHandler message");
                TestRunner.Assert(!clientHandler.HasHandler<SampleBroadcast>(), "Rollback detaches ServerBroadcastHandler message");

                net.MarkModded(peerA);
                peerA.IsConnected = false;
                Time.unscaledTime = 220f;
                updateMethod.Invoke(net, null);
                TestRunner.AssertEqual(1, disconnected.Count, "BindPeerDisconnect unsubscribed after Rollback");
            }
            finally
            {
                Time.unscaledTime = savedTime;
                GameAccess.ServerActiveOverride = false;
                GameAccess.NetworkManagerOverride = null;
                NetworkPlayerStubExtensions.Resolver = null;
                PlayerIdentity.Resolver = null;
                MissionProfile.SetDisabled(null);
                if (File.Exists(cfgPath)) File.Delete(cfgPath);
            }
        });

        TestRunner.Run("BoscaliSummer.Tests CLI parses --filter/--quiet/--list and selects matching suites deterministically", () =>
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var suite in Program.AllSuites) TestRunner.Assert(names.Add(suite.Name), $"{suite.Name} runs once");
            foreach (string file in Directory.GetFiles(TestRepo.Path("tests", "BoscaliSummer.Tests", "Suites"), "*Tests.cs"))
                TestRunner.Assert(names.Contains(Path.GetFileNameWithoutExtension(file)), $"{Path.GetFileName(file)} holds a suite of its own name with a static Run(), so it runs");

            TestRunner.Assert(Program.TryParseArgs(Array.Empty<string>(), out bool listOnly, out bool showHelp, out bool quiet, out List<string> filters, out string err), "empty args valid");
            TestRunner.Assert(!listOnly && !showHelp && !quiet && filters.Count == 0 && err == null, "empty args defaults");
            TestRunner.AssertEqual(Program.AllSuites.Length, Program.SelectSuites(filters).Count, "empty filter selects every suite");

            TestRunner.Assert(Program.TryParseArgs(new[] { "ArchitectureGuard" }, out listOnly, out showHelp, out quiet, out filters, out err), "positional filter valid");
            TestRunner.AssertEqual(1, Program.SelectSuites(filters).Count, "ArchitectureGuard matches 1 suite");

            TestRunner.Assert(Program.TryParseArgs(new[] { "--quiet", "--filter", "Ponytail", "--filter=Avionics", "--list" }, out listOnly, out showHelp, out quiet, out filters, out err), "combined flags valid");
            TestRunner.Assert(listOnly && quiet && filters.Count == 2, "combined flags parsed");
            TestRunner.AssertEqual(2, Program.SelectSuites(filters).Count, "combined filters match 2 suites");

            TestRunner.AssertEqual(0, Program.SelectSuites(new[] { "zzzz_no_match" }).Count, "unknown filter matches 0 suites");

            TestRunner.Assert(!Program.TryParseArgs(new[] { "--filter" }, out _, out _, out _, out _, out err), "missing --filter value rejected");
            TestRunner.Assert(err != null && err.Contains("missing value", StringComparison.OrdinalIgnoreCase), "missing --filter message");

            TestRunner.Assert(!Program.TryParseArgs(new[] { "--bad" }, out _, out _, out _, out _, out err), "unknown option rejected");
            TestRunner.Assert(err != null && err.Contains("unknown option", StringComparison.OrdinalIgnoreCase), "unknown option message");
        });

        TestRunner.EndSuite();
    }
}
