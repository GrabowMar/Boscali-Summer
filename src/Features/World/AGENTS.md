# `src/Features/World/` — Custom Maps, Dynamic Weather & Sea Forts

- **Module**: [WorldModule.cs](WorldModule.cs) (`id = "world"`, `namespace BoscaliSummer.Features.World`, `AffectsBattlefield = true`, 98 files)

## Independence & Synergies

- Depends ONLY on Core (`BoscaliExtension`, no `Dependencies` override).
- Optional Core/State synergies: `BoscaliMission`, `MissionProfile`, `WeatherState`, `HudBus`, and `RadioState`.

## Structure

Flat layer layout (no nested subfolders):

- `Domain/` (28 files) — [MapTerrainField.cs](Domain/MapTerrainField.cs), [WeatherField.cs](Domain/WeatherField.cs), sea-structure layout, sky/ocean/tree-LOD models.
- `Runtime/` (38 files) — [MapCatalog.cs](Runtime/MapCatalog.cs), [MapBuilder.cs](Runtime/MapBuilder.cs), [SeaStructureService.cs](Runtime/SeaStructureService.cs), [WeatherManager.cs](Runtime/WeatherManager.cs), [WeatherNet.cs](Runtime/WeatherNet.cs).
- `Presentation/` (5 files) — [WeatherMfdPanel.cs](Presentation/WeatherMfdPanel.cs), Met Office window, weather environment view.
- `Patches/` (5 files) — [WorldPatches.cs](Patches/WorldPatches.cs), map/high-pad/road-network/tree-LOD patches.
- `Visuals/` (21 files) — [OceanDressing.cs](Visuals/OceanDressing.cs), cloud rendering passes, rain, sky atmosphere, sea spray, canopy glass.

## Key Invariants & Notes

- **Config tripwire (`ConfigKeyTripwireTests`)**: [WorldModule.cs](WorldModule.cs) MUST keep the literal call `settings.Section("Maps").Entry("Terrain", ...)` (do not refactor it into `new SettingsSection(...)`, or `nomodkit` regex tripwires break).
- **Asset enumeration**: [MapCatalog.cs](Runtime/MapCatalog.cs) uses `AssetStore.WithPrefix(...)` (never scan `AssetStore.Names` outside `AssetStore.cs`, enforced by `ArchitectureGuardTests` Invariant 14).
- **Teardown & reflections**: [MapBuilder.cs](Runtime/MapBuilder.cs) cleans spawned hierarchy via `DestroyHolder()` and reads Mirage state through `GameRefs` (`NetworkIdentityHasSpawnedRef`).
- **Ticks & shaders**: [OceanDressing.cs](Visuals/OceanDressing.cs) ticks via `CoreLoop` (`ILateTickRunner`); use `ShaderIds.*` everywhere (zero string shader property literals).
- **Networking**: [WeatherNet.cs](Runtime/WeatherNet.cs) defines `WeatherSyncMessage` — bump `ProtocolVersion` and keep literal `ctx.AddNetMessage<WeatherSyncMessage>` registration on wire changes.
