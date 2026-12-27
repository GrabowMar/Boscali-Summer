# `src/Features/Wing/` — Wing (AI Wingmen, Squad Hunts, Progression & Unit Control)

- **Module**: [WingModule.cs](WingModule.cs) (`namespace BoscaliSummer.Features.Wing`, `id = "wing"`, `AffectsBattlefield = true`, 19 LOC manifest, 93 files)
- **Dependencies**: Core only (zero sibling dependencies; legacy sub-IDs `squad`, `progression`, `unit-control` remain gated via `MissionProfile.AllowsModule(...)`)
- **Optional synergies**: `Support` base perks ([BaseBenefitState.cs](../../Core/State/BaseBenefitState.cs)) and OPS authorizations ([Authorizations.cs](../../Core/State/Authorizations.cs), [ProgressionState.cs](../../Core/State/ProgressionState.cs)); binds `WingRosterState.SquadSlot` via `ctx.BindPort`, and `RosterViewSlot`/`OrdersSlot`/`MapMenuSlot`/`ExtendedOrdersSlot` via `ctx.BindPortLease` (`PortLease<T>`, `IWingExtendedOrdersPort` adapter in [WingCommandsAndBridges.cs](Presentation/WingCommandsAndBridges.cs)). `WingCommandUnit` declares `DependsOnUnits => ["wing-squad-progression"]`.
- **Layout**: flat layer folders (0 `Domain -> Higher` leaks; `MemberDuty`/`SnapshotFlags`/`SnapshotMember` live in [WmcDomain.cs](Domain/WmcDomain.cs)) — `Domain/` (23), `Runtime/` (38), `Presentation/` (25), `Patches/` (3), `Visuals/` (1).
- **`ExtensionUnit` slices (60 patches total)**: [WingSquadAndProgressionUnit.cs](Runtime/WingSquadAndProgressionUnit.cs) (3 patches), [UnitControlUnit.cs](Runtime/UnitControlUnit.cs) (37 patches), and [WingCommandUnit.cs](Runtime/WingCommandUnit.cs) (20 patches).
- **Key files**: [WingManager.cs](Runtime/WingManager.cs), [SqdMfdPanel.cs](Presentation/SqdMfdPanel.cs) (`.StudioAndSkills.cs`), [WmcPanel.cs](Presentation/WmcPanel.cs), [UnitControlService.cs](Runtime/UnitControlService.cs), [UnitControlMapOverlay.cs](Presentation/UnitControlMapOverlay.cs), [UnitControlCameraState.cs](Presentation/UnitControlCameraState.cs) (outside, cockpit, sight, bridge, binoculars), [BallisticSolver.cs](Domain/BallisticSolver.cs), [SquadNet.cs](Runtime/SquadNet.cs), [ProgressionNet.cs](Runtime/ProgressionNet.cs), [UnitControlNet.cs](Runtime/UnitControlNet.cs).

## Architecture & Guardrails

- **Authorizations contract**: [Authorizations.cs](../../Core/State/Authorizations.cs) defines the 18 saved OPS pick bits earned in `Wing` and honoured in `Support` — **never renumber** existing bits.
- **Shared Core math**: [BallisticSolver.cs](Domain/BallisticSolver.cs) delegates to `Core/Math/BallisticComputer.TrySolveStaticPoint`; extend Core math rather than duplicating ballistic solvers.
- **Cockpits of controlled units**: `Wing` owns the view ([UnitCockpitView.cs](Presentation/UnitCockpitView.cs)), the lettering of the displays and the moving controls ([UnitCockpitInstruments.cs](Presentation/UnitCockpitInstruments.cs)); the model comes through `UnitCockpitState` from whichever feature binds it, so every unit still works without one. An interior exists only in the one unit the player controls and is drawn only while the eyes are in its seat and only for the player's own camera: never in another vehicle, from outside, in the sight or in a feed. Views cut in and out of the seat for that reason; keep it so. The lettering of its displays is a canvas, which no camera can be denied; it lives only while the interior does and stands behind the hull, but an operator's consoles stand over the roof: a new camera that can see the unit while a player sits in it must not draw world-space canvases.
- **Keep `MonoBehaviour` for `SimHooks`**: [SquadNet.cs](Runtime/SquadNet.cs) and [ProgressionNet.cs](Runtime/ProgressionNet.cs) must remain `: MonoBehaviour` (`RuntimeComponent<T>()`).
- **Merged Harmony patches**: `SquadPilotDeathPatch` owns the merged `Pilot.ApplyDamage` hook — do not add duplicate patches targeting it.
- **Networking**: 14 net messages across Wing, Squad, Progression, and Unit Control; keep literal `ctx.AddNetMessage<T>` registrations and run `bs.py net wing` before changing wire layouts.

## Shortcuts

- `python3 .agents/skills/boscali-summer/scripts/bs.py map wing` · `bs.py deps wing` · `bs.py net wing` · `bs.py trace WingRosterState`
