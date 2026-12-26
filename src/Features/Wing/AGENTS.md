# `src/Features/Wing/` — Wing Command, Squad Hunts, Progression & Unit Control

- **Module**: [WingModule.cs](WingModule.cs) (`namespace BoscaliSummer.Features.Wing`, `id = "wing"`, 87 files)
- **Subsystems**: `wing`, `squad`, `progression`, `unit-control`
- **Key files**: [WingManager.cs](Runtime/WingManager.cs), [SqdMfdPanel.cs](Presentation/SqdMfdPanel.cs) (`.StudioAndSkills.cs`), [WmcPanel.cs](Presentation/Wmc/WmcPanel.cs), [UnitControlService.cs](Runtime/UnitControl/UnitControlService.cs), [UnitControlMapOverlay.cs](Presentation/UnitControl/UnitControlMapOverlay.cs), [BallisticSolver.cs](Domain/UnitControl/BallisticSolver.cs), [SquadNet.cs](Runtime/SquadNet.cs), [ProgressionNet.cs](Runtime/ProgressionNet.cs).

## Architecture & Guardrails

- **Authorizations contract**: [Authorizations.cs](../../Core/State/Authorizations.cs) defines the 18 saved OPS pick bits earned in `Wing` and honoured in `Support` — **never renumber** existing bits.
- **Shared Core math**: [BallisticSolver.cs](Domain/UnitControl/BallisticSolver.cs) delegates to `Core/Math/BallisticComputer.TrySolveStaticPoint`; extend Core math rather than duplicating ballistic solvers.
- **Keep `MonoBehaviour` for `SimHooks`**: [SquadNet.cs](Runtime/SquadNet.cs) and [ProgressionNet.cs](Runtime/ProgressionNet.cs) must remain `: MonoBehaviour` (`RuntimeComponent<T>()`).
- **Merged Harmony patches**: `SquadPilotDeathPatch` owns the merged `Pilot.ApplyDamage` hook — do not add duplicate patches targeting it.
- **Networking**: 14 net messages across Wing, Squad, Progression, and Unit Control; keep literal `ctx.AddNetMessage<T>` registrations and run `bs.py net wing` before changing wire layouts.

## Shortcuts

- `python3 .agents/skills/boscali-summer/scripts/bs.py map wing` · `bs.py net wing` · `bs.py patches wing` · `bs.py state WingRosterState`
