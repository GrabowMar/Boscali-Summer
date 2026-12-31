using System.IO;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Theater.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class TheaterPerfStabilityTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("Theater Performance, Stability & Multiplayer Contracts");

        TestRunner.Run("WarCommandController rejects closed seats and invalid enum values on active theater", () =>
        {
            var model = new WarModel();
            var z1 = new Zone(1, "Alpha", WarZoneKind.Airbase, 0f, 0f, owner: 1, strength: 0.7f);
            var z2 = new Zone(2, "Bravo", WarZoneKind.Town, 3000f, 0f, owner: 2, strength: 0.5f);
            model.SetGraph(new[] { z1, z2 }, new[] { new Link(1, 1, 2) }, gameTime: 10f);

            var ctrl = new WarCommandController();
            ctrl.SeatsClosed = true;
            WarOrderResult closed = ctrl.TakeSeat(1, 42UL, "Pilot", ai: null, isHost: false);
            TestRunner.Assert(!closed.Accepted, "SeatsClosed blocks TakeSeat");

            ctrl.SeatsClosed = false;
            WarOrderResult taken = ctrl.TakeSeat(1, 42UL, "Pilot", ai: null, isHost: false);
            TestRunner.Assert(taken.Accepted, "TakeSeat succeeds when open");

            int sector1 = model.GetSectorIdOfZone(1);
            WarOrderResult badOrder = ctrl.CommandGroupsToSector(model, 1, 42UL, false, new[] { 1 }, sector1, (WarSectorOrderKind)99, null);
            TestRunner.Assert(!badOrder.Accepted, "invalid sector order rejected");

            WarOrderResult badStance = ctrl.CommandGroupsToSector(model, 1, 42UL, false, new[] { 1 }, sector1, WarSectorOrderKind.Garrison, (WarGroupStance)99);
            TestRunner.Assert(!badStance.Accepted, "invalid group stance rejected");

            WarOrderResult badTemplate = ctrl.DeployGroupInSector(model, 1, 42UL, false, (WarGroupTemplate)99, sector1, false);
            TestRunner.Assert(!badTemplate.Accepted, "invalid group template rejected");

            WarOrderResult badGeneral = ctrl.AssignGeneral(model, 1, 42UL, false, 999, WarGeneralAttachmentKind.TheaterHq, 1);
            TestRunner.Assert(!badGeneral.Accepted, "missing general rejected");
        });

        TestRunner.Run("Theater source contracts enforce crash, leak, caching, and MP fixes", () =>
        {
            string airAssault = Read("src", "Features", "Theater", "Runtime", "AirAssaultController.cs");
            AssertContains(airAssault, "cachedWarHeliEncyclopedia", "AirAssaultController tracks heli encyclopedia separately");
            AssertContains(airAssault, "cachedWarGunshipEncyclopedia", "AirAssaultController tracks gunship encyclopedia separately");
            AssertContains(airAssault, "urban != null ? urban.TroopsPerDeploy.Value", "DeployHalo guards null urban settings");
            AssertContains(airAssault, "rappelWaves = Math.Max(0, rappelWaves - 1);", "ResolveRappelCamps resets rappelWaves in finally");
            AssertContains(airAssault, "pendingDrops = Math.Max(0, pendingDrops - 1);", "ResolveLater resets pendingDrops in finally");
            AssertContains(airAssault, "if (FactionRegistry.airbaseLookup == null) return null;", "FindNearestAirbase guards null airbaseLookup");

            string transit = Read("src", "Features", "Theater", "Runtime", "WarGeneralTransitService.cs");
            AssertContains(transit, "cachedFallbackEncyclopedia", "WarGeneralTransitService tracks fallback building encyclopedia separately");

            string glide = Read("src", "Features", "Theater", "Runtime", "GroundGlide.cs");
            AssertContains(glide, "if (along.sqrMagnitude > 1e-6f)", "GroundGlide guards degenerate LookRotation vector");
            AssertContains(glide, "float.IsFinite(axis.y) && float.IsFinite(axis.z)", "GroundGlide checks all axis components for finiteness");

            string airLobotomy = Read("src", "Features", "Theater", "Patches", "AirLobotomyPatches.cs");
            AssertContains(airLobotomy, "expiredToggleIds", "AirSimplePhysicsState prunes expired entries before clearing all");

            string bigBattle = Read("src", "Features", "Theater", "Patches", "BigBattlePerfPatches.cs");
            AssertContains(bigBattle, "if (hq == null) return list;", "TurretOutOfReachPatch guards null HQ before forwarding");
            AssertContains(bigBattle, "if (stations == null) return true;", "OutOfReach guards null stations");
            AssertContains(bigBattle, "if (!(distSq > 0f)) return false;", "OutOfReach guards zero distance");

            string urbanDmg = Read("src", "Features", "Theater", "Patches", "UrbanDamagePatches.cs");
            AssertContains(urbanDmg, "if (!visualOnly || ___impacted || !GameAccess.IsServer() || owner == null || !owner.remoteSim)", "JoinedGunfirePatch skips non-server/non-visual rounds in Prefix");

            string garrisons = Read("src", "Features", "Theater", "Runtime", "ZoneGarrisonManager.cs");
            AssertContains(garrisons, "cachedGarrisonsEnabled = urban.GarrisonsEnabled.Value;", "ZoneGarrisonManager caches GarrisonsEnabled");
            AssertContains(garrisons, "cachedSiegeEnabled = urban.SiegeEnabled.Value;", "ZoneGarrisonManager caches SiegeEnabled");
            AssertContains(garrisons, "cachedStrikeSuppression = urban.StrikeSuppression.Value;", "ZoneGarrisonManager caches StrikeSuppression");

            string steerer = Read("src", "Features", "Theater", "Runtime", "WarRegimentSteerer.cs");
            AssertContains(steerer, "nextTacticsRefreshAt = now + 0.5f;", "WarRegimentSteerer throttles tacticsEnabled config read");
            AssertContains(steerer, "bridges.Clear();\n        bridgesOf = null;", "WarRegimentSteerer clears cached bridges on ResetForScene");

            string steererGroups = Read("src", "Features", "Theater", "Runtime", "WarRegimentSteerer.Groups.cs");
            AssertContains(steererGroups, "if (!model.TryGetZone(road.ZoneA, out ours) || !model.TryGetZone(road.ZoneB, out theirs)) return false;", "TryEnds checks TryGetZone results");

            string trenchOverlay = Read("src", "Features", "Theater", "Presentation", "TrenchMapOverlay.cs");
            AssertContains(trenchOverlay, "settings.Enabled.SettingChanged += HandleSettingsChanged;", "TrenchMapOverlay caches Enabled via SettingChanged");
            AssertContains(trenchOverlay, "settings.Enabled.SettingChanged -= HandleSettingsChanged;", "TrenchMapOverlay unsubscribes SettingChanged");

            string lzCue = Read("src", "Features", "Theater", "Runtime", "LandingZoneCue.cs");
            AssertContains(lzCue, "stickMapCaptions", "LandingZoneCue caches map stick captions");
            int maxIdx = lzCue.IndexOf("if (map == null || map.mapImage == null || !DynamicMap.mapMaximized)", System.StringComparison.Ordinal);
            int copyIdx = lzCue.IndexOf("AirAssaultVisuals.CopyActiveHaloSticks(activeSticks);", maxIdx > 0 ? maxIdx : 0, System.StringComparison.Ordinal);
            TestRunner.Assert(maxIdx > 0 && copyIdx > maxIdx, "UpdateMapSticks checks mapMaximized before CopyActiveHaloSticks");

            string airAssaultNet = Read("src", "Features", "Theater", "Runtime", "AirAssaultNet.cs");
            AssertNotContains(airAssaultNet, "throttle.Remove((ulong)ac.persistentID.Id);", "AirAssaultNet avoids removing unrelated persistentID throttle key");
            AssertContains(airAssaultNet, "if (!GameAccess.IsServer() || aircraft == null || count <= 0) return;", "BroadcastExfilDone guards server and count");
            AssertContains(airAssaultNet, "NetHub.CanSendToServer(client)", "RequestExfil checks CanSendToServer");
            AssertContains(airAssaultNet, "private void OnDestroy() => ResetForScene();", "AirAssaultNet clears throttle on OnDestroy");

            string lzNet = Read("src", "Features", "Theater", "Runtime", "LandingZoneNet.cs");
            AssertNotContains(lzNet, "throttle.Remove((ulong)ac.persistentID.Id);", "LandingZoneNet avoids removing unrelated persistentID throttle key");

            string siegeNet = Read("src", "Features", "Theater", "Runtime", "UrbanSiegeNet.cs");
            AssertContains(siegeNet, "Defender = NetText.Clip(r.ReadString(), MaxFactionLength)", "UrbanSiegeNet clips Defender on Read");
            AssertContains(siegeNet, "Zone = NetText.Clip(r.ReadString(), MaxZoneLength)", "UrbanSiegeNet clips Zone on Read");
            AssertContains(siegeNet, "!MissionProfile.AllowsModule(\"urban-combat\")", "UrbanSiegeNet checks urban-combat module gate");

            string warNet = Read("src", "Features", "Theater", "Runtime", "WarNet.cs");
            AssertContains(warNet, "seats ??= owner.ExportSeats();", "BroadcastSnapshot lazily exports seats for remote peers");
            // Read-only STR watching on Escalation (living-war off) is intentional.
            int recvGraphIdx = warNet.IndexOf("internal void ReceiveGraph(", System.StringComparison.Ordinal);
            int recvSnapIdx = warNet.IndexOf("internal void ReceiveSnapshot(", System.StringComparison.Ordinal);
            TestRunner.Assert(recvGraphIdx > 0 && recvSnapIdx > recvGraphIdx, "WarNet receivers located");
            string recvGraphBody = warNet.Substring(recvGraphIdx, recvSnapIdx - recvGraphIdx);
            AssertNotContains(recvGraphBody, "AllowsModule(\"living-war\")", "ReceiveGraph remains open for read-only STR watching");

            string warMap = Read("src", "Features", "Theater", "Presentation", "WarSectorMapLayer.cs");
            AssertContains(warMap, "FlatMapPlace => 5", "WarSectorMapLayer renders at FlatMapPlace 5");

            string spine = Read("src", "Features", "Theater", "Runtime", "WarSpineService.cs");
            AssertContains(spine, "if (stagingZoneSidePower.Length > 0) Array.Clear(stagingZoneSidePower, 0, stagingZoneSidePower.Length);", "WarSpineService clears stagingZoneSidePower on ResetForScene");

            string trenchMgr = Read("src", "Features", "Theater", "Runtime", "TrenchManager.cs");
            AssertContains(trenchMgr, "Array.Clear(factions, 0, factions.Length);", "TrenchManager clears factions array on ResetForScene");

            string plant = Read("src", "Features", "Theater", "Runtime", "WarPlantService.cs");
            AssertContains(plant, "restoredFrame = -1;", "WarPlantService resets restoredFrame on ResetForScene");

            string supply = Read("src", "Features", "Theater", "Runtime", "WarSupplyLogistics.cs");
            AssertNotContains(supply, "FindFirstLiveConvoyVehicle", "dead FindFirstLiveConvoyVehicle removed");
        });

        TestRunner.EndSuite();
    }

    private static string Read(params string[] parts) =>
        File.ReadAllText(TestRepo.Path(parts)).Replace("\r\n", "\n");

    private static void AssertContains(string text, string needle, string message) =>
        TestRunner.Assert(text.Contains(needle, System.StringComparison.Ordinal), message);

    private static void AssertNotContains(string text, string needle, string message) =>
        TestRunner.Assert(!text.Contains(needle, System.StringComparison.Ordinal), message);
}
