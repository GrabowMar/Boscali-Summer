using System;
using System.IO;
using BoscaliSummer.Features.Command.Domain;

namespace BoscaliSummer.Tests.Suites;

/// <summary>
/// Contract and domain tests covering Wave 3 Command perf/stability fixes: empty sub-canvas removal, owned material
/// disposal, null guards, fast paths, setting caches, and frozen SimHooks / nomodkit contracts.
/// </summary>
internal static class CommandPerfStabilityTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("Command Perf & Stability Contracts");

        string commandDir = Path.Combine(TestRepo.Root, "src", "Features", "Command");
        string Read(string rel) => File.ReadAllText(Path.Combine(commandDir, rel));

        TestRunner.Run("MfdMapControls root has no empty AvLay.Nest sub-canvas", () =>
        {
            string src = Read("Presentation/MfdMapControls.cs");
            int buildIdx = src.IndexOf("private static void Build(Canvas canvas)", StringComparison.Ordinal);
            int slotIdx = src.IndexOf("SelectionSlot = AvLay.Child", StringComparison.Ordinal);
            TestRunner.Assert(buildIdx >= 0 && slotIdx > buildIdx, "Build method layout changed");
            string header = src.Substring(buildIdx, slotIdx - buildIdx);
            TestRunner.Assert(!header.Contains("AvLay.Nest(root", StringComparison.Ordinal),
                "MfdMapControls.root holds only inactive legacy slots and must not create a nested Canvas");
            TestRunner.Assert(src.Contains("AvLay.Nest(selectRoot, true);", StringComparison.Ordinal),
                "selectRoot stays isolated from DynamicMap");
            TestRunner.Assert(src.Contains("AvLay.Nest(selectMenu, true);", StringComparison.Ordinal),
                "selectMenu stays isolated from DynamicMap");
            TestRunner.Assert(src.Contains("AvLay.Nest(promptRoot, false);", StringComparison.Ordinal),
                "promptRoot stays isolated from DynamicMap");
        });

        TestRunner.Run("MfdNewsTicker owns and destroys cloned TMP fontMaterials and caches ticker prefs", () =>
        {
            string src = Read("Presentation/MfdNewsTicker.cs");
            TestRunner.Assert(src.Contains("DestroyOwnedMaterials();", StringComparison.Ordinal),
                "MfdNewsTicker must destroy owned fontMaterial clones on Rebuild and Restore");
            TestRunner.Assert(src.Contains("private static Material labelAMat;", StringComparison.Ordinal) &&
                src.Contains("private static Material labelBMat;", StringComparison.Ordinal),
                "Both marquee label material instances must be tracked");
            TestRunner.Assert(src.Contains("private static void PollPrefs()", StringComparison.Ordinal),
                "NewsTickerEnabled/NewsTickerSpeed must be cached instead of read every frame");
        });

        TestRunner.Run("SatelliteOverlay destroys orphaned ink sibling when reparenting", () =>
        {
            string src = Read("Presentation/SatelliteOverlay.cs");
            int attachIdx = src.IndexOf("if (active == null || active.transform.parent != image)", StringComparison.Ordinal);
            int endIdx = src.IndexOf("if (theaterLayers != null) Destroy(theaterLayers.gameObject);", StringComparison.Ordinal);
            TestRunner.Assert(attachIdx >= 0 && endIdx > attachIdx, "Attach block not found");
            string block = src.Substring(attachIdx, endIdx - attachIdx);
            TestRunner.Assert(block.Contains("if (active.ink != null) Destroy(active.ink.gameObject);", StringComparison.Ordinal),
                "SatelliteOverlay.Attach must destroy active.ink before replacing active");
        });

        TestRunner.Run("SamCoverOverlay guards ThreatPictureService.Active in DataRevision", () =>
        {
            string src = Read("Presentation/SamCoverOverlay.cs");
            TestRunner.Assert(src.Contains("ThreatPictureService.Active != null", StringComparison.Ordinal),
                "SamCoverOverlay.DataRevision must null-check ThreatPictureService.Active");
        });

        TestRunner.Run("AirfieldMapLayer skips unchanged vector rebuilds and sibling reordering", () =>
        {
            string src = Read("Presentation/AirfieldMapLayer.cs");
            TestRunner.Assert(src.Contains("AvBind.SiblingFirst(root);", StringComparison.Ordinal) &&
                src.Contains("AvBind.SiblingLast(root);", StringComparison.Ordinal),
                "AirfieldMapLayer must use dirty-checked sibling helpers");
            TestRunner.Assert(src.Contains("marks.Signature != drawnSignature || styleGen != drawnStyleGen", StringComparison.Ordinal),
                "AirfieldMapLayer must skip Paint/Commit when signature and style generation are unchanged");
        });

        TestRunner.Run("MfdMapInteractions caches ContactAt per frame and preserves ShowMenu held name", () =>
        {
            string src = Read("Presentation/MfdMapInteractions.cs");
            TestRunner.Assert(src.Contains("private static int contactCacheFrame = -1;", StringComparison.Ordinal),
                "ContactAt must use a single-frame cache");
            TestRunner.Assert(src.Contains("internal static MapRightClick RightRule(DynamicMap map, bool overContact)", StringComparison.Ordinal),
                "Hint callers must be able to pass pre-sampled hover contact state");
            TestRunner.Assert(src.Contains("private static void ShowMenu(DynamicMap map, GlobalPosition ground, Vector2 click)", StringComparison.Ordinal),
                "SimHooks held name MfdMapInteractions.ShowMenu must stay intact");
            string cursor = Read("Presentation/MapCursor.cs");
            TestRunner.Assert(cursor.Contains("MfdMapInteractions.RightRule(map, overContact: false);", StringComparison.Ordinal),
                "MapCursor must reuse its null contact result instead of rescanning all map icons");
            string cue = Read("Presentation/MapCursorCue.cs");
            TestRunner.Assert(cue.Contains("MfdMapInteractions.RightRule(map, MapCursor.HoveredContact != null);", StringComparison.Ordinal),
                "MapCursorCue must reuse MapCursor.HoveredContact");
        });

        TestRunner.Run("Hot icon patch, relief teardown, and runtime setting caches are in place", () =>
        {
            string reliefPatch = Read("Patches/ReliefMapPatches.cs");
            TestRunner.Assert(reliefPatch.Contains("if (!clusterActive && clusteredHidden.Count == 0) return true;", StringComparison.Ordinal),
                "MfdReliefUnitIconPatch.Prefix must short-circuit when clustering is inactive");

            string relief = Read("Presentation/MfdTerrainRelief.cs");
            TestRunner.Assert(relief.Contains("drawCommands.Dispose();", StringComparison.Ordinal),
                "MfdTerrainRelief.Release must dispose drawCommands");
            TestRunner.Assert(relief.Contains("mapImageSource = null;", StringComparison.Ordinal) &&
                relief.Contains("anchoredWaypoint = null;", StringComparison.Ordinal),
                "MfdTerrainRelief.Reset must clear cached Unity scene references");

            string symbology = Read("Presentation/MapSymbology.cs");
            TestRunner.Assert(symbology.Contains("private static int prefFrame = -1;", StringComparison.Ordinal),
                "MapSymbology must cache preference checks per frame");

            string com = Read("Presentation/ComMapOverlay.cs");
            TestRunner.Assert(com.Contains("private ThreatMap threat", StringComparison.Ordinal) &&
                com.Contains("private RawImage overlayImage;", StringComparison.Ordinal),
                "SimHooks held fields ComMapOverlay.{threat,overlayImage} must stay intact");
            TestRunner.Assert(com.Contains("UnhookSettings();", StringComparison.Ordinal),
                "ComMapOverlay must unhook SettingChanged on reconfigure/destroy");

            string hold = Read("Runtime/MapHoldKey.cs");
            TestRunner.Assert(hold.Contains("UnhookSettings();", StringComparison.Ordinal),
                "MapHoldKey must unhook SettingChanged on reconfigure/destroy");

            string ghost = Read("Runtime/TerrainGhostOverlay.cs");
            TestRunner.Assert(ghost.Contains("UnhookStrength();", StringComparison.Ordinal),
                "TerrainGhostOverlay must unhook SettingChanged on reconfigure/destroy");

            string presets = Read("Runtime/TargetPresetRuntime.cs");
            TestRunner.Assert(presets.Contains("if (key1 == KeyCode.None && key2 == KeyCode.None && key3 == KeyCode.None) return;", StringComparison.Ordinal),
                "TargetPresetHotkeys must short-circuit when all slots are unbound");

            TestRunner.Assert(File.Exists(Path.Combine(commandDir, "Presentation", "MapMinis.cs")),
                "MapMinis.cs must stay because nomodkit MapMinisUnityCheck references it");
            TestRunner.Assert(!File.Exists(Path.Combine(commandDir, "Presentation", "MapStroke.cs")),
                "Dead MapStroke.cs should stay deleted");
        });

        TestRunner.Run("QuickMapMath and MapFix reject non-finite inputs cleanly", () =>
        {
            TestRunner.AssertEqual(QuickMapMath.DefaultZoom, QuickMapMath.StepZoom(float.NaN, 0f), "NaN zoom falls back");
            TestRunner.AssertEqual(0f, QuickMapMath.LookAheadMetres(float.NaN, 1f, 1f, false), "NaN look-ahead");
            TestRunner.AssertEqual(0f, QuickMapMath.RingStepMetres(500f, 0f, 1f, true, false, out int count, out float px), "zero display factor");
            TestRunner.AssertEqual(0, count, "ring count when disabled");
            TestRunner.AssertEqual(0f, px, "ring px when disabled");
            TestRunner.AssertEqual(-1, MapFix.EtaSeconds(1000f, float.NaN), "NaN speed ETA");
            TestRunner.AssertEqual(MapFix.Hold.Unknown, MapFix.Classify(true, float.NaN), "NaN hold classification");
            TestRunner.AssertEqual(FlatFocus.AreaZoom, FlatFocus.Zoom(float.NaN, zoomIn: true), "NaN zoom-in falls back to AreaZoom");
        });

        TestRunner.EndSuite();
    }
}
