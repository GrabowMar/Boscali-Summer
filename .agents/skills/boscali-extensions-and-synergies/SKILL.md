---
name: boscali-extensions-and-synergies
description: Use when creating, refactoring, decoupling, splitting, or auditing BoscaliExtension modules, adding cross-extension optional synergies through Core/State or ExtensionRegistry, or syncing Boscali-Summer changes with nomodkit hooks and wire snapshots.
---

# Boscali Summer — Extensions, Synergies & Splitting

All 10 feature directories under `src/Features/` are standalone extensions of Core. Start every module task with `python3 .agents/skills/boscali-summer/scripts/bs.py modules [name]`.

## 1. Canonical Extension & Unit Contract (Invariants 11 & 17, `bs.py check --fast`)

```text
src/Features/<Mod>/
  AGENTS.md               # Descriptor, independence/synergies, flat links, invariants
  <Mod>Module.cs          # : BoscaliExtension (0 Dependencies, 0 SubSystems; <= 140 LOC when using units)
  <Mod>Settings.cs        # Optional module settings (literal .Section("...").Entry(...), SettingsSection param 1)
  Domain/                 # Pure C# logic              -> BoscaliSummer.Features.<Seg>.Domain
  Runtime/                # Services, net, *Unit.cs    -> BoscaliSummer.Features.<Seg>.Runtime
  Presentation/           # UI panels, HUD, map layers -> BoscaliSummer.Features.<Seg>.Presentation
  Patches/                # Harmony patches 1-to-1     -> BoscaliSummer.Features.<Seg>.Patches
  Visuals/                # Optional 3D/shaders/FX     -> BoscaliSummer.Features.<Seg>.Visuals
```

- **Segment rule**: `<Seg>` equals `<Mod>`, except `Aircraft` → `Airframes` (avoids shadowing game type `Aircraft`).
- **Zero nested subfolders** inside any layer folder; zero duplicate or self-referencing plain `using <Ns>;` lines.
- **Zero inter-extension dependencies**: never override `Dependencies`; `FeatureModule.SubSystems` and `LegacySubsystems` are deleted.
- **Vertical slices (`ExtensionUnit`)**: large extensions (`Aircraft`: 32 LOC, 7 units; `Theater`: 22 LOC, 6 units) override `CreateUnits()` and compose concrete `: ExtensionUnit` subclasses directly inside `src/Features/<Mod>/Runtime/`. `BoscaliExtension.InstallUnits(ctx)` evaluates `IsActive` once per unit, excludes disabled units' `PatchTypes`, rejects null/duplicate intra-extension patches, records timing in `ExtensionDiagnostics`, and rolls back installed units + `BindPort`s atomically in LIFO order on failure. Every concrete unit must be instantiated in its owning module (Invariant 3).
- **Non-kernel shell**: `CoreShellHost` owns `MfdPageHost`, optional `ThreatPictureService`, client-only tab-0 `HelpMiscTab`, settings/misc panels, autosave, and `MissionPrompt`—never model it as a synthetic `BoscaliExtension`.
- **Compatibility**: [`MissionProfile`](../../../src/Core/Game/MissionProfile.cs) keeps `LegacyParentById` so saved legacy sub-IDs, scenarios, and `WarBox` (`RequiredDisabled = ["combat"]`) continue cascading cleanly.

## 2. Zero-Dependency Optional Synergies & Typed State Ports

Never import a sibling `BoscaliSummer.Features.*` namespace (Invariant 2). Communicate exclusively through Core and degrade gracefully when the peer module is disabled:

| Pattern | When to Use | Example |
|---|---|---|
| `StateSlot<TPort>` + `ctx.BindPort<TPort>` (`*Ports.cs`) | Single-provider capability contracts (replaces wide positional `Bind(...)` bags) | `Support` implements `IWarOpsPort` and binds `WarState.OpsSlot`; `Theater` binds `WarState.CommandSlot`/`OpsHostSlot` + `TheaterState.ZoneUrbanSlot` (independent of `UrbanSlot`). |
| `Core/State/*State.cs` (`StateHub` + `CoreStateRegistry`) | Cross-extension data/events | `Support` reads `ProgressionState` (returns `OpsAuthority.Cleared` if `Wing` is absent) and publishes `BaseBenefitState` for `Wing`. |
| `ExtensionRegistry<T>` (`src/Core/Contracts/`) | UI/menu slot contributions | `MiscTabRegistry`, `RadialPageRegistry`, `HangarPageRegistry`. |
| `ModuleServices.TryGet<T>` | Optional runtime service handle | Consumer checks return value and falls back cleanly. |

- Every `Core/State/*.cs` hub defining `ResetForScene` or `ClearBindings` must define both and register via `StateHub.Register` in [`CoreStateRegistry.cs`](../../../src/Core/State/CoreStateRegistry.cs).
- `StateSlot<T>` auto-registers live port metadata (`StateHub.SnapshotPorts()`), and `ctx.BindPort(slot, provider)` records `ModuleId` provenance, warns once on overwrite, and binds a reference-checked LIFO unbind closure so rolling back provider A never clobbers provider B.
- Direct `TeardownReset()` unbinds must guard with `ReferenceEquals(Slot.Current, this)`; `ResetForScene()` preserves ports.
- `WarState` is split across 4 partials (`WarState.cs` 305 LOC sole lifecycle file, `Types`, `Orders`, `Ops`) with transitional `Legacy*Overlay` shims for legacy test bindings; `WarState.Unbind()` clears `CommandSlot` + `OpsHostSlot` while preserving `OpsSlot`.

## 3. Agent Workflow: Edit, Audit, Split & Sync

1. **Map the module**: `bs.py modules <Mod>` (layers, `ExtensionUnit`s, `BindPort`s, patch/net/UI counts, shared synergy hubs).
2. **Trace callers across BOTH repos**: `bs.py refs <Symbol>` and `bs.py owner <Symbol>` (checks `SimHooks` locks and `BoscaliSummer.Tests` links).
3. **Scaffold cleanly**: `bs.py scaffold <extension|unit|port|patch|runner|net-msg|aircraft-net|map-layer|mfd-page|state-hub|domain-test> <Name> --feature <Mod>`.
4. **Check impact**: `bs.py impact` (shows compile tier, matching offline suites, and `SimHooks` references).
5. **Verify**:
   - `python3 -B .agents/skills/boscali-summer/scripts/bs.py check --self-test` (runs fast guards, doc/link checks, CLI smoke tests, **and** `nomodkit`'s `Sync-CanonicalNamespaces.py --check` when sibling `nomodkit` is present).
   - `dotnet build tests/AvionicsLib/AvionicsLib.csproj -c Release -nologo --no-restore -warnaserror`
   - `dotnet run --project tests/BoscaliSummer.Tests/BoscaliSummer.Tests.csproj -c Release --no-restore -- --quiet --filter <Suite>`
6. **Sync `nomodkit` hooks & wire snapshot**: run `python3 ../nomodkit/mods/boscalisummer/tools/Sync-CanonicalNamespaces.py --check` (or `--apply` / `--sync-wire` when moving types or changing wire structs/versions).

## 4. Splitting an Extension into Its Own Assembly Later

Because every extension already has zero sibling dependencies, flat layers, canonical namespaces, typed `StateSlot<TPort>` seams, and `Core/State` contracts:
1. Move `src/Features/<Mod>/` into the new project referencing only `Core` / `AvionicsLib` + game DLLs.
2. Replace `FeatureRegistry.Compose` registration with standalone BepInEx plugin bootstrap calling the same `BoscaliExtension` contract.
3. Run `Sync-CanonicalNamespaces.py --sync-wire` if any message struct namespace moves, and ship host + client together.

## 5. Ponytail Discipline & Offline-Invisible Traps

- Smallest complete diff; deletion beats addition (e.g., `World/Domain/MinHeap.cs` removed in favor of Core `MinHeap<T>`); no speculative abstractions or wide positional delegate bags (`> 6` params blocked by Invariant 17).
- Unity objects: explicit `== null` / `!= null` only (never `?.`, `??`, `is null`).
- Inside `BoscaliSummer.Core.*` (outside `Core.Math`): qualify `System.Math.*`.
- Target is `netstandard2.1` + C# 12 (no `init;`, `record`, `CollectionsMarshal`, `FrozenDictionary`, `Random.Shared`).
- Keep literal `ctx.AddNetMessage<ConcreteMsg>(...)`, literal `settings.Section("...").Entry(...)`, and `SettingsSection` as param 1 in `*Settings` constructors for `nomodkit` tripwires.
