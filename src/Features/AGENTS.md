# `src/Features/` — Rules for All 10 Extensions

All 10 directories under `src/Features/` are declarative extensions inheriting `BoscaliExtension`. Keep every extension self-contained, lean, and strictly compliant with `ArchitectureGuardTests` (15 invariants) and `nomodkit` tripwires.

## Universal Conventions

- **No sibling-feature imports** (Invariant 2): share cross-feature data through `src/Core/State/` hubs, `src/Core/Contracts/`, or `ModuleServices.TryGet<T>`.
- **Folder layout**: `<Feature>Module.cs : BoscaliExtension`, `Domain/` (pure C# when testable — no `NuclearOption`/`Mirage`), `Runtime/`, `Presentation/`, `Patches/`, optional `Visuals/`.
- **Lifecycle**: configure settings idempotently in `ConfigureSettings(SettingsRegistry)`, gate via `IsEnabled(SettingsRegistry)`, and pair registrations in `Install(ModuleContext ctx)` using `ctx.BindState`, `ctx.BindPeerAuth`, `ctx.BindPeerDisconnect`, `ctx.AddRunner`, `ctx.EveryFrame`, `ctx.Every`.
- **`CoreLoop` vs `MonoBehaviour`**: run plain C# `ITickRunner` (`void Tick(float dt)`), `ILateTickRunner`, and `IFixedTickRunner` on `CoreLoop`. Before dropping `: MonoBehaviour`, run `bs.py owner <Type>` to check for `SimHooks` `RuntimeComponent<T>()` / `FindObjectsOfTypeAll<T>()` locks.
- **Harmony patches**: list every non-abstract `[HarmonyPatch]` class 1-to-1 in `<Feature>Module.PatchTypes`. Wrap bodies in `try/catch` with `PatchGuard.Report`.
- **Network & config tripwires**: keep literal `ctx.AddNetMessage<ConcreteMsg>(...)` (with `NetChannels.HostCommandHandler` / `ServerBroadcastHandler` or `AircraftSystemNet`) and literal `settings.Section("...").Entry(...)`.
- **Unity 6.3 fast paths**: explicit `== null`/`!= null` on `UnityEngine.Object`, `ShaderIds.*` (zero string shaders), `Physics.*NonAlloc` (zero `RaycastAll`/`OverlapSphere`), `AssetStore.WithPrefix` (zero `AssetStore.Names`), zero `LayoutGroup`/`ContentSizeFitter` or hot-loop `System.Linq` in `Presentation/`.

## Shortcuts

- `python3 .agents/skills/boscali-summer/scripts/bs.py map <feature>` · `bs.py owner <sym>` · `bs.py patches <feature>` · `bs.py net <feature>`
- `python3 .agents/skills/boscali-summer/scripts/bs.py scaffold <patch|runner|net-msg|map-layer|mfd-page|domain-test> <Name> --feature <Feature>`
- `python3 .agents/skills/boscali-summer/scripts/bs.py check --fast`
