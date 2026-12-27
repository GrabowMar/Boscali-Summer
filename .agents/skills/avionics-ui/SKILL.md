---
name: avionics-ui
description: Use when creating or modifying AvionicsLib files (tests/AvionicsLib/AvionicsLib.csproj), MFD pages (MfdPage), Kit v2 FUI widgets (Av*), tactical map overlays (TacticalMapLayerBase), HUD layers, or procedural/streamed audio (AvAudioSynth, AudioKit).
---

# AvionicsLib, Kit v2 FUI, Tactical Map Layers & Audio

Check available files and host seams first with `python3 .agents/skills/boscali-summer/scripts/bs.py avionics [query]` and `bs.py shaders [query]`. Full library overview: [tests/AvionicsLib/README.md](../../../tests/AvionicsLib/README.md).

## 1. `AvionicsLib` Zero-Game-Dependency Contract

- **131** engine-agnostic `src/Core/{Math,Util,Ui,Ai}` files compile standalone in `tests/AvionicsLib/AvionicsLib.csproj` (`netstandard2.1`, C# 12, `Microsoft.Unity.Analyzers` `1.28.0`, `-warnaserror`) while still shipping inside single-file `BoscaliSummer.dll` (`BSAPACK1` PE overlay).
- **Zero references** allowed to `BoscaliSummer.Features.*`, `NuclearOption.*`, `Mirage`, `BepInEx`, or `0Harmony` (`ArchitectureGuardTests` Invariant 10).
- **Host seam**: `src/Core/Avionics/AvionicsBootstrap.cs` binds `AvStyleHost`, `AvBundle`, `AvTextures`, `AvTheme`, `AvType`, `AvInput.KeyboardGuard`, and `TacticalMapHost` once in `Plugin.Awake`. Never reach into `AssetStore`, `ThemeManager`, `MFDScreen`, `Rewired`, or `DynamicMap` from `AvionicsLib` files.
- **Verify in ~1 s**: `dotnet build tests/AvionicsLib/AvionicsLib.csproj -c Release -nologo --no-restore -warnaserror`.

## 2. Kit v2 FUI Rules (`src/Core/Ui/Fui/` & `src/Core/Ui/Pure/`)

- **Zero layout groups**: never use `HorizontalLayoutGroup`, `VerticalLayoutGroup`, `GridLayoutGroup`, or `ContentSizeFitter` (Invariant 9). Use `AvFlow`, `AvCard`, `AvRow`, `AvTable`, `AvTabBar`, `AvControl`, `AvPagedStack`, `AvFooter`.
- **Zero hot-loop rebuilds or LINQ**: never call `Canvas.ForceUpdateCanvases` or `LayoutRebuilder.ForceRebuildLayoutImmediate` in `Update`/`LateUpdate`/`FixedUpdate`/`OnLate`/`OnBeginCamera` (Invariants 7 & 8).
- **No raw literals in migrated consoles**: `Command`, `Support`, `Multiplayer`, `Theater`, `World`, `Radio`, and `Wing` `Presentation/` folders avoid `new Color(`, `fontSize =`, and legacy v1 APIs (`AvKit`/`AvButton`). Use `AvInk`, `.avss` tokens (`NOAvionics.avionics.<theme>.avss` in `core-ui.bsa`), and `AvText.Make(..., AvTextRole.*)`.
- **`StrMfdPanel` map-free boundary**: `src/Features/Command/Presentation/Str/**` and `StrMfdPanel*.cs` must never name map types (`DynamicMap`, `MfdTerrainRelief`, `ReliefNavigator`, `MapUiPointer`, `MapFocus`).
- **Input & arbitration**:
  - `AvInput.StripNavigation` (`Navigation.Mode.None`) on every `Selectable`; `AvInput.Deselect(gameObject)` after clicks.
  - `AvInput.KeyboardGuard.Acquire()` / `Release()` while typing in fields so cockpit keys don't fire weapons.
  - `AvHit.HierarchyRevision` automatically invalidates `WindowInput.Pointer` hit-test caches (zero idle `GetComponentsInChildren` scans).
  - `BezelRegistry` arbitrates MFD bezel slots; `MapPicker` arbitrates armed map clicks (both thread-safe, no `AppDomain.SetData`).
- **Sizing & typography**: `AvTokens.PanelWidth = 512f`, `PanelHeight = 596f` (max `1064f`), `AvTypeScale.Floor = 11f` (never 9–10 px). Reflow with `wrap: true` and `AvText.Height`; use `TextClean.Clip` only when strictly required.

## 3. `TacticalMapLayerBase` v2 Recipe (8 Layers Migrated)

Scaffold via `bs.py scaffold map-layer MyMapLayer --feature <Feature>`. Reference implementations: [OpsMapLayer.cs](../../../src/Features/Support/Presentation/OpsMapLayer.cs), [UrbanSiegeMapLayer.cs](../../../src/Features/Theater/Presentation/UrbanCombat/UrbanSiegeMapLayer.cs), [Sa74MapLayer.cs](../../../src/Features/Aircraft/Presentation/Sa74MapLayer.cs).

```csharp
internal sealed class MyMapLayer : TacticalMapLayerBase, ISceneService // MUST list ISceneService if registered via ctx.AddSceneService<T>
{
    protected override string LayerObjectName => "Boscali My Map Layer";
    protected override int VectorCapacity => 512;
    protected override bool AllowInReliefProjection => true; // auto-reparents onto TheaterVectorHost + surface matrix
    protected override float AnimatedRedrawIntervalSeconds => 0.1f;

    protected override bool ShouldDisplay => /* active data check */;
    protected override int DataRevision => /* monotonically bumped on change */;

    protected override void Populate(in TacticalMapViewport viewport, AvQuadBuffer buf)
    {
        viewport.DrawWorldRing(buf, worldX, worldZ, radiusM, 1.5f, new Rgba(255, 200, 90, 220), 32);
        AddCallout(viewport, worldX, worldZ, "LABEL", new Rgba(255, 200, 90, 255));
    }
}
```

Always register under `if (!Application.isBatchMode) ctx.AddSceneService<MyMapLayer>(order);`.

## 4. `MfdPage` Recipe

Scaffold via `bs.py scaffold mfd-page MyMfdPanel --feature <Feature>`. Reference: [RadioMfdPanel.cs](../../../src/Features/Radio/Presentation/RadioMfdPanel.cs).

- Subclass `MfdPage`, pass `MfdSlots.*`, compose using `AvConsole` / `AvFlow` / `AvCard` / `AvRow` / `AvTip`, and register via `if (!Application.isBatchMode) ctx.AddMfdPage(new MyMfdPanel());`.
- `MfdPageHost` ticks on `CoreLoop` (`UiScheduler` is retired).

## 5. Audio (`AvAudioSynth` & `AudioKit`)

- **Pure/engine-agnostic DSP (`src/Core/Ui/AvAudioSynth.cs`, in `AvionicsLib`)**:
  - `CreateMono(name, sampleRate, samples, hideAndDontSave: true)`
  - `NextWhiteNoise(ref uint lcgState)`, `SoftClipTanh(sample, drive)`
  - `NormalizeRmsSoftKnee(samples, targetRms, knee = 0.8f)` (**returns `void`** — call before `clip.SetData(samples, 0)`!)
  - `Configure2D(source, loop, priority)`, `Configure3D(source, minDist, maxDist, loop, priority)`
- **Game/BSA audio (`src/Core/Effects/Fx/AudioKit.cs`)**:
  - `Route(source, AudioMixerKind.Effects | Interface | Music, fallbackToEffects)` — null-safe on `SoundManager.i`.
  - `UnpackCachedAsset(logicalName, relCachePath, maxBytes)` — checks `AssetStore.StreamBytes` **before** reading bytes, eliminating 4–6 MB BSA allocations on disk-cache hits.
  - `InferAudioType(pathOrName)` & `LoadClipFromFileAsync(filePath, compressed, streamAudio, ct)` — handles cancelled-clip destruction and empty-sample guards.

## 6. Pure Math & Ballistics (`src/Core/Math/`)

- `AvEase` (`Clamp01`, `InverseLerp`, `EaseOutCubic`, `EaseInOutCubic`, `DampFactor`), `SpringDamper` (incl. 360-wrap `StepAngleDeg`), `SpringDamper2D`.
- `BallisticComputer`: `TrySolveVacuumPitch`, `SimulateDraggedRange`, `TrySolveStaticPoint` (public), `BarrelDirection`, `TryPointAtDistance`, `TrySolveIntercept`, `ClosestApproachTime`, `ClosestApproachSegmentSq`.
- `CloudClearance.PublishChannel(channel, IReadOnlyList<CloudClearanceSphere>, count, priority)` — zero `.ToArray()` copy.
