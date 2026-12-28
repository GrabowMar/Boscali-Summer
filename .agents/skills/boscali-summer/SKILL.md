---
name: boscali-summer
description: Use when navigating, editing, reviewing, testing, or scaffolding code under Boscali-Summer (src/**, tests/**, assets/*.bsa), adding a Harmony patch, CoreLoop runner, setting, net message, StateHub, or domain test, or whenever docs mention stale pre-overhaul names (IModule, UiScheduler, AvTheme.Truncate, GameAccess.MfdAvailable, RoadPathfinderAStarPatch, MapInkOverlay, AssetStore.Names).
---

# Boscali Summer — Architecture, Shortcuts & Recipes

One BepInEx 5 plugin (`BoscaliSummer.dll`, *Nuclear Option* 0.35, Unity 6.3 `6000.3.28f1`, `netstandard2.1`, C# 12, HarmonyX, Mirage) built on Ponytail principles: thin declarative extensions (`BoscaliExtension`), a lean Core kernel, and standalone-verified `AvionicsLib`.

## First 30 Seconds (`bs.py` Shortcut CLI)

Run from the repo root via `python3 .agents/skills/boscali-summer/scripts/bs.py` (`--json` before or after subcommand for JSON output; `<0.3 s` for static queries):

| Question | Command |
|---|---|
| What exists in Core or an extension? | `bs.py map [all\|core\|avionics\|<feature>] [--budget N]` |
| Where is a type, method, `GameRefs`, or `ShaderIds` symbol? | `bs.py find <query> [--in area] [--limit N]` |
| Where is a symbol referenced across `src/`, `tests/`, and `nomodkit`? | `bs.py refs <symbol> [--in area] [--no-nomodkit] [--limit N]` |
| Extension metadata, flat layers, `ExtensionUnit`s, `BindPort`s, patch/net/UI counts, and synergies? | `bs.py modules [module]` |
| Who owns this symbol/file, is it tested, is it `SimHooks`-locked? | `bs.py owner <symbol-or-path>` |
| Which Harmony patches hit a target or module/`ExtensionUnit`? | `bs.py patches [feature\|TargetType]` |
| Which net messages exist, what are their Mirage IDs, do they evict disconnects? | `bs.py net [feature\|MsgName]` |
| Which `Core/State` hubs (partials grouped), `*Ports.cs`, `StateSlot<T>`, and `BindPort` sites exist? | `bs.py state [HubName]` |
| Which zero-boxing `GameRefs*.cs` accessor exists? | `bs.py gamerefs [query]` |
| Which `ShaderIds` constant matches `_PropName`? | `bs.py shaders [name\|_Prop]` |
| Which 131 files live in `AvionicsLib` & what are its host seams? | `bs.py avionics [query]` |
| Is a `src/` file linked in `BoscaliSummer.Tests.csproj` (90 suites)? | `bs.py tests [query\|src/path.cs]` |
| Does an asset exist in `assets/*.bsa` (and is it `BSC3`)? | `bs.py bsa [prefix-or-query]` |
| What are the section/type/method line spans of a large `.cs` file? | `bs.py outline <file\|symbol> [--no-methods]` |
| Which `.cfg` keys (`[Section] Key`) exist & are snapshot-locked? | `bs.py config [query]` |
| What modules, compile tiers, suites, & `SimHooks` do my edits touch? | `bs.py impact [paths...] [--staged]` |
| Emit a clean Ponytail C# template | `bs.py scaffold <extension\|unit\|port\|patch\|runner\|net-msg\|aircraft-net\|map-layer\|mfd-page\|state-hub\|domain-test> <Name> [--feature F]` |
| Pre-flight guards / filtered tests / full offline gate / cross-repo self-test | `bs.py check --fast` · `--filter <Suite> --quiet` · `--full` · `--self-test` |
| Static architecture scorecard & budget check (exit 1 on breach) | `bs.py health [--json]` |
| Core sub-namespace graph (+ 2-cycles) or intra-feature layer leaks | `bs.py deps [core\|all\|<feature>]` |
| End-to-end trace of any `Core/State` hub, `I*Port`, or `*Slot` | `bs.py trace <PortOrHub> [--limit N]` |
| Fast pre-PR static diff reviewer against `--base` (exit 1 on findings) | `bs.py review [--base main]` |

## Companion Skills & Hierarchical Guides

- Entrypoint, glossary & full index: [llms.txt](../../../llms.txt) · [AGENTS.md](../../../AGENTS.md) · [GLOSSARY.md](../../../GLOSSARY.md)
- Extensions, flat layers, `ExtensionUnit`s, typed `StateSlot<TPort>` synergies & `nomodkit` sync: [boscali-extensions-and-synergies](../boscali-extensions-and-synergies/SKILL.md)
- AvionicsLib, Kit v2 FUI, `TacticalMapLayerBase`, `AvAudioSynth`/`AudioKit`: [avionics-ui](../avionics-ui/SKILL.md)
- Aircraft, vehicles, `AirframeKit` v2, `AircraftSystemNet`, cockpit kits: [boscali-airframes](../boscali-airframes/SKILL.md)
- Multiplayer authority, `NetChannels`, `ScheduleJoinReplay`, `nomodkit` tripwires: [boscali-multiplayer-and-simhooks](../boscali-multiplayer-and-simhooks/SKILL.md)
- Area-local rules auto-loaded by directory: [src/Core/AGENTS.md](../../../src/Core/AGENTS.md), [src/Features/AGENTS.md](../../../src/Features/AGENTS.md), and `src/Features/<Name>/AGENTS.md`.

## Ponytail Architecture Flow

```text
src/Plugin.cs           Awake: EngineHeapFix/EngineJobFix -> AssetStore.Mount -> AvionicsBootstrap.Configure -> BoscaliMod.Start
src/FeatureRegistry.cs  Composes the 10 BoscaliExtension modules (0 closures)
src/GlobalUsings.cs     Global usings for Core.{Contracts,Diagnostics,Game,Lifecycle,Modules,Net,Services,Settings,State}
src/Core/               Framework kernel + cross-extension contracts + shared fast paths (NEVER imports Features.*)
  BoscaliMod.cs         377 LOC orchestrator (BoscaliMod.Live removed, Dispose calls RecordDisabled); ModulePatcher.cs (123 LOC)
  Modules/              BoscaliExtension (validates DependsOnUnits), ExtensionUnit, FeatureModule, ModulePatcher, CoreShellHost (CoreShellConfig), ModuleContext (LIFO + BindPort/BindPortLease), ModuleGraph
  Lifecycle/            CoreLoop (ProfileTicks, SnapshotJobs, JobFault on first fault), ITickRunner, SceneLifecycle
  Diagnostics/          Diagnostics.cs (standalone, IssueCounts.Snapshot), DiagnosticTimeline.cs (128-entry ring buffer), ExtensionDiagnostics.cs (MarkExtensionUnits preserves Disabled)
  Contracts/            ExtensionRegistry<T> backing MiscTabRegistry, RadialPageRegistry, HangarPageRegistry
  State/                StateHub (SnapshotChannels/SnapshotPorts), StateSlot<T> (47/47 bound, onBound), CoreStateRegistry (26), 12 1:1 *Ports.cs, WarState*.cs (4 partials), HudBus
  Net/                  NetHub (+ ScheduleJoinReplay, PeerDisconnected), NetChannels, AircraftSystemNet, SenderThrottle
  Game/                 GameRefs*.cs (6 partials, ValidateStartup locked in GameRefs.cs, GroundPathingRefs isolated), AirframeKit, ContentPack, RoadPathfinderPatch
  Assets/ & Effects/    BsaIndex, AssetStore (BSC3), AudioKit, MaterialPool, ShaderIds (82), FxBus, CoreEffectsModules (+ ImmersionCoreModule)
  Avionics/             AvionicsBootstrap (binds host delegates into AvionicsLib once at startup)
  Math/, Ui/, Ai/, Util/ 131 zero-game-dep AvionicsLib files; MfdStrings*.cs (4 partials <= 604/900 LOC)
src/Features/<Name>/    10 flat dirs (all *Module.cs <= 119 LOC; 36 ExtensionUnits across 8 + Radio 59L + Support 119L; 0 Domain->Higher leaks)
```

## Stale-Name Translation (Do Not Reintroduce)

| Old / Legacy Name | Current Canonical Equivalent |
|---|---|
| `FeatureModule` (for new/edited modules) | `BoscaliExtension` (plus `ExtensionUnit` vertical slices for large extensions) |
| `FeatureModule.SubSystems` / `LegacySubsystems` | Deleted (standalone modules; `MissionProfile.LegacyParentById` handles saved sub-IDs) |
| Wide positional `Bind*` delegate bags (`> 4` delegate params) | Typed port interfaces (`*Ports.cs`) + `StateSlot<TPort>` + `ctx.BindPort`/`ctx.BindPortLease` (exceptions: `WarState*` legacy shims, `HudBus`) |
| `World/Domain/MinHeap.cs` | Deleted shallow wrapper — use `BoscaliSummer.Core.Ai.Flight.Ground.MinHeap<T>` |
| Legacy nested feature sub-namespaces (38 removed) | Canonical `BoscaliSummer.Features.<Seg>[.<Layer>]` (`Aircraft` -> `Airframes`); sync via `Sync-CanonicalNamespaces.py` |
| `UiScheduler` / per-service `MonoBehaviour.Update` | `CoreLoop` (`ctx.AddRunner`, `ctx.EveryFrame`, `ctx.Every`) |
| 9 rollback lists / ad-hoc `ctx.OnTeardown` | Paired `ctx.BindPort`, `ctx.BindPortLease`, `ctx.BindState(bind, unbind)`, `ctx.BindPeerAuth`, `ctx.BindPeerDisconnect` |
| `MiscTab`/`RadialPage`/`HangarPage` hand-rolled lists | `ExtensionRegistry<T>` |
| `AvTheme.Truncate` | `TextClean.Clip` (`NetText.Clip` forwards to it) |
| `GameAccess.MfdAvailable` / `MapBuilding*Available` / `AiPilotCombatAvailable` / `NativeCamera.Available` | Removed (always true on 0.35) |
| `RoadPathfinderAStarPatch` / `RoadPathfindPatch` | Core `RoadPathfinderPatch` + `RoadGraphPathfinder` + `MinHeap<T>` |
| `MapInkOverlay` / hand-rolled map layers | `TacticalMapLayerBase` v2 (`VectorHost`, `DrawWorldRing`, `AddCallout`) |
| `AssetStore.Names` linear scan | `AssetStore.WithPrefix(prefix)` (ordinal binary search) |
| `Physics.RaycastAll` / `OverlapSphere` / `OverlapBox` / `SphereCastAll` | `Physics.*NonAlloc` with preallocated scratch buffers |
| `.SetFloat("_...")` / `.HasProperty("_...")` | `ShaderIds.*` (82 shared IDs) or cached `static readonly int` |
| Boxing `FieldInfo.GetValue`/`SetValue`/`MethodInfo.Invoke` | `GameRefs.*Ref` (`Reflect.FieldRef<T,F>`) / `*Fn` (`OpenDelegate`/`OpenAction`) |

## `ModuleContext` Surface (Auto-Rolled-Back in LIFO Order)

| Call | Purpose |
|---|---|
| `Settings(section?)` | Bind config entries (undo auto-registered for client/host/switch tables) |
| `BindPort<TPort>(slot, provider)` | Bind typed `StateSlot<TPort>` with `ModuleId` provenance, collision warning, timeline event, and reference-checked LIFO unbind |
| `BindPortLease<TPort>(slot, initial?)` | Allocate a `PortLease<TPort>` for toggleable/rebound typed slots (idempotent `Set`, `Clear`, auto-clears on rollback) |
| `BindState(bind, unbind)` / `BindState(unbind)` | Pair static/event/bus binding with rollback cleanup |
| `BindPeerAuth(handler, waitForSceneReady = true)` | Subscribe `Net.ClientAuthenticated` (or `PeerAuthenticated`) with auto-unhook |
| `BindPeerDisconnect(handler)` | Subscribe `Net.PeerDisconnected` with auto-unhook (use to evict `SenderThrottle`) |
| `AddRunner<T>(runner, ticks, role, subsystem, resetOrder)` | Register plain C# `ITickRunner`/`ILateTickRunner`/`IFixedTickRunner`/`ISceneService` on `CoreLoop` |
| `EveryFrame(tick, phase, role, subsystem)` / `Every(intervalS, tick, role, subsystem)` | Zero-alloc scheduled delegate on `CoreLoop` |
| `AddSceneService<T>(resetOrder)` / `AddComponent<T>()` | Attach a `MonoBehaviour` only when Unity/SimHooks requires a `Component` |
| `AddNetMessage<T>(write, read, onServer, onClient)` | Literal Mirage registration (keeps `nomodkit` `NetworkWireTripwireTests` green) |
| `AddHostCommand<T>` / `AddServerBroadcast<T>` | Declarative Core net helpers (use `NetChannels.*Handler` with literal `AddNetMessage<T>` for wire-tripwired messages) |
| `AddMfdPage` / `AddMiscTab` / `AddRadialPage` / `AddHangarPage` / `AddClientEffect` / `AddKey` / `AddService<T>` | Declarative UI, FX, keybind, and service registrations |

## Core Recipes

- **ExtensionUnit slice**: `bs.py scaffold unit MySlice --feature <Feature>`, instantiate `new MySliceUnit()` inside `<Feature>Module.CreateUnits()`.
- **Typed State Port**: `bs.py scaffold port MyCap`, declare `StateSlot<IMyCapPort>` on the owning `Core/State/*State.cs` hub, bind via `ctx.BindPort(...)`.
- **Harmony patch**: `bs.py scaffold patch MyPatch --feature <Feature>`. Target via `GameRefs`, add `Prepare() => TargetMethod() != null`, wrap body in `try { ... } catch (Exception ex) { PatchGuard.Report("MyPatch", ex); }`, register `typeof(MyPatch)` in `<Feature>Module.PatchTypes` or its owning `ExtensionUnit.PatchTypes`. Order sibling patches with `[HarmonyAfter("com.marci.boscalisummer.module.<id>")]`.
- **CoreLoop runner**: `bs.py scaffold runner MyRunner --feature <Feature>`. Exact signatures: `void Tick(float deltaTime)`, `void LateTick(float dt)`, `void FixedTick(float dt)`.
- **Setting**: `settings.Section("Section").Entry("Key", default, desc)` inside `ConfigureSettings(SettingsRegistry)`. Never rename or delete existing `.cfg` keys (`ConfigKeyTripwireTests`), and keep `SettingsSection` as param 1 in `*Settings` constructors.
- **Offline domain test**: Keep `Domain/` free of Unity/game/Mirage types and higher-layer refs. Reuse `tests/BoscaliSummer.Tests/CoreTestHarness.cs`, run `bs.py tests src/Features/<Feature>/Domain/<File>.cs` for the exact `<Compile>` XML line, add `Suites/<Name>Tests.cs` (`bs.py scaffold domain-test <Name> --feature <Feature>`), and register it in `tests/BoscaliSummer.Tests/Program.cs` (90 suites).

## 19 Guarded Invariants (`ArchitectureGuardTests.cs`)

1. Zero `BoscaliSummer.Features` inside `src/Core/**`.
2. Exactly 10 feature directories, one `BoscaliSummer.Features.<Seg>` namespace each, zero sibling-feature imports.
3. 100% 1-to-1 `[HarmonyPatch]` registration across owning module and `ExtensionUnit` `PatchTypes`; `>= 30` (currently `36`) concrete `ExtensionUnit`s instantiated in owning modules (0 orphans); never parameterless `Harmony.PatchAll()`.
4. Zero `Find*` / `Resources.FindObjectsOfTypeAll` / `GameObject.Find` in explicit OR implicit-private `Update`/`LateUpdate`/`FixedUpdate`.
5. Zero empty `catch {}` blocks (use `PatchGuard.Report` or `ModLog.WarnOnce`).
6. Every standalone `// shortcut:` comment carries an upgrade trigger (`; <trigger>` or `if|when|until|before|once|upgrade`).
7. UI Perf A: zero `Canvas.ForceUpdateCanvases` / `LayoutRebuilder.ForceRebuildLayoutImmediate` in UI hot loops.
8. UI Perf B: zero `Find*` or `System.Linq` allocs in UI `Update`/`LateUpdate`/`FixedUpdate`.
9. UI Perf C: zero `Horizontal/Vertical/GridLayoutGroup` or `ContentSizeFitter` in UI.
10. `AvionicsLib`: `>= 125` (currently 131) real `src/` files with zero `Features`/`NuclearOption`/`Mirage`/`BepInEx`/`HarmonyLib` refs.
11. All 10 feature `*Module.cs` + Core modules inherit `BoscaliExtension`; flat 5-folder layout with zero nested subdirectories; canonical `BoscaliSummer.Features.<Seg>[.<Layer>]` namespaces (`Aircraft` -> `Airframes`); zero `Dependencies` overrides or `SubSystems`/`LegacySubsystems`; all 26 `Core/State/*.cs` lifecycle hubs register in `CoreStateRegistry.cs`.
12. Full Roslyn C# 12 AST parse + balanced delimiters + `netstandard2.1` API compatibility across all `src/**/*.cs`.
13. Zero string-literal shader property calls (`"_..."`) anywhere in `src/**/*.cs`.
14. Zero allocating multi-hit `Physics.*` calls (`RaycastAll`/`OverlapSphere`/`OverlapBox`/`SphereCastAll`) and zero external `AssetStore.Names` scans.
15. Mirage 16-bit wire-ID uniqueness & single struct declaration per registered message, zero stale pre-overhaul symbols, Core `Math.*` shadow safety, and zero Unity null-conditionals.
16. Repo-level cleanliness (`nomodkit` `ModuleBoundaryTests`: no `tools/`, `reports/`, `docs/`, `.nomodkit/`, `.claude/`, `output/`, `scratch/`, `tmp/` at repo root; no scripts under `src/`), `PluginVersion` parity, complete `AGENTS.md`/`SKILL.md` frontmatters, and live relative markdown doc links.
17. Core/Extensions depth, seams & domain: all 10 feature `*Module.cs <= 140 LOC`; `src/Core/BoscaliMod.cs <= 400 LOC`; `src/Core/Game/GameRefs.cs <= 900 LOC` (with `ValidateStartup()`) and every `GameRefs.*.cs <= 700 LOC`; every `src/Core/Ui/MfdStrings*.cs <= 900 LOC`; concrete `ExtensionUnit` classes reside directly in `src/Features/<Mod>/Runtime/` or `src/Core/Modules/`; zero wide positional `Bind*` (`> 4` delegate params) in `src/Core/State/*.cs` except `WarState*.cs` legacy shims and `HudBus.cs`; `GLOSSARY.md` exists and is linked from both `AGENTS.md` and `llms.txt`.
18. Deep-module layering & zero debug tags: zero `src/Features/*/Domain/*.cs` refs to `BoscaliSummer.Features.<Seg>.(Runtime|Presentation|Patches|Visuals)` (`System.Runtime.*` allowed); zero leftover `[DEBUG-` markers in `src/**/*.cs`; negative self-tests prove all scanners catch violations.
19. Doc-to-code integrity: `GLOSSARY.md` has zero `src/` paths or `.cs` filenames and uses bold `**...**` cross-references; every literal backticked `src/...` path across `AGENTS.md`, `llms.txt`, `src/**/AGENTS.md`, and `.agents/skills/*/SKILL.md` exists on disk.

## `nomod` CLI Integration (When Installed in Sibling Workspace)

| Goal | Command |
|---|---|
| Offline suite (`BoscaliSummer.Tests`) | `nomod test ./tests` (raw: `dotnet run --project tests/BoscaliSummer.Tests/BoscaliSummer.Tests.csproj -c Release --no-restore`) |
| Standalone `AvionicsLib` gate | `dotnet build tests/AvionicsLib/AvionicsLib.csproj -c Release -nologo --no-restore -warnaserror` |
| Dev build (packs `.bsa` + compiles mod) | `nomod build` (release: `nomod build --public`, defines `PUBLIC_RELEASE`) |
| Check Harmony targets against game DLLs | `nomod verify` |
| Search decompiled game symbols / recipes | `nomod code context "<task or symbol>"` |
| Validate & run sandbox sim | `nomod sim check <scenario>` then `nomod sim run <scenario> --inst <sandbox>` |
| Pack assets (`BSC3` + `.bsa`) | `nomod asset pack` (sources live in `nomodkit/mods/boscalisummer/assets/assets.toml`) |

Never pass `--inst main` or `--confirm` (reserved for the user).

## Red Flags (Offline Tests Won't Always Catch These!)

| Trap | Rule |
|---|---|
| `obj?.Field` / `obj ?? fallback` / `obj is null` on `UnityEngine.Object` | Always write `obj == null` / `obj != null` (`UNT0007`/`UNT0008`/`UNT0029`) |
| Unqualified `Math.Abs` / `Math.Max` inside `namespace BoscaliSummer.Core.*` | Write `System.Math.*` (`Core.Math` shadows `Math`) |
| `.NET 8` APIs (`CollectionsMarshal`, `FrozenDictionary`, `Random.Shared`) or `init;`/`record` | Target is `netstandard2.1` + C# 12 (`IsExternalInit` absent) |
| Editing `Runtime/`, `Presentation/`, or `Patches/` without semantic double-check | Offline tests only compile curated `Domain/` + Core files; run `bs.py check --fast` and verify exact member names with `bs.py find`/`gamerefs`/`shaders` |
