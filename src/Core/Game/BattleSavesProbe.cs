#if !PUBLIC_RELEASE
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;

namespace BoscaliSummer.Core.Game
{
    // Sim hooks (nomodkit tests/ingame/battle-saves.json, "call" op): save a running battle, load it, compare the field.
    public static class BattleSavesProbe
    {
        // { ok, message }
        public static object Save(Dictionary<string, object> args)
        {
            bool ok = BattleSaves.Save(out string message);
            return new Dictionary<string, object> { ["ok"] = ok, ["message"] = message };
        }

        // Loads the newest save. { ok, message }
        public static object LoadNewest(Dictionary<string, object> args)
        {
            string[] saves = BattleSaves.List();
            if (saves.Length == 0) return new Dictionary<string, object> { ["ok"] = false, ["message"] = "no saves" };
            bool ok = BattleSaves.Load(saves[0], out string message);
            return new Dictionary<string, object> { ["ok"] = ok, ["message"] = message };
        }

        // args.kill: how many living map buildings to take down first; args.stir: also give the pilot 1500 score, move
        // every faction's morale by +20 and finish one running objective (so a save has something to carry).
        // { mission, aircraft, vehicles, ships, down (map units down), funds "faction:amount,...", done and running
        //   (objective counts), score (the pilot's), morale "faction:value,...", hp (lowest part of the pilot's aircraft),
        //   ammo (rounds on it), joining (join screen up), prompt (mission prompt pending) }
        public static object Census(Dictionary<string, object> args)
        {
            int kill = args != null && args.TryGetValue("kill", out object k) && int.TryParse(k?.ToString(), out int n) ? n : 0;
            foreach (KeyValuePair<string, Unit> pair in UnitRegistry.customIDLookup.ToArray())
            {
                if (kill <= 0) break;
                if (!(pair.Value is Building) || pair.Value.disabled || !pair.Key.StartsWith(Unit.BUILTIN_UNIT_PREFIX, System.StringComparison.Ordinal)) continue;
                pair.Value.DisableUnit();
                kill--;
            }
            NuclearOption.Networking.Player pilot = GameManager.GetLocalPlayer(out NuclearOption.Networking.Player found) ? found : null;
            Services.ModuleServices.TryGet(out Contracts.IFactionMoraleView moraleView);
            if (args != null && args.ContainsKey("stir"))
            {
                if (pilot != null) pilot.SetScore(1500f);
                if (pilot != null && pilot.Aircraft != null)
                {
                    // 40 points off the last part, 50 rounds out of the first gun.
                    Aircraft own = pilot.Aircraft;
                    own.Damage((byte)(own.damageables.Count - 1), new DamageInfo(0f, 0f, 0f, 40f));
                    foreach (WeaponStation station in own.weaponStations)
                        foreach (Weapon weapon in station.Weapons)
                            if (weapon is Gun gun && gun.ammo > 60) { gun.ammo -= 50; station.AccountAmmo(); goto spent; }
                    spent: ;
                }
                if (moraleView != null)
                    foreach (FactionHQ hq in FactionRegistry.GetAllHQs()) if (hq != null) moraleView.Award(hq.GetInstanceID(), 20f);
                if (MissionManager.Runner != null && MissionManager.Runner.ActiveObjectives.Count > 0)
                    MissionManager.Runner.CompleteObjective(MissionManager.Runner.ActiveObjectives[0]);
            }
            int done = 0, running = 0;
            if (MissionManager.Objectives != null)
                foreach (NuclearOption.SavedMission.Objective objective in MissionManager.Objectives.AllObjectives)
                {
                    if (objective.Status == NuclearOption.SavedMission.ObjectiveStatus.Complete) done++;
                    else if (objective.Status == NuclearOption.SavedMission.ObjectiveStatus.Running) running++;
                }
            string morale = moraleView == null ? "" : string.Join(",", FactionRegistry.GetAllHQs().Where(hq => hq != null && hq.faction != null)
                .Select(hq => hq.faction.factionName + ":" + (moraleView.TryGetMorale(hq.GetInstanceID(), out float m) ? m.ToString("0", CultureInfo.InvariantCulture) : "?")));
            int hp = -1, ammo = -1;
            if (pilot != null && pilot.Aircraft != null)
            {
                hp = 100;
                ammo = 0;
                foreach (DamageablePart part in pilot.Aircraft.damageables)
                    if (part.Damageable is UnitPart p && p != null) hp = Mathf.Min(hp, Mathf.RoundToInt(p.hitPoints));
                foreach (WeaponStation station in pilot.Aircraft.weaponStations)
                    foreach (Weapon weapon in station.Weapons)
                        if (weapon != null) ammo += Mathf.Max(0, BattleSaves.Left(weapon));
            }
            NuclearOption.UI.LeaderboardMenu menu = SceneSingleton<NuclearOption.UI.LeaderboardMenu>.i;
            bool joining = menu != null && menu.gameObject.activeInHierarchy && menu.currentMode == NuclearOption.UI.MenuMode.Join;
            int aircraft = 0, vehicles = 0, ships = 0;
            foreach (Unit unit in UnitRegistry.allUnits)
            {
                if (unit == null || unit.disabled || unit.BuiltIn) continue;
                if (unit is Aircraft) aircraft++;
                else if (unit is GroundVehicle) vehicles++;
                else if (unit is Ship) ships++;
            }
            int down = UnitRegistry.customIDLookup.Count(p =>
                p.Key.StartsWith(Unit.BUILTIN_UNIT_PREFIX, System.StringComparison.Ordinal) && (p.Value == null || p.Value.disabled));
            string funds = string.Join(",", FactionRegistry.GetAllHQs().Where(hq => hq != null && hq.faction != null)
                .Select(hq => hq.faction.factionName + ":" + hq.factionFunds.ToString("0", CultureInfo.InvariantCulture)));
            return new Dictionary<string, object>
            {
                ["mission"] = MissionManager.CurrentMission?.Name, ["aircraft"] = aircraft, ["vehicles"] = vehicles, ["ships"] = ships,
                ["down"] = down, ["funds"] = funds, ["done"] = done, ["running"] = running,
                ["score"] = pilot != null ? Mathf.RoundToInt(pilot.PlayerScore) : -1, ["morale"] = morale,
                ["hp"] = hp, ["ammo"] = ammo, ["joining"] = joining, ["prompt"] = BoscaliMission.PendingMission != null,
            };
        }
    }
}
#endif
