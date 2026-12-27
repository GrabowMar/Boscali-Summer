# AvionicsLib — Standalone Avionics, Math & Tactical UI Verification

`AvionicsLib` is Boscali Summer's **131-file** engine-agnostic avionics UI toolkit, 2D vector renderer, procedural audio synth, tactical map projection layer, pure math/ballistics library, road CSR A*, and flight/chatter/strategic solver subset located under `src/Core/{Math,Util,Ui,Ai}`.

## Zero-Game-Dependency Contract

Every source file linked in `AvionicsLib.csproj` (131 `src/` files) compiles against `netstandard2.1` (C# 12) with `EnableNETAnalyzers=true`, `EnforceCodeStyleInBuild=true`, and `Microsoft.Unity.Analyzers` `1.28.0`, against only `AvionicsUnityStubs.cs` (minimal Unity uGUI / TextMeshPro / Audio / `NativeArray<T>` surface) and `Newtonsoft.Json.dll`:

- **Zero references** to `Assembly-CSharp` (`NuclearOption.*`), `Mirage`, `BepInEx`, `0Harmony`, or `BoscaliSummer.Features.*`.
- **Zero Unity object lifetime warnings** (`UNT0007`, `UNT0008`, `UNT0029`).

Verify offline in ~1.0 s from the repository root:

```powershell
dotnet build tests/AvionicsLib/AvionicsLib.csproj -c Release -nologo --no-restore -warnaserror
```

Runtime unit tests for `AvionicsLib` primitives (`AvEase`, `SpringDamper`, `BallisticComputer`, `AvAudioSynth`, `TextClean`, `CloudClearance`, `MapPicker`, `BezelRegistry`) run inside `tests/BoscaliSummer.Tests/Suites/AvionicsLibTests.cs`.

## Why `AvionicsLib.csproj` Lives Under `tests/AvionicsLib/`

1. **Single-file player distribution (`BSAPACK1`)**: `BoscaliSummer.csproj` globs `src\**\*.cs` into one assembly so `nomod package` merges all mod code and `.bsa` asset packs into a single `BoscaliSummer.dll` with no extra sidecar DLLs.
2. **Clean `src/` tree**: placing a `.csproj` inside `src/` generates `obj/*AssemblyAttributes.cs` inside the `src\**\*.cs` glob and trips `nomodkit` `ModuleBoundaryTests` ship-only `src/` checks, whereas `tests/` is the designated verification root.
3. **Manual `<Compile>` curation**: when adding a new zero-game-dependency file under `src/Core/{Math,Util,Ui,Ai}`, add a `<Compile Include="../../src/Core/..." />` link to `AvionicsLib.csproj` so the standalone build continues guarding its isolation.

## Host Binding Seam (`src/Core/Avionics/AvionicsBootstrap.cs`)

`AvionicsLib` never reaches into `AssetStore`, `ThemeManager`, `MFDScreen`, `Rewired`, or `DynamicMap` directly. At mod startup (`Plugin.Awake`), `AvionicsBootstrap.Configure(...)` wires thin host delegates once:

| `AvionicsLib` Host Seam | Bound By `AvionicsBootstrap` To |
|---|---|
| `AvStyleHost.TextAssetProvider` / `TabCaptionResolver` / `WarnOnce` | `AssetStore.Text`, `MfdStrings.TabCaption`, bounded 128-key log sink |
| `AvBundle.BundleProvider` | `AssetStore.Bundle` (`NOAvionics.*` asset bundle) |
| `AvTextures.BytesProvider` (`DecodeAlphaMask`) | `AssetStore.Bytes` + precomputed 256-byte linear-gamma LUT via `NativeArray<Color32>` |
| `AvTheme.LiveThemeReader` | `NuclearOption.UIStyleSystem.ThemeManager` active palette |
| `AvType.FallbackFontProvider` | `MFDScreen` TMP font fallback |
| `KeyboardGuard.ReadKeyboardEnabled` / `WriteKeyboardEnabled` | `Rewired` flight/UI keyboard map toggle |
| `TacticalMapHost.ViewportReader` | `DynamicMap` maximized canvas + `CommandOverlayState.MapProjection` / `TheaterVectorHost` 2D/3D relief projector |

## Reusable Tiers & Key Symbols

- **Tier 1A — Pure Math, Ballistics & Binary/Text Utilities (`src/Core/Math/`, `src/Core/Util/`)**: `Vec3`, `Scalar`, `AvEase`, `SpringDamper`, `SpringDamper2D` (incl. 360-wrap `StepAngleDeg`), `BallisticComputer` (`TrySolveVacuumPitch`, `SimulateDraggedRange`, `TrySolveStaticPoint`, `BarrelDirection`, `TryPointAtDistance`, `TrySolveIntercept`, `ClosestApproachTime`, `ClosestApproachSegmentSq`), `Pidf`, `Filters`, `CloudClearance` (`PublishChannel`), `TextClean` (`Clip`, `IsValidSlug`), `Bytes`, `JsonHelp`.
- **Tier 1B — Pure UI Tokens, Layout & Thread-Safe Picking (`src/Core/Ui/Pure/`)**: `AvionicsTokens` (`Rgba`), `AvThemes`, `AvIconTable`, `HudFraming`, `HudLook`, `HudStandard`, lock-safe `MapPicker` and `BezelRegistry`.
- **Tier 1C — Pure Flight, Road CSR A*, Chatter & Strategic Solvers (`src/Core/Ai/{Flight,Tactical,Strategic,Chatter}/`)**: `RoadGraphCsr`, `RoadGraphPathfinder`, `MinHeap<T>`, `AirframeProfile`, `FixedWingFlight`, `RotaryFlight`, `AutopilotHold`, `TrackingGuidance`, `GroundOpsMath`, `GroundTraffic`, `TaxiNetwork`, `ThreatAssessor`, `EngagementDoctrine`, `PilotTier`, `AirDefenceRings`, `ControlFieldCore`, `SectorGeometry`, `TacticalSectorGrid`, `ChatterBusProfile`, `ChatterDirector`, `ChatterScript`, `ChatterSpeech`, `ChatterTypes`.
- **Tier 2A — FUI Console Widget Toolkit (`src/Core/Ui/Fui/`)**: `AvWindow`, `AvConsole`, `AvFlow`, `AvTable`, `AvTabBar`, `AvControl`, `AvPopup`, `AvPagedStack`, `AvFooter`, `AvHit` (`HierarchyRevision`-gated pointer hit-testing; manual rect layout; zero Unity `LayoutGroup`/`ContentSizeFitter`).
- **Tier 2B — Canvas, Vector, Procedural Audio, HUD & Tactical Map Layers (`src/Core/Ui/`)**: `AvVector` / `AvQuadBuffer`, `AvAudioSynth` (`CreateMono`, `NextWhiteNoise`, `SoftClipTanh`, `NormalizeRmsSoftKnee`, `Configure2D`, `Configure3D`), `ScopeBus`, `HudView`, `HudMarkerCanvas`, `HudPlate`, `HudZones`, `MapOverlayHost`, `MapControlRects`, and `TacticalMapLayerBase` v2 (`VectorHost` + `HostsRevision` auto-reparenting & surface-matrix projection, `DrawWorldRing`, pooled `AvFrame` + `TMP_Text` callouts, zoom debounce, `ResetForScene`).
