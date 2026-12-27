# `src/Core/` — Framework Kernel & Shared Libraries

Core provides the Ponytail framework kernel, cross-extension state/contracts, Unity 6.3 fast paths, and the 131 zero-game-dependency files verified by `tests/AvionicsLib/AvionicsLib.csproj`.

## Hard Rules

- **Never reference `BoscaliSummer.Features.*`** (`ArchitectureGuardTests` Invariant 1).
- **Qualify `System.Math.*`** inside `namespace BoscaliSummer.Core.*` (`Core.Math` shadows unqualified `Math`).
- **Keep `AvionicsLib` pure**: files listed in `tests/AvionicsLib/AvionicsLib.csproj` must have zero `NuclearOption`, `Mirage`, `BepInEx`, `HarmonyLib`, or `BoscaliSummer.Features` references (Invariant 10). Bind host hooks in [AvionicsBootstrap.cs](Avionics/AvionicsBootstrap.cs).
- **Zero drift in `StateHub`**: every `Core/State/*.cs` file defining `ResetForScene` or `ClearBindings` must define both and register via `StateHub.Register` in [CoreStateRegistry.cs](State/CoreStateRegistry.cs) (Invariant 11).
- **Zero-boxing reflection**: keep all game/engine/URP/Mirage reflection in [GameRefs.cs](Game/GameRefs.cs) (790 LOC, keeps `ValidateStartup()` lock) and its 5 `GameRefs.*.cs` partials (`Net`, `World`, `Aircraft`, `Combat` with isolated `GroundPathingRefs`, `UiAndMap`; each `<= 700 LOC`), using `Reflect.FieldRef<T, F>` and `OpenDelegate`/`OpenAction`.
- **Keep `Diagnostics.cs` standalone**: zero `CoreLoop`/`StateHub`/`BoscaliMod` imports in [Diagnostics.cs](Diagnostics/Diagnostics.cs) (standalone `nomodkit` test surface); cross-subsystem reporting lives in [ExtensionDiagnostics.cs](Diagnostics/ExtensionDiagnostics.cs).

## Directory Map

| Folder | Key Symbols / Role |
|---|---|
| `Modules/` | `BoscaliExtension`, `ExtensionUnit`, `FeatureModule`, `CoreShellHost` (non-kernel shell, tab-0 `HelpMiscTab`, two-phase `Dispose`), `ModuleContext` (LIFO teardown, `BindPort<TPort>`, `InstalledUnits`/`BoundPorts`), `ModuleGraph`, `MissionProfileModule` |
| `Lifecycle/` | `CoreLoop` (root Unity 6.3 scheduler, `ProfileTicks`, `SnapshotJobs`, `CoreLoopJobSnapshot`, cold-path `Faults++`), `ITickRunner`/`ILateTickRunner`/`IFixedTickRunner`, `SceneLifecycle` |
| `Contracts/` | `ExtensionRegistry<T>` backing `MiscTabRegistry`, `RadialPageRegistry`, `HangarPageRegistry`, `IClientEffect` |
| `State/` | `StateHub` (`SnapshotChannels`, `SnapshotPorts`), `StateSlot<T>` (auto-registered port metadata + reference-checked unbind), `CoreStateRegistry` + 26 paired hubs, `*Ports.cs` (`AircraftCapabilityPorts`, `TheaterPorts`, `WarPorts`), 4-file partial `WarState*.cs` (`WarState.cs` sole lifecycle file + `Legacy*Overlay` shims) |
| `Net/` | `NetHub` (`ScheduleJoinReplay`, `PeerDisconnected`, `IsCurrentServerPeer`), `NetChannels` (`HostCommandHandler`, `ServerBroadcastHandler`), `AircraftSystemNet<TActive, TIntent, TState>`, `SenderThrottle` |
| `Game/` | `GameRefs*.cs` (6 partials, 2,483 LOC), `Reflect`, `GameAccess`, `AirframeKit`, `ContentPack`, `RoadPathfinderPatch`, `FactionHelpers` (`FactionSideMap`, `PlayerIdentity`, `SideNames`), `MfdHost`, `MfdAirbaseFormatter`, `BattleSaves` |
| `Avionics/` | `AvionicsBootstrap` (wires host delegates into `AvionicsLib` once in `Plugin.Awake`) |
| `Assets/` | `BsaIndex` (persistent stream pool, `WithPrefix` binary search, `BSAPACK1` overlay), `CompactMeshCodec` |
| `Effects/` | `AssetStore` (`TryLoadBsc3`, `WithPrefix`, `StreamBytes`), `ShaderIds` (82 IDs), `MaterialPool` (`ConfigureTransparent`), `CoreEffectsModules` (`ImmersionCoreModule` nested name locked by `PatchProbe`), `Fx/AudioKit`, `Fx/FxBus`, `Fire/`, `Immersion/`, `Buildings/`, `PostFx/` |
| `Math/` | `Vec3`, `Scalar`, `AvEase`, `SpringDamper`, `SpringDamper2D`, `BallisticComputer`, `Pidf`, `Filters`, `CloudClearance` |
| `Ui/` | `AvionicsLib` Kit v2 widgets (`Fui/`), pure tokens/math (`Pure/`), `AvAudioSynth`, `AvHit` (`HierarchyRevision`), `TacticalMapLayerBase` v2, `MfdPage`, `HudLayer`, `HudView`, `ScopeBus`, `MfdStrings` |
| `Ai/` | `RoadGraphCsr`, `RoadGraphPathfinder`, `MinHeap<T>` (replaces deleted `World/Domain/MinHeap.cs`), `Flight/`, `Tactical/`, `Strategic/`, `Chatter/` |
| `Settings/`, `Diagnostics/`, `Storage/`, `Util/` | `SettingsRegistry`, `SettingsSection`, `HostSettingsTable`, `ClientSettingsBoard`, `ConfigMenu`, `ModLog` (`SnapshotWarnings`), `PatchGuard` (`Snapshot`), `IssueCounts` (`Snapshot`), `ExtensionDiagnostics`, `AtomicFile`, `MeshReadback`, `TextClean`, `Bytes`, `JsonHelp` |

## Shortcuts

- `python3 .agents/skills/boscali-summer/scripts/bs.py map core`
- `python3 .agents/skills/boscali-summer/scripts/bs.py gamerefs <query>` · `bs.py shaders <query>` · `bs.py state [hub]` · `bs.py scaffold port <Name>`
- `dotnet build tests/AvionicsLib/AvionicsLib.csproj -c Release -nologo --no-restore -warnaserror`
