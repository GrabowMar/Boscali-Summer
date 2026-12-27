# `src/Features/Support/` — OPS Board (Fires, Space, Cyber, SOF)

- **Module**: [SupportModule.cs](SupportModule.cs) (`namespace BoscaliSummer.Features.Support`, `id = "support"`, `Dependencies = { "wing" }`, 45 files)
- **Key files**: [OpsService.cs](Runtime/OpsService.cs) (`.Bases.cs`, `.Saves.cs`), [OpsNet.cs](Runtime/OpsNet.cs), [OpsMapLayer.cs](Presentation/OpsMapLayer.cs), [OpsSitesPanel.cs](Presentation/OpsSitesPanel.cs) (`.Feed.cs`, `.Growth.cs`, `.Orders.cs`), [OpsCallKey.cs](Presentation/OpsCallKey.cs), [OpsBaseVisual.cs](Presentation/Visuals/OpsBaseVisual.cs).

## Architecture & Guardrails

- **Cross-feature contract**: `Wing` earns the 18 OPS authorizations ([Authorizations.cs](../../Core/State/Authorizations.cs); saved pick bits — never renumber), and `Support` honours them through `BaseBenefitState` and `WarState`. Teardown calls `WarState.UnbindOps()`.
- **Map & UI**: [OpsMapLayer.cs](Presentation/OpsMapLayer.cs) inherits `TacticalMapLayerBase, ISceneService`. Keep [OpsCallKey.cs](Presentation/OpsCallKey.cs) as `: MonoBehaviour` because `SimHooks` discovers it via `FindObjectsOfTypeAll`.
- **Network wire (`ProtocolVersion = 13`)**: [OpsNet.cs](Runtime/OpsNet.cs) defines `OpsSnapshotMessage`, `OpsCallRequestMessage`, `OpsCallReplyMessage`, and `OpsBaseOrderMessage`. Keep literal `ctx.AddNetMessage<T>` registrations and bump `ProtocolVersion` whenever wire fields change (`NetworkWireTripwireTests`).
- **Config & `nomodkit` parity**: verify `[Support]` changes with `OpsOrders.Tests` in `nomodkit` (`OpsPaths`, `OpsAuthority`, and `SupportFrontState` live across `Domain/` and `Core/State/`).

## Shortcuts

- `python3 .agents/skills/boscali-summer/scripts/bs.py map support` · `bs.py net support` · `bs.py patches support` · `bs.py state WarState`
