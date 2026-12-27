---
name: boscali-multiplayer-and-simhooks
description: Use when writing or editing Mirage network messages, NetHub/NetChannels/AircraftSystemNet handlers, SenderThrottle logic, late-join snapshots, .cfg config keys, MonoBehaviour-to-CoreLoop migrations, or anything constrained by nomodkit tripwires (NetworkWireTripwireTests, ConfigKeyTripwireTests, ModuleBoundaryTests, SimHooks, PatchProbe).
---

# Multiplayer Authority, `Core.Net` & `nomodkit` Tripwire Safety

Check existing messages and disconnect hooks first with `python3 .agents/skills/boscali-summer/scripts/bs.py net [filter]`, `bs.py refs <Type>`, and `bs.py owner <Type>`. Wire structs live in canonical layer namespaces (`BoscaliSummer.Features.<Seg>.Runtime`); sync `nomodkit` hooks and `NetworkWire.snapshot.txt` via `../nomodkit/mods/boscalisummer/tools/Sync-CanonicalNamespaces.py --check/--sync-wire`.

## 1. Host-Authority & Net Hygiene Checklist

1. **Server mutations**: guard with `GameAccess.IsServer()`, resolve authenticated sender with `NetChannels.TryResolveSender(sender, out Player player)` (or `AircraftSystemNet.TryResolveOwnedAircraft`), verify `msg.Protocol == ProtocolVersion`, and clip all strings with `TextClean.Clip` / `NetText.Clip`.
2. **Client handlers**: guard with `NetHub.IsCurrentServerPeer(sender)` + `MissionProfile.AllowsModule(subsystem)` (prevents spoofed packets and disabled-subsystem drift).
3. **Throttling & disconnect eviction**:
   - `new SenderThrottle(capacity)` takes **one** `int` argument (`64` default).
   - `throttle.Allow(key, now, minIntervalS)` takes **three** arguments (key via `NetChannels.SenderKey(sender, player)` or `NetChannels.PeerKey(peer)`).
   - Always subscribe `ctx.BindPeerDisconnect(peer => throttle.Remove(NetChannels.PeerKey(peer)));` (NEVER `NetHub.PeerDisconnected +=` — it is an **instance** event on `ctx.Net`, not static!).
   - Evict by `Remove(ulong)`, `RemovePrefix(ulong, shift)`, or `RemoveWhere(...)` — there is no `.Forget(...)` method.
4. **Silent-server guard**: check `NetHub.CanSendToServer(client)` before sending from client (skips sending on vanilla servers where `NetHub.ServerSilent` is true).
5. **Coroutine-free late-join replay**: use `NetHub.Live?.ScheduleJoinReplay(peer, send, firstDelayS: 3f, secondDelayS: 9f)` (or `ReadOnlySpan<float> delaysFromNowS`) + `ctx.BindPeerAuth(handler)` instead of `WaitForSecondsRealtime` coroutines. Auto-skips local host and cancels on disconnect.

## 2. Tripwire-Safe Registration (`nomodkit` Regex Contracts)

| Tripwire Test | Rule You MUST Keep |
|---|---|
| `NetworkWireTripwireTests` (`141` structs/regs) | Always write literal `ctx.AddNetMessage<ConcreteMsg>(Write, Read, onServer, onClient);` so the regex finds it. Wrap handlers via `NetChannels.HostCommandHandler<TMsg>(...)` and `NetChannels.ServerBroadcastHandler<TMsg>(...)` (or `AircraftSystemNet.ReceiveIntent`/`ReceiveState`). Never rename/move/alter wire structs or skip bumping `ProtocolVersion` on layout changes. |
| `ConfigKeyTripwireTests` (`476` keys) | Always write literal `settings.Section("Section").Entry("Key", ...)` (NOT `new SettingsSection(settings, "Section")`). Never rename or delete existing `.cfg` keys; retire via `SettingsMaintenance`. |
| `ModuleBoundaryTests` (`3,964` assertions) | No forbidden root entries (`tools`, `reports`, `docs`, `.nomodkit`, `.audition`, `.claude`, `output`, `scratch`, `tmp`), no scripts inside `src/`, no sibling-feature imports, keep `Str*` map-free, keep migrated `Presentation/` consoles free of `new Color(`/`fontSize =`/v1 kits. |

## 3. `SimHooks` / `PatchProbe` `MonoBehaviour` Locks

Before removing `: MonoBehaviour` from ANY service to move it onto `CoreLoop`, run `bs.py owner <Type>`. `SimHooks` uses `RuntimeComponent<T>()` / `FindObjectsOfTypeAll<T>()` on these types — keep `: MonoBehaviour, ISceneService` (via `ctx.AddSceneService<T>`), while still moving their `Update()` tick body onto `CoreLoop`:

- **Core (`SceneLifecycle.Tests` reflection)**: `NetHub` (non-public `Awake`/`Update`/`OnDestroy`), `SceneLifecycle` (non-public `OnEnable`/`OnDisable`), `CoreEffectsModules+ImmersionCoreModule` (exact nested name + `ClientOnly` + `Id`), `AssetStore` private static field `index`.
- **UI (`SimHooks` private fields)**: `AvConsole.pageNames`, `AvFooter.text`, `MiscWindow.console`, `MissionPrompt.{window,deck,systemsPage,systemsTab}`, `WarFrontMapLayer.{mapRoot,staticVector,countersVector,animVector}`, `MfdMapInteractions.ShowMenu`, `ScopeBoardDomain.ShadeField`.
- **Feature `Component` probes**: `SessionNet`, `CompatService`, `CommsService`, `SquadNet`, `ProgressionNet`, `AirAssaultNet`, `LandingZoneNet`, `AceRadialMenuUi`, `FallenAceDirector`, `OpsCallKey`, `Ch56CollisionFilter`, `SkylarkCollisionFilter`.
- **Co-removal markers**: keep `// PHASE-2C-REMOVE` (`WarBrigade*`, `WarRegiment*`, `RegimentId`, `BrigadeId`, `WarIntel.Regiments`) until removed together with `nomodkit`.

## 4. Offline-Invisible Compile Hazards (Check Before Finishing)

Because `BoscaliSummer.Tests.csproj` does not compile `Runtime/`, `Patches/`, or `Presentation/` game files, verify these manually:

1. `ctx.AddSceneService<T>(order)` requires `where T : MonoBehaviour, ISceneService` — any `TacticalMapLayerBase` subclass passed to it MUST declare `: TacticalMapLayerBase, ISceneService`.
2. `ITickRunner` method name is **exact**: `void Tick(float deltaTime)` (not `OnTick`).
3. When dropping `: MonoBehaviour` from a helper class, remove `.isActiveAndEnabled`, `transform`, and `gameObject` references in callers.
4. `AvAudioSynth.NormalizeRmsSoftKnee` returns `void`, not `bool`.
5. `SenderThrottle` is `new SenderThrottle(64)` and `.Allow(key, now, interval)` + `.Remove(key)`.
6. `UnityEngine.Object` checks use `== null` / `!= null` only; inside `BoscaliSummer.Core.*` qualify `System.Math.*`.
