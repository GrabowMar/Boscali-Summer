# `src/Features/World/` — Custom Maps, Weather & Sea Structures

- **Module**: [WorldModule.cs](WorldModule.cs) (`namespace BoscaliSummer.Features.World`, `id = "world"`, 98 files)
- **Subsystems**: `maps`, `sea-content`, `sea`, `weather`
- **Key files**: [MapCatalog.cs](Runtime/MapCatalog.cs), [MapBuilder.cs](Runtime/MapBuilder.cs), [OceanDressing.cs](Visuals/OceanDressing.cs), [WeatherNet.cs](Runtime/WeatherNet.cs), [WeatherMfdPanel.cs](Presentation/WeatherMfdPanel.cs), [WorldPatches.cs](Patches/WorldPatches.cs).

## Architecture & Guardrails

- **Config tripwire (`ConfigKeyTripwireTests`)**: [WorldModule.cs](WorldModule.cs) MUST keep the literal call `settings.Section("Maps").Entry("Terrain", ...)` (do not refactor it into `new SettingsSection(...)`, or `nomodkit` regex tripwires break).
- **Asset enumeration**: [MapCatalog.cs](Runtime/MapCatalog.cs) uses `AssetStore.WithPrefix(...)` (never scan `AssetStore.Names` outside `AssetStore.cs`, enforced by `ArchitectureGuardTests` Invariant 14).
- **Teardown & reflections**: [MapBuilder.cs](Runtime/MapBuilder.cs) cleans spawned hierarchy via `DestroyHolder()` and reads Mirage state through `GameRefs` (`NetworkIdentityHasSpawnedRef`).
- **Ticks & shaders**: [OceanDressing.cs](Visuals/OceanDressing.cs) ticks via `CoreLoop` (`ILateTickRunner`); use `ShaderIds.*` everywhere (zero string shader property literals).
- **Networking**: [WeatherNet.cs](Runtime/WeatherNet.cs) defines `WeatherSyncMessage` — bump `ProtocolVersion` and keep literal `ctx.AddNetMessage<WeatherSyncMessage>` registration on wire changes.

## Shortcuts

- `python3 .agents/skills/boscali-summer/scripts/bs.py map world` · `bs.py patches world` · `bs.py net world` · `bs.py shaders`
