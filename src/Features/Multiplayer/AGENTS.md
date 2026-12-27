# `src/Features/Multiplayer/` — Session Handshake, Comms Board & Compat

- **Module**: [MultiplayerModule.cs](MultiplayerModule.cs) (`namespace BoscaliSummer.Features.Multiplayer`, `id = "multiplayer"`, 25 files)
- **Subsystems**: `session`, `comms`, `player-spawn-priority`, `compatibility`
- **Key files**: [SessionNet.cs](Runtime/SessionNet.cs), [CommsNet.cs](Runtime/CommsNet.cs), [CompatService.cs](Runtime/CompatService.cs), [CommsMfdPanel.cs](Presentation/CommsMfdPanel.cs), [CommsMapLayer.cs](Presentation/CommsMapLayer.cs).

## Architecture & Guardrails

- **Map & UI**: `CommsMapLayer` inherits `TacticalMapLayerBase, ISceneService` (hybrid static `CommsInkGraphic` + animated base `Host.Vector`). `CommsCockpitMarkers` runs on `CoreLoop` (no `MonoBehaviour`, pass `null` owner transform to `canvas.Create`).
- **Net messages**: `SessionHello`, `HostSettingsMessage`, `CommsUpMessage`, `CommsDownMessage`, `JettisonRequest`. Always register via literal `ctx.AddNetMessage<T>`, wire `ctx.BindPeerAuth` & `ctx.BindPeerDisconnect`, and bump `ProtocolVersion` on wire changes (`NetworkWireTripwireTests`).
- **Keep `MonoBehaviour` for `SimHooks` / `SceneLifecycle.Tests`**: `SessionNet` (private `peers` / `PushChanges`), `CommsService`, and `CompatService` MUST remain `: MonoBehaviour` (`RuntimeComponent<T>()`), even though `CommsService` and `CompatService` ticks run on `CoreLoop`.
- **`CompatService` reflection**: optional third-party mod (`NoAtmoFXApi`) delegates bind once via `Delegate.CreateDelegate` inside `FindApi` (not validated in `GameRefs.ValidateStartup`).

## Shortcuts

- `python3 .agents/skills/boscali-summer/scripts/bs.py map multiplayer` · `bs.py net multiplayer` · `bs.py owner SessionNet`
