# Boscali Summer — Engineering Guide

Mod for *Nuclear Option* (`netstandard2.1`, C# 12, BepInEx 5, HarmonyX, Mirage).
Offline tests run on `net8.0` via `tests/BoscaliSummer.Tests/` with zero network/NuGet access.

## Architecture Map

- **Entrypoint (`src/Plugin.cs`)**: `Plugin.Awake()` loads styles/bundles and calls `BoscaliMod.Start(Logger, Settings, FeatureRegistry.Compose)`. `Plugin.OnDestroy()` disposes the mod. The content bundle (Skylark art, Vanguard weapons, container ship) is loaded and registered by `src/Core/Game/ContentPack.cs` from the `Encyclopedia.AfterLoad` patch; the Blueprinter plugin is not used.
- **Composition Root (`src/FeatureRegistry.cs` & `src/Core/BoscaliMod.cs`)**:
  - `FeatureRegistry.Compose` returns the 10 feature modules.
  - `BoscaliMod` combines `MissionProfileModule`, `CoreEffectsModules`, and the 10 feature modules; resolves `ModuleGraph` topological dependencies (`Dependencies`); validates unique `PatchTypes` ownership; installs `ModuleContext` services, settings, and Mirage messages; and runs deterministic `Rollback` / `OnTeardown` on scene reload or profile toggle.
- **Core (`src/Core/`)**: Shared engine & avionics infrastructure (zero feature dependencies):
  - `Ai/` — Pure-C# flight (`Flight/` incl. `GroundOpsMath`), `Tactical/`, `Strategic/`, and `Chatter/`.
  - `Contracts/` & `State/` — Cross-feature interfaces/bindings (`*State.cs` including `WarState` + thin `TheaterState` compatibility facade, `HudBus`, `CoreStateRegistry`), the 18 OPS authorizations (`AuthorizationCatalog`: Wing earns them, Support honours them; ids are the saved pick bits, never renumber), and `BaseBenefitState` (the wing perks a base's SKILL buildings grant).
  - `Diagnostics/` — `ModLog.WarnOnce` (256-key bounded) and `PatchGuard.Report` (256-key bounded).
  - `Game/` — `GameRefs.cs`, `GameAccess`, `BoscaliMission`, `MissionProfile`, `BattleSaves`, `NativeHooks`.
  - `Lifecycle/` & `Services/` — `SceneLifecycle` (`ISceneService`), `ServiceRegistry`, `PhasedGate`.
  - `Modules/` & `Settings/` — `FeatureModule`, `ModuleContext`, `ModuleGraph`, `SettingsRegistry`, `SettingsMaintenance`.
  - `Net/`, `Math/`, `Storage/`, `Util/` — `NetHub`, `SenderThrottle`, `NetText`, `Vec3`, `Scalar`, `Deterministic`.
  - `Ui/` — Pure style/layout tokens (`Pure/`), `AvionicsUi` widgets (`Fui/`: `AvLay`, `AvPart`, `AvRowChrome`), `MfdPage`.
  - `Effects/` — `CoreEffectsModules` (`FireDestructionCoreModule`, `PostFxCoreModule`, `ImmersionCoreModule`).
- **Features (`src/Features/<Name>/`)**: 10 standardized feature modules:
  - `Aircraft` (ns `Airframes`) — Groza, Nightjar, Skylark, Vanguard weapons/stores, SA-74N.
  - `Cockpit` — Player autopilot holds/landing, radial menu, HUD board, tuning/QoL.
  - `Command` — Command map layers, relief terrain, tactical log, MFD chrome.
  - `Mission` — Scripted scenarios, gamemodes, PMC side, Spooktober, ARES.
  - `Multiplayer` — Tactical comms, `SessionNet` handshake/overrides, spawn priority, compat.
  - `Radio` — Broadcast music player and procedural voice chatter.
  - `Support` — Site-grounded tactical ops (`OpsService`, 4 families: Fires, Space, Cyber, Sof) bound into `WarState` pools, effects, and contracts. A base grows along three paths (`OpsPaths`: COMMAND, OPS, SKILL); the owner's authorizations (`OpsAuthority`) clear its Space/Cyber/SOF tiers (grades 1-3) and give mastery (grades 4-6); its SKILL buildings (`OpsSkillPerks`) grant wing perks. Map layers read the bases through `WarState.OpsBases` (`WarOpsBaseView`, phase from `OpsFobStatus`); the relief chart draws them in `SatelliteInk` and the flat map in `OpsMapLayer`. Map picks (FOB site, OPS target) use the right button like every map tool (`MapPicker` + `MapTool`).
  - `Theater` — Unified strategic `War` spine (`Domain/War`, `Runtime/War`, `Presentation/War`: `WarModel`, typed `Effect`s, `WarGeneralAi`, `WarSpineService`, `WarNet`, `WarRegimentSteerer`, `WarStateAdapters`, `WarFrontMapLayer`), `NavalFrontService`, `TerritoryControlView`, `Trenches`, `AirSurvival`, `CombatAdjust`, and `UrbanCombat`.
  - `Wing` — Wingman AI/orders, ground ops, squadron roster, the authorization board (picks earned by score), emblems.
  - `World` — Custom maps, terrain, sea structures, weather/clouds.
  - Standard layout per feature:
    - `Domain/` — Pure C# logic (no `UnityEngine`, `NuclearOption`, or `Mirage`) so `BoscaliSummer.Tests` tests it directly.
    - `Runtime/` — `MonoBehaviour` scene services (`ISceneService`), Mirage `*Net.cs` handlers, and orchestration.
    - `Presentation/` — MFD panels (`MfdPage`), HUD overlays, and `AvionicsUi` views.
    - `Patches/` — Targeted `[HarmonyPatch]` classes registered by `<Feature>Module.cs`.
    - `Visuals/` (optional) — Shader/mesh helpers. There is no `Assets/` folder: asset files are not in this repo.
- **Assets (`assets/*.bsa`, never embedded)**: sources and the manifest live in the kit (`nomodkit/mods/boscalisummer/assets/`, `assets.toml`: source file -> logical name; each aircraft's pack is declared in its own `nomodkit/mods/boscalisummer/aircraft/<id>/aircraft.toml`, which `assets.toml` includes). `nomod asset pack` (run by `nomod build`) writes `assets/*.bsa`; the csproj copies them beside the DLL. `nomod package` merges `assets/*.bsa` into a single self-contained `BoscaliSummer.dll` player release via the `BSAPACK1` PE overlay (zero `EmbeddedResource`), while dev builds keep `assets/*.bsa` loose beside the 7 MB DLL. At runtime `Plugin.Awake` calls `AssetStore.Mount()`, `src/Core/Assets/BsaIndex.cs` mounts the overlay (or falls back to adjacent `*.bsa` containers), and code reads by logical name only through `src/Core/Effects/AssetStore.cs` (`Bytes`, `Text`, `Open`, `Bundle`, `Texture`, `Wav`, ...). Format: `nomodkit/docs/bsa.md`.

## Hard Invariants

1. **Module Boundaries (`0` violations)**:
   - `src/Core/**` must NEVER reference `BoscaliSummer.Features.*`.
   - Feature modules must NEVER reference another feature (`BoscaliSummer.Features.<Other>`); communicate strictly through `src/Core/State/` bindings and `src/Core/Contracts/`.
2. **Pure `Domain/` Layer**: Keep `Domain/` free of Unity/game types so domain rules compile and run cleanly in `BoscaliSummer.Tests`.
3. **Unity Object Lifetime (`UNT0006` / `UNT0007` / `UNT0008` / `UNT0029`)**: Never use `?.`, `??`, or `is null` on `UnityEngine.Object` subclasses (`Unit`, `Aircraft`, `Airbase`, `Component`, `GameObject`). Always write explicit `== null` / `!= null`.
4. **Zero Empty Catch Blocks**: Never leave `catch {}` or silent swallowing catches. Use explicit null/bounds guards or `ModLog.WarnOnce(key, ex)`; Harmony patch boundaries use `PatchGuard.Report(key, ex)`.
5. **Centralized Reflection (`src/Core/Game/GameRefs.cs`)**: Keep all game, BepInEx, URP, and Mirage internal reflection (`AccessTools`, `Reflect`, `FindMethodByPrefix`, `FindExplicitMethod`) inside `GameRefs.cs`, validated once at boot by `GameRefs.ValidateStartup()`. Never scatter ad-hoc reflection in feature/Core code.
6. **100% Harmony Patch Registration**: Every non-abstract `[HarmonyPatch]` class in `src/` must be explicitly listed in its owning module's `FeatureModule.PatchTypes` (or Core `PatchTypes`) with `0` unregistered patches and `0` duplicate claims. Never call `Harmony.PatchAll()`.
7. **Multiplayer & Authority**:
   - World, economy, and mission state mutations stay host-authoritative (`GameAccess.IsServer()`).
   - Rate-limit client requests with `SenderThrottle` (`src/Core/Net/SenderThrottle.cs`), clip strings with `NetText.Clip`, hook peer connect via `NetHub.ClientAuthenticated`, and sync host battlefield masks through `SessionNet` + `MissionProfile.ApplyRemoteBattlefieldOverrides` / `ClearRemoteBattlefieldOverrides`.
8. **Hot-Loop & Allocation Hygiene**: Never call `FindObjectsOfType*`, `FindObjectOfType*`, `Resources.FindObjectsOfTypeAll*`, or `GameObject.Find`, and avoid LINQ / `.ToArray()` allocations inside `Update`, `LateUpdate`, or `FixedUpdate`.
9. **Deterministic Teardown**: Every singleton, static cache, `Core.State` binding, and `NetHub.ClientAuthenticated` handler installed in `FeatureModule.Install(ModuleContext ctx)` must register cleanup in `ctx.OnTeardown(...)`.
10. **Version Parity**: `<Version>` in `BoscaliSummer.csproj` must match `Plugin.PluginVersion` in `src/Plugin.cs` (enforced by `CheckPluginVersionMatchesCsproj`).
11. **No Embedded Assets**: Never add an asset `EmbeddedResource` to the csproj (only the licence/notice texts are embedded); add a line to the kit's `assets.toml` (an aircraft's: its `aircraft/<id>/aircraft.toml`). Logical names are stable ids: moving a source file must not change its name.

## Shortcut Marker Rule

Document any intentional simplification or temporary assumption directly in code:
```csharp
// shortcut: <assumption>; <upgrade trigger>
```
`ArchitectureGuardTests` parses all `shortcut:` comments in `src/**/*.cs` and fails if an upgrade trigger/condition is omitted.

## Build, Test & Verification

`NuGet.Config` keeps restores offline; pass `--no-restore` when building with cached packages:

```bash
# 1. Run full offline test suite (Core + Architecture Guards + Pure-C# Feature Domain)
dotnet run --project tests/BoscaliSummer.Tests/BoscaliSummer.Tests.csproj -c Release

# 2. Build mod DLL only (Release, zero C#/analyzer warnings)
dotnet build BoscaliSummer.csproj -c Release -nologo --no-restore -p:GameDir=/home/antigravity/NuclearOption

# 3. Build full solution (BoscaliSummer + BoscaliSummer.Tests)
dotnet build BoscaliSummer.sln -c Release -nologo --no-restore -p:GameDir=/home/antigravity/NuclearOption
```

Expected results:
- **Tests (`tests/BoscaliSummer.Tests/`)**: `0 Error(s)`, `0 Warning(s)`, `0 failed` across 10 suites:
  - Core suites (`ModuleGraphTests`, `SettingsTests`, `FlightAiTests`, `TacticalAiTests`, `StrategicAiTests`, `NetTests`)
  - `ArchitectureGuardTests` — enforces Core/Feature isolation, 100% `PatchTypes` parity, zero hot-loop `Find*`, zero empty catches, and valid `shortcut:` triggers.
  - `DomainLogicTests` — exercises pure-C# `GroundOpsMath`, `GarrisonMath`, `Wing/Domain`, `Mission/Domain`, and `Multiplayer/Domain` rules.
  - `WarSpineTests` & `OpsDomainTests` — exercise the unified `WarModel` / `Effect` strategic spine and 4-family site-grounded `Support` ops domain.
- **Mod / Solution build**: `0 Error(s)`, `0` C#/analyzer warnings (only the `WarnWhenNoAssetPacks` warning when `assets/*.bsa` are absent; run `nomod asset pack`).

## Pre-Commit Checklist

- Keep pure logic in `Domain/`, Unity adapters in `Runtime/` or `Presentation/`, Harmony hooks in `Patches/`.
- Register any new `[HarmonyPatch]` in `PatchTypes`; centralize new game reflection in `GameRefs.cs`.
- Run both `dotnet run --project tests/BoscaliSummer.Tests/BoscaliSummer.Tests.csproj -c Release` and `dotnet build BoscaliSummer.sln -c Release -nologo --no-restore -p:GameDir=/home/antigravity/NuclearOption` before committing.
