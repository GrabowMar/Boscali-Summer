# `src/Features/Command/` — Strategic Sectors, MFD Maps & Overlays

- **Module**: [CommandModule.cs](CommandModule.cs) (`namespace BoscaliSummer.Features.Command`, `id = "command"`, `ClientOnly = true`, `AffectsBattlefield = false`)
- **Role**: Expanded tactical map, terrain relief, MFD panel dock, drone control board, streamlined `STR` 3-tab sector command console (`SECTORS | ARMIES | CONTRACTS`), and 2-tab `FAC` economy console (`ECONOMY | WAR EFFORT`).

## Independence & Synergies

- Depends only on Core (zero sibling feature namespace imports; no `Dependencies` override).
- Optional Core/State synergies: binds `CommandOverlayState.MapProjectionSlot` (static `IMapProjectionPort` singleton in [TacticalMapUnit.cs](Runtime/TacticalMapUnit.cs), `DependsOnUnits => ["target-presets"]`) and `TacticalLogSlot` (static `ITacticalLogPort` singleton in [StrategicCommandUnit.cs](Runtime/StrategicCommandUnit.cs), `DependsOnUnits => ["target-presets", "tactical-map"]`), plus terrain ghost getter/setter; registers `"boscali.sector.context"` via [SectorMapController.cs](Runtime/SectorMapController.cs); consumes `WarState`, `TheaterState`, `SupportFrontState`, `SupportMapMode`, and `UnitControlState` when active.

## Structure

Flat 4-folder layout (canonical `BoscaliSummer.Features.Command[.<Layer>]` namespaces, zero `Domain -> Higher` leaks; inspect counts via `./bs modules command`):

- `Domain/`: map math, relief rig, quick map, selection gestures, seat/sector view models — e.g. [MapMath.cs](Domain/MapMath.cs), [ReliefRig.cs](Domain/ReliefRig.cs), [StrGeneralSeatModel.cs](Domain/StrGeneralSeatModel.cs).
- `Runtime/`: `ClientOnly` `ExtensionUnit` slices ([TargetPresetsUnit.cs](Runtime/TargetPresetsUnit.cs), [TacticalMapUnit.cs](Runtime/TacticalMapUnit.cs), [StrategicCommandUnit.cs](Runtime/StrategicCommandUnit.cs)) plus [MapUiManager.cs](Runtime/MapUiManager.cs), [MapHoldKey.cs](Runtime/MapHoldKey.cs), [SectorMapController.cs](Runtime/SectorMapController.cs), and [TacticalLog.cs](Runtime/TacticalLog.cs).
- `Presentation/`: MFD pages, tactical map overlays, terrain relief, satellite console, `STR` 3-tab console, `FAC` 2-tab economy console, and vanilla MFD rebuild — e.g. [StrMfdPanel.cs](Presentation/StrMfdPanel.cs), [StrMfdPanel.Sectors.cs](Presentation/StrMfdPanel.Sectors.cs), [StrMfdPanel.Armies.cs](Presentation/StrMfdPanel.Armies.cs), [StrMfdPanel.Contracts.cs](Presentation/StrMfdPanel.Contracts.cs), [FactionEconomyView.cs](Presentation/FactionEconomyView.cs), [VanillaMfdRebuild.Faction.cs](Presentation/VanillaMfdRebuild.Faction.cs), [DroneMfdPanel.cs](Presentation/DroneMfdPanel.cs), [LogisticsMapOverlay.cs](Presentation/LogisticsMapOverlay.cs), [OrderMapOverlay.cs](Presentation/OrderMapOverlay.cs), [ComMapOverlay.cs](Presentation/ComMapOverlay.cs), [MfdMapInteractions.cs](Presentation/MfdMapInteractions.cs).
- `Patches/`: dynamic map, grid labels, MFD chrome, rail, and relief map Harmony patches — e.g. [DynamicMapPatches.cs](Patches/DynamicMapPatches.cs), [ReliefMapPatches.cs](Patches/ReliefMapPatches.cs), [MfdRailPatch.cs](Patches/MfdRailPatch.cs).

## Where to change what

| Area | Files |
|---|---|
| `STR` console (`SECTORS / ARMIES / CONTRACTS`) | [StrMfdPanel.cs](Presentation/StrMfdPanel.cs), [StrMfdPanel.Sectors.cs](Presentation/StrMfdPanel.Sectors.cs), [StrMfdPanel.Armies.cs](Presentation/StrMfdPanel.Armies.cs), [StrMfdPanel.Contracts.cs](Presentation/StrMfdPanel.Contracts.cs) |
| `FAC` economy & sector output | [VanillaMfdRebuild.Faction.cs](Presentation/VanillaMfdRebuild.Faction.cs), [FactionEconomyView.cs](Presentation/FactionEconomyView.cs) |
| Map picking & right-click RTS orders | [SectorMapController.cs](Runtime/SectorMapController.cs), [MapContextCard.cs](Presentation/MapContextCard.cs), [MfdMapInteractions.cs](Presentation/MfdMapInteractions.cs) |
| Tactical map layers & relief | [ComMapOverlay.cs](Presentation/ComMapOverlay.cs), [LogisticsMapOverlay.cs](Presentation/LogisticsMapOverlay.cs), [OrderMapOverlay.cs](Presentation/OrderMapOverlay.cs), [ReliefMapPatches.cs](Patches/ReliefMapPatches.cs) |

## Key Invariants & Notes

- **`Str*` map-free boundary (`ModuleBoundaryTests`)**: `StrMfdPanel*.cs` (namespace `BoscaliSummer.Features.Command.Presentation`) must **never** name map types (`DynamicMap`, `MfdTerrainRelief`, `ReliefNavigator`, `MapUiPointer`, `MapFocus`).
- **Zero floating toolbar / tool-mode lock-in**: [SectorMapController.cs](Runtime/SectorMapController.cs) routes LMB/box-drag through `MfdMapInteractions` and RMB strictly through `MapContextCard` — no `StrMapHitLayer`, `StrMapToolbar`, or `Alpha1-9` hotkey hijacking.
- **Map layers**: [ComMapOverlay.cs](Presentation/ComMapOverlay.cs) suppresses its territory fill whenever `WarSectorMapLayer` (`FlatMapPlace => 5`) is active while keeping `ThreatMap` live.
- **Migrated console rules**: avoid `new Color(`, `fontSize =`, and v1 UI kits in `Presentation/`; use strict ASCII + `AvIcons`, and keep `TMP_Text` heights `>= 22px`.
- **Config keys**: preserve live `[Command]` `.cfg` entries in [CommandSettings.cs](CommandSettings.cs).
- **Frozen `SimHooks` contracts**: `SelectionArea` (`Commit`, `Sample`, `Tick`), [MapHoldKey.cs](Runtime/MapHoldKey.cs) (`LateUpdate`), [MfdMapInteractions.cs](Presentation/MfdMapInteractions.cs) private static `ShowMenu`, `LogisticsMapOverlay` metrics, and `ComMapOverlay`'s `threat` and `overlayImage`.

## Shortcuts

- `python3 .agents/skills/boscali-summer/scripts/bs.py map command` · `bs.py deps command` · `bs.py trace CommandOverlayState` · `bs.py owner MfdMapInteractions`
