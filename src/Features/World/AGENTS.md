# `src/Features/World/` — Custom Maps, Dynamic Weather, Sea Forts & Modular Bases

- **Module**: [WorldModule.cs](WorldModule.cs) (`id = "world"`, `namespace BoscaliSummer.Features.World`, `AffectsBattlefield = true`; inspect slices via `./bs modules world`)

## Independence & Synergies

- Depends ONLY on Core (`BoscaliExtension`, no `Dependencies` override).
- Optional Core/State synergies: `BoscaliMission`, `MissionProfile`, `ModularBaseState` (`PortSlot` bound in [ModularBaseUnit.cs](Runtime/ModularBaseUnit.cs)), `SubmarineState` (`Slot`, through which `Wing` dives and surfaces the Fathom), `WeatherState` (`EnvironmentSlot`, `SamplerSlot`, `CanopyGlassSlot`, `ActiveSlot` bound once via `ctx.BindPort` — zero per-frame allocs in `WeatherVolumeDressing`), `HudBus`, and `RadioState`.

## Structure

Flat layer layout (no nested subfolders, 0 `Domain -> Higher` leaks):

- `Domain/` — [MapTerrainField.cs](Domain/MapTerrainField.cs), [WeatherField.cs](Domain/WeatherField.cs), sea-structure & modular-base layout, sky/ocean/tree-LOD models (incl. [SkySystem.cs](Domain/SkySystem.cs), [AurenaSky.cs](Domain/AurenaSky.cs)).
- `Runtime/` — `ExtensionUnit` slices ([MapsUnit.cs](Runtime/MapsUnit.cs), [SeaStructuresUnit.cs](Runtime/SeaStructuresUnit.cs), [WeatherUnit.cs](Runtime/WeatherUnit.cs), [ModularBaseUnit.cs](Runtime/ModularBaseUnit.cs), whose `ReplaceSeaFortSpawns` retires delayed `SeaFort` spawns while keeping `OilRig`) plus [MapCatalog.cs](Runtime/MapCatalog.cs), [MapBuilder.cs](Runtime/MapBuilder.cs), [SeaStructureService.cs](Runtime/SeaStructureService.cs), [ModularBaseService.cs](Runtime/ModularBaseService.cs) (`world-bases.bsa`), [WeatherManager.cs](Runtime/WeatherManager.cs), [WeatherNet.cs](Runtime/WeatherNet.cs), and `kairun` monsoon map (`map-kairun.bsa`).
- `Presentation/` — [WeatherMfdPanel.cs](Presentation/WeatherMfdPanel.cs), Met Office window, weather environment view, [ModularBaseMapLayer.cs](Presentation/ModularBaseMapLayer.cs).
- `Patches/` — [WorldPatches.cs](Patches/WorldPatches.cs), [ModularBasePatches.cs](Patches/ModularBasePatches.cs), map/high-pad/road-network/tree-LOD patches.
- `Visuals/` — [OceanDressing.cs](Visuals/OceanDressing.cs), cloud rendering passes (`_CloudCabinClear`, bundle `cirrus.png`, `world-weather.bsa`), rain, sky atmosphere (Savra ring/sun/moon/yard & `kairun`/space skies), sea spray, canopy glass.

## Key Invariants & Notes

- **Config tripwire (`ConfigKeyTripwireTests`)**: [MapsUnit.cs](Runtime/MapsUnit.cs) MUST keep the literal call `settings.Section("Maps").Entry("Terrain", ...)` (do not refactor it into `new SettingsSection(...)`, or `nomodkit` regex tripwires break).
- **Asset enumeration**: [MapCatalog.cs](Runtime/MapCatalog.cs) uses `AssetStore.WithPrefix(...)` (never scan `AssetStore.Names` outside `AssetStore.cs`, enforced by `ArchitectureGuardTests` Invariant 14).
- **Teardown & reflections**: [MapBuilder.cs](Runtime/MapBuilder.cs) cleans spawned hierarchy via `DestroyHolder()` and reads Mirage state through `GameRefs` (`NetworkIdentityHasSpawnedRef`). `WeatherUnit` orders `ctx.BindPort` calls after `BindState(..., WeatherState.ClearBindings)` for clean LIFO port unbinds.
- **Ticks & shaders**: [OceanDressing.cs](Visuals/OceanDressing.cs) ticks via `CoreLoop` (`ILateTickRunner`); use `ShaderIds.*` everywhere (zero string shader property literals).
- **Clouds under DLSS**: the cloud march, its image and its history use the camera's steady projection; only the composite adds the upscaler's shift (`_CloudScreenShift`). A new shader that lays `_BoscaliCloudCover` over the screen subtracts that shift from its screen uv, and one that reads the camera depth for the image adds it. [CloudMotionPass.cs](Visuals/CloudMotionPass.cs) writes the clouds' motion vectors, only for the reduced-resolution clouds.
- **Networking**: [WeatherNet.cs](Runtime/WeatherNet.cs) defines `WeatherSyncMessage` (`ProtocolVersion = 10`) — bump `ProtocolVersion` and keep literal `ctx.AddNetMessage<WeatherSyncMessage>` registration on wire changes.
