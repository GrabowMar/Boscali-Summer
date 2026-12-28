---
name: boscali-airframes
description: Use when adding, modifying, debugging, or auditing aircraft, drones, ground vehicles, strategic weapons, livery swappers, hangars, cockpits, or airframe Harmony patches under src/Features/Aircraft/.
---

# Boscali Summer — Airframes, Vehicles & Cockpit Kits

`src/Features/Aircraft/` (`namespace BoscaliSummer.Features.Airframes`) is a single standalone `BoscaliExtension` (`id = "aircraft"`) registering all custom aircraft, drones, ground vehicles, and strategic weapons via [AircraftModule.cs](../../../src/Features/Aircraft/AircraftModule.cs). Layer files use canonical `Airframes.{Domain,Runtime,Presentation,Patches}` namespaces (including `AircraftBootDomain`/`AircraftUiAnimDomain` in `Domain/` and `AircraftCockpitUiKit` in `Presentation/`). Area summary: [src/Features/Aircraft/AGENTS.md](../../../src/Features/Aircraft/AGENTS.md).

Use `./bs` first: `./bs modules aircraft`, `./bs map aircraft`, `./bs find <prefix> --in aircraft`, `./bs refs <sym> --in aircraft`, `./bs patches aircraft`, `./bs net aircraft`, `./bs shaders <prop>`, `./bs gamerefs <type>`.

## 1. Legacy Sub-IDs & Prefix Map (`MissionProfile.LegacyParentById` → `"aircraft"`)

| Prefix | Platform / Role | Legacy Sub-ID |
|---|---|---|
| `Megaplane*` | KY-44 Groza heavy carrier aircraft (bridge, stern air deck, AWACS) | `megaplane` |
| `Nightjar*` | Stealth reconnaissance / strike aircraft | `nightjar` |
| `Gigafly*` | Heavy utility / drone platform | `gigafly` |
| `Skylark*` | Electric VTOL / fan-duct aircraft | `skylark` |
| `Sv78*` | Windowless XVS-dome rotorcraft | `sv78` |
| `Rh68*` | Compound raid helicopter on the UH-90 with a pusher drive of its own (`Rh68Propulsion`) | `rh68` |
| `Km24*` | Armoured assault helicopter with a troop bay (KM-24 Kaiman): stock rotor, own tail rotor (`Km24Systems`) | `km24` |
| `Kr37*` | Thrust-vectoring jet (`SwivelDuctSystem`, dorsal `Krd9`) | `kr37` |
| `Hx42*` | COFFIN dome cockpit, coilgun, hybrid propulsion | `hx42` |
| `Qv7*` | QV-7 Lancehead, uncrewed tail-sitter interceptor (`UCAV1` donor, own hover law `Qv7Flight`, no cockpit) | `qv7` |
| `Cb43*`, `Fs76*`, `Jf45*`, `Vx77*` | Heavy bomber, airlifter and tanker (CB-43 Petrel), fighter, militia fighter-bomber (JF-45 Lanner, `aircraft-jf45.bsa`), tilt-pod gunship (VX-77 Stargazer) | `cb43` (and core) |
| `Fs9*` | FS-9B Lawin (Revoker donor, `aircraft-fs9.bsa`) | core / `aircraft` |
| `Uc48*` | UC-48 Bustard (Cricket donor, `aircraft-uc48.bsa`) | core / `aircraft` |
| `Tr59*` | TR-59 Thunderhead, uncrewed tilt-rotor gunship: flight computer instead of a pilot, no cockpit | `tr59` |
| `Ch56*` | Heavy transport rotorcraft (ramp, kneel, EW pod) | core / `aircraft` |
| `Uh14*` | Light utility helicopter (UH-14 Heron: door guns, eight seats, outriggers) | `uh14` |
| `Palaglider*` | Para-glider / jumper platform | core / `aircraft` |
| `Vanguard*`, `Sa74*`, `Skywell*`, `Watchtower*`, `Crockett*`, `Lance*` | Strategic weapons, ICBM / fallout (`Sa74MapLayer`), orbital/ISR | `vanguard` |
| `Drone*`, `Dlv2*` | UCAVs + DLV-2 Sokolnik launcher truck | core / `aircraft` |
| `Ground*`, `Fenrir*`, `Hadrian*` | Ground vehicles (`TK-79`, `BV-72`, `KR-375` via `GroundMilitia.cs`; `AT-86` via [GroundAt86.cs](../../../src/Features/Aircraft/Runtime/GroundAt86.cs); `GroundTemplates`, `GroundArt` `BSC3`) | core / `aircraft` |

## 2. `AirframeKit` v2 (`src/Core/Game/AirframeKit.cs`) — Never Copy-Paste Boilerplate

- **`FactionCatalog`**: single-pass cached `Bdf`, `Pala`, `Find`, `BuildLiveries(parameters, ...)` — **never** call `Resources.FindObjectsOfTypeAll<Faction>()`.
- **`AirframePrefabBank`**: shared `DontDestroyOnLoad` `Root`, `TryResolveDonor`, `TryCloneDonor`, `RegisterInCatalogue`, `UnlistFromCatalogue`, `DropNetworkIndex`, `UnregisterPrefab`, `Teardown`. Reuse it instead of creating new `prefabHolder` GameObjects or `DropIndex`/`Unindex` methods.
- **`AirframeInternalCollisionFilter`**: clone-safe base (`[SerializeField] private Aircraft aircraft` + `Awake()` re-binding `onInitialize`, zero-alloc `queryScratch`). `Ch56CollisionFilter` is a 1-line subclass for `SimHooks`; `SkylarkCollisionFilter` stays separate for debris `OnDetach`.
- **`HangarSupplyHelper`**: `IncludeInHangar` / `SetListed` / `MatchSupply` — removes airframes cleanly when host overrides disable a subsystem mid-session.
- **`AirframeHookRegistry` (19 shared O(1) `jsonKey` Harmony dispatchers in [AirframeCataloguePatches.cs](../../../src/Features/Aircraft/Patches/AirframeCataloguePatches.cs))**:
  - `SharedAirframeAeroInitializePatch`, `SharedAirframeComplexPhysicsPatch`, `SharedAirframeSpawnWeaponsPatch`, `SharedAirframeControlsFilterPatch`, `SharedAirframeModeButtonPatch`, `SharedAirframeGearBreakPatch`, `SharedAirframeSilentRunningPatch`, `SharedAirframeElectricFuelPatch`, `SharedAirframeStatusInitializePatch`, `SharedAirframeAiLoadoutPatch`, `SharedAirframeGunFirePatch`, `SharedAirframeFilterInputsPatch`, `SharedAirframeLoadoutMenuPatch`, `SharedAirframeLoadoutDropdownPatch`, `SharedAirframeTurbojetFixedUpdatePatch`, `SharedAirframeLiveryPatch`, `SharedAirframeStatusReportPatch`, `SharedAirframeNozzleGaugePatch`, `SharedAirframeNozzleCaptionPatch`.
  - **Rule**: register a new `AirframeHookSpec` callback instead of adding another per-aircraft `[HarmonyPatch]` class targeting the same vanilla method.

## 3. Shared Presentation, Networking & Fast-Path Kits

- **Per-aircraft net sync (`AircraftSystemNet<TActive, TIntent, TState>`)**: scaffold via `bs.py scaffold aircraft-net MyPlane --feature Aircraft`. Keeps literal `ctx.AddNetMessage<ConcreteIntent/State>` registrations (required by `nomodkit` `NetworkWireTripwireTests`) while sharing throttle, ownership validation, 4 s `CoreLoop` resend, and late-join `ClientAuthenticated` replay. Wire `ctx.BindPeerDisconnect` on any standalone `SenderThrottle` (`MegaplaneNet`, `PalagliderJumpNet`, `VanguardNet`, `WatchtowerNet`, `DroneRailNet`).
- **Liveries & materials (`AirframeLiveryKit` in [AirframeInternals.cs](../../../src/Features/Aircraft/Presentation/AirframeInternals.cs))**: reuse `FindDonorAircraftSkin`, `FindBundleTexture`, `BuildFactionMaterials`, `ApplyFactionMaterials`, `CreateLiveryAsset`, `InjectFactionLiveries`, `CloneFactionSkin`, `BindBaseMap`, `LoadCachedSprite`, and `ContentPack.FindTexture` (zero `Resources.FindObjectsOfTypeAll<Texture2D>`!).
- **Cockpit UI & XVS boot**: reuse `AircraftCockpitUiKit.cs` (world/panel canvas, `MakePill`/`MakeStatCell`, `MotionPivot`, `BindWarning`, `Daylight`, gear-lock lamps, `RefitMapAndStatusDisplay`, `WindowlessCockpitNightLights`, `AirframeTacticalVectorBase`) and `XvsDomeBootDriver` (`AircraftBootSequence.cs`).
- **Shaders & physics**: use `ShaderIds.*` (`./bs shaders`, Invariant 13) and `Physics.OverlapSphereNonAlloc`/`OverlapBoxNonAlloc` (Invariant 14). For `GroundArt` textures, reuse `AssetStore.TryLoadBsc3`.
- **Zero-boxing reflection**: use `GameRefs.{AircraftRefs, NativeCore, GroundRefs, GroundPathingRefs}.*Ref` / `*Fn` (`./bs gamerefs <type>`). Keep `GroundVehicle`/`PathfindingAgent` refs isolated in `GroundPathingRefs`/`GroundRefs` for CoreCLR Burst safety (`Vanguard2CatalogTests`).

## 4. Frozen `SimHooks` Contracts (Verify with `./bs context <Type>`)

Keep these names/behaviors stable: `SkylarkFlightMode` (`FixedUpdate`, `CaptureCommand`, `Set`), `SkylarkGear` (`LateUpdate`), `SkylarkWeapons` (`Refit`), `SkylarkCoilsDryPatch.Refused`, `SkylarkHangars.IsCompatible`, `SkylarkCollisionFilter`, `Skylark{CockpitDetails,FlightStrip,TacticalVector}`, `Ch56CollisionFilter`, `Ch56CockpitLighting.LightCount`, `Ch56LiveTacScreenBinder.{IsLiveBound,TacRenderer}`, `Cb43AvionicsDisplay`, `NightjarCockpit` fields, `Sa74MapLayer` (inherits `TacticalMapLayerBase`), and `Vanguard2OrdnanceWiring.cs` (`ownerByRelPath` in `ArchitectureGuardTests.cs`).
