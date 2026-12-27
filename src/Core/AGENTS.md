# `src/Core/` — Framework Kernel & Shared Libraries

Core provides the Ponytail framework kernel, cross-extension state/contracts, Unity 6.3 fast paths, and the 131 zero-game-dependency files verified by `tests/AvionicsLib/AvionicsLib.csproj`.

## Hard Rules

- **Never reference `BoscaliSummer.Features.*`** (`ArchitectureGuardTests` Invariant 1).
- **Qualify `System.Math.*`** inside `namespace BoscaliSummer.Core.*` (`Core.Math` shadows unqualified `Math`).
- **Keep `AvionicsLib` pure**: files listed in `tests/AvionicsLib/AvionicsLib.csproj` must have zero `NuclearOption`, `Mirage`, `BepInEx`, `HarmonyLib`, or `BoscaliSummer.Features` references (Invariant 10). Bind host hooks in [AvionicsBootstrap.cs](Avionics/AvionicsBootstrap.cs).
- **Zero drift in `StateHub`**: every `Core/State/*.cs` file defining `ResetForScene` or `ClearBindings` must define both and register via `StateHub.Register` in [CoreStateRegistry.cs](State/CoreStateRegistry.cs) (Invariant 11).
- **Zero-boxing reflection**: keep all game/engine/URP/Mirage reflection in [GameRefs.cs](Game/GameRefs.cs) (790 LOC, keeps `ValidateStartup()` lock) and its 5 `GameRefs.*.cs` partials (`Net`, `World`, `Aircraft`, `Combat` with isolated `GroundPathingRefs`, `UiAndMap`; each `<= 700 LOC`), using `Reflect.FieldRef<T, F>` and `OpenDelegate`/`OpenAction`.
- **Keep `Diagnostics.cs` standalone**: zero `CoreLoop`/`StateHub`/`BoscaliMod` imports in [Diagnostics.cs](Diagnostics/Diagnostics.cs) (standalone `nomodkit` test surface); timeline & cross-subsystem reporting live in [DiagnosticTimeline.cs](Diagnostics/DiagnosticTimeline.cs) and [ExtensionDiagnostics.cs](Diagnostics/ExtensionDiagnostics.cs).

## Directory Map

| Folder | Key Symbols / Role |
|---|---|
| `Modules/` | `BoscaliExtension` (validates `DependsOnUnits`), `ExtensionUnit`, `FeatureModule`, [ModulePatcher.cs](Modules/ModulePatcher.cs) (123 LOC; Harmony validate/apply/unpatch/report seam from `BoscaliMod.cs`, 377 LOC, `BoscaliMod.Live` removed, `Dispose()` calls `RecordDisabled`), `CoreShellHost` (takes `in CoreShellConfig`), `ModuleContext` (LIFO teardown, `BindPort<TPort>`, `BindPortLease<TPort>`/`PortLease<T>`), `ModuleGraph`, `MissionProfileModule` |
| `Lifecycle/` | `CoreLoop` (root Unity 6.3 scheduler, `ProfileTicks`, `SnapshotJobs`, `JobFault` on first fault), `ITickRunner`/`ILateTickRunner`/`IFixedTickRunner`, `SceneLifecycle` |
| `Contracts/` | `ExtensionRegistry<T>` backing `MiscTabRegistry`, `RadialPageRegistry`, `HangarPageRegistry`, `IClientEffect` |
| `State/` | `StateHub` (`SnapshotChannels`, `SnapshotPorts`), `StateSlot<T>` (auto-registered port metadata + `onBound` + reference-checked unbind), `CoreStateRegistry` (26 hubs), 12 1:1 `*Ports.cs` files (`47/47` `StateSlot<T>`s bound via `BindPort`/`BindPortLease`), 4-file partial `WarState*.cs` (`onBound` clears stale `legacy*` overlays) + `HudBus.cs` (`hud-waypoint.json` lock) |
| `Net/` | `NetHub` (`ScheduleJoinReplay`, `PeerDisconnected`, `IsCurrentServerPeer`), `NetChannels` (`HostCommandHandler`, `ServerBroadcastHandler`), `AircraftSystemNet<TActive, TIntent, TState>`, `SenderThrottle` |
| `Game/` | `GameRefs*.cs` (6 partials, 2,483 LOC), `Reflect`, `GameAccess`, `AirframeKit`, `ContentPack`, `RoadPathfinderPatch`, `FactionHelpers`, `MfdHost`, `MfdAirbaseFormatter`, `BattleSaves` |
| `Avionics/` | `AvionicsBootstrap` (wires host delegates into `AvionicsLib` once in `Plugin.Awake`) |
| `Assets/` | `BsaIndex` (persistent stream pool, `WithPrefix` binary search, `BSAPACK1` overlay), `CompactMeshCodec` |
| `Effects/` | `AssetStore` (`TryLoadBsc3`, `WithPrefix`, `StreamBytes`), `ShaderIds` (82 IDs), `MaterialPool`, `CoreEffectsModules` (`ImmersionCoreModule` locked by `PatchProbe`), `Immersion/` (`IKneeboardPort`/`ILightingPort` adapters), `Fx/`, `Fire/`, `Buildings/`, `PostFx/` |
| `Math/` | `Vec3`, `Scalar`, `AvEase`, `SpringDamper`, `SpringDamper2D`, `BallisticComputer`, `Pidf`, `Filters`, `CloudClearance` |
| `Ui/` | `AvionicsLib` Kit v2 widgets (`Fui/`), pure tokens/math (`Pure/`), `AvAudioSynth`, `AvHit`, `TacticalMapLayerBase` v2, `MfdPage`, `HudLayer`, `HudView`, `ScopeBus`, `MfdStrings*.cs` (4 partials: base 541L, `Operations` 604L, `Comms` 517L, `Flight` 598L) |
| `Ai/` | `RoadGraphCsr`, `RoadGraphPathfinder`, `MinHeap<T>`, `Flight/`, `Tactical/`, `Strategic/`, `Chatter/` |
| `Settings/`, `Diagnostics/`, `Storage/`, `Util/` | `SettingsRegistry`, `SettingsSection`, `HostSettingsTable`, `ClientSettingsBoard`, `ConfigMenu`, `ModLog`, `PatchGuard`, `IssueCounts`, `DiagnosticTimeline` (128-entry ring buffer), `ExtensionDiagnostics`, `AtomicFile`, `MeshReadback`, `TextClean`, `Bytes`, `JsonHelp` |

## Shortcuts

- `python3 .agents/skills/boscali-summer/scripts/bs.py map core` · `bs.py deps core` · `bs.py health`
- `python3 .agents/skills/boscali-summer/scripts/bs.py gamerefs <query>` · `bs.py shaders <query>` · `bs.py trace <PortOrHub>` · `bs.py scaffold port <Name>`
- `dotnet build tests/AvionicsLib/AvionicsLib.csproj -c Release -nologo --no-restore -warnaserror`
