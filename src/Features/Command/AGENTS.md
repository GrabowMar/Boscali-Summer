# `src/Features/Command/` — Strategic Board, MFD Maps & Overlays

- **Module**: [CommandModule.cs](CommandModule.cs) (`namespace BoscaliSummer.Features.Command`, `id = "command"`, `ClientOnly = true`, `AffectsBattlefield = false`, 104 files)
- **Role**: Expanded tactical map, terrain relief, MFD panel dock, drone control board, and strategic command console.

## Independence & Synergies

- Depends only on Core (zero sibling feature namespace imports; no `Dependencies` override).
- Optional Core/State synergies: publishes `CommandOverlayState` (`MapProjection`, `TacticalLog`, terrain ghost getter/setter); consumes `WarState`, `TheaterState`, `SupportFrontState`, `SupportMapMode`, `PoliticsWire`, and `UnitControlState` when Theater, Support, and Wing are active.

## Structure

Flat 4-folder layout (canonical `BoscaliSummer.Features.Command[.<Layer>]` namespaces):

- `Domain/` (16 files): map math, relief rig, quick map, selection gestures, STR models, theater bridge — e.g. [MapMath.cs](Domain/MapMath.cs), [ReliefRig.cs](Domain/ReliefRig.cs), [StrGeneralSeatModel.cs](Domain/StrGeneralSeatModel.cs), [WarIntel.cs](Domain/WarIntel.cs).
- `Runtime/` (10 files): map input/hold-key, STR commander controller, tactical log, terrain ghost, target presets — e.g. [MapUiManager.cs](Runtime/MapUiManager.cs), [MapHoldKey.cs](Runtime/MapHoldKey.cs), [StrCommanderController.cs](Runtime/StrCommanderController.cs), [TacticalLog.cs](Runtime/TacticalLog.cs).
- `Presentation/` (71 files): MFD pages, tactical map overlays, terrain relief, satellite console, STR board & banner, and vanilla MFD rebuild — e.g. [StrMfdPanel.cs](Presentation/StrMfdPanel.cs), [StrCardBanner.cs](Presentation/StrCardBanner.cs), [DroneMfdPanel.cs](Presentation/DroneMfdPanel.cs), [LogisticsMapOverlay.cs](Presentation/LogisticsMapOverlay.cs), [OrderMapOverlay.cs](Presentation/OrderMapOverlay.cs), [ComMapOverlay.cs](Presentation/ComMapOverlay.cs), [MfdMapInteractions.cs](Presentation/MfdMapInteractions.cs).
- `Patches/` (5 files): dynamic map, grid labels, MFD chrome, rail, and relief map Harmony patches — e.g. [DynamicMapPatches.cs](Patches/DynamicMapPatches.cs), [ReliefMapPatches.cs](Patches/ReliefMapPatches.cs), [MfdRailPatch.cs](Patches/MfdRailPatch.cs).

## Key Invariants & Notes

- **`Str*` map-free boundary (`ModuleBoundaryTests`)**: `StrMfdPanel`, `StrCardBanner`, `StrUiKit`, `StrPill`, and `StrAvatar` (including `StrMfdPanel*.cs` and [StrCardBanner.cs](Presentation/StrCardBanner.cs), namespace `BoscaliSummer.Features.Command.Presentation`) must **never** name map types (`DynamicMap`, `MfdTerrainRelief`, `ReliefNavigator`, `MapUiPointer`, `MapFocus`).
- **Map layers**: [LogisticsMapOverlay.cs](Presentation/LogisticsMapOverlay.cs) and [OrderMapOverlay.cs](Presentation/OrderMapOverlay.cs) inherit `TacticalMapLayerBase, ISceneService`; [ComMapOverlay.cs](Presentation/ComMapOverlay.cs) uses zero-alloc `GetRawTextureData<uint>()` clearing; `ThreatMapOverlay` & `RoadMapOverlay` run on `CoreLoop`.
- **Migrated console rules**: avoid `new Color(`, `fontSize =`, and v1 UI kits in `Presentation/`.
- **Config keys**: preserve all `[Command]` `.cfg` entries in [CommandSettings.cs](CommandSettings.cs) (`ConfigKeyTripwireTests`).
- **Frozen `SimHooks` contracts**: `SelectionArea` (`Commit`, `Sample`, `Tick`), [MapHoldKey.cs](Runtime/MapHoldKey.cs) (`LateUpdate`), [MfdMapInteractions.cs](Presentation/MfdMapInteractions.cs) private static `ShowMenu` (`ReliefChartProbe`), `LogisticsMapOverlay` metrics (`Active`, `IsKnownTransport`, `SiteCount`, `SupplyLinkCount`, `TruckCount`, `VisibleSiteCount`), `WarIntel.Regiments` (`// PHASE-2C-REMOVE`), and `ComMapOverlay.frontlineGraphic`.

## Shortcuts

- `python3 .agents/skills/boscali-summer/scripts/bs.py map command` · `bs.py patches command` · `bs.py owner MfdMapInteractions`
