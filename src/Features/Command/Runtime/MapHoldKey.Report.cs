using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Command.Domain;
using BoscaliSummer.Features.Command.Presentation;

namespace BoscaliSummer.Features.Command.Runtime;

// What the quick map says under the pointer and on its buttons, and the airfield it points you back to.
internal sealed partial class MapHoldKey
{
    private const float FieldInterval = .5f;
    private float nextField;

    /// <summary>The pinned return field, else the nearest friendly airfield that takes a landing.</summary>
    internal Airbase NearestField { get; private set; }

    private void ForgetNearestField()
    {
        NearestField = null;
        nextField = 0f;
    }

    private void SampleField(Aircraft aircraft)
    {
        if (aircraft == null || aircraft.NetworkHQ == null)
        {
            NearestField = null;
            return;
        }
        if (Time.unscaledTime < nextField) return;
        nextField = Time.unscaledTime + FieldInterval;
        Airbase found = ReturnField(aircraft.NetworkHQ);
        if (found == null)
        {
            var query = new RunwayQuery { RunwayType = RunwayQueryType.Landing, MinSize = 0f, LandingSpeed = 0f, TailHook = false };
            found = aircraft.NetworkHQ.GetNearestAirbase(aircraft.transform.position, query);
        }
        NearestField = found;
    }

    private static Vector3 Me(Aircraft aircraft)
    {
        CameraStateManager cameras = SceneSingleton<CameraStateManager>.i;
        return aircraft != null ? aircraft.GlobalPosition().AsVector3()
            : cameras != null ? cameras.transform.position.ToGlobalPosition().AsVector3() : Vector3.zero;
    }

    /// <summary>"12km · 045°" from where you are to a ground point.</summary>
    private static string Away(Vector3 from, float x, float z)
    {
        float east = x - from.x, north = z - from.z;
        return UnitConverter.DistanceReading(Mathf.Sqrt(east * east + north * north)) + " · " + QuickMapMath.Bearing(east, north);
    }

    // The position the side knows, which is where the map draws the symbol: never more than that.
    private static bool Known(DynamicMap map, Unit unit, out Vector3 at)
    {
        at = default;
        if (unit == null || !map.iconLookup.TryGetValue(unit, out UnitMapIcon icon) || icon == null ||
            map.mapDisplayFactor <= 0f) return false;
        at = icon.globalPosition / map.mapDisplayFactor;
        return true;
    }

    private static bool Accurate(DynamicMap map, Unit unit) =>
        unit.NetworkHQ == null || map.HQ == null || unit.NetworkHQ == map.HQ ||
        map.HQ.IsTargetPositionAccurate(unit, 20f);

    private static string Named(Unit unit) =>
        unit is Aircraft a && a.Player != null
            ? unit.unitName + " · " + a.Player.GetDisplayName(PlayerNameContext.Other)
            : unit.unitName;

    private static string SideWord(DynamicMap map, FactionHQ hq, out AvState state)
    {
        if (hq == null) { state = AvState.Inert; return "Neutral"; }
        if (map.HQ == null) { state = AvState.Inert; return hq.faction.factionName; }
        bool own = hq == map.HQ;
        state = own ? AvState.Info : AvState.Danger;
        return own ? "Friendly" : FactionPeace.Between(map.HQ.faction.factionName, hq.faction.factionName) ? "Ally" : "Hostile";
    }

    private void Describe(DynamicMap map, UnitMapIcon unit, AirbaseMapIcon field, out string name, out string line,
        out string more, out Color tone)
    {
        Aircraft own = Flown();
        Vector3 me = Me(own);
        name = line = more = "";
        FactionHQ side = null;
        if (unit != null)
        {
            Unit u = unit.unit;
            side = u.NetworkHQ;
            name = Named(u);
            line = SideWord(map, side, out _);
            if (own != null && u == own) line = "You";
            else if (Known(map, u, out Vector3 at)) line += " · " + Away(me, at.x, at.z);
            if (u is Aircraft && Accurate(map, u))
                more = "Altitude " + UnitConverter.AltitudeReading(u.radarAlt) + " · " + UnitConverter.SpeedReading(u.speed);
            else if (u is Aircraft) more = "Last seen position";
        }
        else if (field != null && field.airbase != null)
        {
            Airbase a = field.airbase;
            side = a.CurrentHQ;
            name = MfdAirbaseFormatter.Format(a);
            line = SideWord(map, side, out _);
            if (a.center != null)
            {
                GlobalPosition at = a.center.GlobalPosition();
                line += " · " + Away(me, at.x, at.z);
            }
            more = FieldHint(map, a, own);
        }
        tone = side == null || map.HQ == null ? AvInk.Ink : side == map.HQ ? AvInk.Friendly : AvInk.Hostile;
    }

    private string FieldHint(DynamicMap map, Airbase field, Aircraft own)
    {
        if (map.HQ == null) return "";
        AirfieldUse use = AirfieldState.Use(field, map.HQ);
        if (Choosing(map))
            return AirfieldLook.Usable(use) ? "Click to start here" : "No start here: " + AirfieldLook.Why(use);
        if (own == null || field.CurrentHQ != own.NetworkHQ) return "";
        return field == returnField ? "Return field · click to clear" : "Click to set as return field";
    }

    private static string Grounded(DynamicMap map, bool choosing, out bool canChoose)
    {
        canChoose = false;
        if (GameManager.GetLocalPilotDismounted(out _)) return "You have ejected.";
        if (OnFootState.Walking) return "You are on foot.";
        if (map.HQ == null) return "Spectating. Click a unit to follow it.";
        if (GameManager.gameResolution == GameResolution.Defeat) return "Mission failed: no spawn points.";
        if (!choosing) return "Waiting for your aircraft.";
        GameplayUI ui = SceneSingleton<GameplayUI>.i;
        Airbase home = ui != null ? ui.homeAirbase : null;
        // The game's spawn panel drops such a field, so Choose aircraft must not offer it.
        if (home == null || home.CurrentHQ != map.HQ || home.UnitDestroyed() || home.GetAvailableAircraft().Count == 0)
            return "Click one of your airfields to choose where to start.";
        canChoose = true;
        return "Starting at " + MfdAirbaseFormatter.Format(home) + ".";
    }

    private static bool HasSelection(DynamicMap map, Aircraft aircraft) =>
        aircraft != null && aircraft.weaponManager != null
            ? aircraft.weaponManager.GetTargetList()?.Count > 0
            : map.selectedIcons?.Count > 0;
}
