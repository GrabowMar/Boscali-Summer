# `src/Features/Theater/` — Strategic Theater, Living War, Trenches & Urban Combat

- **Module**: [TheaterModule.cs](TheaterModule.cs) (`namespace BoscaliSummer.Features.Theater`, `id = "theater"`, 135 files — largest feature module)
- **Subsystems**: `strategic`, `living-war`, `events`, `trenches`, `theater-ops`, `air-survival`, `combat`, `urban-combat`
- **War spine**: [WarSpineService.cs](Runtime/War/WarSpineService.cs) (`.Factories.cs`, `.ProductionSave.cs`), [WarFrontMapLayer.cs](Presentation/War/WarFrontMapLayer.cs), [WarHudFeedbackRunner.cs](Presentation/War/WarHudFeedbackRunner.cs) (`CoreLoop` 2 Hz runner).
- **Map layers & nets**: [TrenchMapOverlay.cs](Presentation/Trenches/TrenchMapOverlay.cs) & [UrbanSiegeMapLayer.cs](Presentation/UrbanCombat/UrbanSiegeMapLayer.cs) (`TacticalMapLayerBase, ISceneService`); [AirAssaultNet.cs](Runtime/UrbanCombat/AirAssaultNet.cs) & [LandingZoneNet.cs](Runtime/UrbanCombat/LandingZoneNet.cs).

## Architecture & Guardrails

- **Frozen `SimHooks` contracts**:
  - Keep `AirAssaultNet` and `LandingZoneNet` as `: MonoBehaviour` (`SimHooks` resolves them via `RuntimeComponent<T>()`).
  - Preserve `WarFrontMapLayer` private fields `mapRoot`, `staticVector`, `countersVector`, and `animVector`.
- **Shared Core hubs**: use `FactionSideMap` from Core (no local faction-side tables) and `CoreLoop` runners (`ctx.BindPeerDisconnect(...)`, never static `NetHub.PeerDisconnected` event hooks).
- **`// PHASE-2C-REMOVE` co-removal**: remove temporary phase-2C hooks together across Theater and Command only as a coordinated change.
- **Networking**: 16 wire messages (`LandingZone*`, `RopeExfil*`, `Trench*`, `War*`) — keep literal `ctx.AddNetMessage<T>` registrations and run `NetworkWireTripwireTests` awareness via `bs.py net theater`.

## Shortcuts

- `python3 .agents/skills/boscali-summer/scripts/bs.py map theater` · `bs.py net theater` · `bs.py patches theater` · `bs.py owner WarSpineService`
