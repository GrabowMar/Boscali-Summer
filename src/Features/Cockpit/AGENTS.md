# `src/Features/Cockpit/` — Autopilot, HUD, Scopes, Radial Menu & Cameras

- **Module**: [CockpitModule.cs](CockpitModule.cs) (`namespace BoscaliSummer.Features.Cockpit`, `id = "cockpit"`, `AffectsBattlefield = false`, 22 LOC manifest, 103 files)
- **Role**: Autopilot holds and autoland, arcade mouse-aim flight director, tactical HUD board, cockpit scopes, radial action wheel, camera views, and cockpit QoL. Not `ClientOnly` because a dedicated server runs the host half of joined pilots' chaff and laser switch ([ChaffAndLaserNetUnit.cs](Runtime/ChaffAndLaserNetUnit.cs) stays `ClientOnly => false`); all other units, patches, and UI are skipped in batch mode.

## Independence & Synergies

- Depends only on Core (zero sibling feature namespace imports; no `Dependencies` override).
- Optional Core/State integrations: binds `CockpitState.AutopilotSlot` (`IAutopilotPort` in [AutopilotUnit.cs](Runtime/AutopilotUnit.cs)) and `MarkpointSlot` (`IMarkpointPort` via `ctx.BindPort` in [CockpitQolUnit.cs](Runtime/CockpitQolUnit.cs)); publishes `TacBoardState` and `HudBus` (`hud-waypoint.json` lock); reads `ScopeBus`, `TheaterState`, `WingRosterState`, `AircraftCapabilityState`, and `UnitControlState` when active.

## Structure

Flat 4-folder layout (canonical `BoscaliSummer.Features.Cockpit[.<Layer>]` namespaces, 0 `Domain -> Higher` leaks):

- `Domain/`: pure flight/HUD/scope/radial-menu math and models — e.g. [MouseAimDomain.cs](Domain/MouseAimDomain.cs), [ScopeBoardDomain.cs](Domain/ScopeBoardDomain.cs), [ApproachAndRouteDomain.cs](Domain/ApproachAndRouteDomain.cs), [MenuModel.cs](Domain/MenuModel.cs), [MenuController.cs](Domain/MenuController.cs).
- `Runtime/`: 7 `ExtensionUnit` slices ([ChaffAndLaserNetUnit.cs](Runtime/ChaffAndLaserNetUnit.cs), [AutopilotUnit.cs](Runtime/AutopilotUnit.cs), [MouseAimUnit.cs](Runtime/MouseAimUnit.cs), [CockpitControlsUnit.cs](Runtime/CockpitControlsUnit.cs), [HudBoardUnit.cs](Runtime/HudBoardUnit.cs), [CockpitPerformanceUnit.cs](Runtime/CockpitPerformanceUnit.cs), [CockpitQolUnit.cs](Runtime/CockpitQolUnit.cs); 35 patches total) plus [PlayerAutopilot.cs](Runtime/PlayerAutopilot.cs), [AutopilotLandController.cs](Runtime/AutopilotLandController.cs), [LaserSwitchNet.cs](Runtime/LaserSwitchNet.cs), [ChaffDispenser.cs](Runtime/ChaffDispenser.cs), [CameraViews.cs](Runtime/CameraViews.cs), [HudScopeFeeds.cs](Runtime/HudScopeFeeds.cs).
- `Presentation/`: the visor (one painter per block, all drawing with `GlassPen` on `HudLayer`) and the radial menu — e.g. [HudBoard.cs](Presentation/HudBoard.cs) reads the state and places the blocks, [TopBar.cs](Presentation/TopBar.cs), [ThreatDial.cs](Presentation/ThreatDial.cs), [AlertLine.cs](Presentation/AlertLine.cs), [AceRadialMenuUi.cs](Presentation/AceRadialMenuUi.cs). The glass only adds light: dark parts go through `HudLayer.ShadeOf`, which `GlassPen` does by itself.
- `Patches/`: autopilot, mouse-aim, cockpit controls, gun aim assist, HUD, performance, and speedbrake Harmony patches — e.g. [AutopilotPatches.cs](Patches/AutopilotPatches.cs), [MouseAimPatches.cs](Patches/MouseAimPatches.cs), [CockpitControlsPatches.cs](Patches/CockpitControlsPatches.cs), [HudPatches.cs](Patches/HudPatches.cs).

## Key Invariants & Notes

- `ChaffAndLaserNetUnit` and `AutopilotUnit` must precede dependent units (enforced via `ExtensionUnit.DependsOnUnits`: `CockpitControlsUnit` → `["chaff-and-laser-net", "autopilot"]`; `MouseAimUnit`, `HudBoardUnit`, `CockpitPerformanceUnit`, `CockpitQolUnit` → `["autopilot"]`; `ServiceRegistry` supplies `ChaffDispenser` and `CockpitSettings`).
- `CoreLoop` drives `MouseAimController`, `PerformanceMonitor`, `ArMarkpointTracker`, `LandingLight`, `ApproachScopeFeed`, and `ChaffDispenser` housekeeping.
- Reuse `AvionicsLib` `AvEase` / `SpringDamper` / `BallisticComputer`, `GameAccess.TryGetLiveLocalAircraft` / `TryGetLocalFaction`, `GameRefs.AircraftRefs.LaserDesignatorMaxTargetsRef`, and `Physics.RaycastNonAlloc` (`CameraViews`).
- `MouseAimAxisPatch` runs on `PilotPlayerState.PlayerAxisControls` (very-high priority Prefix + Finalizer suppresses vanilla virtual joystick without mutating `PlayerPrefs`; normal priority Postfix runs after `PlayerAutopilotPatches.AxisPostfix` at high priority and before `GunAimAssistPatch` at low priority). `MouseAimOrbitCameraPatch` coordinates with `WingviewCameraPatch` via `MouseAimController.OwnsOrbitCamera`.
- Net messages: `LaserSwitchMessage` and `ChaffFireMessage` (keep literal `ctx.AddNetMessage<T>` + `LaserSwitchNet` scene-reset service and `ctx.BindPeerDisconnect`).
- No `System.Linq` or string shader calls; explicit `== null`/`!= null` on `UnityEngine.Object`.
- **Frozen `SimHooks` / `nomodkit` contracts**:
  - Keep `AceRadialMenuUi` as a `: MonoBehaviour` (`FindObjectsOfTypeAll` + Harmony patches on `OnApplicationFocus`, `StillValid`, plus private state fields).
  - Keep `AceRadialInputSource.Sample`, `ShotScopeFeed.Read` (inside [HudScopeFeeds.cs](Runtime/HudScopeFeeds.cs)).

## Shortcuts

- `python3 .agents/skills/boscali-summer/scripts/bs.py map cockpit` · `bs.py deps cockpit` · `bs.py trace CockpitState` · `bs.py owner AceRadialMenuUi`
