# `src/Features/Aircraft/` — Airframes, Vehicles & Vanguard Kit

- **Module**: [AircraftModule.cs](AircraftModule.cs) (32 LOC declarative manifest, `namespace BoscaliSummer.Features.Airframes`, `id = "aircraft"`, `DisplayName = "Aircraft"`, `AffectsBattlefield = true`, 291 `.cs` files, 7 `ExtensionUnit`s)
- **Settings**: [AircraftSettings.cs](AircraftSettings.cs) (plus module-registered `Hangar`, `Megaplane`, `HX42`, `CH56`, and `DroneControls` sections; keep `SettingsSection` as parameter 1)

## Independence & Synergies

- Depends only on Core (`Dependencies` is not overridden); zero references to sibling feature namespaces.
- Optional synergies via `Core/State/*`: binds all 12 `AircraftCapabilityState` `StateSlot<T>` ports via `ctx.BindPort(...)` (defined in `AircraftCapabilityPorts.cs`: `Aoa`, `CarrierBay`, `Groza`, `TargetCycle`, `Skylark`, `Sv78`, `Rh68`, `Kr37`, `Cb43`, `SkywellHud`, `SkywellWing`, `Drones`), `Sa74ControlState.{Sa74Slot,OrbitalLaunchSlot}` (defined in `Sa74ControlPorts.cs`, bound in [Sa74StoreAndModel.cs](Runtime/Sa74StoreAndModel.cs)), `CommandPlatform.Provider`, `UnitCockpitState.CockpitSlot` (interiors of ground vehicles for unit control: [GroundCockpitProvider.cs](Runtime/GroundCockpitProvider.cs)), and listens to `UnitControlState.LocalPossessionEntered` to release drone piloting cleanly.
- Vanguard weapons, drones, pods, and SA-74N are runtime-gated behind `HasVanguard => ContentPack.Present`.

## Structure

Flat 4-layer layout (no nested subfolders):

- `Domain/` (52 files) — pure C# flight, weapons, hangar, and UI math (no `NuclearOption`/`Mirage`).
- `Runtime/` (121 files) — 7 `ExtensionUnit` slices ([AirframeCatalogueUnit.cs](Runtime/AirframeCatalogueUnit.cs), [HangarAndTuningUnit.cs](Runtime/HangarAndTuningUnit.cs), [GrozaUnit.cs](Runtime/GrozaUnit.cs), [NightjarAndGigaflyUnit.cs](Runtime/NightjarAndGigaflyUnit.cs), [RotorAndVtolAirframesUnit.cs](Runtime/RotorAndVtolAirframesUnit.cs), [JetAirframesUnit.cs](Runtime/JetAirframesUnit.cs), [VanguardArsenalUnit.cs](Runtime/VanguardArsenalUnit.cs)), `*Airframe.cs`, `*Template.cs`, `*Net.cs`, `*Propulsion.cs`, `*Weapons.cs`, [GroundTemplate.cs](Runtime/GroundTemplate.cs), [Vanguard2OrdnanceWiring.cs](Runtime/Vanguard2OrdnanceWiring.cs).
- `Presentation/` (89 files) — `*Cockpit.cs`, `*Visuals.cs`, hangar screen/pages ([HangarConsole.cs](Presentation/HangarConsole.cs), [HangarScreen.cs](Presentation/HangarScreen.cs), `Hangar*.cs`), [AircraftCockpitUiKit.cs](Presentation/AircraftCockpitUiKit.cs), [AircraftBootSequence.cs](Presentation/AircraftBootSequence.cs), [AirframeInternals.cs](Presentation/AirframeInternals.cs), [GroundArt.cs](Presentation/GroundArt.cs), [Sa74MapLayer.cs](Presentation/Sa74MapLayer.cs).
- `Patches/` (27 files) — 178 registered Harmony patches (167 direct + 11 `Vanguard2OrdnanceWiring` spread, `Hx42GlocPatch` before `TuningGlocPatch`), including 19 shared O(1) dispatchers in [AirframeCataloguePatches.cs](Patches/AirframeCataloguePatches.cs).

## Key Invariants & Notes

- **Shared Core kits**: reuse [AirframeKit.cs](../../Core/Game/AirframeKit.cs) (`FactionCatalog`, `AirframePrefabBank`, `AirframeInternalCollisionFilter`, `HangarSupplyHelper`, `AirframeHookRegistry`), `ShaderIds.*`, `AssetStore.TryLoadBsc3`, and `AircraftSystemNet<TActive, TIntent, TState>` with literal `ctx.AddNetMessage<ConcreteMsg>` and `ctx.BindPeerDisconnect`.
- **Add airframe hooks via dispatchers**: register an `AirframeHookSpec` callback in [AirframeCataloguePatches.cs](Patches/AirframeCataloguePatches.cs) instead of duplicating per-aircraft `[HarmonyPatch]` classes.
- **Full airframe prefix map & recipes**: [boscali-airframes skill](../../../.agents/skills/boscali-airframes/SKILL.md).
- Keep `GroundVehicle`/`PathfindingAgent` refs isolated in `GameRefs.Combat.cs` (`GroundPathingRefs` / `GroundRefs`) and `ValidateStartup()` locked in `GameRefs.cs` (`Vanguard2CatalogTests` Burst safety).
- **Ground vehicle interiors**: one table, [GroundCockpitDomain.cs](Domain/GroundCockpitDomain.cs), says which interior and which seat every vehicle has, ours and the game's. A class shares one (`apc`, `ifv`, `tank`, `mech`, `bridge`, `remote`); every truck and car has its own cab. A new vehicle needs a `Cockpit` in its `GroundSpec` and an empty `cockpit` node in its art.
- Preserve [Vanguard2OrdnanceWiring.cs](Runtime/Vanguard2OrdnanceWiring.cs) patch-list ownership (`ownerByRelPath` in `ArchitectureGuardTests.cs`).
- Frozen `SimHooks` targets: `SkylarkFlightMode`/`Gear`/`Weapons`/`CoilsDryPatch.Refused`/`Hangars.IsCompatible`/`CollisionFilter`, `Ch56CollisionFilter`, `Ch56CockpitLighting.LightCount`, `Ch56LiveTacScreenBinder`, `Cb43AvionicsDisplay`, `NightjarCockpit`, `GroundTemplate` ([GroundTemplate.cs](Runtime/GroundTemplate.cs)), `Sa74MapLayer` ([Sa74MapLayer.cs](Presentation/Sa74MapLayer.cs)).
- Keep `AircraftModule.cs <= 140 LOC` (Invariant 17), canonical `BoscaliSummer.Features.Airframes[.<Layer>]` namespaces, `.cfg` keys, Mirage wire structs/`ProtocolVersion`s, and `MissionProfile.AllowsModule(...)` guards intact.

## Shortcuts

- `python3 .agents/skills/boscali-summer/scripts/bs.py modules aircraft` · `bs.py patches aircraft` · `bs.py net aircraft` · `bs.py owner <Type>`
