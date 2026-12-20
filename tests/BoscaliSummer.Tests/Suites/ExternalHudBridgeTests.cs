using BoscaliSummer.Features.Cockpit.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class ExternalHudBridgeTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("External HUD bridge rules (0.35 Physical3D & LegacyCanvas)");

        TestRunner.Run("Physical3D third person enables designator, steps marker visibility, and skips legacy overlays", () =>
        {
            ExternalHudBridgePlan plan = ExternalHudBridgeRules.EvaluateActive(
                isPhysical3D: true,
                drawUnitMarkers: false,
                ownAircraftThirdPerson: true,
                landingMode: false,
                droveDesignator: false);

            TestRunner.Assert(plan.DriveDesignator, "designator rectangle shown in Physical3D third person");
            TestRunner.Assert(!plan.RestoreDesignator, "not restoring while actively driving designator");
            TestRunner.Assert(plan.StepMarkerVisibility, "steps marker visibility while drawUnitMarkers is false");
            TestRunner.Assert(!plan.RefreshLegacyOverlays, "skips dormant legacy airbase/objective/ally overlays in Physical3D");
        });

        TestRunner.Run("Physical3D missile cam or landing mode restores previously driven designator", () =>
        {
            ExternalHudBridgePlan missileCam = ExternalHudBridgeRules.EvaluateActive(
                isPhysical3D: true,
                drawUnitMarkers: false,
                ownAircraftThirdPerson: false,
                landingMode: false,
                droveDesignator: true);

            TestRunner.Assert(!missileCam.DriveDesignator, "missile cam does not drive designator");
            TestRunner.Assert(missileCam.RestoreDesignator, "missile cam restores designator driven in third person");
            TestRunner.Assert(missileCam.StepMarkerVisibility, "missile cam still steps marker visibility");
            TestRunner.Assert(!missileCam.RefreshLegacyOverlays, "missile cam skips legacy overlays in Physical3D");

            ExternalHudBridgePlan landing = ExternalHudBridgeRules.EvaluateActive(
                isPhysical3D: true,
                drawUnitMarkers: false,
                ownAircraftThirdPerson: true,
                landingMode: true,
                droveDesignator: true);

            TestRunner.Assert(!landing.DriveDesignator, "landing mode hides designator");
            TestRunner.Assert(landing.RestoreDesignator, "landing mode restores previously driven designator");
        });

        TestRunner.Run("LegacyCanvas mode yields designator and keeps legacy overlays untouched", () =>
        {
            ExternalHudBridgePlan legacy = ExternalHudBridgeRules.EvaluateActive(
                isPhysical3D: false,
                drawUnitMarkers: true,
                ownAircraftThirdPerson: true,
                landingMode: false,
                droveDesignator: true);

            TestRunner.Assert(!legacy.DriveDesignator, "LegacyCanvas weapon state owns targetDesignator");
            TestRunner.Assert(!legacy.RestoreDesignator, "F8 switch to LegacyCanvas must not disable LegacyCanvas designator");
            TestRunner.Assert(!legacy.StepMarkerVisibility, "CombatHUD.UpdateMarkers already steps visibility in LegacyCanvas");
            TestRunner.Assert(legacy.RefreshLegacyOverlays, "LegacyCanvas refreshes legacy overlays");
        });

        TestRunner.Run("EvaluateRestore hides every driven legacy element in Physical3D and none in LegacyCanvas", () =>
        {
            ExternalHudRestorePlan p3d = ExternalHudBridgeRules.EvaluateRestore(
                isPhysical3D: true,
                drawUnitMarkers: false,
                legacyHudVisible: false,
                droveDesignator: true);

            TestRunner.Assert(p3d.HideLegacyMarkers, "hides legacy unit markers when drawUnitMarkers is false");
            TestRunner.Assert(p3d.HideTargetCaptions, "hides 2D target arrow/info in Physical3D");
            TestRunner.Assert(p3d.HideDesignator, "hides 2D target designator in Physical3D when mod drove it");
            TestRunner.Assert(p3d.HideVelocityVector, "hides 2D velocity vector when LegacyHUDVisible is false");

            ExternalHudRestorePlan p3dNoDesignator = ExternalHudBridgeRules.EvaluateRestore(
                isPhysical3D: true,
                drawUnitMarkers: false,
                legacyHudVisible: false,
                droveDesignator: false);

            TestRunner.Assert(p3dNoDesignator.HideLegacyMarkers, "still hides legacy markers after missile cam");
            TestRunner.Assert(!p3dNoDesignator.HideDesignator, "does not touch designator when it was not driven");
            TestRunner.Assert(p3dNoDesignator.HideVelocityVector, "hides velocity vector after missile cam");

            ExternalHudRestorePlan legacy = ExternalHudBridgeRules.EvaluateRestore(
                isPhysical3D: false,
                drawUnitMarkers: true,
                legacyHudVisible: true,
                droveDesignator: true);

            TestRunner.Assert(!legacy.HideLegacyMarkers, "never hides markers in LegacyCanvas");
            TestRunner.Assert(!legacy.HideTargetCaptions, "never hides target captions in LegacyCanvas");
            TestRunner.Assert(!legacy.HideDesignator, "never hides designator in LegacyCanvas");
            TestRunner.Assert(!legacy.HideVelocityVector, "never hides velocity vector in LegacyCanvas");
        });

        TestRunner.Run("ShouldBridgeTargetSelect requires active third-person Physical3D ownership", () =>
        {
            TestRunner.Assert(
                ExternalHudBridgeRules.ShouldBridgeTargetSelect(true, true, true, false),
                "bridges TargetSelect in active third person when drawUnitMarkers is false");
            TestRunner.Assert(
                !ExternalHudBridgeRules.ShouldBridgeTargetSelect(false, true, true, false),
                "does not bridge when external projection inactive");
            TestRunner.Assert(
                !ExternalHudBridgeRules.ShouldBridgeTargetSelect(true, false, true, false),
                "does not bridge a different CombatHUD instance");
            TestRunner.Assert(
                !ExternalHudBridgeRules.ShouldBridgeTargetSelect(true, true, false, false),
                "does not bridge on cockpit transition frame or missile cam");
            TestRunner.Assert(
                !ExternalHudBridgeRules.ShouldBridgeTargetSelect(true, true, true, true),
                "does not bridge when native drawUnitMarkers is already true");
        });

        TestRunner.EndSuite();
    }
}
