# `src/Features/Support/` — Support (OPS Board: Fires, Space, Cyber & SOF)

- **Module**: [SupportModule.cs](SupportModule.cs) (`namespace BoscaliSummer.Features.Support`, `id = "support"`, `AffectsBattlefield = true`, 119 LOC single-file manifest, 47 files)
- **Dependencies**: Core only (zero sibling dependencies; degrades cleanly when `Wing` is absent — `OpsService.ResolveAuthority` returns `OpsAuthority.Open` whenever `!ProgressionState.Available`: every mission, no mastery)
- **Optional synergies**: `Wing` ([Authorizations.cs](../../Core/State/Authorizations.cs), [BaseBenefitState.cs](../../Core/State/BaseBenefitState.cs)), `Theater` (`WarState.OpsSlot` via `IWarOpsPort`), `Aircraft` (`Sa74ControlState.OrbitalPayloadSlot` bound via `ctx.BindPort`; `DropOrbitalPod` drops the troop pod and returns 0 without `Aircraft`); [SupportModule.cs](SupportModule.cs) binds `SupportFrontState.SupportFrontSlot` via `callKeyDriver.CreatePort()` ([OpsCallKey.cs](Presentation/OpsCallKey.cs)).
- **Layout**: flat layer folders (0 `Domain -> Higher` leaks) — `Domain/` (16), `Runtime/` (11), `Presentation/` (7), `Patches/` (7), `Visuals/` (5).
- **Key files**: [OpsService.cs](Runtime/OpsService.cs) (`.Bases.cs`, `.Saves.cs`), [OpsNet.cs](Runtime/OpsNet.cs), [OpsMapLayer.cs](Presentation/OpsMapLayer.cs), [OpsSitesPanel.cs](Presentation/OpsSitesPanel.cs) ([OpsSitesPanel.Feed.cs](Presentation/OpsSitesPanel.Feed.cs), [OpsSitesPanel.Growth.cs](Presentation/OpsSitesPanel.Growth.cs), [OpsSitesPanel.Orders.cs](Presentation/OpsSitesPanel.Orders.cs)), [OpsCallKey.cs](Presentation/OpsCallKey.cs), [OpsBaseVisual.cs](Visuals/OpsBaseVisual.cs).

## Architecture & Guardrails

- **Cross-feature contract**: `Wing` earns the 18 OPS authorizations ([Authorizations.cs](../../Core/State/Authorizations.cs); saved pick bits — never renumber), and `Support` honours them via `ProgressionState` (falling back to `OpsAuthority.Open` when absent), publishes base perks through [BaseBenefitState.cs](../../Core/State/BaseBenefitState.cs), and clears `WarState.OpsSlot` via `ctx.BindPort` LIFO teardown (`WarState.UnbindOps()` remains safe for legacy callers).
- **Map & UI**: [OpsMapLayer.cs](Presentation/OpsMapLayer.cs) inherits `TacticalMapLayerBase, ISceneService` and draws OPS on the flat map only. The satellite map, which players see by default, is drawn by [SatelliteInk.Ops.cs](../Command/Presentation/SatelliteInk.Ops.cs): a new map mark goes into both, over `SupportMapPlot` in [CommandOverlayState.cs](../../Core/State/CommandOverlayState.cs). Keep [OpsCallKey.cs](Presentation/OpsCallKey.cs) as `: MonoBehaviour` because `SimHooks` discovers it via `FindObjectsOfTypeAll`.
- **What each family does its own way** (rule in `Domain/`, so it is testable; keep it readable on the panel and the map before the call):
  - Fires: the guns need eyes ([OpsGunnery.cs](Domain/OpsGunnery.cs)). Every target goes through `OpsService.KnowsEnemy`; never aim at a unit the side has not found.
  - Cyber: the trace ([OpsTrace.cs](Domain/OpsTrace.cs)). It lives on the data center's site record and goes over the wire to the owner's side only.
  - SOF: the team stays in (`OpsOrders.TeamHoldS`, `TeamReachM`, `ChargeFuseS`). `SofOpsHandler` keeps waiting teams in `holding`, apart from `activeMissions`.
  - Space: where the satellite stands ([OpsOrbit.cs](Domain/OpsOrbit.cs)). Missions, rods and troop pods need its footprint, and only a player releases rods and pods; a GMTI lock takes the optics along.
  - FOB: the AI commander keeps its base within the guns' reach of the town its general attacks (`OpsService.FollowFront`); new bases stand behind their town, at the far end of the battery's band (`OpsPlacement`).
- **Network wire (`ProtocolVersion = 14`)**: [OpsNet.cs](Runtime/OpsNet.cs) defines `OpsSnapshotMessage`, `OpsCallRequestMessage`, `OpsCallReplyMessage`, and `OpsBaseOrderMessage`. Keep literal `ctx.AddNetMessage<T>` registrations and bump `ProtocolVersion` whenever wire fields change (`NetworkWireTripwireTests`).
- **Config & `nomodkit` parity**: verify `[Support]` changes with `OpsOrders.Tests` in `nomodkit` (`OpsPaths`, `OpsAuthority`, and `SupportFrontState` live across `Domain/` and `Core/State/`).

## Shortcuts

- `python3 .agents/skills/boscali-summer/scripts/bs.py map support` · `bs.py deps support` · `bs.py trace IWarOpsPort` · `bs.py net support`
