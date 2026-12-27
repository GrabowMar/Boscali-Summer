# `src/Features/Mission/` — Scenarios, Gamemodes, PMC & ARES

- **Module**: [MissionModule.cs](MissionModule.cs) (`id = "mission"`, `namespace BoscaliSummer.Features.Mission`, `AffectsBattlefield = true`, 83 files)

## Independence & Synergies

- Depends ONLY on Core (`BoscaliExtension`, no `Dependencies` override).
- Optional Core/State synergies: `BoscaliMission`, `MissionProfile`, `MissionState`, `FieldRepair`, `WeatherState` (camera exclusions for Hell/North Pole), `ChatterBus`, `HudBus`, `SupportFrontState`, `UnitControlState`, and `WingRosterState`.

## Structure

Flat layer layout (no nested subfolders):

- `Domain/` (13 files) — pure scenario, gamemode, boss, and ARES rules.
- `Runtime/` (54 files) — [ScenarioHost.cs](Runtime/ScenarioHost.cs), [ScenarioLibrary.cs](Runtime/ScenarioLibrary.cs), [ExtraSides.cs](Runtime/ExtraSides.cs), [GhostSide.cs](Runtime/GhostSide.cs), [GamemodeNet.cs](Runtime/GamemodeNet.cs), [KaijuNet.cs](Runtime/KaijuNet.cs), [FallenAceDirector.cs](Runtime/FallenAceDirector.cs), [AresHost.cs](Runtime/AresHost.cs).
- `Presentation/` (10 files) — [HellPortalMapLayer.cs](Presentation/HellPortalMapLayer.cs) (`TacticalMapLayerBase, ISceneService`), ARES tabs, Fuzzball HUD, scenario stage view, Spooktober menu.
- `Patches/` (5 files) — [GamemodePatches.cs](Patches/GamemodePatches.cs), [PmcPatches.cs](Patches/PmcPatches.cs), [SpooktoberPatches.cs](Patches/SpooktoberPatches.cs), [AresPatches.cs](Patches/AresPatches.cs), plus mission patches.

## Key Invariants & Notes

- **Patch helper ownership (`ArchitectureGuardTests.ownerByRelPath`)**: keep the static patch-type arrays in `GamemodePatches`, `PmcPatches`, `SpooktoberPatches`, and `AresPatches` aligned 1-to-1 with `MissionModule.PatchTypes`.
- **`CoreLoop` vs `SimHooks`**: `RadGhostWatcher`, `GigaflyDirector`, `HellGateDirector`, `ChristmasDirector`, `KaijuDirector`, `SpookBosses`, `GamemodeRuntime`, `FuzzballHud`, and `AresEditor` run on `CoreLoop`. Keep [FallenAceDirector.cs](Runtime/FallenAceDirector.cs) as `: MonoBehaviour` (`HellAceAutomation` calls `FindObjectsOfTypeAll<FallenAceDirector>()`).
- **Config & gamemode gating**: keep `SpooktoberEnabled`/`AresEnabled` patch gating and all `.cfg` keys intact; `GamemodePreset` returns `["combat"]` for `WarBox` and `MissionProfile.BattlefieldModules` otherwise.
- **Net messages**: `GamemodeQuery`, `GamemodeReply`, `KaijuSpikes`, `KaijuState` — keep literal `ctx.AddNetMessage<T>` and `ctx.BindPeerDisconnect` (`replies.Remove(...)`).
- **Shared kits**: use `CustomFactionKit`, `SideNames`, `AudioKit.UnpackCachedAsset`/`LoadClipFromFileAsync` + `AvAudioSynth.NormalizeRmsSoftKnee` (`void`!), `AssetStore.WithPrefix` in `ScenarioLibrary`, `GameRefs.MirageRefs.NetworkIdentitySceneIdRef`, and `ShaderIds.*`.
