---
name: boscali-extensions-and-synergies
description: Use when creating, refactoring, decoupling, splitting, or auditing BoscaliExtension modules, adding cross-extension optional synergies through Core/State or ExtensionRegistry, or syncing Boscali-Summer changes with nomodkit hooks and wire snapshots.
---

# Boscali Summer — Extensions, Synergies & Splitting

All 10 feature directories under `src/Features/` are standalone extensions of Core. Start every module task with `python3 .agents/skills/boscali-summer/scripts/bs.py modules [name]`.

## 1. Canonical Extension Contract (Enforced by Invariant 11 & `bs.py check --fast`)

```text
src/Features/<Mod>/
  AGENTS.md               # Descriptor, independence/synergies, flat links, invariants
  <Mod>Module.cs          # : BoscaliExtension (0 Dependencies, 0 SubSystems, declarative metadata)
  <Mod>Settings.cs        # Optional module settings (keep literal settings.Section("...").Entry(...))
  Domain/                 # Pure C# logic              -> BoscaliSummer.Features.<Seg>.Domain
  Runtime/                # Services, net, state       -> BoscaliSummer.Features.<Seg>.Runtime
  Presentation/           # UI panels, HUD, map layers -> BoscaliSummer.Features.<Seg>.Presentation
  Patches/                # Harmony patches 1-to-1     -> BoscaliSummer.Features.<Seg>.Patches
  Visuals/                # Optional 3D/shaders/FX     -> BoscaliSummer.Features.<Seg>.Visuals
```

- **Segment rule**: `<Seg>` equals `<Mod>`, except `Aircraft` → `Airframes` (avoids shadowing game type `Aircraft`).
- **Zero nested subfolders** inside any layer folder; zero duplicate or self-referencing plain `using <Ns>;` lines.
- **Zero inter-extension dependencies**: never override `Dependencies`; `FeatureModule.SubSystems` and `LegacySubsystems` are deleted.
- **Declarative metadata**: set `Id`, `DisplayName`, `Summary`, `Description`, `AffectsBattlefield`, and optional `ClientOnly` on `<Mod>Module.cs`. [`MissionPrompt`](../../../src/Core/Ui/MissionPrompt.cs) renders modules directly into `BATTLEFIELD MODULES` / `COCKPIT & CLIENT MODULES`.
- **Compatibility**: [`MissionProfile`](../../../src/Core/Game/MissionProfile.cs) keeps `LegacyParentById` so saved legacy sub-IDs, scenarios, and `WarBox` (`RequiredDisabled = ["combat"]`) continue cascading cleanly.

## 2. Zero-Dependency Optional Synergies

Never import a sibling `BoscaliSummer.Features.*` namespace (Invariant 2). Communicate exclusively through Core and degrade gracefully when the peer module is disabled:

| Pattern | When to Use | Example |
|---|---|---|
| `Core/State/*State.cs` (`StateHub` + `CoreStateRegistry`) | Cross-extension data/delegates/events | `Support` reads `ProgressionState` (returns `OpsAuthority.Cleared` if `Wing` is absent) and publishes `BaseBenefitState` for `Wing`. |
| `ExtensionRegistry<T>` (`src/Core/Contracts/`) | UI/menu slot contributions | `MiscTabRegistry`, `RadialPageRegistry`, `HangarPageRegistry`. |
| `ModuleServices.TryGet<T>` | Optional runtime service handle | Consumer checks return value and falls back cleanly. |

Every `Core/State/*.cs` hub defining `ResetForScene` or `ClearBindings` must define both and register via `StateHub.Register` in [`CoreStateRegistry.cs`](../../../src/Core/State/CoreStateRegistry.cs). Pair every binding in `Install(ModuleContext ctx)` with `ctx.BindState(bind, unbind)` so module toggles and `Rollback()` leave zero dangling state.

## 3. Agent Workflow: Edit, Audit, Split & Sync

1. **Map the module**: `bs.py modules <Mod>` (layers, patch/net/UI counts, shared `Core/State` synergy hubs).
2. **Trace callers across BOTH repos**: `bs.py refs <Symbol>` and `bs.py owner <Symbol>` (checks `SimHooks` locks and `BoscaliSummer.Tests` links).
3. **Scaffold cleanly**: `bs.py scaffold <extension|patch|runner|net-msg|aircraft-net|map-layer|mfd-page|state-hub|domain-test> <Name> --feature <Mod>`.
4. **Check impact**: `bs.py impact` (shows compile tier, matching offline suites, and `SimHooks` references).
5. **Verify**:
   - `python3 -B .agents/skills/boscali-summer/scripts/bs.py check --self-test` (runs fast guards, doc/link checks, CLI smoke tests, **and** `nomodkit`'s `Sync-CanonicalNamespaces.py --check` when sibling `nomodkit` is present).
   - `dotnet build tests/AvionicsLib/AvionicsLib.csproj -c Release -nologo --no-restore -warnaserror`
   - `dotnet run --project tests/BoscaliSummer.Tests/BoscaliSummer.Tests.csproj -c Release --no-restore -- --quiet --filter <Suite>`
6. **Sync `nomodkit` hooks & wire snapshot**: run `python3 ../nomodkit/mods/boscalisummer/tools/Sync-CanonicalNamespaces.py --check` (or `--apply` / `--sync-wire` when moving types or changing wire structs/versions).

## 4. Splitting an Extension into Its Own Assembly Later

Because every extension already has zero sibling dependencies, flat layers, canonical namespaces, and `Core/State` contracts:
1. Move `src/Features/<Mod>/` into the new project referencing only `Core` / `AvionicsLib` + game DLLs.
2. Replace `FeatureRegistry.Compose` registration with standalone BepInEx plugin bootstrap calling the same `BoscaliExtension` contract.
3. Run `Sync-CanonicalNamespaces.py --sync-wire` if any message struct namespace moves, and ship host + client together.

## 5. Ponytail Discipline & Offline-Invisible Traps

- Smallest complete diff; deletion beats addition; no speculative abstractions or "for later" wrappers.
- Unity objects: explicit `== null` / `!= null` only (never `?.`, `??`, `is null`).
- Inside `BoscaliSummer.Core.*` (outside `Core.Math`): qualify `System.Math.*`.
- Target is `netstandard2.1` + C# 12 (no `init;`, `record`, `CollectionsMarshal`, `FrozenDictionary`, `Random.Shared`).
- Keep literal `ctx.AddNetMessage<ConcreteMsg>(...)` and literal `settings.Section("...").Entry(...)` for `nomodkit` tripwires.
