# `src/Features/Mission/` — Scenarios, Gamemodes, PMC & ARES

- **Module**: [MissionModule.cs](MissionModule.cs) (`id = "mission"`, `namespace BoscaliSummer.Features.Mission`, `AffectsBattlefield = true`, 21 LOC manifest, 88 files)

## Independence & Synergies

- Depends ONLY on Core (`BoscaliExtension`, no `Dependencies` override).
- Optional Core/State synergies: `BoscaliMission`, `MissionProfile`, `MissionState`, `FieldRepair`, `WeatherState` (camera exclusions for Hell), `ChatterBus`, `HudBus`, `SupportFrontState`, `UnitControlState`, and `WingRosterState`.

## Structure

Flat layer layout (no nested subfolders, 0 `Domain -> Higher` leaks):

- `Domain/` (13 files) — pure scenario, gamemode, boss, and ARES rules.
- `Runtime/` (51 files) — 5 `ExtensionUnit` slices ([ScenariosUnit.cs](Runtime/ScenariosUnit.cs) — named to avoid `Domain.ScenarioUnit` CS0104, [GamemodesUnit.cs](Runtime/GamemodesUnit.cs), [PmcUnit.cs](Runtime/PmcUnit.cs), [SpooktoberUnit.cs](Runtime/SpooktoberUnit.cs), [AresUnit.cs](Runtime/AresUnit.cs)) plus [ScenarioHost.cs](Runtime/ScenarioHost.cs), [ScenarioLibrary.cs](Runtime/ScenarioLibrary.cs), [ExtraSides.cs](Runtime/ExtraSides.cs), [GhostSide.cs](Runtime/GhostSide.cs), [GamemodeNet.cs](Runtime/GamemodeNet.cs), [KaijuNet.cs](Runtime/KaijuNet.cs), [FallenAceDirector.cs](Runtime/FallenAceDirector.cs), [AresHost.cs](Runtime/AresHost.cs).
- `Presentation/` (10 files) — [HellPortalMapLayer.cs](Presentation/HellPortalMapLayer.cs) (`TacticalMapLayerBase, ISceneService`), ARES tabs, Fuzzball HUD, scenario stage view, Spooktober menu.
- `Patches/` (5 files) — [GamemodePatches.cs](Patches/GamemodePatches.cs), [PmcPatches.cs](Patches/PmcPatches.cs), [SpooktoberPatches.cs](Patches/SpooktoberPatches.cs), [AresPatches.cs](Patches/AresPatches.cs), plus mission patches.

## Key Invariants & Notes

- **Patch helper ownership (`ArchitectureGuardTests` Invariant 3)**: keep the static patch-type arrays in `GamemodePatches`, `PmcPatches`, `SpooktoberPatches`, and `AresPatches` aligned 1-to-1 with their owning `ExtensionUnit.PatchTypes` (71 patches total).
- **`CoreLoop` vs `SimHooks`**: `RadGhostWatcher`, `GigaflyDirector`, `HellGateDirector`, `KaijuDirector`, `SpookBosses`, `GamemodeRuntime`, `FuzzballHud`, `KaijuDrive`, and `AresEditor` run on `CoreLoop`. Keep [FallenAceDirector.cs](Runtime/FallenAceDirector.cs) as `: MonoBehaviour` (`HellAceAutomation` calls `FindObjectsOfTypeAll<FallenAceDirector>()`).
- **Config & gamemode gating**: `SpooktoberUnit` binds all `Spooktober`/`Kaiju` `.cfg` keys unconditionally before `if (!SpooktoberEnabled) return;` and gates `PatchTypes` on `SpooktoberEnabled`; `AresUnit` gates on `AresEnabled` and owns its `MissionProfile.Changed` refresh hook. `GamemodePreset` returns `["combat"]` for `WarBox` and `MissionProfile.BattlefieldModules` otherwise.
- **Net messages**: `GamemodeQuery`, `GamemodeReply`, `KaijuState`, `KaijuShells`, `KaijuCommand` (client to host: a player's orders) — keep literal `ctx.AddNetMessage<T>` and `ctx.BindPeerDisconnect` (`replies.Remove(...)`).
- **Shared kits**: use `CustomFactionKit`, `SideNames`, `AudioKit.UnpackCachedAsset`/`LoadClipFromFileAsync` + `AvAudioSynth.NormalizeRmsSoftKnee` (`void`!), `AssetStore.WithPrefix` in `ScenarioLibrary`, `GameRefs.MirageRefs.NetworkIdentitySceneIdRef`, and `ShaderIds.*`.
