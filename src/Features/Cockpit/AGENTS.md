# `src/Features/Cockpit/` — Autopilot, HUD, Scopes, Radial Menu & Cameras

- **Module**: [CockpitModule.cs](CockpitModule.cs) (`namespace BoscaliSummer.Features.Cockpit`, `id = "cockpit"`, 97 files)
- **Subsystems**: `autopilot`, `hud`, `performance`, `qol`
- **Key files**: [AceRadialMenuUi.cs](Presentation/AceRadialMenuUi.cs), [ShotPage.cs](Presentation/Scope/Pages/ShotPage.cs), [ScopeBoardDomain.cs](Domain/Scope/ScopeBoardDomain.cs), [LaserSwitchNet.cs](Runtime/LaserSwitchNet.cs), [CameraViews.cs](Runtime/CameraViews.cs).

## Architecture & Conventions

- `CoreLoop` drives `PerformanceMonitor`, `ArMarkpointTracker`, `LandingLight`, `ApproachScopeFeed`, and `ChaffDispenser` housekeeping.
- Reuse `AvionicsLib` `AvEase` / `SpringDamper` / `BallisticComputer`, `GameAccess.TryGetLiveLocalAircraft` / `TryGetLocalFaction`, `GameRefs.UiRefs.CombatHudDrawUnitMarkersRef`, `GameRefs.AircraftRefs.LaserDesignatorMaxTargetsRef`, and `Physics.RaycastNonAlloc` (`CameraViews`).
- Net messages: `LaserSwitchMessage` and `ChaffFireMessage` (keep literal `ctx.AddNetMessage<T>` + `LaserSwitchNet` scene-reset service and `ctx.BindPeerDisconnect`).
- No `System.Linq` or string shader calls; explicit `== null`/`!= null` on `UnityEngine.Object`.

## Frozen `SimHooks` / `nomodkit` Contracts

- Keep `AceRadialMenuUi` as a `: MonoBehaviour` (`FindObjectsOfTypeAll` + Harmony patches on `OnApplicationFocus`, `StillValid`, plus private state fields).
- Keep `AceRadialInputSource.Sample`, `ShotPage.Edges`, `ShotScopeFeed.Read` (inside `Runtime/HudScopeFeeds.cs`), and `ScopeBoardDomain.ShadeField` (reflected by `HudLogUnityCheck.Scope.Frame.cs`).

## Shortcuts

- `python3 .agents/skills/boscali-summer/scripts/bs.py map cockpit` · `bs.py patches cockpit` · `bs.py net cockpit` · `bs.py owner AceRadialMenuUi`
