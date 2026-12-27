# `src/Features/Multiplayer/` — Session Sync, Team Comms & Map Pings

- **Module**: [MultiplayerModule.cs](MultiplayerModule.cs) (`id = "multiplayer"`, `namespace BoscaliSummer.Features.Multiplayer`, `AffectsBattlefield = false`, 25 files)

## Independence & Synergies

- Depends ONLY on Core (`BoscaliExtension`, no `Dependencies` override).
- Optional Core/State synergies: `SessionState`, `CommsState`, `MissionProfile`, `HudBus`, `WeatherState`, and `WingRosterState`.

## Structure

Flat layer layout (no nested subfolders):

- `Domain/` (7 files) — [SessionPolicy.cs](Domain/SessionPolicy.cs), [CommsCatalog.cs](Domain/CommsCatalog.cs), comms board/authority/stroke codec models.
- `Runtime/` (7 files) — [SessionNet.cs](Runtime/SessionNet.cs), [CommsNet.cs](Runtime/CommsNet.cs), [CommsService.cs](Runtime/CommsService.cs), [CompatService.cs](Runtime/CompatService.cs).
- `Presentation/` (7 files) — [CommsMfdPanel.cs](Presentation/CommsMfdPanel.cs), [CommsMapLayer.cs](Presentation/CommsMapLayer.cs), [CommsCockpitMarkers.cs](Presentation/CommsCockpitMarkers.cs).
- `Patches/` (3 files) — [MultiplayerPatches.cs](Patches/MultiplayerPatches.cs), late-join vehicle registry, parked vehicle pose sync.

## Key Invariants & Notes

- **Net messages**: `SessionHello`, `HostSettingsMessage`, `CommsUpMessage`, `CommsDownMessage`, `JettisonRequest` — keep literal `ctx.AddNetMessage<T>`, `ctx.BindPeerAuth`, `ctx.BindPeerDisconnect`, and bump `ProtocolVersion` on wire changes (`NetworkWireTripwireTests`). `JettisonRequest` is registered here so dedicated servers answer it even without client-only Cockpit.
- **Keep `MonoBehaviour` for `SimHooks` / `SceneLifecycle.Tests`**: `SessionNet` (private `peers` / `PushChanges`), `CommsService`, and `CompatService` MUST remain `: MonoBehaviour` (`RuntimeComponent<T>()`), even though `CommsService` and `CompatService` ticks run on `CoreLoop`.
- **Map & UI**: `CommsMapLayer` inherits `TacticalMapLayerBase, ISceneService` (hybrid static `CommsInkGraphic` + animated base `Host.Vector`). `CommsCockpitMarkers` runs on `CoreLoop` (no `MonoBehaviour`, pass `null` owner transform to `canvas.Create`).
- **`CompatService` reflection**: optional third-party mod (`NoAtmoFXApi`) delegates bind once via `Delegate.CreateDelegate` inside `FindApi` (not validated in `GameRefs.ValidateStartup`).
