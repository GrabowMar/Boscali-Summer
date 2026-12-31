# `src/Features/Radio/` — Cockpit Radio Stations & Combat Chatter

- **Module**: [RadioModule.cs](RadioModule.cs) (`id = "radio"`, `namespace BoscaliSummer.Features.Radio`, `AffectsBattlefield = false`, `ClientOnly = true`, 59 LOC)

## Independence & Synergies

- Depends ONLY on Core (`BoscaliExtension`, no `Dependencies` override).
- Optional Core/State synergies: binds `RadioState` (`RemoteSlot` via `IRadioRemotePort`, `ExtendedSlot` via `IRadioExtendedPort`, and `RadioSlot` via `ChatterBus.IHost` using `ctx.BindPortLease`), `ScopeBus`, `MissionProfile`, `HudBus`, `WeatherState`, `TheaterState`, `CommandOverlayState`, `SupportFrontState`, `WingRosterState`, and `AircraftCapabilityState`.

## Structure

Flat layer layout (no nested subfolders, 0 `Domain -> Higher` leaks):

- `Domain/` (3 files) — [RadioSettings.cs](Domain/RadioSettings.cs), radio domain and chatter rules.
- `Runtime/` (10 files) — [RadioManager.cs](Runtime/RadioManager.cs), [RadioLibrary.cs](Runtime/RadioLibrary.cs), [RadioProgram.cs](Runtime/RadioProgram.cs), [ChatterService.cs](Runtime/ChatterService.cs), [ChatterVoices.cs](Runtime/ChatterVoices.cs).
- `Presentation/` (3 files) — [RadioMfdPanel.cs](Presentation/RadioMfdPanel.cs), radio parts, chatter strip.
- `Patches/` (1 file) — [RadioPatches.cs](Patches/RadioPatches.cs) (5 vanilla music hooks + 3 chatter hooks).

## Key Invariants & Notes

- **Client-only**: `ClientOnly = true` causes `BoscaliMod` to drop the entire module in batch mode; do not add server-authoritative gameplay state here.
- **Canonical minimal module**: `RadioModule.cs` (59 LOC, no `ExtensionUnit` split needed) demonstrates declarative `BoscaliExtension` metadata plus paired `ctx.AddSceneService<T>(priority)`, `ctx.BindPortLease(...)` (`PortLease<T>`), `ctx.AddMfdPage(...)`, and `ScopeBus.RegisterGauge(...)` teardown.
- **Audio & `nomodkit` contracts**: keep [RadioLibrary.cs](Runtime/RadioLibrary.cs) at its exact path (`ModuleBoundaryTests` checks `Radio/Runtime/RadioLibrary.cs`), and reuse Core `AudioKit` helpers (`Route`, `UnpackCachedAsset`, `LoadClipFromFileAsync`).
- **Radio sound**: every spoken line, scripted mission voices included, plays through Core `RadioBus` (`Core/Effects/Fx`), which runs `RadioVoiceChain` on the audio thread. A channel differs only by its `ChatterBusProfile`; do not add Unity audio filters per feature.
- **Chatter words** live in the kit's `.chatter` packs, never in code: raise an event with facts. A line is one whole recording; changing values go in `{...}`, which is subtitle only. `ChatterBus.Say` is for generated text and is never voiced.
- **Broadcast stations are static for now**: no songs, adverts or news are packed, so `RadioManager.OnStatic` loops `nuclear-radio-static`. To bring a line-up back, add the clips and `broadcast.tsv` to `[pack.radio]` in the kit's `assets.toml`; `RadioBroadcastSegments` picks them up.
- **Built-in chatter voice recordings are removed for now**: `[pack.radio-voices]` is commented out in the kit's `assets.toml` while awaiting re-recording. Lines still air as subtitles with radio clicks/effects, and custom user voice packs continue working.
- **Harmony patches**: all 8 patch classes in `RadioPatches.cs` must stay listed 1-to-1 in `RadioModule.PatchTypes`.
