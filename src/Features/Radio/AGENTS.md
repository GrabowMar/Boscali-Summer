# `src/Features/Radio/` — Radio Station & Combat Chatter

- **Module**: [RadioModule.cs](RadioModule.cs) (`namespace BoscaliSummer.Features.Radio`, `id = "radio"`, `ClientOnly = true`, 18 files — smallest canonical reference extension)
- **Subsystems**: `radio`, `chatter`
- **Key files**: [RadioManager.cs](Runtime/RadioManager.cs), [RadioLibrary.cs](Runtime/RadioLibrary.cs), [RadioProgram.cs](Runtime/RadioProgram.cs), [ChatterService.cs](Runtime/ChatterService.cs), [ChatterVoices.cs](Runtime/ChatterVoices.cs), [RadioMfdPanel.cs](Presentation/RadioMfdPanel.cs), [RadioSettings.cs](Domain/RadioSettings.cs), [RadioPatches.cs](Patches/RadioPatches.cs).

## Architecture & Guardrails

- **Client-only**: `ClientOnly = true` causes `BoscaliMod` to drop the entire module in batch mode; do not add server-authoritative gameplay state here.
- **Canonical extension template**: copy `RadioModule.cs` patterns (`Subsystem(...)`, `ctx.AddSceneService<T>(priority)`, `ctx.BindState(...)`, `ctx.AddMfdPage(...)`, `ScopeBus.RegisterGauge(...)` paired teardown) when creating or refactoring modules.
- **Audio & `nomodkit` contracts**: keep [RadioLibrary.cs](Runtime/RadioLibrary.cs) at its exact path (`ModuleBoundaryTests` checks `Radio/Runtime/RadioLibrary.cs`), and reuse Core `AudioKit` helpers (`Route`, `UnpackCachedAsset`, `LoadClipFromFileAsync`) instead of ad-hoc clip loaders or raw `AudioSource` routing.
- **Harmony patches**: 8 patches in `RadioPatches.cs` (5 vanilla music hooks + 3 chatter hooks); every patch class must stay listed in `RadioModule.PatchTypes`.

## Shortcuts

- `python3 .agents/skills/boscali-summer/scripts/bs.py map radio` · `bs.py patches radio` · `bs.py owner RadioLibrary`
