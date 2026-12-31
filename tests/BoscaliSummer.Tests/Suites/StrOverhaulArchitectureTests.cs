using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Tests.Suites;

/// <summary>Regression guard asserting zero references to purged STR bloat and verifying v14 sector UI/HUD contracts.</summary>
internal static class StrOverhaulArchitectureTests
{
    private static readonly Regex BannedSymbolRegex = new Regex(
        @"\b(WarDoctrine|WarFocusTree|WarFocusStatus|WarFocusNodeView|WarEventCatalog|EventsAlertBanner|WarReconIntel|WarAirDoctrine|TheaterAirDirector|StrMapToolbar|StrMapHitLayer|StrStaffReport|StrOrders|WarNotices|StrCardBanner|WarHudFeedbackRunner|PoliticsWire|WarNoticeMessage|WarObjectiveStatus|WarAggressiveness|WarDirective|WarVerbKind|WarOrderPreview|StrCommanderController|FactionFocusTreeView|WarResource\.(Oil|Metals|RareEarths|Uranium)|WarEconomyPreset\.Fortress)\b",
        RegexOptions.Compiled);

    public static void Run()
    {
        TestRunner.BeginSuite("STR Sector Overhaul Architecture & Anti-Bloat Guard");

        TestRunner.Run("zero purged STR bloat symbols remain anywhere in src/", () =>
        {
            string srcRoot = TestRepo.Path("src");
            var hits = new List<string>();
            foreach (string file in Directory.GetFiles(srcRoot, "*.cs", SearchOption.AllDirectories))
            {
                string rel = Path.GetRelativePath(srcRoot, file).Replace('\\', '/');
                string[] lines = File.ReadAllLines(file);
                for (int i = 0; i < lines.Length; i++)
                {
                    string trimmed = lines[i].TrimStart();
                    if (trimmed.StartsWith("//", StringComparison.Ordinal) || trimmed.StartsWith("*", StringComparison.Ordinal))
                        continue;
                    Match m = BannedSymbolRegex.Match(lines[i]);
                    if (m.Success)
                    {
                        hits.Add($"{rel}:{i + 1} -> {m.Value}");
                        if (hits.Count >= 40) break;
                    }
                }
                if (hits.Count >= 40) break;
            }
            TestRunner.Assert(hits.Count == 0, "Purged STR symbols found:\n  - " + string.Join("\n  - ", hits));
        });

        TestRunner.Run("WarSectorMapLayer, WarHudChipRunner, and WarSectorTypes uphold locked contracts", () =>
        {
            string mapLayer = File.ReadAllText(TestRepo.Path("src/Features/Theater/Presentation/WarSectorMapLayer.cs"));
            TestRunner.Assert(mapLayer.Contains("FlatMapPlace => 5", StringComparison.Ordinal), "WarSectorMapLayer FlatMapPlace => 5");
            TestRunner.Assert(mapLayer.Contains("AllowInReliefProjection => true", StringComparison.Ordinal), "WarSectorMapLayer supports 3D relief");

            string hudChip = File.ReadAllText(TestRepo.Path("src/Features/Theater/Presentation/WarHudChipRunner.cs"));
            TestRunner.Assert(hudChip.Contains("GlassPen", StringComparison.Ordinal), "WarHudChipRunner uses GlassPen");
            TestRunner.Assert(hudChip.Contains("HudLayer.Data", StringComparison.Ordinal), "WarHudChipRunner draws on HudLayer.Data");
            TestRunner.Assert(!hudChip.Contains("HudBus.Acquire(", StringComparison.Ordinal), "WarHudChipRunner does NOT use HudBus.Acquire");

            string warTypes = File.ReadAllText(TestRepo.Path("src/Core/State/WarSectorTypes.cs"));
            TestRunner.Assert(!Regex.IsMatch(warTypes, @"^\s*using\s+(UnityEngine|NuclearOption|Mirage|HarmonyLib)\b", RegexOptions.Multiline),
                "WarSectorTypes.cs remains pure C#");

            TestRunner.AssertEqual(0, (int)WarResource.Fuel, "Fuel == 0");
            TestRunner.AssertEqual(1, (int)WarResource.Munitions, "Munitions == 1");
            TestRunner.AssertEqual(2, (int)WarResource.Components, "Components == 2");
            TestRunner.AssertEqual(3, (int)WarResource.Nuclear, "Nuclear == 3");
            TestRunner.AssertEqual(3, (int)WarEconomyPreset.Defense, "Defense == 3");

            string card = File.ReadAllText(TestRepo.Path("src/Features/Command/Presentation/MapContextCard.cs"));
            TestRunner.Assert(card.Contains("ShowVisual(", StringComparison.Ordinal), "MapContextCard exposes ShowVisual");
            TestRunner.Assert(card.Contains("IsVisualMode", StringComparison.Ordinal), "MapContextCard exposes IsVisualMode");
            TestRunner.Assert(card.Contains("HasActionLabel(", StringComparison.Ordinal), "MapContextCard exposes HasActionLabel");

            // D-SEC-10 map readability, LOD, responsiveness, and hover contracts.
            string overlay = File.ReadAllText(TestRepo.Path("src/Core/State/CommandOverlayState.cs"));
            TestRunner.Assert(overlay.Contains("public static int HoveredGroupId { get; private set; }", StringComparison.Ordinal),
                "CommandOverlayState exposes HoveredGroupId");
            TestRunner.Assert(overlay.Contains("public static void SetHoveredGroup(int id)", StringComparison.Ordinal),
                "CommandOverlayState exposes SetHoveredGroup");
            TestRunner.Assert(Regex.Matches(overlay, @"\bHoveredGroupId\s*=\s*0;").Count >= 2,
                "CommandOverlayState clears HoveredGroupId in ResetForScene and ClearBindings");

            string baseLayer = File.ReadAllText(TestRepo.Path("src/Core/Ui/TacticalMapLayerBase.cs"));
            TestRunner.Assert(baseLayer.Contains("protected virtual float ZoomScaleThreshold => 0.02f;", StringComparison.Ordinal),
                "TacticalMapLayerBase exposes virtual ZoomScaleThreshold");
            TestRunner.Assert(baseLayer.Contains("ZoomScaleThreshold;", StringComparison.Ordinal),
                "TacticalMapLayerBase applies ZoomScaleThreshold");

            TestRunner.Assert(mapLayer.Contains("ZoomDebounceSeconds => 0f", StringComparison.Ordinal),
                "WarSectorMapLayer overrides ZoomDebounceSeconds => 0f");
            TestRunner.Assert(mapLayer.Contains("ZoomScaleThreshold => 0.004f", StringComparison.Ordinal),
                "WarSectorMapLayer overrides ZoomScaleThreshold => 0.004f");
            TestRunner.Assert(mapLayer.Contains("ActiveBadgeCount", StringComparison.Ordinal) &&
                              mapLayer.Contains("VisibleEmblemCount", StringComparison.Ordinal),
                "WarSectorMapLayer exposes ActiveBadgeCount and VisibleEmblemCount");
            TestRunner.Assert(!mapLayer.Contains("overrideSorting = true", StringComparison.Ordinal),
                "WarSectorMapLayer does not use overrideSorting = true");

            Match styleKeyMatch = Regex.Match(mapLayer, @"var\s+styleKey\s*=\s*\(([^;]+)\);");
            TestRunner.Assert(styleKeyMatch.Success, "WarSectorMapLayer defines badge styleKey");
            string styleKey = styleKeyMatch.Groups[1].Value;
            TestRunner.Assert(styleKey.Contains("zoomedIn", StringComparison.Ordinal),
                "WarSectorMapLayer styleKey tracks zoomedIn LOD transition");
            TestRunner.Assert(!styleKey.Contains("ProjectionRevision", StringComparison.Ordinal) &&
                              !styleKey.Contains("badgePx", StringComparison.Ordinal),
                "WarSectorMapLayer styleKey excludes ProjectionRevision and badgePx for orbit fast path");

            string cue = File.ReadAllText(TestRepo.Path("src/Features/Command/Presentation/MapCursorCue.cs"));
            TestRunner.Assert(cue.Contains("PillHeight = 22f", StringComparison.Ordinal) &&
                              cue.Contains("RulerLabelHeight = 22f", StringComparison.Ordinal),
                "MapCursorCue pill and ruler heights >= 22f");

            string nav = File.ReadAllText(TestRepo.Path("src/Features/Command/Presentation/ReliefNavigator.cs"));
            TestRunner.Assert(nav.Contains("ZoomTau = .035f", StringComparison.Ordinal) &&
                              nav.Contains("AngleTau = .045f", StringComparison.Ordinal) &&
                              nav.Contains("FocusTau = .075f", StringComparison.Ordinal) &&
                              nav.Contains("CoastTau = .095f", StringComparison.Ordinal),
                "ReliefNavigator uses tightened D-SEC-10 damping taus");

            string relief = File.ReadAllText(TestRepo.Path("src/Features/Command/Presentation/MfdTerrainRelief.cs"));
            TestRunner.Assert(relief.Contains("SlowFrame = .033f", StringComparison.Ordinal),
                "MfdTerrainRelief SlowFrame == 0.033f");

            string deck = File.ReadAllText(TestRepo.Path("src/Features/Command/Presentation/MfdMapDeck.cs"));
            TestRunner.Assert(deck.Contains("Mathf.Max(mapTrayOpacity, 0.72f)", StringComparison.Ordinal) &&
                              deck.Contains("WithAlpha(0.92f)", StringComparison.Ordinal),
                "MfdMapDeck enforces 0.72f tray backdrop floor and 0.92f mapBackground alpha");

            // D-SEC-11/D-SEC-12 hover radar/AA rings, unified SectorControlCache, default-off ThreatHeat, visual unit takeover card, and tactical map bars.
            string comOverlay = File.ReadAllText(TestRepo.Path("src/Features/Command/Presentation/ComMapOverlay.cs"));
            TestRunner.Assert(comOverlay.Contains("SectorControlCache", StringComparison.Ordinal) &&
                              comOverlay.Contains("UsingSectorCache", StringComparison.Ordinal),
                "ComMapOverlay uses unified SectorControlCache");
            TestRunner.Assert(!mapLayer.Contains("SectorCoastlineTint", StringComparison.Ordinal) &&
                              !mapLayer.Contains("UpdateCoastlineTint", StringComparison.Ordinal),
                "WarSectorMapLayer removed duplicate SectorCoastlineTint pipeline");

            string cmdSettings = File.ReadAllText(TestRepo.Path("src/Features/Command/CommandSettings.cs"));
            TestRunner.Assert(cmdSettings.Contains("s.Toggle(\"ThreatHeat\", false,", StringComparison.Ordinal),
                "CommandSettings.ThreatHeat defaults to false");

            string threatMap = File.ReadAllText(TestRepo.Path("src/Core/Ai/Strategic/ThreatMap.cs"));
            TestRunner.Assert(threatMap.Contains("landSectorMask", StringComparison.Ordinal) &&
                              threatMap.Contains("HatchStride", StringComparison.Ordinal),
                "ThreatMap supports coastline landSectorMask and diagonal tactical hatching");

            string satInk = File.ReadAllText(TestRepo.Path("src/Features/Command/Presentation/SatelliteInk.cs"));
            TestRunner.Assert(satInk.Contains("ThreatMapOverlay.DrawSatellite(this, SatelliteOverlay.SensorsOn);", StringComparison.Ordinal) &&
                              !Regex.IsMatch(satInk, @"if\s*\(\s*SatelliteOverlay\.SensorsOn\s*\)\s*ThreatMapOverlay\.DrawSatellite"),
                "SatelliteInk always draws hover radar rings in Tactical mode");

            string satOverlay = File.ReadAllText(TestRepo.Path("src/Features/Command/Presentation/SatelliteOverlay.cs"));
            TestRunner.Assert(satOverlay.Contains("IPointerMoveHandler", StringComparison.Ordinal) &&
                              satOverlay.Contains("ink.Invalidate()", StringComparison.Ordinal) &&
                              satOverlay.Contains("SetHoveredForTest(", StringComparison.Ordinal),
                "SatelliteOverlay supports IPointerMoveHandler, immediate ink invalidation, and test hover hook");

            string threat = File.ReadAllText(TestRepo.Path("src/Features/Command/Presentation/ThreatMapOverlay.cs"));
            TestRunner.Assert(threat.Contains("GetSensorRange(", StringComparison.Ordinal) &&
                              threat.Contains("GetAaWeaponRange(", StringComparison.Ordinal) &&
                              threat.Contains("unit.radar is Radar", StringComparison.Ordinal),
                "ThreatMapOverlay exposes direct Radar and AA range helpers");

            string chromeLay = File.ReadAllText(TestRepo.Path("src/Features/Command/Presentation/MfdChromeLay.cs"));
            TestRunner.Assert(chromeLay.Contains("PaintTacticalBar(", StringComparison.Ordinal),
                "MfdChromeLay defines PaintTacticalBar");

            string reliefHud = File.ReadAllText(TestRepo.Path("src/Features/Command/Presentation/ReliefMapHud.cs"));
            string mapControls = File.ReadAllText(TestRepo.Path("src/Features/Command/Presentation/MfdMapControls.cs"));
            string satConsole = File.ReadAllText(TestRepo.Path("src/Features/Command/Presentation/SatelliteConsole.cs"));
            string ticker = File.ReadAllText(TestRepo.Path("src/Features/Command/Presentation/MfdNewsTicker.cs"));
            TestRunner.Assert(reliefHud.Contains("PaintTacticalBar(", StringComparison.Ordinal) &&
                              mapControls.Contains("PaintTacticalBar(", StringComparison.Ordinal) &&
                              satConsole.Contains("PaintTacticalBar(", StringComparison.Ordinal) &&
                              ticker.Contains("PaintTacticalBar(", StringComparison.Ordinal),
                "Floating map bars unified on PaintTacticalBar");

            string interactions = File.ReadAllText(TestRepo.Path("src/Features/Command/Presentation/MfdMapInteractions.cs"));
            TestRunner.Assert(interactions.Contains("SyncFlatTooltip(", StringComparison.Ordinal) &&
                              interactions.Contains("MapContextCard.ShowVisual(", StringComparison.Ordinal) &&
                              interactions.Contains("UnitControlState.TryGetMapAction(", StringComparison.Ordinal),
                "MfdMapInteractions syncs 2D hover tooltip and uses visual-first unit takeover card");
        });

        TestRunner.EndSuite();
    }
}
