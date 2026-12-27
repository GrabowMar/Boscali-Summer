# `src/Features/World/` — Custom Maps, Dynamic Weather & Sea Forts

- **Module**: [WorldModule.cs](WorldModule.cs) (`id = "world"`, `namespace BoscaliSummer.Features.World`, `AffectsBattlefield = true`, 19 LOC manifest, 102 files)

## Independence & Synergies

- Depends ONLY on Core (`BoscaliExtension`, no `Dependencies` override).
- Optional Core/State synergies: `BoscaliMission`, `MissionProfile`, `WeatherState` (`EnvironmentSlot`, `SamplerSlot`, `CanopyGlassSlot`, `ActiveSlot` bound once via `ctx.BindPort` — zero per-frame allocs in `WeatherVolumeDressing`), `HudBus`, and `RadioState`.

## Structure

Flat layer layout (no nested subfolders, 0 `Domain -> Higher` leaks):

- `Domain/` (29 files) — [MapTerrainField.cs](Domain/MapTerrainField.cs), [WeatherField.cs](Domain/WeatherField.cs), sea-structure layout, sky/ocean/tree-LOD models.
- `Runtime/` (41 files) — 3 `ExtensionUnit` slices ([MapsUnit.cs](Runtime/MapsUnit.cs), [SeaStructuresUnit.cs](Runtime/SeaStructuresUnit.cs), [WeatherUnit.cs](Runtime/WeatherUnit.cs); 43 patches total) plus [MapCatalog.cs](Runtime/MapCatalog.cs), [MapBuilder.cs](Runtime/MapBuilder.cs), [SeaStructureService.cs](Runtime/SeaStructureService.cs), [WeatherManager.cs](Runtime/WeatherManager.cs), [WeatherNet.cs](Runtime/WeatherNet.cs).
- `Presentation/` (5 files) — [WeatherMfdPanel.cs](Presentation/WeatherMfdPanel.cs), Met Office window, weather environment view.
- `Patches/` (5 files) — [WorldPatches.cs](Patches/WorldPatches.cs), map/high-pad/road-network/tree-LOD patches.
- `Visuals/` (21 files) — [OceanDressing.cs](Visuals/OceanDressing.cs), cloud rendering passes, rain, sky atmosphere, sea spray, canopy glass.

## Key Invariants & Notes

- **Config tripwire (`ConfigKeyTripwireTests`)**: [MapsUnit.cs](Runtime/MapsUnit.cs) MUST keep the literal call `settings.Section("Maps").Entry("Terrain", ...)` (do not refactor it into `new SettingsSection(...)`, or `nomodkit` regex tripwires break).
- **Asset enumeration**: [MapCatalog.cs](Runtime/MapCatalog.cs) uses `AssetStore.WithPrefix(...)` (never scan `AssetStore.Names` outside `AssetStore.cs`, enforced by `ArchitectureGuardTests` Invariant 14).
- **Teardown & reflections**: [MapBuilder.cs](Runtime/MapBuilder.cs) cleans spawned hierarchy via `DestroyHolder()` and reads Mirage state through `GameRefs` (`NetworkIdentityHasSpawnedRef`). `WeatherUnit` orders `ctx.BindPort` calls after `BindState(..., WeatherState.ClearBindings)` for clean LIFO port unbinds.
- **Ticks & shaders**: [OceanDressing.cs](Visuals/OceanDressing.cs) ticks via `CoreLoop` (`ILateTickRunner`); use `ShaderIds.*` everywhere (zero string shader property literals).
- **Networking**: [WeatherNet.cs](Runtime/WeatherNet.cs) defines `WeatherSyncMessage` — bump `ProtocolVersion` and keep literal `ctx.AddNetMessage<WeatherSyncMessage>` registration on wire changes.
