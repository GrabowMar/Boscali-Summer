# `src/Features/Theater/` — Theater

- **Module**: [TheaterModule.cs](TheaterModule.cs) (declarative manifest, `namespace BoscaliSummer.Features.Theater`, `id = "theater"`, `AffectsBattlefield = true`; inspect live file/patch/unit counts via `./bs modules theater`; settings in [TheaterSettings.cs](TheaterSettings.cs))

## Independence & Synergies

- Depends only on `Core` (`Dependencies` not overridden); zero references to sibling feature namespaces.
- **Outbound `Core/State` typed port bindings** (via `ctx.BindPort(...)`):
  - `WarSpineService` implements `IWarCommandPort` & `IWarOpsHostPort` on `WarState.CommandSlot` / `WarState.OpsHostSlot` (`WarSpineUnit` declares `DependsOnUnits => ["territory-and-naval"]` and also binds `TheaterState.WarSlot` via `TheaterWarPortAdapter`). `WarState.Unbind()` preserves `Support`'s `OpsSlot`.
  - `TerritoryControlView` binds `TheaterState.TerritorySlot`.
  - `UrbanCombatUnit` binds `TheaterState.UrbanSlot`, `TheaterState.ZoneUrbanSlot`, and `TheaterState.AirAssaultSlot`.
  - Also binds `WarResources`, `SecondaryObjectivesState`, `JobBoardState`, `LandingZoneState`, and `WorldFireService.IsBuildingOccupied`.
- **Optional inbound synergies** (degrade gracefully when absent):
  - **Command**: `CommandOverlayState` (map projection and coast, selected sector/groups, layer toggles, tactical log).
  - **Support**: `SupportFrontState` (`IsOpsUnit`, `IsOpsAsset`) prevents hijacking Support OPS units.
  - **Wing / Aircraft**: `WingRosterState`, `UnitControlState`, and `AircraftCapabilityState`.

## Structure

All layers are flat (canonical `BoscaliSummer.Features.Theater[.<Layer>]` namespaces):

- **`Domain/`**: pure rules, models, and math (no `NuclearOption`/`Mirage`) — dynamic strategic sectors ([WarSectorPartitioner.cs](Domain/WarSectorPartitioner.cs), [WarModel.Sectors.cs](Domain/WarModel.Sectors.cs), [ZoneCaptureRules.cs](Domain/ZoneCaptureRules.cs), [SectorEconomyModel.cs](Domain/SectorEconomyModel.cs)), living war spine ([WarModel.cs](Domain/WarModel.cs), [WarGeneralAi.cs](Domain/WarGeneralAi.cs), [WarOrders.cs](Domain/WarOrders.cs), [RoadGeometry.cs](Domain/RoadGeometry.cs), [WarTheaterRules.cs](Domain/WarTheaterRules.cs), [WarEconomyModel.cs](Domain/WarEconomyModel.cs), [WarSnapshotData.cs](Domain/WarSnapshotData.cs)), trenches ([TrenchRules.cs](Domain/TrenchRules.cs)), naval/pathing ([NavalTask.cs](Domain/NavalTask.cs), [RoadPathfinderAStar.cs](Domain/RoadPathfinderAStar.cs)), combat ([CombatRules.cs](Domain/CombatRules.cs), [EmconBook.cs](Domain/EmconBook.cs)), and urban combat ([GarrisonMath.cs](Domain/GarrisonMath.cs), [BattleHeat.cs](Domain/BattleHeat.cs)).
- **`Runtime/`**: `ExtensionUnit` slices ([UnitLobotomyUnit.cs](Runtime/UnitLobotomyUnit.cs), [TerritoryAndNavalUnit.cs](Runtime/TerritoryAndNavalUnit.cs), [TrenchesUnit.cs](Runtime/TrenchesUnit.cs), [CombatAdjustUnit.cs](Runtime/CombatAdjustUnit.cs), [UrbanCombatUnit.cs](Runtime/UrbanCombatUnit.cs), [WarSpineUnit.cs](Runtime/WarSpineUnit.cs)) plus scene services, `CoreLoop` runners, and net handlers — war spine ([WarSpineService.cs](Runtime/WarSpineService.cs), [WarSpineService.Factories.cs](Runtime/WarSpineService.Factories.cs), [WarSpineService.ProductionSave.cs](Runtime/WarSpineService.ProductionSave.cs), [WarStateAdapters.cs](Runtime/WarStateAdapters.cs), [WarNet.cs](Runtime/WarNet.cs), [WarPlantService.cs](Runtime/WarPlantService.cs), [WarSupplyLogistics.cs](Runtime/WarSupplyLogistics.cs), [WarGeneralTransitService.cs](Runtime/WarGeneralTransitService.cs)), strategic ([TerritoryControlView.cs](Runtime/TerritoryControlView.cs)), trenches ([TrenchManager.cs](Runtime/TrenchManager.cs), [TrenchNet.cs](Runtime/TrenchNet.cs)), naval/combat ([NavalFrontService.cs](Runtime/NavalFrontService.cs), [CombatAdjustService.cs](Runtime/CombatAdjustService.cs), [UnitLobotomyRuntime.cs](Runtime/UnitLobotomyRuntime.cs)), and urban combat ([ZoneGarrisonManager.cs](Runtime/ZoneGarrisonManager.cs), [BaseDefenseAlarmService.cs](Runtime/BaseDefenseAlarmService.cs), [AirAssaultController.cs](Runtime/AirAssaultController.cs), [AirAssaultNet.cs](Runtime/AirAssaultNet.cs), [LandingZoneNet.cs](Runtime/LandingZoneNet.cs), [UrbanSiegeNet.cs](Runtime/UrbanSiegeNet.cs)).
- **`Presentation/`**: map layers, HUD chip runner, and encyclopedia UI — [WarSectorMapLayer.cs](Presentation/WarSectorMapLayer.cs), [WarHudChipRunner.cs](Presentation/WarHudChipRunner.cs), [TrenchMapOverlay.cs](Presentation/TrenchMapOverlay.cs), [UrbanSiegeMapLayer.cs](Presentation/UrbanSiegeMapLayer.cs), [UrbanSiegeHudLine.cs](Presentation/UrbanSiegeHudLine.cs), [EncyclopediaWindow.cs](Presentation/EncyclopediaWindow.cs), [EncyclopediaMfdPanel.cs](Presentation/EncyclopediaMfdPanel.cs).
- **`Patches/`**: Harmony patches registered across the units' `PatchTypes` — [TheaterOpsPatches.cs](Patches/TheaterOpsPatches.cs), [GroundPathingPatches.cs](Patches/GroundPathingPatches.cs), [GroundLobotomyPatches.cs](Patches/GroundLobotomyPatches.cs), [AirLobotomyPatches.cs](Patches/AirLobotomyPatches.cs), [CombatPatches.cs](Patches/CombatPatches.cs), [TrenchPatches.cs](Patches/TrenchPatches.cs), [UrbanSiegePatches.cs](Patches/UrbanSiegePatches.cs), [UrbanDamagePatches.cs](Patches/UrbanDamagePatches.cs), [StrikeSuppressionPatches.cs](Patches/StrikeSuppressionPatches.cs).
- **`Visuals/`**: instanced visuals, smoke, flares, and warzone audio/FX — [TrenchInstancedRenderer.cs](Visuals/TrenchInstancedRenderer.cs), [SmokeCloudVisual.cs](Visuals/SmokeCloudVisual.cs), [OccupiedBuildingMarking.cs](Visuals/OccupiedBuildingMarking.cs), [AirAssaultVisuals.cs](Visuals/AirAssaultVisuals.cs), [UrbanBattleDirector.cs](Visuals/UrbanBattleDirector.cs).

## Where to change what

| Area | Files |
|---|---|
| Sector partitioning & capture | [WarSectorPartitioner.cs](Domain/WarSectorPartitioner.cs), [WarModel.Sectors.cs](Domain/WarModel.Sectors.cs), [ZoneCaptureRules.cs](Domain/ZoneCaptureRules.cs) |
| Sector economy, plants & supply | [SectorEconomyModel.cs](Domain/SectorEconomyModel.cs), [WarEconomyModel.cs](Domain/WarEconomyModel.cs), [WarPlantService.cs](Runtime/WarPlantService.cs), [WarSupplyLogistics.cs](Runtime/WarSupplyLogistics.cs) |
| RTS orders, AI general & generals | [WarOrders.cs](Domain/WarOrders.cs), [WarGeneralAi.cs](Domain/WarGeneralAi.cs), [WarTheaterRules.cs](Domain/WarTheaterRules.cs), [WarGeneralTransitService.cs](Runtime/WarGeneralTransitService.cs) |
| Sector map & 0.35 HUD chip | [WarSectorMapLayer.cs](Presentation/WarSectorMapLayer.cs), [WarHudChipRunner.cs](Presentation/WarHudChipRunner.cs) |
| War net & saves | [WarNet.cs](Runtime/WarNet.cs), [WarSpineService.ProductionSave.cs](Runtime/WarSpineService.ProductionSave.cs) |

## Key Invariants & Notes

- **Dynamic Strategic Sectors**: `WarSectorPartitioner` deterministically partitions any map into contiguous strategic sectors tied to resources (`Fuel`, `Munitions`, `Components`, `Nuclear`), unified `WarSectorArchetype` bonuses, physical `WarPlantSites`, and supply corridors.
- **One sector planner**: `WarGeneralAi` assigns Army Groups to sectors (`Garrison` / `Attack` / `Reserve`) with hysteresis (`120s` min hold, `1.25x` switch margin) and standard odds staging (`1.35 -> 0.90`).
- **Frozen `SimHooks` contracts**:
  - Keep `AirAssaultNet` and `LandingZoneNet` as `: MonoBehaviour`.
  - Keep `WarSectorMapLayer` at `FlatMapPlace => 5` (`mapRoot` inherited from `TacticalMapLayerBase`) and `WarHudChipRunner` on `GlassPen` + `HudLayer.Data` (zero `HudBus.Acquire`).
- **Shared Core hubs & teardown safety**: `WarSpineService.TeardownReset()` checks `ReferenceEquals` against `WarState.CommandSlot` and `WarState.OpsHostSlot` independently; `ResetForScene()` preserves ports.
- **Networking & config stability**: keep `TheaterModule.cs <= 140 LOC`, canonical `BoscaliSummer.Features.Theater[.<Layer>]` namespaces, literal `ctx.AddNetMessage<T>` registrations, and `WarNet.ProtocolVersion = 14` synced with `nomodkit/mods/boscalisummer/tests/BoscaliSummer.Tests/Architecture/NetworkWire.snapshot.txt`.
- **Mission gates**: keep `MissionProfile.AllowsModule(...)` checks and subsystem gate labels intact (`Living == false` keeps partitioning, borders, capture views, HUD chip, and OPS accrual read-only with `SeatsClosed = true`).
