# `src/Features/Aircraft/` — Airframes, Vehicles & Strategic Weapons

- **Module**: [AircraftModule.cs](AircraftModule.cs) (`namespace BoscaliSummer.Features.Airframes`, `id = "aircraft"`, 280 files)
- **Subsystems**: `megaplane`, `nightjar`, `gigafly`, `skylark`, `sv78`, `rh68`, `kr37`, `hx42`, `cb43`, `vanguard`
- **Layout**: `Domain/` (pure C# flight/UI/weapons math), `Runtime/` (`*Airframe.cs`, `*Template.cs`, `*Net.cs`, `*Propulsion.cs`, `*Weapons.cs`), `Presentation/` (`*Cockpit.cs`, `*Visuals.cs`, `Sa74MapLayer.cs`, `GroundArt.cs`), `Patches/`.

## Shared Kits — Reuse Before Writing

- **Catalogue, prefabs, hangars, collisions**: `Core/Game/AirframeKit.cs` (`FactionCatalog`, `AirframePrefabBank`, clone-safe `AirframeInternalCollisionFilter`, `HangarSupplyHelper`, `AirframeHookRegistry`).
- **19 shared O(1) Harmony dispatchers**: [AirframeCataloguePatches.cs](Patches/AirframeCataloguePatches.cs) — add an `AirframeHookSpec` callback instead of duplicating per-aircraft `[HarmonyPatch]` classes.
- **Livery/material/sprite pipeline**: `AirframeLiveryKit` in [AirframeInternals.cs](Presentation/AirframeInternals.cs) + `ContentPack.FindTexture` + `ShaderIds.*` + `AssetStore.TryLoadBsc3` ([GroundArt.cs](Presentation/GroundArt.cs)).
- **Cockpit & boot UI**: [AircraftCockpitUiKit.cs](Presentation/AircraftCockpitUiKit.cs) (canvases, pills, night lights, gear lamps, tactical vectors, status-display refits) and `XvsDomeBootDriver` in [AircraftBootSequence.cs](Presentation/AircraftBootSequence.cs).
- **Networking**: 8 per-aircraft `*Net.cs` channels use `AircraftSystemNet<TActive, TIntent, TState>` with literal `ctx.AddNetMessage<ConcreteMsg>` and `ctx.BindPeerDisconnect`.
- **Map layer**: [Sa74MapLayer.cs](Presentation/Sa74MapLayer.cs) inherits `TacticalMapLayerBase, ISceneService`.

## Guardrails & Frozen Contracts

- Full airframe prefix map & recipes: [boscali-airframes skill](../../../.agents/skills/boscali-airframes/SKILL.md).
- Keep `GroundVehicle`/`PathfindingAgent` refs isolated in `GameRefs.{GroundPathingRefs, GroundRefs}` (`Vanguard2CatalogTests` Burst safety).
- Preserve [Vanguard2OrdnanceWiring.cs](Runtime/Vanguard2OrdnanceWiring.cs) patch-list ownership (`ownerByRelPath` in `ArchitectureGuardTests.cs`).
- Frozen `SimHooks` targets: `SkylarkFlightMode`/`Gear`/`Weapons`/`CoilsDryPatch.Refused`/`Hangars.IsCompatible`/`CollisionFilter`, `Ch56CollisionFilter`, `Ch56CockpitLighting.LightCount`, `Ch56LiveTacScreenBinder`, `Cb43AvionicsDisplay`, `NightjarCockpit`, `GroundTemplate` (`Runtime/GroundTemplate.cs`), `Sa74MapLayer`.

## Shortcuts

- `python3 .agents/skills/boscali-summer/scripts/bs.py map aircraft` · `bs.py patches aircraft` · `bs.py net aircraft` · `bs.py owner <Type>`
