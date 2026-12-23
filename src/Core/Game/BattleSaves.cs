using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using NuclearOption.SavedMission.Outcomes;
using UnityEngine;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Core.Game
{
    /// <summary>The game has no mid-mission save, but a mission file can describe a whole world. A battle save is the
    /// running mission written back as a mission file with the live units in it, plus a "boscaliSave" block for what a
    /// mission file cannot hold (funds, score, captured airbases, destroyed map buildings). Loading starts that file the
    /// way the pause menu's Restart does and applies the block once the mission runs.</summary>
    // shortcut: missiles in flight, detached parts, cargo and troop loads, and the state of modules that have not
    // registered (see Register) are not saved; upgrade when a save has to resume a battle exactly.
    internal static class BattleSaves
    {
        private const string Stamp = BattleSaveFiles.Stamp;
        private static readonly BattleSaveFiles Files = new BattleSaveFiles();

        private static Group group;
        private static Mission savedMission;
        private static float savedAt;

        internal static string Folder => Path.Combine(Paths.ConfigPath, "BoscaliSummer", "saves");

        /// <summary>Seconds of the running battle that no save holds. Single player, where mission time is level time and
        /// stops while paused.</summary>
        internal static float Unsaved
        {
            get
            {
                float now = Time.timeSinceLevelLoad;
                return ReferenceEquals(savedMission, MissionManager.CurrentMission) && now >= savedAt ? now - savedAt : now;
            }
        }

        /// <summary>Null when a battle can be saved or loaded now, else why not.</summary>
        internal static string Blocked =>
            GameManager.gameState != GameState.SinglePlayer ? "Battle saves work in single player only." :
            !MissionManager.IsRunning || !GameAccess.IsServer() ? "No battle is running." : null;

        /// <summary>Save keys, newest first. A key is the file name: time stamp, then the mission name.</summary>
        internal static string[] List()
        {
            try
            {
                return Directory.Exists(Folder)
                    ? Directory.GetFiles(Folder, "*.json").Select(Path.GetFileNameWithoutExtension)
                        .OrderByDescending(k => k, StringComparer.Ordinal).ToArray()
                    : Array.Empty<string>();
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                ModLog.WarnOnce("BattleSaves.List", error);
                return Array.Empty<string>();
            }
        }

        internal static string Title(string key) => key.Length > Stamp.Length + 1 ? key.Substring(Stamp.Length + 1) : key;

        internal static string When(string key) =>
            key.Length > Stamp.Length ? key.Substring(0, 10) + "  " + key.Substring(11, 5).Replace('.', ':') : "";

        private static string FileOf(string key) =>
            !string.IsNullOrEmpty(key) && Path.GetFileName(key) == key ? Path.Combine(Folder, key + ".json") : null;

        private static readonly Newtonsoft.Json.JsonSerializer Json = Newtonsoft.Json.JsonSerializer.Create(NewtonsoftHelper.Default);

        private static readonly Dictionary<string, (Func<JToken> Capture, Action<JToken> Restore)> parts =
            new Dictionary<string, (Func<JToken>, Action<JToken>)>(StringComparer.Ordinal);

        internal static bool IsSave(Mission mission) =>
            group != null && mission != null && mission.LoadKey.HasValue && ReferenceEquals(mission.LoadKey.Value.Group, group);

        /// <summary>The Boscali systems that were switched off when this save was made; null when it is not a save or is an
        /// older one that did not record them.</summary>
        internal static string[] ModulesOff(Mission mission) =>
            IsSave(mission) && State(mission.LoadKey.Value.Key)?["off"] is JToken off ? MissionProfile.Parse((string)off) : null;

        /// <summary>A module's own state in a save. Both callbacks run on the host only: capture when the player saves,
        /// restore once after a saved battle has started (never per frame). Returns the undo for <c>context.OnTeardown</c>.</summary>
        internal static Action Register(string key, Func<JToken> capture, Action<JToken> restore)
        {
            parts[key] = (capture, restore);
            return () => parts.Remove(key);
        }

        /// <summary>Raised on the host just before a save looks at the units on the map.</summary>
        internal static event Action Saving;

        internal static bool Save(out string message)
        {
            message = Blocked;
            if (message != null) return false;
            try
            {
                Saving?.Invoke();
                var clock = System.Diagnostics.Stopwatch.StartNew();
                Mission live = MissionManager.CurrentMission;
                // One pass over the mission into a JSON tree that is then edited in place: no typed deep copy, no re-parse.
                JObject root = JObject.FromObject(live, Json);
                var seen = new HashSet<Unit>();
                var names = new HashSet<string>(StringComparer.Ordinal);
                var gone = new HashSet<string>(StringComparer.Ordinal);
                var alive = new Dictionary<string, Unit>(StringComparer.Ordinal);
                JArray aircraft = List(root, "aircraft"), vehicles = List(root, "vehicles"), ships = List(root, "ships");
                Sync(live.aircraft, aircraft, seen, names, gone, alive);
                Sync(live.vehicles, vehicles, seen, names, gone, alive);
                Sync(live.ships, ships, seen, names, gone, alive);
                Sync(live.buildings, List(root, "buildings"), seen, names, gone, alive);
                // An objective or outcome that names a unit the save dropped would flag a load error; a "destroy" objective left
                // with no targets completes on load, which is what happened.
                if (gone.Count > 0) { Forget(root["objectives"], gone); Forget(root["outcomes"], gone); }

                int added = 0;
                foreach (Unit unit in UnitRegistry.allUnits)
                {
                    if (unit == null || unit.disabled || unit.BuiltIn || unit.definition == null || !seen.Add(unit)) continue;
                    string name = unit.UniqueName;
                    if (name != null && Array.Exists(ModuleOwned, prefix => name.StartsWith(prefix, StringComparison.Ordinal))) continue;
                    if (string.IsNullOrEmpty(name) || !names.Add(name)) names.Add(name = "bs_save_" + unit.persistentID.Id);
                    SavedUnit saved;
                    JArray list;
                    if (unit is Aircraft plane)
                    {
                        var a = new SavedAircraft(name) { playerControlled = plane.Player != null, liveryKey = plane.LiveryKey };
                        if (plane.Networkloadout != null)
                            a.savedLoadout = new SavedLoadout { Selected = plane.Networkloadout.mounts.Select(SavedMount.FromMount).ToList() };
                        saved = a;
                        list = aircraft;
                    }
                    else if (unit is GroundVehicle) { saved = new SavedVehicle(name); list = vehicles; }
                    else if (unit is Ship) { saved = new SavedShip(name); list = ships; }
                    else continue;   // buildings raised at runtime belong to the module that raised them; missiles and pilots are dropped
                    saved.type = unit.definition.jsonKey;
                    JObject entry = JObject.FromObject(saved, Json);
                    Write(entry, unit);
                    list.Add(entry);
                    alive[name] = unit;
                    added++;
                }

                LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
                if (level != null && root["environment"] is JObject environment) environment["timeOfDay"] = level.timeOfDay;

                var funds = new JObject();
                var scores = new JObject();
                foreach (FactionHQ hq in FactionRegistry.GetAllHQs())
                {
                    if (hq == null || hq.faction == null) continue;
                    funds[hq.faction.factionName] = hq.factionFunds;
                    scores[hq.faction.factionName] = hq.factionScore;
                    // The mission still lists its opening stock: the depots would put that army on the field a second time.
                    foreach (JObject side in List(root, "factions").Children<JObject>())
                        if ((string)side["factionName"] == hq.faction.factionName)
                            side["supplies"] = JArray.FromObject(
                                hq.AircraftSupply.Select(s => new UnitCount(s.Key.jsonKey, s.Value.Count)).Concat(
                                hq.VehicleSupply.Select(s => new UnitCount(s.Key.jsonKey, s.Value.Count))), Json);
                }
                var bases = new JObject();
                foreach (KeyValuePair<string, Airbase> pair in FactionRegistry.airbaseLookup)
                    if (pair.Value != null)
                        bases[pair.Key] = pair.Value.CurrentHQ != null ? pair.Value.CurrentHQ.faction.factionName : "";
                var dead = new JArray();
                foreach (KeyValuePair<string, Unit> pair in UnitRegistry.uniqueNameLookup)
                    if (!pair.Key.StartsWith(Unit.BUILTIN_UNIT_PREFIX, StringComparison.Ordinal)) continue;
                    else if (pair.Value == null || pair.Value.disabled) dead.Add(pair.Key);
                    else alive[pair.Key] = pair.Value;
                // Health and ammunition, only for units that are not whole: most of a battlefield is, so this stays small.
                var worn = new JObject();
                foreach (KeyValuePair<string, Unit> pair in alive)
                    if (Status(pair.Value) is JObject status) worn[pair.Key] = status;
                JArray done = new JArray(), running = new JArray();
                if (MissionManager.Objectives != null)
                    foreach (Objective objective in MissionManager.Objectives.AllObjectives)
                    {
                        string name = objective?.SavedObjective?.UniqueName;
                        if (string.IsNullOrEmpty(name) || objective.Status == ObjectiveStatus.NotStarted) continue;
                        (objective.Status == ObjectiveStatus.Complete ? done : running).Add(name);
                    }
                JObject pilot = null;
                if (GameManager.GetLocalPlayer(out Player player) && player != null)
                    pilot = new JObject
                    {
                        ["score"] = player.PlayerScore, ["rank"] = player.PlayerRank, ["allocation"] = player.Allocation,
                        ["faction"] = player.HQ != null && player.HQ.faction != null ? player.HQ.faction.factionName : null,
                    };
                var modules = new JObject();
                foreach (KeyValuePair<string, (Func<JToken> Capture, Action<JToken> Restore)> part in parts)
                {
                    // One module failing to describe itself must not cost the player the save.
                    try { if (part.Value.Capture() is JToken token) modules[part.Key] = token; }
                    catch (Exception error) { PatchGuard.Report("BattleSaves.Capture." + part.Key, error); }
                }
                root[BattleSaveFiles.StateKey] = new JObject
                {
                    ["mission"] = live.Name, ["funds"] = funds, ["scores"] = scores, ["bases"] = bases, ["dead"] = dead,
                    ["done"] = done, ["running"] = running, ["pilot"] = pilot, ["modules"] = modules,
                    ["off"] = MissionProfile.DisabledList, ["units"] = worn,
                };

                string path = Files.Publish(Folder, DateTime.Now, live.Name, root);
                savedMission = live;
                savedAt = Time.timeSinceLevelLoad;
                int units = aircraft.Count + vehicles.Count + ships.Count;
                message = "Battle saved: " + units + " units, " + dead.Count + " map buildings down.";
                Plugin.Logger?.LogInfo("[Saves] " + path + ": " + units + " units (" + added + " raised in play), " + dead.Count +
                    " map units down, " + worn.Count + " damaged or spent, " + modules.Count + " module states, " + clock.ElapsedMilliseconds + " ms.");
                return true;
            }
            catch (Exception error)
            {
                Plugin.Logger?.LogWarning("[Saves] Save failed: " + error);
                message = "Save failed. See the BepInEx log.";
                return false;
            }
        }

        private static JArray List(JObject root, string name)
        {
            if (!(root[name] is JArray list)) root[name] = list = new JArray();
            return list;
        }

        /// <summary>Entries of a mission list that took the field: the dead leave the save, the living are written where they stand.
        /// An entry that never spawned (an objective still owes it) stays as the mission wrote it.</summary>
        private static void Sync<T>(List<T> live, JArray saved, HashSet<Unit> seen, HashSet<string> names, HashSet<string> gone,
            Dictionary<string, Unit> alive) where T : SavedUnit
        {
            for (int i = System.Math.Min(live.Count, saved.Count) - 1; i >= 0; i--)
            {
                string name = live[i].UniqueName;
                if (string.IsNullOrEmpty(name)) continue;
                names.Add(name);
                if (!UnitRegistry.TryGetUnit(name, out Unit unit, includeDestroyed: true))
                {
                    if (LeftOut(live[i])) { saved.RemoveAt(i); gone.Add(name); }
                    continue;
                }
                if (unit != null && !unit.disabled)
                {
                    seen.Add(unit);
                    alive[name] = unit;
                    if (!unit.BuiltIn && saved[i] is JObject entry) Write(entry, unit);
                }
                // A map unit's entry is an override, not the unit: it stays, and the "dead" list takes the unit down on load.
                else if (!name.StartsWith(Unit.BUILTIN_UNIT_PREFIX, StringComparison.Ordinal))
                {
                    saved.RemoveAt(i);
                    gone.Add(name);
                }
            }
        }

        /// <summary>An objective can pick one of several spawns at random, and loading runs all spawns of a finished one. True for a
        /// unit that was not picked and that no unfinished objective can still bring in.</summary>
        private static bool LeftOut(SavedUnit unit)
        {
            bool finished = false;
            if (MissionManager.Objectives == null) return false;
            foreach (Objective objective in MissionManager.Objectives.AllObjectives)
                foreach (Outcome outcome in objective.Outcomes)
                    if (outcome is SpawnUnitOutcome spawn && spawn.UnitsToSpawn.Contains(unit))
                        if (objective.Status == ObjectiveStatus.Complete) finished = true;
                        else return false;
            return finished;
        }

        // Units a Boscali module (or a boss side that will not exist on load) raises and tracks itself: saved as plain
        // units they would come back unowned and the module would raise a second set beside them.
        private static readonly string[] ModuleOwned =
        {
            "BoscaliSummer:", "SEA#", "HELL:", "FALLEN-ACE", "GIGAFLY-",
            "HQ - Gen. ", "HQ Air - Gen. ", "BS_WAR_CONVOY_",
            SupportFrontState.TruckPrefix, SupportFrontState.DefenderPrefix, SupportFrontState.SofPrefix,
        };

        private static void Forget(JToken node, HashSet<string> gone)
        {
            if (node is JArray array)
            {
                for (int i = array.Count - 1; i >= 0; i--)
                    if (array[i].Type == JTokenType.String) { if (gone.Contains((string)array[i])) array.RemoveAt(i); }
                    else Forget(array[i], gone);
            }
            else if (node is JObject item)
                foreach (KeyValuePair<string, JToken> pair in item) Forget(pair.Value, gone);
        }

        private static void Write(JObject saved, Unit unit)
        {
            saved["globalPosition"] = JToken.FromObject(unit.GlobalPosition(), Json);
            saved["rotation"] = JToken.FromObject(unit.transform.rotation, Json);
            if (unit.NetworkHQ != null) saved["faction"] = unit.NetworkHQ.faction.factionName;
            if (unit is Aircraft plane)
            {
                saved["fuel"] = plane.GetFuelLevel();
                saved["startingSpeed"] = plane.rb != null ? plane.rb.linearVelocity.magnitude : 0f;
            }
        }

        // Rounds a weapon still holds, or -1 for kinds a save does not carry (cargo, troops, sling loads).
        internal static int Left(Weapon weapon) =>
            weapon is MountedMissile ? weapon.GetAmmoLoaded() : weapon is Gun || weapon is MissileLauncher ? weapon.GetAmmoTotal() : -1;

        /// <summary>What a mission file cannot say about a unit: parts below full health ("hp", by part index) and, when any weapon
        /// is below its full load, every station's rounds ("ammo", by station then weapon). Null for a whole unit.</summary>
        private static JObject Status(Unit unit)
        {
            JObject status = null, hp = null;
            for (int i = 0; i < unit.damageables.Count; i++)
                if (!unit.damageables[i].Removed && unit.damageables[i].Damageable is UnitPart part && part != null && part.hitPoints < 99.5f)
                    (hp = hp ?? new JObject())[i.ToString()] = Mathf.Round(part.hitPoints * 10f) / 10f;
            if (hp != null) status = new JObject { ["hp"] = hp };

            List<WeaponStation> stations = unit.weaponStations;
            bool spent = false;
            if (stations != null)
                foreach (WeaponStation station in stations)
                    foreach (Weapon weapon in station.Weapons)
                        spent |= weapon != null && Left(weapon) >= 0 && Left(weapon) < weapon.GetFullAmmo();
            if (!spent) return status;
            var ammo = new JArray();
            foreach (WeaponStation station in stations)
            {
                var row = new JArray();
                foreach (Weapon weapon in station.Weapons) row.Add(weapon != null ? Left(weapon) : -1);
                ammo.Add(row);
            }
            (status = status ?? new JObject())["ammo"] = ammo;
            return status;
        }

        /// <summary>Wears a freshly spawned unit down to what the save recorded. False when the unit is not on the field (yet).</summary>
        private static bool Wear(string name, JObject status)
        {
            if (!UnitRegistry.TryGetUnit(name, out Unit unit) || unit == null || unit.disabled) return false;
            if (status["hp"] is JObject hp)
                foreach (KeyValuePair<string, JToken> pair in hp)
                {
                    if (!int.TryParse(pair.Key, out int i) || i < 0 || i >= unit.damageables.Count || i >= byte.MaxValue ||
                        !(unit.damageables[i].Damageable is UnitPart part) || part == null) continue;
                    float loss = part.hitPoints - (float)pair.Value;
                    // The game's own damage message, already netted of armour: no kill credit, and the smoke and scars follow.
                    if (loss > 0.5f) unit.Damage(new DamageableIndex(i), new DamageInfo(0f, 0f, 0f, loss));
                }
            if (status["ammo"] is JArray ammo && unit.weaponStations != null)
                for (int s = 0; s < ammo.Count && s < unit.weaponStations.Count; s++)
                {
                    WeaponStation station = unit.weaponStations[s];
                    if (!(ammo[s] is JArray row)) continue;
                    int firstLoaded = -1;
                    for (int w = 0; w < row.Count && w < station.Weapons.Count; w++)
                    {
                        Weapon weapon = station.Weapons[w];
                        int left = (int)row[w];
                        if (weapon == null || left < 0 || left >= Left(weapon)) { if (firstLoaded < 0 && left != 0) firstLoaded = w; continue; }
                        if (weapon is MountedMissile missile)
                        {
                            // What firing leaves behind, without the launch: Rearm undoes exactly this.
                            missile.fired = true;
                            missile.ammo = 0;
                            missile.gameObject.SetActive(false);
                            if (missile.hardpoint != null)
                            {
                                missile.hardpoint.ModifyMass(-missile.info.massPerRound);
                                if (missile.mount != null)
                                {
                                    missile.hardpoint.ModifyDrag(-missile.mount.GetDragPerRound());
                                    missile.hardpoint.ModifyRCS(-missile.mount.GetRCSPerRound());
                                }
                            }
                        }
                        else if (weapon is Gun gun)
                        {
                            if (gun.hardpoint != null) gun.hardpoint.ModifyMass(gun.info.massPerRound * (left - gun.ammo));
                            gun.ammo = left;
                            gun.bulletsLoaded = Mathf.Min(gun.bulletsLoaded, left);
                            if (gun.maxMagazines > 0 && gun.magazineCapacity > 0) gun.magazines = Mathf.Min(gun.magazines, left / gun.magazineCapacity);
                        }
                        else weapon.ammo = left;
                        if (firstLoaded < 0 && left != 0) firstLoaded = w;
                    }
                    // A station fires its mounts in order from this index.
                    if (station.Weapons.Count > 0 && station.Weapons[0] is MountedMissile)
                        station.weaponIndex = firstLoaded < 0 ? station.Weapons.Count : firstLoaded;
                    station.AccountAmmo();
                    station.Updated();
                }
            return true;
        }

        internal static bool Delete(string key)
        {
            try
            {
                return Files.Delete(FileOf(key));
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                Plugin.Logger?.LogWarning("[Saves] Could not delete " + key + ": " + error.Message);
                return false;
            }
        }

        /// <summary>Leaves the running battle and starts the saved one. False with a reason when it cannot.</summary>
        internal static bool Load(string key, out string message)
        {
            message = Blocked;
            if (message != null) return false;
            JObject state = State(key, refresh: true);
            if (state == null) { message = "That save cannot be read."; return false; }
            group = group ?? new Group();
            var missionKey = new MissionKey(key, (string)state["mission"] ?? Title(key), null, group);
            if (!MissionSaveLoad.TryLoad(missionKey, out Mission mission, out string error))
            {
                Plugin.Logger?.LogWarning("[Saves] Could not load " + key + ": " + error);
                message = "That save cannot be loaded. See the BepInEx log.";
                return false;
            }
            Start(mission).Forget();
            message = "Loading " + Title(key) + "...";
            return true;
        }

        // The steps of MissionManager.RestartMission, with the saved mission in place of a reload of the current one.
        private static async UniTaskVoid Start(Mission mission)
        {
            LoadingScreen screen = LoadingScreen.GetLoadingScreen();
            try
            {
                screen.ShowLoadingScreen();
                screen.SetProgressRange(0f, 0.3f);
                TimeScaleManager.Scale = 0f;
                await NetworkManagerNuclearOption.i.StopAsync(setDisconnectReason: true);
                await UniTask.Yield();
                MissionManager.SetMission(mission, checkIfSame: false);
                UniTask host = NetworkManagerNuclearOption.i.StartHostAsync(new HostOptions(SocketType.Offline, GameState.SinglePlayer, mission.MapKey));
                screen.SetProgressRange(0.3f, 1f);
                await host;
            }
            catch (Exception error) { PatchGuard.Report("BattleSaves.Load", error); }
            finally { screen.HideLoadingScreen(); }
        }

        private static JObject State(string key, bool refresh = false)
        {
            try
            {
                return Files.ReadState(FileOf(key), refresh);
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is Newtonsoft.Json.JsonException)
            {
                Plugin.Logger?.LogWarning("[Saves] Could not read " + key + ": " + error.Message);
                return null;
            }
        }

        /// <summary>Called as a mission's scene comes up (also on the pause menu's Restart of a loaded save).</summary>
        internal static void OnSceneLoaded(Mission mission)
        {
            if (group == null || mission == null || !mission.LoadKey.HasValue || !ReferenceEquals(mission.LoadKey.Value.Group, group)) return;
            Apply(mission, mission.LoadKey.Value.Key).Forget();
        }

        private static async UniTaskVoid Apply(Mission mission, string key)
        {
            try
            {
                await UniTask.DelayFrame(5);   // the mission's own start sets funds and spawns its units first
                if (!ReferenceEquals(MissionManager.CurrentMission, mission) || !MissionManager.IsRunning || !GameAccess.IsServer()) return;
                JObject state = State(key);
                if (state == null) return;

                foreach (FactionHQ hq in FactionRegistry.GetAllHQs())
                {
                    if (hq == null || hq.faction == null) continue;
                    string faction = hq.faction.factionName;
                    if (state["funds"]?[faction] != null) hq.SetFunds((float)state["funds"][faction]);
                    if (state["scores"]?[faction] != null) hq.SetScore((float)state["scores"][faction]);
                }
                if (state["bases"] is JObject bases)
                    foreach (KeyValuePair<string, JToken> pair in bases)
                    {
                        if (!FactionRegistry.airbaseLookup.TryGetValue(pair.Key, out Airbase airbase) || airbase == null) continue;
                        string owner = (string)pair.Value;
                        FactionHQ hq = string.IsNullOrEmpty(owner) ? null : FactionRegistry.HqFromName(owner);
                        if (hq != null && airbase.CurrentHQ != hq) ((ICapturable)airbase).OnCapture(hq);
                    }
                int down = 0;
                if (state["dead"] is JArray dead)
                    foreach (JToken name in dead)
                        if (UnitRegistry.TryGetUnit((string)name, out Unit unit) && unit != null && !unit.disabled)
                        {
                            unit.DisableUnit();
                            down++;
                        }
                Objectives(state);

                // Back on the side the pilot flew for, so a load does not stop at the join screen (Mission Control).
                JObject pilot = state["pilot"] as JObject;
                Player player = null;
                await UniTask.WaitUntil(() => !ReferenceEquals(MissionManager.CurrentMission, mission) ||
                    GameManager.GetLocalPlayer(out player) && player != null);
                if (!ReferenceEquals(MissionManager.CurrentMission, mission) || !MissionManager.IsRunning) return;
                FactionHQ side = pilot != null && (string)pilot["faction"] is string flown ? FactionRegistry.HqFromName(flown) : null;
                if (side != null)
                {
                    if (player.HQ == null) player.SetFaction(side);
                    if (SceneSingleton<DynamicMap>.i != null) SceneSingleton<DynamicMap>.i.SetFaction(side);
                    NuclearOption.UI.LeaderboardMenu menu = SceneSingleton<NuclearOption.UI.LeaderboardMenu>.i;
                    if (menu != null && menu.gameObject.activeInHierarchy && menu.currentMode == NuclearOption.UI.MenuMode.Join) menu.Close();
                    GameManager.flightControlsEnabled = true;
                }

                // Module state waits for the modules: several clear themselves on their first tick.
                await UniTask.WaitUntil(() => BoscaliMission.PendingMission == null);
                await UniTask.DelayFrame(30);
                if (!ReferenceEquals(MissionManager.CurrentMission, mission) || !MissionManager.IsRunning) return;
                var late = new List<KeyValuePair<string, JToken>>();
                int worn = 0;
                if (state["units"] is JObject units)
                    foreach (KeyValuePair<string, JToken> pair in units)
                        if (!(pair.Value is JObject status)) continue;
                        else if (Wear(pair.Key, status)) worn++;
                        else late.Add(pair);
                int restored = 0;
                if (state["modules"] is JObject modules)
                    foreach (KeyValuePair<string, (Func<JToken> Capture, Action<JToken> Restore)> part in parts.ToArray())
                    {
                        if (!(modules[part.Key] is JToken token)) continue;
                        // A module that cannot take its state back starts fresh; the others still get theirs.
                        try { part.Value.Restore(token); restored++; }
                        catch (Exception error) { PatchGuard.Report("BattleSaves.Restore." + part.Key, error); }
                    }
                Plugin.Logger?.LogInfo("[Saves] Restored " + key + ": " + down + " map units taken down, " + worn + " units worn, " +
                    restored + " module states.");

                if (pilot == null) return;
                await UniTask.WaitUntil(() => !ReferenceEquals(MissionManager.CurrentMission, mission) || player == null || player.HQ != null);
                if (!ReferenceEquals(MissionManager.CurrentMission, mission) || !MissionManager.IsRunning || player == null) return;
                player.SetScore((float)pilot["score"]);
                player.SetRank((int)pilot["rank"], false);
                player.SetAllocation((float)pilot["allocation"]);

                // Units that were not on the field yet: in practice the pilot's own aircraft, which spawns once the pilot is in.
                if (late.Count == 0) return;
                await UniTask.WaitUntil(() => !ReferenceEquals(MissionManager.CurrentMission, mission) || player == null || player.Aircraft != null);
                await UniTask.DelayFrame(30);   // its weapons are mounted over the next frames
                if (!ReferenceEquals(MissionManager.CurrentMission, mission) || !MissionManager.IsRunning) return;
                foreach (KeyValuePair<string, JToken> pair in late) Wear(pair.Key, (JObject)pair.Value);
            }
            catch (Exception error) { PatchGuard.Report("BattleSaves.Restore", error); }
        }

        /// <summary>The mission starts its objectives from the top. This moves them to where the save left them: finished ones are
        /// closed without their rewards and messages running twice, except that the units they brought in (those that
        /// survived, which the save holds) are spawned, also when one has already finished again with another random pick.</summary>
        private static void Objectives(JObject state)
        {
            MissionRunner runner = MissionManager.Runner;
            if (runner == null || MissionManager.Objectives == null || !(state["done"] is JArray done)) return;
            var finished = new HashSet<string>(done.Select(t => (string)t), StringComparer.Ordinal);
            var started = new HashSet<string>((state["running"] as JArray ?? new JArray()).Select(t => (string)t), StringComparer.Ordinal);
            foreach (Objective objective in MissionManager.Objectives.AllObjectives.ToArray())
            {
                string name = objective?.SavedObjective?.UniqueName;
                if (name == null) continue;
                if (finished.Contains(name))
                {
                    // StopObjective looks the objective up among the active ones, so only a running one may go through it.
                    if (objective.Status == ObjectiveStatus.Running) runner.StopObjective(objective);
                    else objective.Status = ObjectiveStatus.Complete;
                    if (objective.Outcomes != null)
                        foreach (Outcome outcome in objective.Outcomes)
                            if (outcome is SpawnUnitOutcome) outcome.Complete(objective);
                }
                else if (started.Contains(name) && objective.Status == ObjectiveStatus.NotStarted) runner.StartObjective(objective);
            }
        }

        private sealed class Group : MissionGroup
        {
            internal Group() : base("Boscali Summer Saves") { }

            public override IEnumerable<MissionKey> GetMissions() => List().Select(k => new MissionKey(k, this));

            public override bool TryGetJson(MissionKey key, out string json)
            {
                string path = FileOf(key.Key);
                json = path != null && File.Exists(path) ? File.ReadAllText(path) : null;
                return json != null;
            }

            public override UniTask<Sprite> GetPreview(string key, System.Threading.CancellationToken token = default) =>
                UniTask.FromResult<Sprite>(null);
        }
    }

    internal sealed class BattleSaveFiles
    {
        internal const string StateKey = "boscaliSave";
        internal const string Stamp = "yyyy-MM-dd HH.mm.ss";

        // The prompt and delayed restore read the same block. An explicit load always starts a fresh read.
        private FileInfo cachedFile;
        private JObject cachedState;

        internal string Publish(string folder, DateTime savedAt, string missionName, JObject root)
        {
            char[] invalid = Path.GetInvalidFileNameChars();
            string title = string.Concat((missionName ?? "Battle").Select(c => Array.IndexOf(invalid, c) >= 0 ? '_' : c)).Trim();
            if (title.Length > 60) title = title.Substring(0, char.IsHighSurrogate(title[59]) ? 59 : 60).Trim();
            string key = savedAt.ToString(Stamp, System.Globalization.CultureInfo.InvariantCulture) + " " + title;
            Directory.CreateDirectory(folder);
            string temp = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".tmp");
            bool staged = false;
            try
            {
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    staged = true;
                    using (var text = new StreamWriter(stream, new System.Text.UTF8Encoding(false, true), 4096, leaveOpen: true))
                    using (var writer = new Newtonsoft.Json.JsonTextWriter(text))
                        root.WriteTo(writer);
                    stream.Flush(flushToDisk: true);
                }

                // Move within the same directory without replacing an earlier save. Let the move
                // decide collisions, including another writer finishing in the same second.
                for (int copy = 1; ; copy++)
                {
                    string suffix = copy == 1 ? "" : " (" + copy.ToString("D4", System.Globalization.CultureInfo.InvariantCulture) + ")";
                    string path = Path.Combine(folder, key + suffix + ".json");
                    try { File.Move(temp, path); }
                    catch (IOException) when (File.Exists(path)) { continue; }
                    staged = false;
                    Invalidate();
                    return path;
                }
            }
            finally
            {
                if (staged)
                {
                    try { File.Delete(temp); }
                    catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
                    {
                        ModLog.WarnOnce("BattleSaves.RemoveStagingFile", error);
                    }
                }
            }
        }

        internal bool Delete(string path)
        {
            if (path == null || !File.Exists(path)) return false;
            File.Delete(path);
            Invalidate();
            return true;
        }

        internal JObject ReadState(string path, bool refresh = false)
        {
            var file = path == null ? null : new FileInfo(path);
            if (!refresh && file != null && file.Exists && cachedFile != null && cachedFile.FullName == file.FullName &&
                cachedFile.LastWriteTimeUtc == file.LastWriteTimeUtc && cachedFile.Length == file.Length)
                return cachedState;

            Invalidate();
            if (file == null || !file.Exists) return null;
            // Keep only the block, not the mission tree that owns it.
            cachedState = (JObject.Parse(File.ReadAllText(path))[StateKey] as JObject)?.DeepClone() as JObject;
            cachedFile = file;
            return cachedState;
        }

        private void Invalidate()
        {
            cachedFile = null;
            cachedState = null;
        }
    }
}
