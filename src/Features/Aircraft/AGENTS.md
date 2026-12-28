# `src/Features/Aircraft/` — Airframes, Vehicles & Vanguard Kit

- **Module**: [AircraftModule.cs](AircraftModule.cs) (declarative manifest, `namespace BoscaliSummer.Features.Airframes`, `id = "aircraft"`, `DisplayName = "Aircraft"`, `AffectsBattlefield = true`; inspect slices and counts via `./bs modules aircraft`)
- **Settings**: [AircraftSettings.cs](AircraftSettings.cs) (plus module-registered `Hangar`, `Megaplane`, `HX42`, `CH56`, and `DroneControls` sections; keep `SettingsSection` as parameter 1)

## Independence & Synergies

- Depends only on Core (`Dependencies` is not overridden); zero references to sibling feature namespaces.
- Optional synergies via `Core/State/*`: binds all 12 `AircraftCapabilityState` `StateSlot<T>` ports via `ctx.BindPort(...)` (defined in `AircraftCapabilityPorts.cs`: `Aoa`, `CarrierBay`, `Groza`, `TargetCycle`, `Skylark`, `Sv78`, `Rh68`, `Kr37`, `Cb43`, `SkywellHud`, `SkywellWing`, `Drones`), `Sa74ControlState.{Sa74Slot,OrbitalLaunchSlot}` (defined in `Sa74ControlPorts.cs`, bound in [Sa74StoreAndModel.cs](Runtime/Sa74StoreAndModel.cs)), `CommandPlatform.Provider`, `UnitCockpitState.CockpitSlot` (interiors of ground vehicles for unit control: [GroundCockpitProvider.cs](Runtime/GroundCockpitProvider.cs)), and listens to `UnitControlState.LocalPossessionEntered` to release drone piloting cleanly.
- Vanguard weapons, drones, pods, and SA-74N are runtime-gated behind `HasVanguard => ContentPack.Present`.

## Structure

Flat 4-layer layout (no nested subfolders):

- `Domain/` — pure C# flight, weapons, hangar, and UI math (no `NuclearOption`/`Mirage`).
- `Runtime/` — `ExtensionUnit` slices ([AirframeCatalogueUnit.cs](Runtime/AirframeCatalogueUnit.cs), [HangarAndTuningUnit.cs](Runtime/HangarAndTuningUnit.cs), [GrozaUnit.cs](Runtime/GrozaUnit.cs), [NightjarAndGigaflyUnit.cs](Runtime/NightjarAndGigaflyUnit.cs), [RotorAndVtolAirframesUnit.cs](Runtime/RotorAndVtolAirframesUnit.cs), [JetAirframesUnit.cs](Runtime/JetAirframesUnit.cs), [VanguardArsenalUnit.cs](Runtime/VanguardArsenalUnit.cs)), `*Airframe.cs` (incl. `Fs9Airframe.cs` `FS-9B Lawin`, Revoker donor, `aircraft-fs9.bsa`; `Uc48Airframe.cs` `UC-48 Bustard`, Cricket donor, `aircraft-uc48.bsa`; `Rh68*` compound raid helo; `Jf45*`, `aircraft-jf45.bsa`), `*Template.cs`, `*Net.cs`, `*Propulsion.cs`, `*Weapons.cs`, [GroundTemplate.cs](Runtime/GroundTemplate.cs), [Vanguard2OrdnanceWiring.cs](Runtime/Vanguard2OrdnanceWiring.cs).
- `Presentation/` — `*Cockpit.cs`, `*Visuals.cs`, hangar screen/pages ([HangarConsole.cs](Presentation/HangarConsole.cs), [HangarScreen.cs](Presentation/HangarScreen.cs), `Hangar*.cs`), [AircraftCockpitUiKit.cs](Presentation/AircraftCockpitUiKit.cs), [AircraftBootSequence.cs](Presentation/AircraftBootSequence.cs), [AirframeInternals.cs](Presentation/AirframeInternals.cs), [GroundArt.cs](Presentation/GroundArt.cs), [Sa74MapLayer.cs](Presentation/Sa74MapLayer.cs).
- `Patches/` — registered Harmony patches (`./bs patches aircraft`, `Hx42GlocPatch` before `TuningGlocPatch`), including shared O(1) dispatchers in [AirframeCataloguePatches.cs](Patches/AirframeCataloguePatches.cs).

## Key Invariants & Notes

- **Cockpit displays**: one standard, one entry point: [DISPLAYS.md](DISPLAYS.md). Draw no page, frame or boot outside `CockpitGlass`.
- **Shared Core kits**: reuse [AirframeKit.cs](../../Core/Game/AirframeKit.cs) (`FactionCatalog`, `AirframePrefabBank`, `AirframeInternalCollisionFilter`, `HangarSupplyHelper`, `AirframeHookRegistry`), `ShaderIds.*`, `AssetStore.TryLoadBsc3`, and `AircraftSystemNet<TActive, TIntent, TState>` with literal `ctx.AddNetMessage<ConcreteMsg>` and `ctx.BindPeerDisconnect`.
- **Add airframe hooks via dispatchers**: register an `AirframeHookSpec` callback in [AirframeCataloguePatches.cs](Patches/AirframeCataloguePatches.cs) instead of duplicating per-aircraft `[HarmonyPatch]` classes.
- **Full airframe prefix map & recipes**: [boscali-airframes skill](../../../.agents/skills/boscali-airframes/SKILL.md).
- Keep `GroundVehicle`/`PathfindingAgent` refs isolated in `GameRefs.Combat.cs` (`GroundPathingRefs` / `GroundRefs`) and `ValidateStartup()` locked in `GameRefs.cs` (`Vanguard2CatalogTests` Burst safety).
- **Ground vehicles**: a `GroundSpec` in [GroundDomain.cs](Domain/GroundDomain.cs) (new ones go to the end: the order is the network index) and a `GroundTemplate` that binds the art to a stock donor. Includes `TK-79 Sirocco`, `BV-72 Jackal`, `KR-375 Barge` (`GroundMilitia.cs`/`GroundDomain.cs`), and `AT-86 Bulwark`. [GroundBinding.cs](Runtime/GroundBinding.cs) has the pivots, wheels, colliders and wreck, [GroundArms.cs](Runtime/GroundArms.cs) weapons and armour the donor does not have (guns: [GroundGunDomain.cs](Domain/GroundGunDomain.cs)), [GroundMovers.cs](Runtime/GroundMovers.cs) gun stops over the own cab, hydraulic rams and missile boxes that rise. [GroundGrafts.cs](Runtime/GroundGrafts.cs) puts turrets, launch cells and sensors of stock ships on the Kolos and the AT-86. Whether a player has chosen a weapon says `UnitControlState.IsWeaponChosen`, never `Turret.manual`: unit control does not set that. Every hook must leave a working vehicle when the art pack is missing.
- **Walkers** (MW-9, QP-4): the gaits are engine-free ([Mw9GaitDomain.cs](Domain/Mw9GaitDomain.cs), [Qp4GaitDomain.cs](Domain/Qp4GaitDomain.cs)). [GroundWalk.cs](Runtime/GroundWalk.cs) tells them how the hull moves, on every peer, and where the ground is under a foot. A foot that stands never moves in the world.
- **AT-86 train**: the unit's root is its front bogie. Every peer records the way of that bogie and stands the cars, running gear and track panels on it ([GroundTrainDomain.cs](Domain/GroundTrainDomain.cs) has the maths and no engine types, [GroundTrain.cs](Runtime/GroundTrain.cs) the objects); every few seconds the host tells the last 93 m for players who joined later ([TrainNet.cs](Runtime/TrainNet.cs)). The peer that drives it turns it only as tight as a train can go.
- **Ground vehicle interiors**: one table, [GroundCockpitDomain.cs](Domain/GroundCockpitDomain.cs), says which interior and which seat every vehicle has, ours and the game's. A class shares one (`apc`, `ifv`, `tank`, `mech`, `bridge`, `remote`, `lcv`); each of the game's two truck families has its cab, and every truck of ours its own. A new vehicle needs a `Cockpit` in its `GroundSpec` and an empty `cockpit` node in its art.
- Preserve [Vanguard2OrdnanceWiring.cs](Runtime/Vanguard2OrdnanceWiring.cs) patch-list ownership (`ownerByRelPath` in `ArchitectureGuardTests.cs`).
- Frozen `SimHooks` targets: `SkylarkFlightMode`/`Gear`/`Weapons`/`CoilsDryPatch.Refused`/`Hangars.IsCompatible`/`CollisionFilter`, `Ch56CollisionFilter`, `Ch56CockpitLighting.LightCount`, `Ch56LiveTacScreenBinder`, `Cb43AvionicsDisplay`, `NightjarCockpit`, `GroundTemplate` ([GroundTemplate.cs](Runtime/GroundTemplate.cs)), `Sa74MapLayer` ([Sa74MapLayer.cs](Presentation/Sa74MapLayer.cs)).
- Keep `AircraftModule.cs <= 140 LOC` (Invariant 17), canonical `BoscaliSummer.Features.Airframes[.<Layer>]` namespaces, `.cfg` keys, Mirage wire structs/`ProtocolVersion`s, and `MissionProfile.AllowsModule(...)` guards intact.

## Shortcuts

- `./bs modules aircraft` · `./bs patches aircraft` · `./bs net aircraft` · `./bs context <Type>`
