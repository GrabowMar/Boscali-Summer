using System.Collections.Generic;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Command.Domain;
using BoscaliSummer.Features.Command.Presentation;

namespace BoscaliSummer.Features.Command.Runtime;

// What the quick map says beside the map and under the pointer, read from the game a few times a second.
internal sealed partial class MapHoldKey
{
    private const float FieldInterval = .5f;
    private readonly QuickMapReport report = new QuickMapReport();
    private readonly List<Aircraft> wingmen = new List<Aircraft>(8);
    private readonly List<Unit> picked = new List<Unit>(16);
    private readonly string[] weaponNames = new string[QuickRows.Max];
    private readonly int[] weaponAmmo = new int[QuickRows.Max];
    private float nextField;

    /// <summary>The pinned return field, else the nearest friendly airfield that takes a landing.</summary>
    internal Airbase NearestField { get; private set; }

    /// <summary>The last report drawn (tests).</summary>
    internal QuickMapReport Report => report;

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
        return UnitConverter.DistanceReading(Mathf.Sqrt(east * east + north * north)) + " · " + QuickMapText.Bearing(east, north);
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

    private QuickMapReport Collect(DynamicMap map, Aircraft aircraft, bool choosing)
    {
        QuickMapReport r = report;
        r.Clear();
        GameManager.GetLocalPlayer(out Player player);
        FactionHQ hq = map.HQ;
        Vector3 me = Me(aircraft);

        r.NorthUp = view.NorthUp;
        r.Facts = view.NorthUp || aircraft == null ? "North up" : "Heading up";
        if (map.gridLabels != null)
            r.Facts += " · grid " + map.gridLabels.GetGridPosition(new GlobalPosition(me.x, me.y, me.z));
        r.Facts += " · zoom " + QuickMapMath.FormatZoom(view.Zoom);

        if (aircraft != null) Aboard(r, aircraft, me);
        else r.SpawnNote = Grounded(map, choosing, out r.CanChoose);

        if (player != null)
        {
            r.Rank = player.PlayerRank.ToString();
            r.Funds = UnitConverter.ValueReading(player.Allocation);
            r.Score = Mathf.RoundToInt(player.PlayerScore).ToString();
        }
        Wingmen(r, me);
        War(r, hq);
        Selection(r, map, aircraft, me);
        Orders(r, hq);
        News(r);
        return r;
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

    private void Aboard(QuickMapReport r, Aircraft aircraft, Vector3 me)
    {
        r.AircraftName = aircraft.definition != null ? aircraft.definition.unitName : aircraft.unitName;
        r.Fuel = AircraftReadout.Fuel(aircraft);

        float sum = 0f;
        int parts = 0;
        bool lost = false, leak = false, fire = false;
        for (int i = 0; aircraft.partLookup != null && i < aircraft.partLookup.Count; i++)
        {
            UnitPart part = aircraft.partLookup[i];
            if (part == null) continue;
            parts++;
            if (part.IsDetached()) lost = true;
            else sum += Mathf.Clamp01(part.hitPoints / 100f);
        }
        r.Airframe = parts > 0 ? sum / parts : 1f;
        List<FuelTank> tanks = aircraft.GetFuelTanks();
        for (int i = 0; tanks != null && i < tanks.Count; i++)
        {
            if (tanks[i] == null) continue;
            leak |= tanks[i].isLeaking || tanks[i].ruptured;
            fire |= tanks[i].onFire;
        }
        r.Condition = QuickMapText.Condition(leak, fire, lost);
        Loadout(r, aircraft);

        Airbase field = NearestField;
        if (field == null || field.center == null) return;
        GlobalPosition at = field.center.GlobalPosition();
        r.Nav.Add(field == returnField ? "Return field" : "Nearest airfield", Away(me, at.x, at.z));
        r.Nav.Add(MfdAirbaseFormatter.Format(field));
    }

    private void Loadout(QuickMapReport r, Aircraft aircraft)
    {
        int kinds = 0;
        for (int i = 0; aircraft.weaponStations != null && i < aircraft.weaponStations.Count; i++)
        {
            WeaponStation station = aircraft.weaponStations[i];
            if (station == null || station.WeaponInfo == null) continue;
            CargoStationRead.ReadAmmo(station, out int ammo, out int max);
            if (max <= 0) continue;
            string name = station.WeaponInfo.weaponName;
            int k = 0;
            while (k < kinds && weaponNames[k] != name) k++;
            if (k == kinds)
            {
                if (kinds == weaponNames.Length) continue;
                weaponNames[kinds] = name;
                weaponAmmo[kinds++] = 0;
            }
            weaponAmmo[k] += ammo;
        }
        for (int k = 0; k < kinds; k++)
            r.Loadout.Add(weaponNames[k], weaponAmmo[k].ToString(), weaponAmmo[k] == 0 ? AvState.Danger : AvState.Inert);

        CountermeasureManager manager = aircraft.countermeasureManager;
        if (manager == null || manager.countermeasureStations == null) return;
        foreach (var station in manager.countermeasureStations)
            if (station != null && station.maxAmmo > 0)
                r.Loadout.Add(station.displayName, station.ammo.ToString(), station.ammo == 0 ? AvState.Danger : AvState.Inert);
    }

    private void Wingmen(QuickMapReport r, Vector3 me)
    {
        if (WingRosterState.Count == 0) return;
        WingRosterState.ResolveAircraft(wingmen);
        foreach (Aircraft member in wingmen)
        {
            if (member == null || member.disabled) continue;
            GlobalPosition at = member.GlobalPosition();
            r.Wing.Add(Named(member), Away(me, at.x, at.z));
        }
    }

    // Both sides by what every player can see: score, airfields held on the map, players on the scoreboard.
    private static void War(QuickMapReport r, FactionHQ hq)
    {
        FactionHQ mine = hq, theirs = null;
        foreach (FactionHQ other in FactionRegistry.GetAllHQs())
        {
            if (other == null || other.faction == null || other == mine) continue;
            if (mine == null) mine = other;
            else if (theirs == null && !FactionPeace.Between(mine.faction.factionName, other.faction.factionName) &&
                     FieldsHeld(other) > 0) theirs = other;
        }
        if (mine == null || mine.faction == null) return;
        r.Side = mine.faction.factionName;
        r.Enemy = theirs != null ? theirs.faction.factionName : null;
        r.War("Score", Mathf.RoundToInt(mine.factionScore).ToString(), theirs != null ? Mathf.RoundToInt(theirs.factionScore).ToString() : "");
        r.War("Airfields", FieldsHeld(mine).ToString(), theirs != null ? FieldsHeld(theirs).ToString() : "");
        r.War("Players", mine.GetPlayers(false).Count.ToString(), theirs != null ? theirs.GetPlayers(false).Count.ToString() : "");

        MissionManager mission = NetworkSceneSingleton<MissionManager>.i;
        if (mission == null) return;
        string nukes = mission.currentEscalation >= mission.strategicThreshold ? "Strategic weapons released"
            : mission.currentEscalation >= mission.tacticalThreshold ? "Tactical weapons released" : "No nuclear weapons yet";
        r.WarNote = "Mission " + QuickMapText.Clock(mission.MissionTime) + " · " + nukes;
    }

    private static int FieldsHeld(FactionHQ hq)
    {
        int n = 0;
        foreach (Airbase field in hq.GetAirbases())
            if (field != null && !field.disabled) n++;
        return n;
    }

    private void Selection(QuickMapReport r, DynamicMap map, Aircraft aircraft, Vector3 me)
    {
        picked.Clear();
        if (aircraft != null && aircraft.weaponManager != null)
        {
            List<Unit> list = aircraft.weaponManager.GetTargetList();
            for (int i = 0; list != null && i < list.Count; i++)
                if (list[i] != null && !list[i].disabled) picked.Add(list[i]);
        }
        else if (map.selectedIcons != null)
            foreach (MapIcon icon in map.selectedIcons)
                if (icon is UnitMapIcon u && u.unit != null && !u.unit.disabled) picked.Add(u.unit);
        if (picked.Count == 0) return;

        Unit first = picked[0];
        r.Target = Named(first);
        r.CanClear = true;
        r.TargetFacts.Add("Side", SideWord(map, first.NetworkHQ, out AvState side), side);
        if (Known(map, first, out Vector3 at))
        {
            float east = at.x - me.x, north = at.z - me.z;
            r.TargetFacts.Add("Range", UnitConverter.DistanceReading(Mathf.Sqrt(east * east + north * north)));
            r.TargetFacts.Add("Bearing", QuickMapText.Bearing(east, north));
        }
        if (first is Aircraft && Accurate(map, first))
            r.TargetFacts.Add("Altitude", UnitConverter.AltitudeReading(first.radarAlt));
        for (int i = 1; i < picked.Count && i < 3; i++)
            r.TargetFacts.Add("Also " + picked[i].unitName, Known(map, picked[i], out Vector3 other)
                ? UnitConverter.DistanceReading(Vector2.Distance(new Vector2(other.x, other.z), new Vector2(me.x, me.z))) : "");
        if (picked.Count > 3) r.TargetFacts.Add("and " + (picked.Count - 3) + " more");
    }

    private static void Orders(QuickMapReport r, FactionHQ hq)
    {
        if (MissionState.TryReadDashboard(out MissionDashboardStatus match))
        {
            if (!string.IsNullOrWhiteSpace(match.Objective)) r.Orders.Add(match.Objective.Trim());
            if (match.HasTimer) r.Orders.Add("Time left", QuickMapText.Clock(match.RemainingSeconds));
        }
        if (GameAccess.TryGetActiveObjectives(hq, out List<NuclearOption.SavedMission.Objective> active))
        {
            int shown = 0;
            foreach (var objective in active)
            {
                if (shown == 3 || objective?.SavedObjective == null || objective.SavedObjective.Hidden ||
                    objective.Status == NuclearOption.SavedMission.ObjectiveStatus.Complete ||
                    objective.CompletePercent >= .999f || string.IsNullOrWhiteSpace(objective.SavedObjective.DisplayName))
                    continue;
                r.Orders.Add(objective.SavedObjective.DisplayName.Trim(),
                    objective.CompletePercent > .005f ? QuickMapText.Percent(objective.CompletePercent) : "");
                shown++;
            }
        }
        int sides = 0;
        foreach (SecondaryObjectiveView side in SecondaryObjectivesState.Objectives)
        {
            if (side == null || !side.IsActive || side.IsComplete) continue;
            r.Orders.Add(side.Title, QuickMapText.Percent(side.Progress));
            if (++sides == 2) break;
        }
        if (hq != null && hq.faction != null && TheaterState.TryGetMainEffort(hq.faction.factionName, out string effort) &&
            !string.IsNullOrWhiteSpace(effort))
            r.Orders.Add("Main effort", effort);
    }

    private static void News(QuickMapReport r)
    {
        IReadOnlyList<TacticalLogEntry> log = TacticalLog.Entries;
        for (int i = 0; i < log.Count && i < 4; i++)
            r.Events.Add(log[i].Stamp + "  " + log[i].Text);
    }
}
