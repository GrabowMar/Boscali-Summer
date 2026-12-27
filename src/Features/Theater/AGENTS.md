# `src/Features/Theater/` — Theater

- **Module**: [TheaterModule.cs](TheaterModule.cs) (`namespace BoscaliSummer.Features.Theater`, `id = "theater"`, `AffectsBattlefield = true`, 135 `.cs` files; settings in [TheaterSettings.cs](TheaterSettings.cs))

## Independence & Synergies

- Depends only on `Core` (`Dependencies` not overridden); zero references to sibling feature namespaces.
- **Outbound `Core/State` bindings**: publishes `TheaterState`, `WarState`, `WarResources`, `SecondaryObjectivesState`, `JobBoardState`, `LandingZoneState`, and `WorldFireService.IsBuildingOccupied`.
- **Optional inbound synergies** (degrade gracefully when absent):
  - **Command**: `CommandOverlayState` (map projection, selection, layer toggles, tactical log/order pings) and optional `ctx.Registry.TryGet("Command", "GridCellSizeMetres", ...)` fallback to `TacticalSectorGrid.DefaultCellSize`.
  - **Support**: `SupportFrontState` (`IsOpsUnit`, `IsOpsAsset`) prevents hijacking or double-counting Support OPS units.
  - **Wing / Aircraft**: `WingRosterState` (member/task exclusions), `UnitControlState` (player-possessed unit yield), and `AircraftCapabilityState` (`PlayersOnly` spawn filter).

## Structure

All layers are flat (canonical `BoscaliSummer.Features.Theater[.<Layer>]` namespaces):

- **`Domain/`** (44 files): pure rules, models, and math (no `NuclearOption`/`Mirage`) — living war spine ([WarModel.cs](Domain/WarModel.cs), [WarGeneralAi.cs](Domain/WarGeneralAi.cs), [WarTheaterRules.cs](Domain/WarTheaterRules.cs), [WarEconomyModel.cs](Domain/WarEconomyModel.cs), [WarSnapshotData.cs](Domain/WarSnapshotData.cs)), trenches ([TrenchRules.cs](Domain/TrenchRules.cs)), naval/pathing ([NavalTask.cs](Domain/NavalTask.cs), [RoadPathfinderAStar.cs](Domain/RoadPathfinderAStar.cs)), combat ([CombatRules.cs](Domain/CombatRules.cs), [EmconBook.cs](Domain/EmconBook.cs)), air survival ([AirStationPolicy.cs](Domain/AirStationPolicy.cs)), and urban combat ([GarrisonMath.cs](Domain/GarrisonMath.cs), [BattleHeat.cs](Domain/BattleHeat.cs)).
- **`Runtime/`** (52 files): scene services, `CoreLoop` runners, and net handlers — war spine ([WarSpineService.cs](Runtime/WarSpineService.cs), [WarSpineService.Factories.cs](Runtime/WarSpineService.Factories.cs), [WarSpineService.ProductionSave.cs](Runtime/WarSpineService.ProductionSave.cs), [WarStateAdapters.cs](Runtime/WarStateAdapters.cs), [WarNet.cs](Runtime/WarNet.cs), [WarPlantService.cs](Runtime/WarPlantService.cs), [TheaterAirDirector.cs](Runtime/TheaterAirDirector.cs)), strategic ([TerritoryControlView.cs](Runtime/TerritoryControlView.cs)), trenches ([TrenchManager.cs](Runtime/TrenchManager.cs), [TrenchNet.cs](Runtime/TrenchNet.cs)), naval/combat ([NavalFrontService.cs](Runtime/NavalFrontService.cs), [CombatAdjustService.cs](Runtime/CombatAdjustService.cs), [UnitLobotomyRuntime.cs](Runtime/UnitLobotomyRuntime.cs)), and urban combat ([ZoneGarrisonManager.cs](Runtime/ZoneGarrisonManager.cs), [BaseDefenseAlarmService.cs](Runtime/BaseDefenseAlarmService.cs), [AirAssaultController.cs](Runtime/AirAssaultController.cs), [AirAssaultNet.cs](Runtime/AirAssaultNet.cs), [LandingZoneNet.cs](Runtime/LandingZoneNet.cs), [UrbanSiegeNet.cs](Runtime/UrbanSiegeNet.cs)).
- **`Presentation/`** (12 files): map layers, HUD runners, and encyclopedia UI — [WarFrontMapLayer.cs](Presentation/WarFrontMapLayer.cs), [WarHudFeedbackRunner.cs](Presentation/WarHudFeedbackRunner.cs), [TrenchMapOverlay.cs](Presentation/TrenchMapOverlay.cs), [UrbanSiegeMapLayer.cs](Presentation/UrbanSiegeMapLayer.cs), [UrbanSiegeHudLine.cs](Presentation/UrbanSiegeHudLine.cs), [EventsAlertBanner.cs](Presentation/EventsAlertBanner.cs), [EncyclopediaWindow.cs](Presentation/EncyclopediaWindow.cs), [EncyclopediaMfdPanel.cs](Presentation/EncyclopediaMfdPanel.cs).
- **`Patches/`** (14 files): Harmony patches registered 1-to-1 in `TheaterModule.PatchTypes` — [TheaterOpsPatches.cs](Patches/TheaterOpsPatches.cs), [GroundPathingPatches.cs](Patches/GroundPathingPatches.cs), [GroundLobotomyPatches.cs](Patches/GroundLobotomyPatches.cs), [AirLobotomyPatches.cs](Patches/AirLobotomyPatches.cs), [AirMissionStationPatch.cs](Patches/AirMissionStationPatch.cs), [WarAirDeployPatch.cs](Patches/WarAirDeployPatch.cs), [CombatPatches.cs](Patches/CombatPatches.cs), [TrenchPatches.cs](Patches/TrenchPatches.cs), [UrbanSiegePatches.cs](Patches/UrbanSiegePatches.cs), [UrbanDamagePatches.cs](Patches/UrbanDamagePatches.cs), [StrikeSuppressionPatches.cs](Patches/StrikeSuppressionPatches.cs).
- **`Visuals/`** (11 files): instanced visuals, smoke, flares, and warzone audio/FX — [TrenchInstancedRenderer.cs](Visuals/TrenchInstancedRenderer.cs), [SmokeCloudVisual.cs](Visuals/SmokeCloudVisual.cs), [OccupiedBuildingMarking.cs](Visuals/OccupiedBuildingMarking.cs), [AirAssaultVisuals.cs](Visuals/AirAssaultVisuals.cs), [UrbanBattleDirector.cs](Visuals/UrbanBattleDirector.cs).

## Key Invariants & Notes

- **Frozen `SimHooks` contracts**:
  - Keep `AirAssaultNet` and `LandingZoneNet` as `: MonoBehaviour` (`SimHooks` resolves them via `RuntimeComponent<T>()`).
  - Preserve `WarFrontMapLayer` private fields `mapRoot`, `staticVector`, `countersVector`, and `animVector`.
- **Shared Core hubs**: use `FactionSideMap` from Core (no local faction-side tables) and `CoreLoop` runners (`ctx.BindPeerDisconnect(...)`, never static `NetHub.PeerDisconnected` event hooks).
- **`// PHASE-2C-REMOVE` co-removal**: remove temporary phase-2C hooks together across Theater and Command only as a coordinated change.
- **Networking & config stability**: 16 wire messages (`LandingZone*`, `RopeExfil*`, `Trench*`, `War*`) — keep canonical `BoscaliSummer.Features.Theater[.<Layer>]` namespaces, literal `ctx.AddNetMessage<T>` registrations, message structs/`ProtocolVersion`, and `.cfg` keys unchanged (sync wire snapshot via `nomodkit/mods/boscalisummer/tools/Sync-CanonicalNamespaces.py`).
- **Mission gates**: keep `MissionProfile.AllowsModule(...)` checks and subsystem gate labels in `Install` / `TheaterSettings.cs` intact until Core/UI profile migration retires them.
