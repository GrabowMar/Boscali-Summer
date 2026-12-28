namespace BoscaliSummer.Features.Cockpit.Domain;

internal readonly struct ExternalHudBridgePlan
{
    public readonly bool DriveDesignator;
    public readonly bool RestoreDesignator;
    public readonly bool StepMarkerVisibility;
    public readonly bool RefreshLegacyOverlays;

    public ExternalHudBridgePlan(
        bool driveDesignator,
        bool restoreDesignator,
        bool stepMarkerVisibility,
        bool refreshLegacyOverlays)
    {
        DriveDesignator = driveDesignator;
        RestoreDesignator = restoreDesignator;
        StepMarkerVisibility = stepMarkerVisibility;
        RefreshLegacyOverlays = refreshLegacyOverlays;
    }
}

internal readonly struct ExternalHudRestorePlan
{
    public readonly bool HideLegacyMarkers;
    public readonly bool HideTargetCaptions;
    public readonly bool HideDesignator;
    public readonly bool HideVelocityVector;

    public ExternalHudRestorePlan(
        bool hideLegacyMarkers,
        bool hideTargetCaptions,
        bool hideDesignator,
        bool hideVelocityVector)
    {
        HideLegacyMarkers = hideLegacyMarkers;
        HideTargetCaptions = hideTargetCaptions;
        HideDesignator = hideDesignator;
        HideVelocityVector = hideVelocityVector;
    }
}

/// <summary>
/// Decides which of the game's HUD parts (target designator, unit markers, captions) the mod drives in external view, and
/// which it hides again when leaving that view.
/// </summary>
internal static class ExternalHudBridgeRules
{
    public static ExternalHudBridgePlan EvaluateActive(
        bool isPhysical3D,
        bool drawUnitMarkers,
        bool ownAircraftThirdPerson,
        bool landingMode,
        bool droveDesignator)
    {
        bool driveDesignator = isPhysical3D && ownAircraftThirdPerson && !landingMode;
        bool restoreDesignator = droveDesignator && isPhysical3D && !driveDesignator;
        bool stepMarkerVisibility = !drawUnitMarkers;
        bool refreshLegacyOverlays = !isPhysical3D;
        return new ExternalHudBridgePlan(
            driveDesignator,
            restoreDesignator,
            stepMarkerVisibility,
            refreshLegacyOverlays);
    }

    public static ExternalHudRestorePlan EvaluateRestore(
        bool isPhysical3D,
        bool drawUnitMarkers,
        bool legacyHudVisible,
        bool droveDesignator)
    {
        return new ExternalHudRestorePlan(
            hideLegacyMarkers: !drawUnitMarkers,
            hideTargetCaptions: isPhysical3D,
            hideDesignator: isPhysical3D && droveDesignator,
            hideVelocityVector: !legacyHudVisible);
    }

    public static bool ShouldBridgeTargetSelect(
        bool activeExternal,
        bool sameCombatHud,
        bool ownAircraftThirdPerson,
        bool drawUnitMarkers)
    {
        return activeExternal && sameCombatHud && ownAircraftThirdPerson && !drawUnitMarkers;
    }
}
