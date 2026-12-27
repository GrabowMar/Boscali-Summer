# `src/Features/Command/` — Strategic Board, MFD Maps & Overlays

- **Module**: [CommandModule.cs](CommandModule.cs) (`namespace BoscaliSummer.Features.Command`, `id = "command"`, `ClientOnly = true`, 104 files)
- **Subsystems**: `command`, `strategic-command`
- **MFD pages**: [StrMfdPanel.cs](Presentation/StrMfdPanel.cs), [DroneMfdPanel.cs](Presentation/MapUi/DroneMfdPanel.cs)
- **Map layers**: [LogisticsMapOverlay.cs](Presentation/LogisticsMapOverlay.cs) and [OrderMapOverlay.cs](Presentation/OrderMapOverlay.cs) inherit `TacticalMapLayerBase, ISceneService`; [ComMapOverlay.cs](Presentation/ComMapOverlay.cs) uses zero-alloc `GetRawTextureData<uint>()` clearing; `ThreatMapOverlay` & `RoadMapOverlay` run on `CoreLoop`.

## Hard Boundaries & Contracts

- **`Str*` map-free boundary (`ModuleBoundaryTests`)**: files under `Presentation/Str/**` and `StrMfdPanel*.cs` must own `StrMfdPanel`, `StrCardBanner`, `StrUiKit`, `StrPill`, `StrAvatar` and must **never** name map types (`DynamicMap`, `MfdTerrainRelief`, `ReliefNavigator`, `MapUiPointer`, `MapFocus`).
- **Migrated console rules**: avoid `new Color(`, `fontSize =`, and v1 UI kits in `Presentation/`.
- **Config keys**: preserve all `[Command]` `.cfg` entries in `CommandSettings.cs` (`ConfigKeyTripwireTests`).
- **Frozen `SimHooks` contracts**: `SelectionArea` (`Commit`, `Sample`, `Tick`), [MapHoldKey.cs](Runtime/MapHoldKey.cs) (`LateUpdate`), [MfdMapInteractions.cs](Presentation/MapUi/MfdMapInteractions.cs) private static `ShowMenu` (`ReliefChartProbe`), `LogisticsMapOverlay` metrics (`Active`, `IsKnownTransport`, `SiteCount`, `SupplyLinkCount`, `TruckCount`, `VisibleSiteCount`), `WarIntel.Regiments` (`// PHASE-2C-REMOVE`), and `ComMapOverlay.frontlineGraphic`.

## Shortcuts

- `python3 .agents/skills/boscali-summer/scripts/bs.py map command` · `bs.py patches command` · `bs.py owner MfdMapInteractions`
