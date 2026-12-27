# `src/Core/` — Framework Kernel & Shared Libraries

Core provides the Ponytail framework kernel, cross-extension state/contracts, Unity 6.3 fast paths, and the 131 zero-game-dependency files verified by `tests/AvionicsLib/AvionicsLib.csproj`.

## Hard Rules

- **Never reference `BoscaliSummer.Features.*`** (`ArchitectureGuardTests` Invariant 1).
- **Qualify `System.Math.*`** inside `namespace BoscaliSummer.Core.*` (`Core.Math` shadows unqualified `Math`).
- **Keep `AvionicsLib` pure**: files listed in `tests/AvionicsLib/AvionicsLib.csproj` must have zero `NuclearOption`, `Mirage`, `BepInEx`, `HarmonyLib`, or `BoscaliSummer.Features` references (Invariant 10). Bind host hooks in [AvionicsBootstrap.cs](Avionics/AvionicsBootstrap.cs).
- **Zero drift in `StateHub`**: every `Core/State/*.cs` file defining `ResetForScene` or `ClearBindings` must define both and register via `StateHub.Register` in [CoreStateRegistry.cs](State/CoreStateRegistry.cs) (Invariant 11).
- **Zero-boxing reflection**: keep all game/engine/URP/Mirage reflection in [GameRefs.cs](Game/GameRefs.cs) (`ValidateStartup()`), using `Reflect.FieldRef<T, F>` and `OpenDelegate`/`OpenAction`.

## Directory Map

| Folder | Key Symbols / Role |
|---|---|
| `Modules/` | `BoscaliExtension`, `FeatureModule`, `ModuleContext` (single LIFO teardown stack), `ModuleGraph`, `MissionProfileModule` |
| `Lifecycle/` | `CoreLoop` (root Unity 6.3 scheduler, replaces `UiScheduler`), `ITickRunner`/`ILateTickRunner`/`IFixedTickRunner`, `SceneLifecycle` |
| `Contracts/` | `ExtensionRegistry<T>` backing `MiscTabRegistry`, `RadialPageRegistry`, `HangarPageRegistry`, `IClientEffect` |
| `State/` | `StateHub`, `StateSlot<T>`, `CoreStateRegistry` + 26 paired cross-feature hubs (`WarState`, `TheaterState`, `WingRosterState`, `HudBus`, ...) |
| `Net/` | `NetHub` (`ScheduleJoinReplay`, `PeerDisconnected`, `IsCurrentServerPeer`), `NetChannels` (`HostCommandHandler`, `ServerBroadcastHandler`), `AircraftSystemNet<TActive, TIntent, TState>`, `SenderThrottle` |
| `Game/` | `GameRefs`, `Reflect`, `GameAccess` (`TryGetLiveLocalAircraft`, `IsLive`), `AirframeKit` (`FactionCatalog`, `AirframePrefabBank`, `AirframeInternalCollisionFilter`, `HangarSupplyHelper`, `AirframeHookRegistry`), `ContentPack`, `RoadPathfinderPatch`, `FactionHelpers` (`FactionSideMap`, `PlayerIdentity`, `SideNames`), `MfdHost`, `MfdAirbaseFormatter`, `BattleSaves` |
| `Avionics/` | `AvionicsBootstrap` (wires host delegates into `AvionicsLib` once in `Plugin.Awake`) |
| `Assets/` | `BsaIndex` (persistent stream pool, `WithPrefix` binary search, `BSAPACK1` overlay), `CompactMeshCodec` |
| `Effects/` | `AssetStore` (`TryLoadBsc3`, `WithPrefix`, `StreamBytes`), `ShaderIds` (82 IDs), `MaterialPool` (`ConfigureTransparent`), `CoreEffectsModules` (`ImmersionCoreModule` nested name locked by `PatchProbe`), `Fx/AudioKit`, `Fx/FxBus`, `Fire/`, `Immersion/`, `Buildings/`, `PostFx/` |
| `Math/` | `Vec3`, `Scalar`, `AvEase`, `SpringDamper`, `SpringDamper2D`, `BallisticComputer`, `Pidf`, `Filters`, `CloudClearance` |
| `Ui/` | `AvionicsLib` Kit v2 widgets (`Fui/`), pure tokens/math (`Pure/`), `AvAudioSynth`, `AvHit` (`HierarchyRevision`), `TacticalMapLayerBase` v2 (`VectorHost`, `DrawWorldRing`), `MfdPage`, `HudLayer`, `HudView`, `ScopeBus`, `MfdStrings` |
| `Ai/` | `RoadGraphCsr`, `RoadGraphPathfinder`, `MinHeap<T>`, `Flight/`, `Tactical/`, `Strategic/`, `Chatter/` |
| `Settings/`, `Diagnostics/`, `Storage/`, `Util/` | `SettingsRegistry`, `SettingsSection`, `HostSettingsTable`, `ClientSettingsBoard`, `ConfigMenu`, `ModLog`, `PatchGuard`, `AtomicFile`, `MeshReadback`, `TextClean`, `Bytes`, `JsonHelp` |

## Shortcuts

- `python3 .agents/skills/boscali-summer/scripts/bs.py map core`
- `python3 .agents/skills/boscali-summer/scripts/bs.py gamerefs <query>` · `bs.py shaders <query>` · `bs.py state [hub]` · `bs.py avionics`
- `dotnet build tests/AvionicsLib/AvionicsLib.csproj -c Release -nologo --no-restore -warnaserror`
