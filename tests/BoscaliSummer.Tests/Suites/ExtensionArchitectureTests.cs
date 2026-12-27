using System;
using System.Collections.Generic;
using System.IO;
using BepInEx.Configuration;
using BepInEx.Logging;
using BoscaliSummer.Core.Ai.Strategic;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Modules;
using BoscaliSummer.Core.Settings;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using NuclearOption.Networking;
using UnityEngine;

namespace BoscaliSummer.Tests.Suites;

internal static class ExtensionArchitectureTests
{
    private interface IFakePort { }
    private sealed class FakePortA : IFakePort { }
    private sealed class FakePortB : IFakePort { }

    private sealed class PatchStubOne { }
    private sealed class PatchStubTwo { }
    private sealed class PatchStubThree { }

    private sealed class RecordingUnit : ExtensionUnit
    {
        private readonly string unitId;
        private readonly bool clientOnly;
        private readonly Type[] patchTypes;
        private readonly List<string> events;
        private readonly bool throwOnInstall;
        private readonly StateSlot<IFakePort> bindSlot;
        private readonly IFakePort bindProvider;
        private readonly bool enabledDefault;
        private ConfigEntry<bool> gate;

        public int ConfigureCalls;
        public int InstallCalls;

        public RecordingUnit(
            string unitId,
            List<string> events,
            Type[] patchTypes = null,
            bool enabledDefault = true,
            bool clientOnly = false,
            bool throwOnInstall = false,
            StateSlot<IFakePort> bindSlot = null,
            IFakePort bindProvider = null)
        {
            this.unitId = unitId;
            this.events = events;
            this.patchTypes = patchTypes ?? Array.Empty<Type>();
            this.enabledDefault = enabledDefault;
            this.clientOnly = clientOnly;
            this.throwOnInstall = throwOnInstall;
            this.bindSlot = bindSlot;
            this.bindProvider = bindProvider;
        }

        public override string UnitId => unitId;
        public override bool ClientOnly => clientOnly;
        public override Type[] PatchTypes => patchTypes;
        public ConfigEntry<bool> Gate => gate;

        protected override void ConfigureSettings(SettingsRegistry settings)
        {
            ConfigureCalls++;
            gate = settings.File.Bind("ExtArchTest", unitId + "_Enabled", enabledDefault, "test gate");
        }

        protected override bool IsEnabled(SettingsRegistry settings) => gate == null || gate.Value;

        public override void Install(ModuleContext ctx)
        {
            InstallCalls++;
            events?.Add("install:" + unitId);
            if (bindSlot != null && bindProvider != null)
                ctx.BindPort(bindSlot, bindProvider);
            ctx.OnTeardown(() => events?.Add("teardown:" + unitId));
            if (throwOnInstall)
                throw new InvalidOperationException("unit install boom: " + unitId);
        }
    }

    private sealed class ComposedExtension : BoscaliExtension
    {
        private readonly ExtensionUnit[] units;
        private readonly Type[] ownPatchTypes;
        public int ConfigureCalls;

        public ComposedExtension(string id, ExtensionUnit[] units, Type[] ownPatchTypes = null)
        {
            IdValue = id;
            this.units = units;
            this.ownPatchTypes = ownPatchTypes ?? Array.Empty<Type>();
        }

        public string IdValue { get; }
        public override string Id => IdValue;
        public override string DisplayName => "Composed " + IdValue;
        protected override Type[] OwnPatchTypes => ownPatchTypes;
        protected override ExtensionUnit[] CreateUnits() => units;

        protected override void ConfigureSettings(SettingsRegistry settings) => ConfigureCalls++;
    }

    private sealed class FakeHighCommand : TheaterState.IHighCommandHandler
    {
        public bool Available => true;
        public string Status => "OK";
        public float AgeSeconds => 1.5f;
        public IReadOnlyList<CommanderView> Commanders => Array.Empty<CommanderView>();
        public IReadOnlyList<CommanderLogLine> Log => Array.Empty<CommanderLogLine>();
        public bool TryPickStrikePost(FactionHQ attacker, float nearX, float nearZ, float maxMetres, Predicate<int> skip, out CommandPostTarget target)
        {
            target = default;
            return false;
        }
    }

    private sealed class FakeActiveEvents : TheaterState.IActiveEventsHandler
    {
        public event Action<ActiveEventView> EventStarted
        {
            add { _ = value; }
            remove { _ = value; }
        }
        public bool Available => true;
        public ActiveEventView Current => null;
        public float SupportCostMultiplierFor(ulong playerId) => 1.25f;
        public float SupportCooldownMultiplierFor(ulong playerId) => 0.75f;
        public bool AffectsFaction(string factionName) => factionName == "Boscali";
        public string PriceSummaryForFaction(string factionName) => "+25%";
    }

    private sealed class FakeUrbanSiege : TheaterState.IUrbanSiegeHandler
    {
        public event Action<UrbanSiegeEventKind, string, int, FactionHQ> OnSiegeEvent
        {
            add { _ = value; }
            remove { _ = value; }
        }
        public bool TryGetZoneAt(GlobalPosition point, FactionHQ viewer, out UrbanZoneSummary summary)
        {
            summary = new UrbanZoneSummary("Alpha", 2, 3, 4, 0.25f, 1.5f, 1.2f, 1, false, true);
            return true;
        }
        public bool TryGetApproachStatus(out UrbanZoneSummary summary)
        {
            summary = default;
            return false;
        }
        public void CopyVisibleStrongpoints(FactionHQ viewer, List<StrongpointPip> buffer) { }
    }

    private sealed class FakeTheaterWarPort : ITheaterWarPort
    {
        public readonly FakeHighCommand HighCommandImpl = new FakeHighCommand();
        public readonly FakeActiveEvents ActiveEventsImpl = new FakeActiveEvents();
        public float LastMoraleDelta;
        public int LastMoraleFaction;

        public TheaterState.IHighCommandHandler HighCommand => HighCommandImpl;
        public TheaterState.IActiveEventsHandler ActiveEvents => ActiveEventsImpl;

        public bool TryMeasureCensus(FactionHQ hq, out TheaterCensus census)
        {
            census = new TheaterCensus { Known = true, AirFriendly = 7 };
            return true;
        }

        public bool TryGetLatestCensus(out TheaterCensus census, out float appliedAtUnscaled)
        {
            census = new TheaterCensus { Known = true, GroundFriendly = 12 };
            appliedAtUnscaled = 42.5f;
            return true;
        }

        public bool TryGetContractMultiplier(int factionId, out float multiplier)
        {
            multiplier = factionId == 1 ? 1.5f : 1f;
            return true;
        }

        public bool TryGetMorale(int factionId, out float morale)
        {
            morale = 78f;
            return true;
        }

        public bool TryGetShownMorale(int factionId, out float morale, out float contractMultiplier)
        {
            morale = 78f;
            contractMultiplier = 1.5f;
            return true;
        }

        public void AwardMorale(int factionId, float delta)
        {
            LastMoraleFaction = factionId;
            LastMoraleDelta += delta;
        }

        public bool TryGetMainEffort(string factionName, out string objectiveLabel)
        {
            objectiveLabel = "Sector 7";
            return factionName == "Boscali";
        }
    }

    private sealed class FakeTheaterUrbanPort : ITheaterUrbanPort
    {
        public readonly FakeUrbanSiege SiegeImpl = new FakeUrbanSiege();
        public int FortifyCalls;
        public int FortifyAiCalls;

        public TheaterState.IUrbanSiegeHandler UrbanSiege => SiegeImpl;
        public bool IsBaseUnderAttack => true;

        public bool TryFortify(Airbase airbase, FactionHQ owner, Player requester, int shells)
        {
            FortifyCalls += shells;
            return true;
        }

        public bool TryFortifyAi(Airbase airbase, FactionHQ owner, int shells)
        {
            FortifyAiCalls += shells;
            return true;
        }
    }

    private sealed class FakeTheaterZoneUrbanPort : ITheaterZoneUrbanPort
    {
        public int FortifyZoneCalls;

        public bool TryFortifyZone(int zoneId, byte side)
        {
            FortifyZoneCalls++;
            return zoneId == 9 && side == 1;
        }

        public bool QueryZoneUrban(int zoneId, out int tier, out int intactNests, out int initialNests)
        {
            tier = 3;
            intactNests = 5;
            initialNests = 6;
            return zoneId == 9;
        }
    }

    private sealed class FakeTerritoryHandler : TheaterState.ITerritoryHandler
    {
        public TacticalSectorGrid Read(FactionHQ hq) => null;
        public bool TryNearestEdge(int factionId, float playerX, float playerZ, out float x, out float z)
        {
            x = 100f;
            z = 200f;
            return true;
        }
        public bool TryGetHoldStrength(int factionId, float x, float z, out float hold)
        {
            hold = 0.8f;
            return true;
        }
        public int CopyFrontlineTraces(int factionId, FrontlineTracePoint[] points, int[] lengths, float[] pressure) => 1;
    }

    private sealed class FakeAirAssaultHandler : TheaterState.IAirAssaultHandler
    {
        public event Action<int, float, float, int> Landed
        {
            add { _ = value; }
            remove { _ = value; }
        }
        public bool ObservationAvailable => true;
        public bool CanRequestExfil => true;
        public int ExfilCalls;
        public void RequestExfil() => ExfilCalls++;
        public bool TryRooftop(float x, float z, out int shellId, out float roofX, out float roofZ)
        {
            shellId = 1;
            roofX = x;
            roofZ = z;
            return true;
        }
        public bool IsRooftopAvailable(int shellId) => shellId == 1;
    }

    private sealed class FakeWarCommandPort : IWarCommandPort
    {
        public int ResetSceneCount;
        public bool Available => true;
        public int Revision => 11;
        public int TopologyRevision => 5;
        public int CountersRevision => 9;
        public float GameTime => 123.5f;
        public WarSnapshotView Snapshot => WarSnapshotView.Empty;
        public WarSnapshotView ViewerSnapshot => WarSnapshotView.Empty;
        public byte LocalSide => 1;

        public bool TryGetZone(int zoneId, out WarZoneView zone)
        {
            zone = default;
            return zoneId == 4;
        }

        public bool TryGetPool(byte side, out WarPoolView pool)
        {
            pool = default;
            return side == 1;
        }

        public void ResetScene() => ResetSceneCount++;
        public bool IsClusteredGroundUnit(uint persistentId) => persistentId == 77u;
        public WarSeatView GetSeat(byte side) => new WarSeatView(side, true, "Alpha", 99UL, false, false);
        public WarOrderResult TakeSeat() => new WarOrderResult(true, "Seat taken");
        public WarOrderResult ReleaseSeat() => new WarOrderResult(true, "Seat released");
        public WarOrderResult AppointSeat(ulong playerId) => new WarOrderResult(true, "Appointed");
        public WarOrderResult SetSeatLocked(bool locked) => new WarOrderResult(true, locked ? "Locked" : "Unlocked");
        public WarOrderPreview PreviewOrder(WarOrder order) =>
            new WarOrderPreview(true, WarVerbKind.Posture, 1, 2, 0, 0, WarPosture.Hold, WarAggressiveness.Balanced, 1.5f, 30f, "Hold line");
        public WarOrderResult SubmitOrder(WarOrder order) => new WarOrderResult(true, "Order accepted");
        public WarStockpileUnitView[] ReadStockpile(byte side) => Array.Empty<WarStockpileUnitView>();
        public WarBrigadeTemplateStatusView[] ReadBrigadeTemplates(byte side) => Array.Empty<WarBrigadeTemplateStatusView>();
        public WarGeneralView[] ReadGenerals(byte side) => Array.Empty<WarGeneralView>();
        public WarIntelFowView ReadIntelFow(byte side) => WarIntelFowView.Empty;
        public WarOrderResult DeployBrigade(WarBrigadeTemplate template, int spawnZoneId, int assignFrontId, bool allowEmergencyBuy) => new WarOrderResult(true, "Deployed");
        public WarOrderResult CommandBrigade(int brigadeId, WarBrigadeMission mission, int targetId, WarBrigadeStance stance, float microX, float microZ, int focusUnitId) => new WarOrderResult(true, "Commanded");
        public WarOrderResult RejoinFront(int brigadeId) => new WarOrderResult(true, "Rejoined");
        public WarOrderResult DrawFrontLine(int frontIdOrZero, bool isFallback, WarPoint[] points) => new WarOrderResult(true, "Drawn");
        public WarOrderResult DeleteFrontLine(int frontId) => new WarOrderResult(true, "Deleted");
        public WarOrderResult AssignGeneral(int generalId, WarGeneralAttachmentKind kind, int targetId) => new WarOrderResult(true, "Assigned");
        public WarOrderResult FortifyZone(int zoneId) => new WarOrderResult(true, "Fortified");
        public WarGroupTemplateStatusView[] ReadGroupTemplates(byte side) => Array.Empty<WarGroupTemplateStatusView>();
        public WarOrderResult DeployGroup(WarGroupTemplate template, int spawnZoneId, int assignFrontId, bool allowEmergencyBuy) => new WarOrderResult(true, "Group deployed");
        public WarOrderResult CommandGroups(int[] groupIds, WarGroupMission? mission, int targetId, WarGroupStance? stance) => new WarOrderResult(true, "Groups commanded");
        public WarAirDoctrineView ReadAirDoctrine(byte side) => new WarAirDoctrineView(side, WarAirPriority.AirSuperiority, WarFormationSize.Pair2);
        public WarOrderResult LaunchAirPackage(WarAirPackageKind kind, int targetFrontId, int targetZoneId, int baseZoneId, WarFormationSize size) => new WarOrderResult(true, "Launched");
        public WarOrderResult SetAirDoctrine(byte side, WarAirPriority priority, WarFormationSize size) => new WarOrderResult(true, "Air doctrine set");
        public WarOrderResult ApplyEconomyPreset(byte side, WarEconomyPreset preset) => new WarOrderResult(true, "Economy preset");
        public WarCategoryProductionView ReadCategoryProduction(byte side) => default;
        public WarOrderResult AdjustCategoryAllocation(byte side, WarProductionCategory category, int deltaPoints) => new WarOrderResult(true, "Adjusted");
        public WarEconomyTelemetryView ReadEconomyTelemetry(byte side) => default;
        public WarFocusTreeView ReadFocusTree(byte side) => default;
        public WarOrderResult StartFocus(byte side, int focusId) => new WarOrderResult(true, "Focus started");
        public float GetMorale(byte side) => 82f;
        public WarDoctrine GetDoctrine(byte side) => WarDoctrine.Fortress;
        public WarOrderResult SetDoctrine(byte side, WarDoctrine doctrine) => new WarOrderResult(true, "Doctrine updated");
        public float GetOpsCostFactor(byte side) => 0.9f;
        public WarOrderResult AcceptContract(int contractId) => new WarOrderResult(true, "Contract accepted");
        public WarOrderResult CancelContract(int contractId) => new WarOrderResult(true, "Contract cancelled");
    }

    private sealed class FakeWarOpsPort : IWarOpsPort
    {
        public int PlanAiCalls;
        public int ContractCompletedCalls;
        public IReadOnlyList<WarOpsSiteView> OpsSites => Array.Empty<WarOpsSiteView>();
        public IReadOnlyList<WarOpsBaseView> OpsBases => Array.Empty<WarOpsBaseView>();
        public int OpsRevision => 17;
        public IReadOnlyList<WarOpsActionChoice> GetOpsActionsAt(byte side, int zoneId, int linkId, int unitId, float x, float z) => Array.Empty<WarOpsActionChoice>();
        public WarOpsResult CallOpsAction(byte side, WarOpsActionId actionId, int zoneId, int linkId, int unitId, float x, float z) => new WarOpsResult(true, "OPS fired");
        public void PlanAiOps(byte side, int frontId, int targetZoneId) => PlanAiCalls++;
        public bool TryGetOpsPoints(byte side, ulong playerId, out WarOpsOpView view)
        {
            view = new WarOpsOpView(50f, 100f, 2f, 3f, 5f, 4, true);
            return side == 1;
        }
        public void OnContractCompleted(byte side, ulong completerPlayerId, WarContractKind kind) => ContractCompletedCalls++;
    }

    private sealed class FakeWarOpsHostPort : IWarOpsHostPort
    {
        public int EffectsAdded;
        public int ContractsEmitted;
        public bool TrySpendPool(byte side, float cost) => side == 1 && cost <= 50f;
        public void AddOrUpdateEffect(WarEffectSpec spec) => EffectsAdded++;
        public int RemoveEffectsBySource(string sourceId) => sourceId == "ops" ? 3 : 0;
        public void EmitOpsContract(byte side, int zoneId, string sourceLabel, float x, float z) => ContractsEmitted++;
    }

    private sealed class CountingRunner : TickRunner
    {
        public int FrameCalls;
        public int LateCalls;
        public int FixedCalls;
        public bool Spin;

        public override void Tick(float dt)
        {
            FrameCalls++;
            if (Spin)
            {
                long until = System.Diagnostics.Stopwatch.GetTimestamp() + System.Diagnostics.Stopwatch.Frequency / 2000;
                while (System.Diagnostics.Stopwatch.GetTimestamp() < until) { }
            }
        }

        public override void LateTick(float dt) => LateCalls++;
        public override void FixedTick(float fixedDt) => FixedCalls++;
    }

    private static (string CfgPath, GameObject Root, SceneLifecycle Lifecycle, CoreLoop Loop, SettingsRegistry Settings, ServiceRegistry Services, HostSettingsBoard HostBoard, ClientSettingsBoard ClientBoard, ModuleContext Ctx)
        NewContext(string moduleId)
    {
        string cfgPath = Path.Combine(Path.GetTempPath(), "boscali_extarch_" + Guid.NewGuid().ToString("N") + ".cfg");
        var config = new ConfigFile(cfgPath, true);
        var settings = new SettingsRegistry(config);
        var root = new GameObject("Root_" + moduleId);
        var lifecycle = root.AddComponent<SceneLifecycle>();
        var loop = root.AddComponent<CoreLoop>();
        var services = new ServiceRegistry();
        var hostBoard = new HostSettingsBoard();
        var clientBoard = new ClientSettingsBoard();
        var log = new ManualLogSource("ExtArch_" + moduleId);
        var ctx = new ModuleContext(moduleId, root, lifecycle, log, settings, services, hostBoard, clientBoard, null, loop);
        return (cfgPath, root, lifecycle, loop, settings, services, hostBoard, clientBoard, ctx);
    }

    private static StatePortInfo? FindPort(StatePortInfo[] ports, string name)
    {
        for (int i = 0; i < ports.Length; i++)
        {
            if (string.Equals(ports[i].Name, name, StringComparison.Ordinal))
                return ports[i];
        }
        return null;
    }

    private static UnitHealthRecord? FindUnit(UnitHealthRecord[] units, string extId, string unitId)
    {
        for (int i = 0; i < units.Length; i++)
        {
            if (string.Equals(units[i].ExtensionId, extId, StringComparison.Ordinal) &&
                string.Equals(units[i].UnitId, unitId, StringComparison.Ordinal))
                return units[i];
        }
        return null;
    }

    private static CoreLoopJobSnapshot? FindJob(CoreLoopJobSnapshot[] jobs, string keyContains)
    {
        for (int i = 0; i < jobs.Length; i++)
        {
            if (jobs[i].ReportKey != null && jobs[i].ReportKey.IndexOf(keyContains, StringComparison.Ordinal) >= 0)
                return jobs[i];
        }
        return null;
    }

    public static void Run()
    {
        TestRunner.BeginSuite("89. Extension Architecture (ExtensionUnit, BindPort, CoreShellHost, Typed Ports, CoreLoop Profiling, ExtensionDiagnostics)");

        TestRunner.Run("ExtensionUnit and BoscaliExtension ensure idempotent settings, gate inactive/batch units, reject invalid PatchTypes, install in order, and rollback atomically", () =>
        {
            bool savedBatch = Application.isBatchMode;
            const string rollbackSlotName = "Test.ExtArch.RollbackSlot";
            var rollbackSlot = new StateSlot<IFakePort>(rollbackSlotName);
            var h = NewContext("ext-arch-units");
            try
            {
                ExtensionDiagnostics.Reset();
                Application.isBatchMode = false;

                var events = new List<string>();
                var u1 = new RecordingUnit("u1", events, new[] { typeof(PatchStubOne) }, enabledDefault: true);
                var uDisabled = new RecordingUnit("uDisabled", events, new[] { typeof(PatchStubTwo) }, enabledDefault: false);
                var uClient = new RecordingUnit("uClient", events, new[] { typeof(PatchStubThree) }, enabledDefault: true, clientOnly: true);
                var ext = new ComposedExtension("ext-gate", new ExtensionUnit[] { u1, uDisabled, uClient });

                ext.EnsureSettings(h.Settings);
                ext.EnsureSettings(h.Settings);
                TestRunner.Assert(ext.IsAvailable(h.Settings), "extension available");
                TestRunner.AssertEqual(1, ext.ConfigureCalls, "BoscaliExtension.ConfigureSettings runs once across repeated EnsureSettings/IsAvailable");
                TestRunner.AssertEqual(1, u1.ConfigureCalls, "enabled unit ConfigureSettings runs once");
                TestRunner.AssertEqual(1, uDisabled.ConfigureCalls, "disabled unit ConfigureSettings still runs once");
                TestRunner.AssertEqual(1, uClient.ConfigureCalls, "client unit ConfigureSettings runs once outside batch mode");

                Type[] activePatches = ext.PatchTypes;
                TestRunner.AssertEqual(2, activePatches.Length, "disabled unit PatchTypes excluded while active and client units included");
                TestRunner.Assert(Array.IndexOf(activePatches, typeof(PatchStubTwo)) < 0, "disabled PatchStubTwo excluded");

                ext.Install(h.Ctx);
                TestRunner.AssertEqual("install:u1 -> install:uClient", string.Join(" -> ", events), "units install strictly in declaration order");
                TestRunner.AssertEqual(0, uDisabled.InstallCalls, "disabled unit Install skipped");
                TestRunner.AssertEqual(2, h.Ctx.InstalledUnits, "InstalledUnits counts active installed units");

                ExtensionReport diag = ExtensionDiagnostics.Capture(h.Loop);
                TestRunner.AssertEqual(UnitHealthStatus.Loaded, FindUnit(diag.Units, "ext-gate", "u1").Value.Status, "u1 recorded Loaded");
                TestRunner.AssertEqual(UnitHealthStatus.Disabled, FindUnit(diag.Units, "ext-gate", "uDisabled").Value.Status, "uDisabled recorded Disabled");
                TestRunner.AssertEqual(UnitHealthStatus.Loaded, FindUnit(diag.Units, "ext-gate", "uClient").Value.Status, "uClient recorded Loaded");
                h.Ctx.Rollback();

                // Batch mode gates ClientOnly units before ConfigureSettings, PatchTypes, and Install.
                events.Clear();
                Application.isBatchMode = true;
                var batchClientUnit = new RecordingUnit("uBatchClient", events, new[] { typeof(PatchStubThree) }, clientOnly: true);
                var batchExt = new ComposedExtension("ext-batch", new ExtensionUnit[] { batchClientUnit });
                batchExt.EnsureSettings(h.Settings);
                TestRunner.AssertEqual(0, batchClientUnit.ConfigureCalls, "ClientOnly unit skips ConfigureSettings in batch mode");
                TestRunner.AssertEqual(0, batchExt.PatchTypes.Length, "ClientOnly unit PatchTypes excluded in batch mode");
                batchExt.Install(h.Ctx);
                TestRunner.AssertEqual(0, batchClientUnit.InstallCalls, "ClientOnly unit Install skipped in batch mode");
                Application.isBatchMode = false;

                // Intra-extension null and duplicate PatchTypes rejected with InvalidOperationException.
                bool threwNull = false;
                try
                {
                    var nullExt = new ComposedExtension("ext-null", new ExtensionUnit[] { new RecordingUnit("un", null, new Type[] { null }) });
                    nullExt.Install(h.Ctx);
                }
                catch (InvalidOperationException) { threwNull = true; }
                TestRunner.Assert(threwNull, "null patch type rejected with InvalidOperationException");

                bool threwDupUnits = false;
                try
                {
                    var dupExt = new ComposedExtension("ext-dup", new ExtensionUnit[]
                    {
                        new RecordingUnit("da", null, new[] { typeof(PatchStubOne) }),
                        new RecordingUnit("db", null, new[] { typeof(PatchStubOne) }),
                    });
                    dupExt.Install(h.Ctx);
                }
                catch (InvalidOperationException) { threwDupUnits = true; }
                TestRunner.Assert(threwDupUnits, "duplicate patch type across units rejected with InvalidOperationException");

                bool threwDupOwn = false;
                try
                {
                    var dupOwnExt = new ComposedExtension("ext-dup-own",
                        new ExtensionUnit[] { new RecordingUnit("do", null, new[] { typeof(PatchStubOne) }) },
                        ownPatchTypes: new[] { typeof(PatchStubOne) });
                    dupOwnExt.Install(h.Ctx);
                }
                catch (InvalidOperationException) { threwDupOwn = true; }
                TestRunner.Assert(threwDupOwn, "duplicate patch type between OwnPatchTypes and unit rejected with InvalidOperationException");

                // Atomic LIFO rollback when unit #2 throws mid-install.
                events.Clear();
                var rbCtx = new ModuleContext(
                    "ext-rollback", h.Root, h.Lifecycle, new ManualLogSource("RbTest"),
                    h.Settings, h.Services, h.HostBoard, h.ClientBoard, null, h.Loop);
                var rb1 = new RecordingUnit("rb1", events, bindSlot: rollbackSlot, bindProvider: new FakePortA());
                var rb2 = new RecordingUnit("rb2", events, throwOnInstall: true);
                var rb3 = new RecordingUnit("rb3", events);
                var rbExt = new ComposedExtension("ext-rollback", new ExtensionUnit[] { rb1, rb2, rb3 });

                bool installThrew = false;
                try { rbExt.Install(rbCtx); }
                catch (InvalidOperationException) { installThrew = true; }
                TestRunner.Assert(installThrew, "mid-install unit exception propagates for rollback");
                TestRunner.Assert(rollbackSlot.Available, "rb1 port bound before ModuleContext.Rollback");
                TestRunner.AssertEqual(0, rb3.InstallCalls, "rb3 never installed after rb2 threw");

                rbCtx.Rollback();
                TestRunner.Assert(!rollbackSlot.Available && rollbackSlot.Current == null, "rb1 BindPort rolled back cleanly");
                TestRunner.AssertEqual(0, rbCtx.BoundPorts, "BoundPorts reset to 0 on rollback");
                TestRunner.AssertEqual(0, rbCtx.InstalledUnits, "InstalledUnits reset to 0 on rollback");
                TestRunner.AssertEqual("install:rb1 -> install:rb2 -> teardown:rb2 -> teardown:rb1", string.Join(" -> ", events),
                    "LIFO rollback unwinds rb2 then rb1 cleanly");
                ExtensionReport rbDiag = ExtensionDiagnostics.Capture(h.Loop);
                TestRunner.AssertEqual(UnitHealthStatus.Failed, FindUnit(rbDiag.Units, "ext-rollback", "rb2").Value.Status, "rb2 recorded Failed");
            }
            finally
            {
                Application.isBatchMode = savedBatch;
                rollbackSlot.Unregister();
                h.Ctx.Rollback();
                h.Loop.ClearAll();
                ExtensionDiagnostics.Reset();
                if (File.Exists(h.CfgPath)) File.Delete(h.CfgPath);
            }
        });

        TestRunner.Run("ModuleContext.BindPort validates nulls, tracks StateHub snapshots, warns on overwrite, and unbinds reference-safely", () =>
        {
            const string slotName = "Test.ExtArch.OverwriteSlot";
            var slot = new StateSlot<IFakePort>(slotName);
            var hA = NewContext("provider-a");
            var hB = NewContext("provider-b");
            try
            {
                bool threwNullSlot = false;
                try { hA.Ctx.BindPort<IFakePort>(null, new FakePortA()); }
                catch (ArgumentNullException) { threwNullSlot = true; }
                TestRunner.Assert(threwNullSlot, "null slot throws ArgumentNullException");

                bool threwNullProvider = false;
                try { hA.Ctx.BindPort(slot, null); }
                catch (ArgumentNullException) { threwNullProvider = true; }
                TestRunner.Assert(threwNullProvider, "null provider throws ArgumentNullException");

                var portA = new FakePortA();
                var portB = new FakePortB();
                IFakePort returnedA = hA.Ctx.BindPort(slot, portA);
                TestRunner.Assert(ReferenceEquals(portA, returnedA), "BindPort returns bound provider");
                TestRunner.AssertEqual(1, hA.Ctx.BoundPorts, "BoundPorts incremented on ctxA");

                StatePortInfo? snapA = FindPort(StateHub.SnapshotPorts(), slotName);
                TestRunner.Assert(snapA.HasValue && snapA.Value.Bound, "StateHub reports Bound == true");
                TestRunner.AssertEqual("provider-a", snapA.Value.ProviderName, "StateHub reports provider-a");
                TestRunner.AssertEqual(nameof(IFakePort), snapA.Value.ContractType, "StateHub reports contract type name");

                IssueSnapshot warnBefore = ModLog.SnapshotWarnings();
                hB.Ctx.BindPort(slot, portB);
                IssueSnapshot warnAfter = ModLog.SnapshotWarnings();
                TestRunner.Assert(
                    warnAfter.Sites > warnBefore.Sites || warnAfter.Overflow > warnBefore.Overflow,
                    "overwriting bound port emits ModLog.WarnOnce warning");
                TestRunner.AssertEqual(1, hB.Ctx.BoundPorts, "BoundPorts incremented on ctxB");
                TestRunner.AssertEqual("provider-b", FindPort(StateHub.SnapshotPorts(), slotName).Value.ProviderName,
                    "StateHub updated to provider-b");

                // Rolling back provider A must NOT clobber provider B.
                hA.Ctx.Rollback();
                TestRunner.AssertEqual(0, hA.Ctx.BoundPorts, "ctxA BoundPorts reset to 0");
                TestRunner.AssertEqual(0, hA.Ctx.InstalledUnits, "ctxA InstalledUnits reset to 0");
                TestRunner.Assert(slot.Available && ReferenceEquals(portB, slot.Current), "rollback A preserves provider B");
                TestRunner.AssertEqual("provider-b", slot.ProviderName, "provider B name intact after rollback A");

                hB.Ctx.Rollback();
                TestRunner.Assert(!slot.Available && slot.Current == null, "rollback B unbinds provider B");
                TestRunner.AssertEqual(0, hB.Ctx.BoundPorts, "ctxB BoundPorts reset to 0");
                TestRunner.AssertEqual(0, hB.Ctx.InstalledUnits, "ctxB InstalledUnits reset to 0");
                TestRunner.Assert(!FindPort(StateHub.SnapshotPorts(), slotName).Value.Bound, "StateHub reports Bound == false after rollback B");
            }
            finally
            {
                hA.Ctx.Rollback();
                hB.Ctx.Rollback();
                slot.Unregister();
                hA.Loop.ClearAll();
                hB.Loop.ClearAll();
                if (File.Exists(hA.CfgPath)) File.Delete(hA.CfgPath);
                if (File.Exists(hB.CfgPath)) File.Delete(hB.CfgPath);
            }
        });

        TestRunner.Run("CoreShellHost attaches UI panels, resets active screens, handles batch mode, and disposes idempotently", () =>
        {
            bool savedBatch = Application.isBatchMode;
            var h = NewContext("core-shell");
            CoreShellHost shell = null;
            try
            {
                Application.isBatchMode = false;
                MfdPages.Items.Clear();
                MiscTabRegistry.Clear();
                h.Settings.Intel.Enabled.Value = true;
                var log = new ManualLogSource("CoreShellTest");

                shell = new CoreShellHost(h.Root, h.Lifecycle, h.Loop, h.Settings, h.Services, h.HostBoard, h.ClientBoard, log, log);
                TestRunner.Assert(h.Services.TryGet(out ThreatPictureService _), "ThreatPictureService registered when Intel enabled");
                TestRunner.AssertEqual(1, MiscTabRegistry.Items.Count, "HelpMiscTab registered at tab 0");
                TestRunner.Assert(MiscTabRegistry.Items[0] is HelpMiscTab, "tab 0 is HelpMiscTab");
                TestRunner.Assert(h.Loop.JobCount >= 2, "MfdPageHost and ThreatPictureService registered in CoreLoop");

                var offered = new[] { new ModuleMetadata("alpha", "Alpha", "Sum", "Desc", true) };
                Action release = shell.Attach(offered);
                TestRunner.AssertEqual(2, MfdPages.Items.Count, "Settings and Misc MFD panels attached");
                TestRunner.Assert(ReferenceEquals(offered, MissionPrompt.LastCreated.Offered), "MissionPrompt.Offered set");
                TestRunner.Assert(ReferenceEquals(offered, SettingsMfdPanel.LastCreated.Systems), "SettingsMfdPanel.Systems set");
                TestRunner.Assert(ReferenceEquals(h.ClientBoard, MissionPrompt.LastCreated.Board), "MissionPrompt.Board set");

                var screen = new MfdScreenStub { isActive = true };
                SettingsMfdPanel.LastCreated.Screen = screen;
                shell.ResetPanels();
                TestRunner.Assert(!screen.isActive && screen.CloseCount == 1, "ResetPanels closes active MFD screen");
                TestRunner.AssertEqual(1, SettingsMfdPanel.LastCreated.ResetCount, "SettingsMfdPanel reset once");
                TestRunner.AssertEqual(1, MiscMfdPanel.LastCreated.ResetCount, "MiscMfdPanel reset once");

                release();
                release();
                TestRunner.AssertEqual(0, MfdPages.Items.Count, "release removes MFD panels idempotently");
                TestRunner.AssertEqual(1, MiscTabRegistry.Items.Count, "release preserves help tab until Dispose");

                shell.Dispose();
                shell.Dispose();
                shell = null;
                TestRunner.AssertEqual(0, MiscTabRegistry.Items.Count, "Dispose removes help tab idempotently");

                // Batch mode skips UI panels and help tab safely.
                Application.isBatchMode = true;
                shell = new CoreShellHost(h.Root, h.Lifecycle, h.Loop, h.Settings, new ServiceRegistry(), h.HostBoard, h.ClientBoard, log, log);
                TestRunner.AssertEqual(0, MiscTabRegistry.Items.Count, "batch mode omits HelpMiscTab");
                Action batchRelease = shell.Attach(offered);
                TestRunner.AssertEqual(0, MfdPages.Items.Count, "batch mode omits MFD panels");
                batchRelease();
                shell.Dispose();
                shell.Dispose();
                shell = null;
            }
            finally
            {
                Application.isBatchMode = savedBatch;
                shell?.Dispose();
                MfdPages.Items.Clear();
                MiscTabRegistry.Clear();
                h.Loop.ClearAll();
                if (File.Exists(h.CfgPath)) File.Delete(h.CfgPath);
            }
        });

        TestRunner.Run("TheaterState typed ports isolate UnbindZoneUrban from UrbanSlot and ClearBindings clears all 5 slots", () =>
        {
            try
            {
                TheaterState.ClearBindings();
                var war = new FakeTheaterWarPort();
                var urban = new FakeTheaterUrbanPort();
                var zoneUrban = new FakeTheaterZoneUrbanPort();
                var territory = new FakeTerritoryHandler();
                var assault = new FakeAirAssaultHandler();

                TheaterState.BindWar(war);
                TheaterState.BindUrban(urban);
                TheaterState.BindZoneUrbanPort(zoneUrban);
                TheaterState.BindTerritory(territory);
                TheaterState.AirAssault.Bind(assault);

                TestRunner.Assert(TheaterState.TryMeasureCensus(null, out TheaterCensus c1) && c1.AirFriendly == 7, "War port TryMeasureCensus");
                TestRunner.Assert(TheaterState.TryGetLatestCensus(out TheaterCensus c2, out float t) && c2.GroundFriendly == 12 && t == 42.5f, "War port TryGetLatestCensus");
                TestRunner.Assert(TheaterState.TryGetContractMultiplier(1, out float mult) && mult == 1.5f, "War port contract multiplier");
                TestRunner.Assert(TheaterState.TryGetMorale(1, out float mor) && mor == 78f, "War port morale");
                TestRunner.Assert(TheaterState.TryGetShownMorale(1, out float sm, out float sc) && sm == 78f && sc == 1.5f, "War port shown morale");
                TheaterState.AwardMorale(1, 5f);
                TestRunner.AssertEqual(1, war.LastMoraleFaction, "AwardMorale routed faction");
                TestRunner.AssertNear(5f, war.LastMoraleDelta, 1e-5f, "AwardMorale routed delta");
                TestRunner.Assert(TheaterState.HighCommand != null && TheaterState.ActiveEvents != null, "War port exposes HighCommand and ActiveEvents");

                TestRunner.Assert(TheaterState.IsBaseUnderAttack, "Urban port IsBaseUnderAttack");
                TestRunner.Assert(TheaterState.TryGetUrbanSiege(out TheaterState.IUrbanSiegeHandler siege) && siege != null, "Urban port UrbanSiege");
                TestRunner.Assert(TheaterState.TryFortify(null, null, null, 3) && urban.FortifyCalls == 3, "Urban port TryFortify");
                TestRunner.Assert(!TheaterState.TryFortifyZone(0, 1), "ZoneUrban guards zoneId <= 0");
                TestRunner.Assert(!TheaterState.TryFortifyZone(9, 0), "ZoneUrban guards side == 0");
                TestRunner.Assert(TheaterState.TryFortifyZone(9, 1) && zoneUrban.FortifyZoneCalls == 1, "ZoneUrban TryFortifyZone");
                TestRunner.Assert(TheaterState.QueryZoneUrban(9, out int tier, out int intact, out int initial) && tier == 3 && intact == 5 && initial == 6, "ZoneUrban QueryZoneUrban");
                TestRunner.Assert(TheaterState.TryNearestFrontlineEdge(1, 0f, 0f, out float fx, out float fz) && fx == 100f && fz == 200f, "Territory port routed");
                TestRunner.Assert(TheaterState.AirAssault.ObservationAvailable, "AirAssault port routed");

                TheaterState.UnbindZoneUrban();
                TestRunner.Assert(!TheaterState.ZoneUrbanSlot.Available, "UnbindZoneUrban clears ZoneUrbanSlot");
                TestRunner.Assert(!TheaterState.TryFortifyZone(9, 1), "TryFortifyZone false after UnbindZoneUrban");
                TestRunner.Assert(TheaterState.UrbanSlot.Available && TheaterState.IsBaseUnderAttack && TheaterState.UrbanSiege != null,
                    "UnbindZoneUrban leaves UrbanSlot intact");
                TestRunner.Assert(TheaterState.WarSlot.Available && TheaterState.TerritorySlot.Available && TheaterState.AirAssaultSlot.Available,
                    "UnbindZoneUrban leaves remaining 3 slots intact");

                TheaterState.ClearBindings();
                TestRunner.Assert(!TheaterState.WarSlot.Available, "ClearBindings clears WarSlot");
                TestRunner.Assert(!TheaterState.UrbanSlot.Available, "ClearBindings clears UrbanSlot");
                TestRunner.Assert(!TheaterState.ZoneUrbanSlot.Available, "ClearBindings clears ZoneUrbanSlot");
                TestRunner.Assert(!TheaterState.TerritorySlot.Available, "ClearBindings clears TerritorySlot");
                TestRunner.Assert(!TheaterState.AirAssaultSlot.Available, "ClearBindings clears AirAssaultSlot");
                TestRunner.Assert(!TheaterState.IsBaseUnderAttack && TheaterState.UrbanSiege == null, "Urban fallbacks after ClearBindings");
            }
            finally
            {
                TheaterState.ClearBindings();
            }
        });

        TestRunner.Run("WarState typed ports keep Theater and Support lifetimes independent and preserve ports across ResetForScene", () =>
        {
            try
            {
                WarState.ClearBindings();
                var cmd = new FakeWarCommandPort();
                var ops = new FakeWarOpsPort();
                var opsHost = new FakeWarOpsHostPort();

                WarState.BindCommand(cmd);
                WarState.BindOpsPort(ops);
                WarState.BindOpsHostPort(opsHost);

                TestRunner.Assert(WarState.Available && WarState.Revision == 11 && WarState.TopologyRevision == 5 && WarState.CountersRevision == 9, "WarState command props routed");
                TestRunner.AssertNear(123.5f, WarState.GameTime, 1e-4f, "WarState GameTime routed");
                TestRunner.AssertEqual((byte)1, WarState.LocalSide, "WarState LocalSide routed");
                TestRunner.Assert(WarState.TryGetZone(4, out _) && WarState.TryGetPool(1, out _), "WarState zone/pool routed");
                TestRunner.AssertEqual(17, WarState.OpsRevision, "WarState OpsRevision routed");
                TestRunner.Assert(WarState.TryGetOpsPoints(1, 7UL, out WarOpsOpView opView) && opView.Balance == 50f, "WarState TryGetOpsPoints routed");
                TestRunner.Assert(WarState.TrySpendPool(1, 20f) && WarState.RemoveEffectsBySource("ops") == 3, "WarState OpsHost routed");

                // Unbind() clears CommandSlot + OpsHostSlot + preview/causal ONLY (preserves OpsSlot).
                WarState.SetActivePreview(cmd.PreviewOrder(default));
                WarState.RecordCausalFeedback("Before unbind", 10f);
                WarState.Unbind();
                TestRunner.Assert(!WarState.CommandSlot.Available, "Unbind clears CommandSlot");
                TestRunner.Assert(!WarState.OpsHostSlot.Available, "Unbind clears OpsHostSlot");
                TestRunner.Assert(!WarState.ActivePreview.Valid && WarState.LastCausalSentence == string.Empty, "Unbind clears preview and causal state");
                TestRunner.Assert(WarState.OpsSlot.Available && WarState.OpsRevision == 17, "Unbind preserves OpsSlot");

                // Rebind Command + OpsHost, then UnbindOps() clears OpsSlot ONLY.
                WarState.BindCommand(cmd);
                WarState.BindOpsHostPort(opsHost);
                WarState.UnbindOps();
                TestRunner.Assert(!WarState.OpsSlot.Available && WarState.OpsRevision == 0, "UnbindOps clears OpsSlot");
                TestRunner.Assert(WarState.CommandSlot.Available && WarState.Available, "UnbindOps preserves CommandSlot");
                TestRunner.Assert(WarState.OpsHostSlot.Available && WarState.TrySpendPool(1, 10f), "UnbindOps preserves OpsHostSlot");

                // ResetForScene() preserves all 3 ports while clearing preview/causal and calling cmd.ResetScene().
                WarState.BindOpsPort(ops);
                WarState.SetActivePreview(cmd.PreviewOrder(default));
                WarState.RecordCausalFeedback("Scene causal", 50f);
                WarState.ResetForScene();
                TestRunner.AssertEqual(1, cmd.ResetSceneCount, "ResetForScene invokes IWarCommandPort.ResetScene");
                TestRunner.Assert(!WarState.ActivePreview.Valid && WarState.LastCausalSentence == string.Empty, "ResetForScene clears preview and causal state");
                TestRunner.Assert(WarState.CommandSlot.Available && WarState.OpsSlot.Available && WarState.OpsHostSlot.Available,
                    "ResetForScene preserves all 3 ports");

                WarState.ClearBindings();
                TestRunner.Assert(!WarState.CommandSlot.Available && !WarState.OpsSlot.Available && !WarState.OpsHostSlot.Available,
                    "ClearBindings clears all 3 WarState slots");
            }
            finally
            {
                WarState.ClearBindings();
            }
        });

        TestRunner.Run("CoreLoop profiling toggle keeps zero-overhead stats when off, records faults and timings, and resets counters", () =>
        {
            var root = new GameObject("LoopProfRoot");
            var loop = root.AddComponent<CoreLoop>();
            try
            {
                var runner = new CountingRunner { Spin = false };
                loop.RegisterRunner("prof-mod", runner, TickMask.All);
                int afterFault = 0;
                loop.RegisterEveryFrame("prof-mod", () => throw new InvalidOperationException("cold fault"), TickPhase.Update, label: "Boom");
                loop.RegisterEveryFrame("prof-mod", () => afterFault++, TickPhase.Update, label: "AfterBoom");

                loop.ProfileTicks = false;
                loop.StepUpdate(0.016f, 1f, 1f);
                loop.StepLateUpdate(0.016f);
                loop.StepFixedUpdate(0.02f);

                TestRunner.AssertEqual(1, runner.FrameCalls, "runner Update ran with ProfileTicks=false");
                TestRunner.AssertEqual(1, runner.LateCalls, "runner Late ran with ProfileTicks=false");
                TestRunner.AssertEqual(1, runner.FixedCalls, "runner Fixed ran with ProfileTicks=false");
                TestRunner.AssertEqual(1, afterFault, "healthy job ran after throwing job");

                CoreLoopJobSnapshot[] offSnap = loop.SnapshotJobs(resetStats: false);
                CoreLoopJobSnapshot runnerOff = FindJob(offSnap, "CountingRunner").Value;
                CoreLoopJobSnapshot boomOff = FindJob(offSnap, "Boom").Value;
                TestRunner.AssertEqual(0L, runnerOff.Calls, "ProfileTicks=false leaves Calls == 0");
                TestRunner.AssertEqual(0.0, runnerOff.TotalMs, "ProfileTicks=false leaves TotalMs == 0");
                TestRunner.AssertEqual(0.0, runnerOff.MaxMs, "ProfileTicks=false leaves MaxMs == 0");
                TestRunner.AssertEqual(1, boomOff.Faults, "Faults still counted when ProfileTicks=false");

                loop.ProfileTicks = true;
                runner.Spin = true;
                loop.StepUpdate(0.016f, 2f, 2f);
                loop.StepLateUpdate(0.016f);
                loop.StepFixedUpdate(0.02f);

                CoreLoopJobSnapshot[] resetSnap = loop.SnapshotJobs(resetStats: true);
                CoreLoopJobSnapshot runnerOn = FindJob(resetSnap, "CountingRunner").Value;
                CoreLoopJobSnapshot boomOn = FindJob(resetSnap, "Boom").Value;
                TestRunner.AssertEqual(3L, runnerOn.Calls, "ProfileTicks=true records Calls across all 3 phases");
                TestRunner.Assert(runnerOn.TotalMs > 0.0 && runnerOn.MaxMs > 0.0 && runnerOn.TotalMs >= runnerOn.MaxMs,
                    "ProfileTicks=true records non-zero TotalMs >= MaxMs");
                TestRunner.AssertEqual(2, boomOn.Faults, "throwing job Faults incremented across both runs");
                TestRunner.AssertEqual(1L, boomOn.Calls, "throwing job Calls recorded when ProfileTicks=true");

                CoreLoopJobSnapshot[] afterReset = loop.SnapshotJobs(resetStats: false);
                CoreLoopJobSnapshot runnerZero = FindJob(afterReset, "CountingRunner").Value;
                CoreLoopJobSnapshot boomZero = FindJob(afterReset, "Boom").Value;
                TestRunner.AssertEqual(0L, runnerZero.Calls, "SnapshotJobs(resetStats: true) resets Calls");
                TestRunner.AssertEqual(0.0, runnerZero.TotalMs, "SnapshotJobs(resetStats: true) resets TotalMs");
                TestRunner.AssertEqual(0.0, runnerZero.MaxMs, "SnapshotJobs(resetStats: true) resets MaxMs");
                TestRunner.AssertEqual(0, boomZero.Faults, "SnapshotJobs(resetStats: true) resets Faults");

                loop.StepUpdate(0.016f, 3f, 3f);
                TestRunner.AssertEqual(1L, FindJob(loop.SnapshotJobs(), "CountingRunner").Value.Calls, "calls accumulate again");
                loop.ResetForScene();
                CoreLoopJobSnapshot sceneZero = FindJob(loop.SnapshotJobs(), "CountingRunner").Value;
                CoreLoopJobSnapshot sceneBoomZero = FindJob(loop.SnapshotJobs(), "Boom").Value;
                TestRunner.AssertEqual(0L, sceneZero.Calls, "ResetForScene resets Calls");
                TestRunner.AssertEqual(0.0, sceneZero.TotalMs, "ResetForScene resets TotalMs");
                TestRunner.AssertEqual(0.0, sceneZero.MaxMs, "ResetForScene resets MaxMs");
                TestRunner.AssertEqual(0, sceneBoomZero.Faults, "ResetForScene resets Faults");
            }
            finally
            {
                loop.ClearAll();
            }
        });

        TestRunner.Run("ExtensionDiagnostics distinguishes Snapshot vs Drain and formats deterministic ordered reports", () =>
        {
            var root = new GameObject("DiagRoot");
            var loop = root.AddComponent<CoreLoop>();
            var testSlot = new StateSlot<IFakePort>("Test.ExtArch.DiagPort");
            try
            {
                ExtensionDiagnostics.Reset();

                var counts = new IssueCounts();
                TestRunner.AssertEqual(1, counts.Record("alpha"), "first alpha");
                TestRunner.AssertEqual(2, counts.Record("alpha"), "second alpha");
                TestRunner.AssertEqual(1, counts.Record("beta"), "first beta");
                IssueSnapshot s1 = counts.Snapshot();
                IssueSnapshot s2 = counts.Snapshot();
                TestRunner.AssertEqual(2, s1.Sites, "Snapshot reports 2 sites");
                TestRunner.AssertEqual(1L, s1.Repeats, "Snapshot reports 1 repeat");
                TestRunner.AssertEqual("alpha", s1.MostFrequent, "Snapshot reports most frequent");
                TestRunner.AssertEqual(2, s1.Peak, "Snapshot reports peak");
                TestRunner.AssertEqual(s1.Sites, s2.Sites, "Snapshot is non-destructive (sites)");
                TestRunner.AssertEqual(s1.Repeats, s2.Repeats, "Snapshot is non-destructive (repeats)");
                TestRunner.AssertEqual(3, counts.Record("alpha"), "Record continues incrementing after Snapshot");

                string summary = counts.Drain("warnings");
                TestRunner.Assert(summary != null && summary.Contains("sites=2 repeats=2"), "Drain returns summary when repeats > 0");
                TestRunner.Assert(counts.Snapshot().IsEmpty, "Drain clears all counts");

                counts.Record("single");
                TestRunner.Assert(counts.Drain("warnings") == null, "Drain returns null when no repeats or overflow");
                for (int i = 0; i < IssueCounts.Limit; i++)
                    counts.Record("k" + i);
                TestRunner.AssertEqual(-1, counts.Record("overflow-1"), "first overflow returns -1");
                TestRunner.AssertEqual(0, counts.Record("overflow-2"), "subsequent overflow returns 0");
                TestRunner.AssertEqual(2L, counts.Snapshot().Overflow, "Overflow count tracked");

                // Deterministic Format() ordering: faults desc, TotalMs desc, ReportKey ordinal.
                var synthetic = new ExtensionReport(
                    extensions: new[]
                    {
                        new ExtensionHealthRecord("z-ext", "Z", ExtensionHealthStatus.Disabled, 0, 0, 0, 0, 0, 0),
                        new ExtensionHealthRecord("a-ext", "A", ExtensionHealthStatus.Loaded, 5, 2, 3, 0, 1, 1),
                        new ExtensionHealthRecord("m-ext", "M", ExtensionHealthStatus.Degraded, 4, 1, 2, 1, 1, 0),
                        new ExtensionHealthRecord("f-ext", "F", ExtensionHealthStatus.FailedInstall, 1, 0, 0, 0, 0, 0),
                    },
                    units: new[]
                    {
                        new UnitHealthRecord("a-ext", "u2", UnitHealthStatus.Loaded, 2, 1),
                        new UnitHealthRecord("a-ext", "u1", UnitHealthStatus.Disabled, 0, 0),
                    },
                    channels: new[] { new StateChannelInfo("ch", true, true) },
                    ports: new[]
                    {
                        new StatePortInfo("p2", "IPort", "mod-b", true),
                        new StatePortInfo("p1", "IPort", "", false),
                    },
                    jobs: new[]
                    {
                        new CoreLoopJobSnapshot("m", null, "job.z", TickMask.Frame, NetRole.Any, 0f, true, 1, 10.0, 10.0, 0),
                        new CoreLoopJobSnapshot("m", null, "job.b", TickMask.Frame, NetRole.Any, 0f, true, 1, 5.0, 5.0, 2),
                        new CoreLoopJobSnapshot("m", null, "job.a", TickMask.Frame, NetRole.Any, 0f, true, 1, 5.0, 5.0, 2),
                        new CoreLoopJobSnapshot("m", null, "job.fast", TickMask.Frame, NetRole.Any, 0f, true, 1, 2.0, 2.0, 0),
                        new CoreLoopJobSnapshot("m", null, "job.slow", TickMask.Frame, NetRole.Any, 0f, true, 1, 10.0, 10.0, 0),
                    },
                    warnings: new IssueSnapshot(1, 0, 0, "w", 1),
                    patchFailures: new IssueSnapshot(0, 0, 0, null, 0),
                    totalFaults: 4,
                    boundPorts: 1);

                string line = ExtensionDiagnostics.FormatSummaryLine(in synthetic);
                TestRunner.AssertEqual(
                    "Extensions: 1 loaded (1 degraded, 1 failed, 1 disabled), 2 units, 1 state channels, 1/2 ports bound, 5 jobs, 4 job faults, 1 warn sites, 0 patch-guard sites.",
                    line,
                    "FormatSummaryLine matches exact counts");

                string formatted = ExtensionDiagnostics.Format(in synthetic);
                int idxA = formatted.IndexOf("job job.a", StringComparison.Ordinal);
                int idxB = formatted.IndexOf("job job.b", StringComparison.Ordinal);
                int idxSlow = formatted.IndexOf("job job.slow", StringComparison.Ordinal);
                int idxZ = formatted.IndexOf("job job.z", StringComparison.Ordinal);
                int idxFast = formatted.IndexOf("job job.fast", StringComparison.Ordinal);
                TestRunner.Assert(idxA > 0 && idxA < idxB && idxB < idxSlow && idxSlow < idxZ && idxZ < idxFast,
                    "Format sorts jobs by faults desc, TotalMs desc, ReportKey ordinal");

                // Live Capture(loop) reflects recorded extensions, units, bound ports, and job faults.
                ExtensionDiagnostics.RecordExtension("live-ext", "Live", ExtensionHealthStatus.Loaded, 3, 1, 2, 0, 1, 1);
                ExtensionDiagnostics.RecordUnit("live-ext", "live-u", UnitHealthStatus.Loaded, 3, 2);
                testSlot.Bind(new FakePortA(), "live-ext");
                loop.RegisterEveryFrame("live-ext", () => throw new InvalidOperationException("live fault"), label: "LiveJob");
                loop.StepUpdate(0.016f, 1f, 1f);
                ExtensionReport live = ExtensionDiagnostics.Capture(loop);
                TestRunner.AssertEqual(1, live.Extensions.Length, "Capture includes recorded extension");
                TestRunner.AssertEqual(1, live.Units.Length, "Capture includes recorded unit");
                TestRunner.AssertEqual(1, live.TotalFaults, "Capture sums job faults");
                TestRunner.Assert(FindPort(live.Ports, "Test.ExtArch.DiagPort").Value.Bound, "Capture includes bound port");
                TestRunner.Assert(live.BoundPorts >= 1, "Capture counts bound ports");
            }
            finally
            {
                testSlot.Unregister();
                loop.ClearAll();
                ExtensionDiagnostics.Reset();
            }
        });

        TestRunner.EndSuite();
    }
}
