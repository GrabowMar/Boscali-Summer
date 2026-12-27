# `src/Features/` — Rules for All 10 Extensions

All 10 directories under `src/Features/` are declarative extensions inheriting `BoscaliExtension`. Keep every extension self-contained, lean, and strictly compliant with `ArchitectureGuardTests` (Invariants 1–17) and `nomodkit` tripwires.

## Universal Conventions

- **No sibling-feature imports or dependencies** (Invariants 2 & 11): all 10 extensions depend only on Core (zero `override string[] Dependencies`) and are standalone toggleable units (`FeatureModule.SubSystems` and `LegacySubsystems` are deleted). Share optional cross-feature synergies through `src/Core/State/` typed ports (`ctx.BindPort<TPort>`), `src/Core/Contracts/`, or `ModuleServices.TryGet<T>`.
- **Flat folder layout & canonical namespaces** (Invariant 11): `<Feature>Module.cs : BoscaliExtension`, plus flat `Domain/` (pure C# when testable — no `NuclearOption`/`Mirage`), `Runtime/`, `Presentation/`, `Patches/`, and optional `Visuals/`. Zero nested subdirectories inside any layer folder. Every file declares `BoscaliSummer.Features.<Seg>` at root or `BoscaliSummer.Features.<Seg>.<Layer>` inside a layer folder (`Aircraft` -> `Airframes`, all others `<Feature>`) with zero duplicate or self-referencing plain `using` directives; sync external hooks/tests/wire snapshot via `nomodkit/mods/boscalisummer/tools/Sync-CanonicalNamespaces.py`.
- **`ExtensionUnit` slices & lifecycle**: large extensions (`Aircraft`, `Theater`) keep `<Feature>Module.cs <= 140 LOC` by composing concrete `ExtensionUnit` slices directly inside `Runtime/` (`CreateUnits()`, instantiated in the owning module; Invariants 3 & 17). Set declarative `Id`, `DisplayName`, `Summary`, `Description`, `AffectsBattlefield` metadata on the module class. Configure settings idempotently in `ConfigureSettings(SettingsRegistry)`, gate via `IsEnabled(SettingsRegistry)`, and pair registrations in `Install(ModuleContext ctx)` using `ctx.BindPort`, `ctx.BindState`, `ctx.BindPeerAuth`, `ctx.BindPeerDisconnect`, `ctx.AddRunner`, `ctx.EveryFrame`, `ctx.Every`.
- **`CoreLoop` vs `MonoBehaviour`**: run plain C# `ITickRunner` (`void Tick(float dt)`), `ILateTickRunner`, and `IFixedTickRunner` on `CoreLoop`. Before dropping `: MonoBehaviour`, run `bs.py owner <Type>` to check for `SimHooks` `RuntimeComponent<T>()` / `FindObjectsOfTypeAll<T>()` locks.
- **Harmony patches**: list every non-abstract `[HarmonyPatch]` class 1-to-1 in `<Feature>Module.PatchTypes` or its owning `ExtensionUnit.PatchTypes`. Wrap bodies in `try/catch` with `PatchGuard.Report`.
- **Network & config tripwires**: keep literal `ctx.AddNetMessage<ConcreteMsg>(...)` (with `NetChannels.HostCommandHandler` / `ServerBroadcastHandler` or `AircraftSystemNet`), literal `settings.Section("...").Entry(...)`, and `SettingsSection` as parameter 1 in `*Settings` constructors.
- **Unity 6.3 fast paths**: explicit `== null`/`!= null` on `UnityEngine.Object`, `ShaderIds.*` (zero string shaders), `Physics.*NonAlloc` (zero `RaycastAll`/`OverlapSphere`), `AssetStore.WithPrefix` (zero `AssetStore.Names`), zero `LayoutGroup`/`ContentSizeFitter` or hot-loop `System.Linq` in `Presentation/`.

## Shortcuts

- `python3 .agents/skills/boscali-summer/scripts/bs.py modules [feature]` · `bs.py map <feature>` · `bs.py refs <sym>` · `bs.py owner <sym>` · `bs.py patches <feature>` · `bs.py net <feature>`
- `python3 .agents/skills/boscali-summer/scripts/bs.py scaffold <extension|unit|port|patch|runner|net-msg|map-layer|mfd-page|domain-test> <Name> --feature <Feature>`
- `python3 .agents/skills/boscali-summer/scripts/bs.py check --fast` · `bs.py check --self-test`
