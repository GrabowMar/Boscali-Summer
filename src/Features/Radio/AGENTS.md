# `src/Features/Radio/` — Cockpit Radio Stations & Combat Chatter

- **Module**: [RadioModule.cs](RadioModule.cs) (`id = "radio"`, `namespace BoscaliSummer.Features.Radio`, `AffectsBattlefield = false`, `ClientOnly = true`, 59 LOC, 20 files)

## Independence & Synergies

- Depends ONLY on Core (`BoscaliExtension`, no `Dependencies` override).
- Optional Core/State synergies: binds `RadioState` (`RemoteSlot` via `IRadioRemotePort`, `ExtendedSlot` via `IRadioExtendedPort`, and `RadioSlot` via `ChatterBus.IHost` using `ctx.BindPortLease`), `ScopeBus`, `MissionProfile`, `HudBus`, `WeatherState`, `TheaterState`, `CommandOverlayState`, `SupportFrontState`, `WingRosterState`, and `AircraftCapabilityState`.

## Structure

Flat layer layout (no nested subfolders, 0 `Domain -> Higher` leaks):

- `Domain/` (4 files) — [RadioSettings.cs](Domain/RadioSettings.cs), radio domain, [HeatMusic.cs](Domain/HeatMusic.cs) and chatter rules.
- `Runtime/` (11 files) — [RadioManager.cs](Runtime/RadioManager.cs), [RadioLibrary.cs](Runtime/RadioLibrary.cs), [RadioProgram.cs](Runtime/RadioProgram.cs), [HeatRadio.cs](Runtime/HeatRadio.cs), [ChatterService.cs](Runtime/ChatterService.cs), [ChatterVoices.cs](Runtime/ChatterVoices.cs).
- `Presentation/` (3 files) — [RadioMfdPanel.cs](Presentation/RadioMfdPanel.cs), radio parts, chatter strip.
- `Patches/` (1 file) — [RadioPatches.cs](Patches/RadioPatches.cs) (5 vanilla music hooks + 3 chatter hooks).

## Key Invariants & Notes

- **Client-only**: `ClientOnly = true` causes `BoscaliMod` to drop the entire module in batch mode; do not add server-authoritative gameplay state here.
- **Canonical minimal module**: `RadioModule.cs` (59 LOC, no `ExtensionUnit` split needed) demonstrates declarative `BoscaliExtension` metadata plus paired `ctx.AddSceneService<T>(priority)`, `ctx.BindPortLease(...)` (`PortLease<T>`), `ctx.AddMfdPage(...)`, and `ScopeBus.RegisterGauge(...)` teardown.
- **Audio & `nomodkit` contracts**: keep [RadioLibrary.cs](Runtime/RadioLibrary.cs) at its exact path (`ModuleBoundaryTests` checks `Radio/Runtime/RadioLibrary.cs`), and reuse Core `AudioKit` helpers (`Route`, `UnpackCachedAsset`, `LoadClipFromFileAsync`).
- **Heat Radio**: each track is five loops of one exact length plus an end hit, OGG in the kit under `Features/Radio/Assets/Heat`, packed as they are (re-encoding can change a loop's length). All five run in step and only the volumes change, on bar lines. The loudness steps are part of the loops, so give every loop the same gain. The title, tempo and bar count of a track sit in `HeatMusic.Tracks`.
- **Harmony patches**: all 8 patch classes in `RadioPatches.cs` must stay listed 1-to-1 in `RadioModule.PatchTypes`.
