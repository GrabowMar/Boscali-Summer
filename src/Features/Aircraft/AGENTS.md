# `src/Features/Aircraft/` — Airframes, Vehicles & Vanguard Kit

- **Module**: [AircraftModule.cs](AircraftModule.cs) (`namespace BoscaliSummer.Features.Airframes`, `id = "aircraft"`, `DisplayName = "Aircraft"`, `AffectsBattlefield = true`, 280 `.cs` files)
- **Settings**: [AircraftSettings.cs](AircraftSettings.cs) (plus module-registered `Hangar`, `Megaplane`, `HX42`, `CH56`, and `DroneControls` sections)

## Independence & Synergies

- Depends only on Core (`Dependencies` is not overridden); zero references to sibling feature namespaces.
- Optional synergies via `Core/State/*`: publishes `AircraftCapabilityState` (AOA, carrier bay, Groza, target cycle, orbital booster/view key, Skylark, SV-78, RH-68, KR-37, CB-43, Skywell, drones), `CommandPlatform.Provider`, and listens to `UnitControlState.LocalPossessionEntered` to release drone piloting cleanly.
- Vanguard weapons, drones, pods, and SA-74N are runtime-gated behind `HasVanguard => ContentPack.Present`.

## Structure

Flat 4-layer layout (no nested subfolders):

- `Domain/` (50 files) — pure C# flight, weapons, hangar, and UI math (no `NuclearOption`/`Mirage`).
- `Runtime/` (112 files) — `*Airframe.cs`, `*Template.cs`, `*Net.cs`, `*Propulsion.cs`, `*Weapons.cs`, [GroundTemplate.cs](Runtime/GroundTemplate.cs), [Vanguard2OrdnanceWiring.cs](Runtime/Vanguard2OrdnanceWiring.cs).
- `Presentation/` (89 files) — `*Cockpit.cs`, `*Visuals.cs`, hangar screen/pages ([HangarConsole.cs](Presentation/HangarConsole.cs), [HangarScreen.cs](Presentation/HangarScreen.cs), `Hangar*.cs`), [AircraftCockpitUiKit.cs](Presentation/AircraftCockpitUiKit.cs), [AircraftBootSequence.cs](Presentation/AircraftBootSequence.cs), [AirframeInternals.cs](Presentation/AirframeInternals.cs), [GroundArt.cs](Presentation/GroundArt.cs), [Sa74MapLayer.cs](Presentation/Sa74MapLayer.cs).
- `Patches/` (27 files) — airframe, hangar, tuning, Vanguard, and SA-74N Harmony patches, including 19 shared O(1) dispatchers in [AirframeCataloguePatches.cs](Patches/AirframeCataloguePatches.cs).

## Key Invariants & Notes

- **Shared Core kits**: reuse [AirframeKit.cs](../../Core/Game/AirframeKit.cs) (`FactionCatalog`, `AirframePrefabBank`, `AirframeInternalCollisionFilter`, `HangarSupplyHelper`, `AirframeHookRegistry`), `ShaderIds.*`, `AssetStore.TryLoadBsc3`, and `AircraftSystemNet<TActive, TIntent, TState>` with literal `ctx.AddNetMessage<ConcreteMsg>` and `ctx.BindPeerDisconnect`.
- **Add airframe hooks via dispatchers**: register an `AirframeHookSpec` callback in [AirframeCataloguePatches.cs](Patches/AirframeCataloguePatches.cs) instead of duplicating per-aircraft `[HarmonyPatch]` classes.
- **Full airframe prefix map & recipes**: [boscali-airframes skill](../../../.agents/skills/boscali-airframes/SKILL.md).
- Keep `GroundVehicle`/`PathfindingAgent` refs isolated in `GameRefs.{GroundPathingRefs, GroundRefs}` (`Vanguard2CatalogTests` Burst safety).
- Preserve [Vanguard2OrdnanceWiring.cs](Runtime/Vanguard2OrdnanceWiring.cs) patch-list ownership (`ownerByRelPath` in `ArchitectureGuardTests.cs`).
- Frozen `SimHooks` targets: `SkylarkFlightMode`/`Gear`/`Weapons`/`CoilsDryPatch.Refused`/`Hangars.IsCompatible`/`CollisionFilter`, `Ch56CollisionFilter`, `Ch56CockpitLighting.LightCount`, `Ch56LiveTacScreenBinder`, `Cb43AvionicsDisplay`, `NightjarCockpit`, `GroundTemplate` ([GroundTemplate.cs](Runtime/GroundTemplate.cs)), `Sa74MapLayer` ([Sa74MapLayer.cs](Presentation/Sa74MapLayer.cs)).
- Keep canonical `BoscaliSummer.Features.Airframes[.<Layer>]` namespaces, `.cfg` keys, Mirage wire structs/`ProtocolVersion`s, and `MissionProfile.AllowsModule(...)` guards intact.

## Shortcuts

- `python3 .agents/skills/boscali-summer/scripts/bs.py map aircraft` · `bs.py patches aircraft` · `bs.py net aircraft` · `bs.py owner <Type>`
