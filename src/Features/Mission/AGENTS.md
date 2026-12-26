# `src/Features/Mission/` — Scenarios, Gamemodes, PMC, Spooktober & ARES

- **Module**: [MissionModule.cs](MissionModule.cs) (`namespace BoscaliSummer.Features.Mission`, `id = "mission"`, 83 files)
- **Subsystems**: `scenario`, `gamemodes`, `pmc`, `spooktober`, `ares`
- **Key files**: [HellPortalMapLayer.cs](Presentation/HellPortalMapLayer.cs) (`TacticalMapLayerBase, ISceneService`), [ScenarioHost.cs](Runtime/ScenarioHost.cs), [ExtraSides.cs](Runtime/ExtraSides.cs) (`CustomFactionKit`), [GhostSide.cs](Runtime/GhostSide.cs), [GamemodeNet.cs](Runtime/GamemodeNet.cs), [KaijuNet.cs](Runtime/KaijuNet.cs), [FallenAceDirector.cs](Runtime/FallenAceDirector.cs).

## Architecture & Guardrails

- **Patch helper ownership (`ArchitectureGuardTests.ownerByRelPath`)**: keep the static patch-type arrays in [GamemodePatches.cs](Patches/GamemodePatches.cs), [PmcPatches.cs](Patches/PmcPatches.cs), [SpooktoberPatches.cs](Patches/SpooktoberPatches.cs), and [AresPatches.cs](Patches/AresPatches.cs) aligned 1-to-1 with `MissionModule.PatchTypes`.
- **Shared kits**: use `CustomFactionKit` for extra factions/HQs, `SideNames` for faction labels, `AudioKit.UnpackCachedAsset`/`LoadClipFromFileAsync` + `AvAudioSynth.NormalizeRmsSoftKnee` (`void`!) in `ScenarioHost`, `AssetStore.WithPrefix` in `ScenarioLibrary`, `GameRefs.MirageRefs.NetworkIdentitySceneIdRef`, and `ShaderIds.*`.
- **`CoreLoop` vs `SimHooks`**: `RadGhostWatcher`, `GigaflyDirector`, `HellGateDirector`, `ChristmasDirector`, `KaijuDirector`, `SpookBosses`, `GamemodeRuntime`, `FuzzballHud`, and `AresEditor` run on `CoreLoop`. Keep [FallenAceDirector.cs](Runtime/FallenAceDirector.cs) as a `: MonoBehaviour` (`HellAceAutomation` calls `FindObjectsOfTypeAll<FallenAceDirector>()`).
- **Net messages**: `GamemodeQuery`, `GamemodeReply`, `KaijuSpikes`, `KaijuState` — keep literal `ctx.AddNetMessage<T>` and `ctx.BindPeerDisconnect` (`replies.Remove(...)`).

## Shortcuts

- `python3 .agents/skills/boscali-summer/scripts/bs.py map mission` · `bs.py patches mission` · `bs.py net mission` · `bs.py owner FallenAceDirector`
