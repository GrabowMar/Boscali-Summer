# `src/Features/` — Rules for All 10 Extensions

All 10 directories under `src/Features/` are declarative extensions inheriting `BoscaliExtension`. Keep every extension self-contained, lean, and strictly compliant with `ArchitectureGuardTests` (Invariants 1–19) and `nomodkit` tripwires.

## Universal Conventions

- **No sibling-feature imports or dependencies** (Invariants 2 & 11): all 10 extensions depend only on Core (zero `override string[] Dependencies`) and are standalone toggleable units (`FeatureModule.SubSystems` and `LegacySubsystems` are deleted). Share optional cross-feature synergies through `src/Core/State/` typed ports (`ctx.BindPort<TPort>` / `ctx.BindPortLease<TPort>`), `src/Core/Contracts/`, or `ModuleServices.TryGet<T>`.
- **Flat folder layout, canonical namespaces & inward layering** (Invariants 11 & 18): `<Feature>Module.cs : BoscaliExtension`, plus flat `Domain/` (pure C# when testable — **zero** references to `BoscaliSummer.Features.<Seg>.(Runtime|Presentation|Patches|Visuals)`), `Runtime/`, `Presentation/`, `Patches/`, and optional `Visuals/`. Zero nested subdirectories inside any layer folder. Every file declares `BoscaliSummer.Features.<Seg>` at root or `BoscaliSummer.Features.<Seg>.<Layer>` inside a layer folder (`Aircraft` -> `Airframes`, all others `<Feature>`) with zero duplicate or self-referencing plain `using` directives; sync external hooks/tests/wire snapshot via `nomodkit/mods/boscalisummer/tools/Sync-CanonicalNamespaces.py`.
- **`ExtensionUnit` slices & lifecycle** (Invariants 3 & 17): all 10 `<Feature>Module.cs` files stay `<= 140 LOC`; 8 compose concrete `ExtensionUnit` slices directly inside `Runtime/` (`CreateUnits()`, instantiated in the owning module; inspect with `./bs modules`), with explicit intra-extension ordering via `DependsOnUnits` (fail-fast validated in `BoscaliExtension`). Set declarative `Id`, `DisplayName`, `Summary`, `Description`, `AffectsBattlefield` metadata on the module class. Configure settings idempotently in `ConfigureSettings(SettingsRegistry)`, gate via `IsEnabled(SettingsRegistry)`, and pair registrations in `Install(ModuleContext ctx)` using `ctx.BindPort`, `ctx.BindPortLease`, `ctx.BindState`, `ctx.BindPeerAuth`, `ctx.BindPeerDisconnect`, `ctx.AddRunner`, `ctx.EveryFrame`, `ctx.Every`.
- **`CoreLoop` vs `MonoBehaviour`**: run plain C# `ITickRunner` (`void Tick(float dt)`), `ILateTickRunner`, and `IFixedTickRunner` on `CoreLoop`. Before dropping `: MonoBehaviour`, run `./bs context <Type>` to check for `SimHooks` `RuntimeComponent<T>()` / `FindObjectsOfTypeAll<T>()` locks.
- **Harmony patches**: list every non-abstract `[HarmonyPatch]` class 1-to-1 in `<Feature>Module.PatchTypes` or its owning `ExtensionUnit.PatchTypes`. Wrap bodies in `try/catch` with `PatchGuard.Report`.
- **Network & config tripwires**: keep literal `ctx.AddNetMessage<ConcreteMsg>(...)` (with `NetChannels.HostCommandHandler` / `ServerBroadcastHandler` or `AircraftSystemNet`), literal `settings.Section("...").Entry(...)`, and `SettingsSection` as parameter 1 in `*Settings` constructors.
- **Unity 6.3 fast paths & hygiene**: explicit `== null`/`!= null` on `UnityEngine.Object`, `ShaderIds.*` (zero string shaders), `Physics.*NonAlloc` (zero `RaycastAll`/`OverlapSphere`), `AssetStore.WithPrefix` (zero `AssetStore.Names`), zero `[DEBUG-` markers, zero `LayoutGroup`/`ContentSizeFitter` or hot-loop `System.Linq` in `Presentation/`.

## Shortcuts

- `./bs modules [feature]` · `./bs graph areas` · `./bs trace <PortOrHub>` · `./bs context <sym>` · `./bs patches <feature>` · `./bs net <feature>`
- `./bs scaffold <extension|unit|port|patch|runner|net-msg|map-layer|mfd-page|domain-test> <Name> --feature <Feature>`
- `./bs health` · `./bs review --base main` · `./bs check --self-test`
