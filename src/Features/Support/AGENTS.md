# `src/Features/Support/` — Support (OPS Board: Fires, Space, Cyber & SOF)

- **Module**: [SupportModule.cs](SupportModule.cs) (`namespace BoscaliSummer.Features.Support`, `id = "support"`, `AffectsBattlefield = true`, 45 files)
- **Dependencies**: Core only (zero sibling dependencies; degrades cleanly when `Wing` is absent — `OpsService.ResolveAuthority` returns `OpsAuthority.Cleared` whenever `!ProgressionState.Available`)
- **Optional synergies**: `Wing` ([Authorizations.cs](../../Core/State/Authorizations.cs), [BaseBenefitState.cs](../../Core/State/BaseBenefitState.cs)), `Theater` (`WarState`), `Aircraft` (`Sa74ControlState` orbital payload binding)
- **Layout**: flat layer folders — `Domain/`, `Runtime/`, `Presentation/`, `Patches/`, `Visuals/` (canonical `BoscaliSummer.Features.Support[.<Layer>]` namespaces; sync hooks/wire snapshot via `nomodkit/mods/boscalisummer/tools/Sync-CanonicalNamespaces.py`)
- **Key files**: [OpsService.cs](Runtime/OpsService.cs) (`.Bases.cs`, `.Saves.cs`), [OpsNet.cs](Runtime/OpsNet.cs), [OpsMapLayer.cs](Presentation/OpsMapLayer.cs), [OpsSitesPanel.cs](Presentation/OpsSitesPanel.cs) (`.Feed.cs`, `.Growth.cs`, `.Orders.cs`), [OpsCallKey.cs](Presentation/OpsCallKey.cs), [OpsBaseVisual.cs](Visuals/OpsBaseVisual.cs).

## Architecture & Guardrails

- **Cross-feature contract**: `Wing` earns the 18 OPS authorizations ([Authorizations.cs](../../Core/State/Authorizations.cs); saved pick bits — never renumber), and `Support` honours them via `ProgressionState` (falling back to `OpsAuthority.Cleared` when absent), publishes base perks through [BaseBenefitState.cs](../../Core/State/BaseBenefitState.cs), and clears `WarState` via `WarState.UnbindOps()` on teardown.
- **Map & UI**: [OpsMapLayer.cs](Presentation/OpsMapLayer.cs) inherits `TacticalMapLayerBase, ISceneService`. Keep [OpsCallKey.cs](Presentation/OpsCallKey.cs) as `: MonoBehaviour` because `SimHooks` discovers it via `FindObjectsOfTypeAll`.
- **Network wire (`ProtocolVersion = 13`)**: [OpsNet.cs](Runtime/OpsNet.cs) defines `OpsSnapshotMessage`, `OpsCallRequestMessage`, `OpsCallReplyMessage`, and `OpsBaseOrderMessage`. Keep literal `ctx.AddNetMessage<T>` registrations and bump `ProtocolVersion` whenever wire fields change (`NetworkWireTripwireTests`).
- **Config & `nomodkit` parity**: verify `[Support]` changes with `OpsOrders.Tests` in `nomodkit` (`OpsPaths`, `OpsAuthority`, and `SupportFrontState` live across `Domain/` and `Core/State/`).

## Shortcuts

- `python3 .agents/skills/boscali-summer/scripts/bs.py map support` · `bs.py net support` · `bs.py patches support` · `bs.py state WarState`
