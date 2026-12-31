using System.Collections.Generic;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using NuclearOption.SceneLoading;
using UnityEngine;
using BoscaliSummer.Features.Mission.Domain;

namespace BoscaliSummer.Features.Mission.Runtime;

/// <summary>Fuzzball's air war (host): even sides of bots, the next plane for a pilot who lost theirs, nobody flying home.</summary>
internal static class FuzzballFlight
{
    private sealed class Flyer
    {
        public readonly PlaneWatch Watch = new PlaneWatch();
        public int Kills, Streak;
    }

    private sealed class Bot
    {
        public Aircraft Aircraft;
        public Loadout Loadout;
        public int Team;
    }

    private struct Choice
    {
        public AircraftDefinition Definition;
        public Loadout Loadout;
    }

    private const float Speed = 180f, TrackShareSeconds = 2f;

    private static int spawnSequence;
    private static float nextTrackShare;
    private static NuclearOption.SavedMission.Mission lastMission;
    private static Airbase north, south;

    private static bool reloadSurfaceScene;
    private static readonly Dictionary<Player, Flyer> flyers = new Dictionary<Player, Flyer>();
    private static readonly List<Player> departed = new List<Player>();
    private static readonly List<Bot> bots = new List<Bot>();
    private static readonly List<Choice>[] choices = { new List<Choice>(), new List<Choice>() };
    private static readonly int[] choiceCounter = new int[2];
    private static readonly List<Unit> surfaceUnits = new List<Unit>();
    public static bool Active => GamemodeRuntime.Kind == GameModeKind.Fuzzball;

    internal static void SceneReady()
    {
        if (!Active) return;
        reloadSurfaceScene = true;
        Enforce();
    }

    internal static void BeforeMapLoad(MapLoader loader)
    {
        if (!reloadSurfaceScene) return;
        loader.ClearMap();
        reloadSurfaceScene = false;
    }

    public static void Reset()
    {
        lastMission = null;
        north = south = null;
        surfaceUnits.Clear();
        flyers.Clear();
        ClearRound();
    }

    // What belongs to one round: the bots and the line-up, not who is playing.
    private static void ClearRound()
    {
        spawnSequence = 0;
        nextTrackShare = 0f;
        bots.Clear();
        choices[0].Clear(); choices[1].Clear();
        // Both sides start the shared list at the same random place, so no two rounds line up alike.
        // (UnityEngine.Random would repeat: the game reseeds it on every map load.)
        choiceCounter[0] = choiceCounter[1] = System.Math.Abs(System.Guid.NewGuid().GetHashCode() % 64);
    }

    internal static bool Surface(Unit unit) => unit is GroundVehicle || unit is Building ||
        unit is Ship || unit is Container || unit is PilotDismounted;

    internal static bool Surface(UnitDefinition definition) => definition != null &&
        definition.unitPrefab != null && Surface(definition.unitPrefab.GetComponent<Unit>());

    internal static List<AircraftDefinition> AircraftFor(Airbase airbase)
    {
        var list = new List<AircraftDefinition>();
        FactionHQ hq = airbase != null ? airbase.CurrentHQ : null;
        if (hq == null || airbase.disabled) return list;
        foreach (KeyValuePair<AircraftDefinition, FactionHQ.RuntimeSupply> entry in hq.AircraftSupply)
            if (Allowed(hq, entry.Key)) list.Add(entry.Key);
        list.Sort((a, b) => string.CompareOrdinal(a.jsonKey, b.jsonKey));
        return list;
    }

    internal static bool Allowed(FactionHQ hq, AircraftDefinition definition) =>
        hq != null && definition != null && definition.unitPrefab != null &&
        definition.IsAllowed(MissionManager.AllowEventContent) &&
        !hq.restrictedAircraft.Contains(definition.jsonKey) && hq.AircraftSupply.ContainsKey(definition);

    public static void Enforce()
    {
        if (!Active || !GameAccess.IsServer()) return;
        if (!ReferenceEquals(lastMission, MissionManager.CurrentMission))
        {
            lastMission = MissionManager.CurrentMission;
            north = south = null;
            flyers.Clear();
            ClearRound();
        }
        Spawner spawner = NetworkSceneSingleton<Spawner>.i;
        if (spawner == null || !spawner.IsServer) return;
        surfaceUnits.Clear();
        foreach (PersistentUnit persistent in UnitRegistry.persistentUnitLookup.Values)
            if (persistent.unit != null && Surface(persistent.unit)) surfaceUnits.Add(persistent.unit);

        foreach (Unit unit in surfaceUnits)
        {
            if (unit == null) continue;
            if (unit.GetComponentInChildren<Airbase>(true) != null) continue;
            spawner.ServerObjectManager.Destroy(unit.gameObject);
        }
        surfaceUnits.Clear();
        GrantAircraft();
        ManageBots(spawner);
        ShareTracks();
    }

    public static void GrantAircraft()
    {
        if (!GamemodeRuntime.Competitive || !GameAccess.IsServer()) return;
        foreach (FactionHQ hq in FactionRegistry.GetAllHQs())
        {
            if (hq == null) continue;
            if (float.IsFinite(hq.factionFunds) && hq.factionFunds < 100000f)
                hq.AddFunds(100000f - hq.factionFunds);
            foreach (var entry in hq.factionPlayers)
            {
                Player player = entry.Player;
                if (player == null || player.HQ != hq) continue;
                if (float.IsFinite(player.Allocation) && player.Allocation < 100000f)
                    player.AddAllocation(100000f - player.Allocation);
                foreach (KeyValuePair<AircraftDefinition, FactionHQ.RuntimeSupply> aircraft in hq.AircraftSupply)
                    if (Allowed(hq, aircraft.Key) && !player.OwnsAirframe(aircraft.Key, includeReserved: true))
                        player.CreditAirframe(aircraft.Key, 1, reserved: false);
            }
        }
    }

    /// <summary>Host, several times a second: a human without a flying plane gets the next one.</summary>
    public static void TickPilots(float now)
    {
        if (!Active || !GameAccess.IsServer() || !GamemodeRuntime.CanFly) return;
        Spawner spawner = NetworkSceneSingleton<Spawner>.i;
        if (spawner == null || !spawner.IsServer) return;
        for (int team = 0; team < 2; team++)
        {
            FactionHQ hq = Hq(team);
            if (hq == null) continue;
            foreach (var entry in hq.factionPlayers)
            {
                Player player = entry.Player;
                if (player == null || player.HQ != hq) continue;
                Aircraft aircraft = player.Aircraft;
                bool flying = Flying(aircraft);
                if (!flyers.TryGetValue(player, out Flyer flyer))
                {
                    if (!flying) continue;   // the first plane is the pilot's own pick
                    flyers.Add(player, flyer = new Flyer());
                }
                bool parked = flying && aircraft.speed < 15f && aircraft.radarAlt < aircraft.definition.spawnOffset.y + 1f;
                if (flyer.Watch.Step(now, !flying, parked, flying && Outside(aircraft.transform.position)))
                    GiveNext(spawner, player, hq, team, flyer);
            }
        }
    }

    /// <summary>After the banner: the runtime has cleared the sky, and the same pilots line up again at once.</summary>
    public static void NewRound()
    {
        ClearRound();
        Spawner spawner = NetworkSceneSingleton<Spawner>.i;
        if (spawner == null || !spawner.IsServer) return;
        GrantAircraft();
        foreach (KeyValuePair<Player, Flyer> pair in flyers)
        {
            pair.Value.Kills = pair.Value.Streak = 0;
            pair.Value.Watch.Reset();
            Player player = pair.Key;
            int team = player != null ? TeamOf(player.HQ) : -1;
            if (team >= 0) SpawnAtLine(spawner, player, player.HQ, team);
        }
    }

    /// <summary>A kill that scored: the shooter's count and streak, for their own callout.</summary>
    public static void Credit(Player killer, Player victim)
    {
        if (victim != null && flyers.TryGetValue(victim, out Flyer down)) down.Streak = 0;
        if (killer == null || !flyers.TryGetValue(killer, out Flyer scorer)) return;
        scorer.Kills++;
        scorer.Streak++;
    }

    public static void Tally(Player player, out int kills, out int streak)
    {
        kills = streak = 0;
        if (player == null || !flyers.TryGetValue(player, out Flyer flyer)) return;
        kills = flyer.Kills;
        streak = flyer.Streak;
    }

    /// <summary>A bot with nothing to shoot turns to the nearest enemy (or the middle) instead of flying home.</summary>
    internal static bool Hunt(AIPilotCombatModes ai)
    {
        if (!Active || ai == null || ai.aircraft == null || ai.currentTarget != null && !ai.currentTarget.disabled && ai.currentWeaponInfo != null) return false;
        Aircraft aircraft = ai.aircraft;
        NearestEnemy(aircraft.NetworkHQ, aircraft.transform.position, out Aircraft enemy);
        if (enemy != null) ai.destination = enemy.GlobalPosition();
        else if (TryCentre(out Vector3 centre)) ai.destination = new Vector3(centre.x, aircraft.transform.position.y, centre.z).ToGlobalPosition();
        else return false;
        ai.timeWithoutTarget = 0f;
        ai.followTerrain = true;
        ai.controlInputs.throttle = 1f;
        return true;
    }

    internal static Airbase.TrySpawnResult Spawn(Airbase airbase, Player player,
        AircraftDefinition definition, LiveryKey livery, Loadout loadout, float fuelLevel)
    {
        Spawner spawner = NetworkSceneSingleton<Spawner>.i;
        if (!GamemodeRuntime.CanFly || !GameAccess.IsServer() || spawner == null || !spawner.IsServer || airbase == null ||
            airbase.disabled || !Allowed(airbase.CurrentHQ, definition) || !float.IsFinite(fuelLevel) ||
            fuelLevel < 0f || fuelLevel > 1f) return default;
        if (player != null && (player.HQ != airbase.CurrentHQ ||
            !player.OwnsAirframe(definition, includeReserved: true) ||
            player.Aircraft != null && !player.Aircraft.disabled && !player.Aircraft.HasEjected())) return default;
        FactionHQ hq = airbase.CurrentHQ;
        if (!TrySpawnPose(hq, out GlobalPosition position, out Quaternion rotation)) return default;
        // Everybody starts with full tanks, whatever the menu said.
        Aircraft aircraft = spawner.SpawnAircraft(player, definition.unitPrefab, loadout, 1f,
            livery, position, rotation, rotation * Vector3.forward * Speed, null, hq, null, 1f, 0.5f);
        if (aircraft == null) return default;

        if (player != null)
        {
            player.FlyOwnedAirframe(definition);
            flyers.TryAdd(player, new Flyer());   // from here on they get the next plane, even if this one is lost at once
        }
        return new Airbase.TrySpawnResult(true, null, false);
    }

    private static void GiveNext(Spawner spawner, Player player, FactionHQ hq, int team, Flyer flyer)
    {
        flyer.Streak = 0;
        Aircraft old = player.Aircraft;
        if (old != null)
        {
            // Parked or out of the arena: the game's own way home, which also clears the pilot's HUD and says nothing.
            if (Flying(old))
            {
                Concede(old);
                old.ReturnToInventory();
            }
            player.RemoveAircraft(old);
        }
        if (TakeBot(spawner, player, hq, team) || SpawnAtLine(spawner, player, hq, team)) flyer.Watch.Reset();
    }

    // "Another plane of your side": the bot closest to the fight that is not about to die. The bot goes, its plane is the pilot's.
    private static bool TakeBot(Spawner spawner, Player player, FactionHQ hq, int team)
    {
        int best = -1;
        float bestCost = float.PositiveInfinity;
        for (int i = 0; i < bots.Count; i++)
        {
            Aircraft candidate = bots[i].Aircraft;
            if (bots[i].Team != team || !Flying(candidate) || Outside(candidate.transform.position)) continue;
            float cost = FuzzballRules.TakeoverCost(candidate.radarAlt, candidate.transform.forward.y, Threatened(candidate),
                NearestEnemy(hq, candidate.transform.position, out _));
            if (cost < 0f || cost >= bestCost) continue;
            best = i;
            bestCost = cost;
        }
        if (best < 0) return false;
        Bot taken = bots[best];
        Aircraft plane = taken.Aircraft;
        var definition = plane.definition as AircraftDefinition;
        GlobalPosition position = plane.GlobalPosition();
        Quaternion rotation = plane.transform.rotation;
        Vector3 velocity = plane.rb != null ? plane.rb.linearVelocity : plane.transform.forward * Speed;
        bots.RemoveAt(best);
        Concede(plane);
        spawner.ServerObjectManager.Destroy(plane.gameObject);
        return SpawnFor(spawner, player, hq, definition, taken.Loadout, position, rotation, velocity);
    }

    private static bool SpawnAtLine(Spawner spawner, Player player, FactionHQ hq, int team) =>
        TryNext(hq, team, out Choice choice) && TrySpawnPose(hq, out GlobalPosition position, out Quaternion rotation) &&
        SpawnFor(spawner, player, hq, choice.Definition, choice.Loadout, position, rotation, rotation * Vector3.forward * Speed);

    private static bool SpawnFor(Spawner spawner, Player player, FactionHQ hq, AircraftDefinition definition, Loadout loadout,
        GlobalPosition position, Quaternion rotation, Vector3 velocity)
    {
        if (definition == null) return false;
        if (!player.OwnsAirframe(definition, includeReserved: true)) player.CreditAirframe(definition, 1, reserved: false);
        Aircraft aircraft = spawner.SpawnAircraft(player, definition.unitPrefab, loadout, 1f, default,
            position, rotation, velocity, null, hq, null, 1f, 0.5f);
        if (aircraft == null) return false;
        player.FlyOwnedAirframe(definition);
        return true;
    }

    // Even sides: bots fill up to the target, give a seat to each human, and are swapped out when they can fight no more.
    private static void ManageBots(Spawner spawner)
    {
        departed.Clear();
        foreach (Player player in flyers.Keys) if (player == null) departed.Add(player);
        foreach (Player player in departed) flyers.Remove(player);

        for (int i = bots.Count - 1; i >= 0; i--)
        {
            Aircraft aircraft = bots[i].Aircraft;
            // A shot-down or ejected bot is out of the fight at once; the game removes the wreck, after counting the kill.
            if (Flying(aircraft))
            {
                if (!Outside(aircraft.transform.position) && !Spent(aircraft)) continue;
                Concede(aircraft);
                spawner.ServerObjectManager.Destroy(aircraft.gameObject);
            }
            bots.RemoveAt(i);
        }
        if (!GamemodeRuntime.CanFly) return;
        int humans0 = Humans(0), humans1 = Humans(1);
        int target = FuzzballRules.Target(humans0, humans1);
        for (int team = 0; team < 2; team++)
        {
            FactionHQ hq = Hq(team);
            if (hq == null) continue;
            int wanted = target - (team == 0 ? humans0 : humans1), have = 0;
            foreach (Bot bot in bots) if (bot.Team == team) have++;
            if (have > wanted) RemoveFarthest(spawner, hq, team);
            // Two a second fills a fresh round in a few seconds without a hitch; a single loss is replaced on the next tick.
            for (int added = 0; have < wanted && added < 2; added++, have++)
                if (!SpawnBot(spawner, hq, team)) break;
        }
    }

    // A plane taken out of the fight with hits on it goes to whoever hit it, as if it had crashed.
    private static void Concede(Aircraft aircraft)
    {
        if (aircraft.damageCredit != null && aircraft.damageCredit.Count > 0) aircraft.ReportKilled();
    }

    private static void RemoveFarthest(Spawner spawner, FactionHQ hq, int team)
    {
        int farthest = -1;
        float distance = -1f;
        for (int i = 0; i < bots.Count; i++)
        {
            if (bots[i].Team != team || bots[i].Aircraft == null) continue;
            float d = NearestEnemy(hq, bots[i].Aircraft.transform.position, out _);
            if (d <= distance) continue;
            farthest = i;
            distance = d;
        }
        if (farthest < 0) return;
        Concede(bots[farthest].Aircraft);
        spawner.ServerObjectManager.Destroy(bots[farthest].Aircraft.gameObject);
        bots.RemoveAt(farthest);
    }

    private static bool SpawnBot(Spawner spawner, FactionHQ hq, int team)
    {
        if (!TryNext(hq, team, out Choice choice) || !TrySpawnPose(hq, out GlobalPosition position, out Quaternion rotation)) return false;
        Aircraft aircraft = spawner.SpawnAircraft(null, choice.Definition.unitPrefab, choice.Loadout, 1f, default,
            position, rotation, rotation * Vector3.forward * Speed, null, hq, null, 0.8f, 0.8f);
        if (aircraft == null) return false;
        bots.Add(new Bot { Aircraft = aircraft, Loadout = choice.Loadout, Team = team });
        return true;
    }

    // Both sides walk the same list in the same order: fixed-wing types, each with a dogfight fit.
    private static bool TryNext(FactionHQ hq, int team, out Choice choice)
    {
        List<Choice> list = choices[team];
        if (list.Count == 0) Fill(hq, list);
        choice = list.Count > 0 ? list[choiceCounter[team]++ % list.Count] : default;
        return list.Count > 0;
    }

    private static void Fill(FactionHQ hq, List<Choice> list)
    {
        foreach (KeyValuePair<AircraftDefinition, FactionHQ.RuntimeSupply> entry in hq.AircraftSupply)
        {
            AircraftDefinition definition = entry.Key;
            if (!Allowed(hq, definition)) continue;
            Aircraft prefab = definition.unitPrefab.GetComponent<Aircraft>();
            if (prefab == null || prefab.weaponManager == null) continue;
            Pilot pilot = prefab.GetComponentInChildren<Pilot>(true);
            if (pilot != null && pilot.pilotType != Pilot.PilotType.Plane) continue;   // helicopters only get in the way here
            StandardLoadout[] presets = definition.aircraftParameters != null ? definition.aircraftParameters.StandardLoadouts : null;
            if (presets != null && presets.Length > 0 && System.Array.TrueForAll(presets, Hauls)) continue;   // a transport
            Loadout loadout = DogfightFit(prefab.weaponManager, hq);
            if (loadout != null) list.Add(new Choice { Definition = definition, Loadout = loadout });
        }
        list.Sort((a, b) => string.CompareOrdinal(a.Definition.jsonKey, b.Definition.jsonKey));
    }

    private static bool Hauls(StandardLoadout preset) =>
        preset.loadout != null && preset.loadout.mounts.Exists(m =>
            m.WeaponMount != null && m.WeaponMount.info != null && (m.WeaponMount.info.troops || m.WeaponMount.info.cargo));

    // Built from the hardpoints, not the presets: the main fighters have none, and a preset's gun rounds or AGMs
    // outweigh its missiles. Each hardpoint takes its most air-to-air missiles, else a gun, else stays empty.
    private static Loadout DogfightFit(WeaponManager weapons, FactionHQ hq)
    {
        var loadout = new Loadout(new List<Loadout.Mount>());
        bool armed = false;
        foreach (HardpointSet set in weapons.hardpointSets)
        {
            WeaponMount best = null;
            float bestWorth = 0f;
            if (!set.BlockedByOtherHardpoint(loadout))
                foreach (WeaponMount option in set.weaponOptions)
                {
                    WeaponInfo info = option != null ? option.info : null;
                    // The mod's Vanguard devices (anti-missile pod, decoys) rate themselves anti-air; they are no missiles.
                    if (info == null || info.nuclear || info.cargo || info.troops || option.Cargo || option.Troops ||
                        option.name.StartsWith("WM_VG_", System.StringComparison.Ordinal) || hq.restrictedWeapons.Contains(option.name)) continue;
                    float air = info.effectiveness.antiAir;
                    float worth = info.gun ? air * option.ammo * 0.001f : air > 0.7f ? 1f + air * Mathf.Max(1, option.ammo) : 0f;
                    if (worth <= bestWorth) continue;
                    best = option;
                    bestWorth = worth;
                }
            loadout.mounts.Add(best != null ? new Loadout.Mount(best) : Loadout.Mount.Empty);
            armed |= bestWorth > 1f;
        }
        return armed ? loadout : null;
    }

    // Every enemy on both radar pictures: there is always something to turn to, and every bot has someone to fight.
    private static void ShareTracks()
    {
        if (Time.time < nextTrackShare) return;
        nextTrackShare = Time.time + TrackShareSeconds;
        for (int team = 0; team < 2; team++)
        {
            FactionHQ hq = Hq(team);
            if (hq == null) continue;
            foreach (Aircraft aircraft in UnitRegistry.allAircraft)
                if (Flying(aircraft) && TeamOf(aircraft.NetworkHQ) == 1 - team) hq.RpcUpdateTrackingInfo(aircraft.persistentID);
        }
    }

    private static FactionHQ Hq(int team) => FactionRegistry.HqFromName(team == 0 ? SideNames.Bdf : SideNames.Pala);

    internal static int TeamOf(FactionHQ hq) => hq == null || hq.faction == null ? -1 :
        hq.faction.factionName == SideNames.Bdf ? 0 : hq.faction.factionName == SideNames.Pala ? 1 : -1;

    private static bool Flying(Aircraft aircraft) => aircraft != null && !aircraft.disabled && !aircraft.HasEjected() &&
        !(aircraft.pilots != null && aircraft.pilots.Length > 0 && aircraft.pilots[0] != null && aircraft.pilots[0].dead);

    private static bool Threatened(Aircraft aircraft)
    {
        MissileWarning warning = aircraft.GetMissileWarningSystem();
        return warning != null && warning.knownMissiles != null && warning.knownMissiles.Count > 0;
    }

    // Out of air-to-air weapons or fuel, with nobody close enough to see it leave.
    private static bool Spent(Aircraft aircraft)
    {
        if (aircraft.GetFuelLevel() >= FuzzballRules.LowFuel)
            foreach (WeaponStation station in aircraft.weaponStations)
                if (station.Ammo > 0 && station.WeaponInfo != null && station.WeaponInfo.effectiveness.antiAir > 0f) return false;
        return NearestEnemy(aircraft.NetworkHQ, aircraft.transform.position, out _) > FuzzballRules.SwapClearM && !Threatened(aircraft);
    }

    private static float NearestEnemy(FactionHQ hq, Vector3 from, out Aircraft nearest)
    {
        nearest = null;
        float best = float.MaxValue;
        foreach (Aircraft other in UnitRegistry.allAircraft)
        {
            if (!Flying(other) || other.NetworkHQ == hq) continue;
            float distance = (other.transform.position - from).sqrMagnitude;
            if (distance >= best) continue;
            best = distance;
            nearest = other;
        }
        return nearest == null ? float.MaxValue : Mathf.Sqrt(best);
    }

    private static int Humans(int team)
    {
        FactionHQ hq = Hq(team);
        if (hq == null) return 0;
        int count = 0;
        foreach (var entry in hq.factionPlayers)
            if (entry.Player != null && entry.Player.HQ == hq && flyers.ContainsKey(entry.Player)) count++;
        return count;
    }

    /// <summary>The middle of the arena: between the two airfields the mode is played over.</summary>
    internal static bool TryCentre(out Vector3 centre)
    {
        centre = default;
        if (north == null || south == null)
        {
            if (!FactionRegistry.airbaseLookup.TryGetValue("K92 Highway Strip", out north) || !FactionRegistry.airbaseLookup.TryGetValue("Dustbowl Highway Strip", out south))
            {
                List<string> own = GamemodeRuntime.ModeStrips();
                if (own.Count < 2 || !FactionRegistry.airbaseLookup.TryGetValue(own[0], out north) || !FactionRegistry.airbaseLookup.TryGetValue(own[1], out south)) return false;
            }
        }
        if (north == null || south == null || north.center == null || south.center == null) return false;
        centre = (north.center.position + south.center.position) * 0.5f;
        return true;
    }

    internal static bool Outside(Vector3 position)
    {
        if (!TryCentre(out Vector3 centre)) return false;
        float x = position.x - centre.x, z = position.z - centre.z;
        return x * x + z * z > FuzzballRules.ArenaRadiusM * FuzzballRules.ArenaRadiusM;
    }

    private static float GroundAt(Vector3 point)
    {
        point.y = Datum.LocalSeaY + 10000f;
        return Physics.Raycast(point, Vector3.down, out RaycastHit hit, 20000f,
            PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore) ? Mathf.Max(Datum.LocalSeaY, hit.point.y) : Datum.LocalSeaY;
    }

    private static bool TrySpawnPose(FactionHQ hq, out GlobalPosition position, out Quaternion rotation)
    {
        position = default;
        rotation = Quaternion.identity;
        int team = TeamOf(hq);
        if (team < 0 || !TryCentre(out Vector3 center)) return false;
        Vector3 forward = team == 0 ? Vector3.back : Vector3.forward;
        Vector3 anchor = center - forward * 8000f;
        rotation = Quaternion.LookRotation(forward);
        Vector3 lateral = Vector3.Cross(Vector3.up, forward);
        int slot = spawnSequence++ & 7;
        Vector3 safest = default;
        float safety = -1f;
        for (int attempt = 0; attempt < 8; attempt++)
        {
            Vector3 point = anchor - forward * (attempt * 500f) + lateral * ((slot - 3.5f) * 450f);
            // The same height on both lines: the higher of the ground here and at the mirrored spot on the other line.
            point.y = Mathf.Max(GroundAt(point), GroundAt(2f * center - point)) + 2500f + slot * 50f;
            float nearest = float.MaxValue;
            bool clear = true;
            foreach (Unit unit in UnitRegistry.allUnits)
            {
                bool missile = unit is Missile;
                if (!missile && !(unit is Aircraft) || unit.disabled) continue;
                float distance = (unit.transform.position - point).magnitude;
                if (unit.NetworkHQ == hq) { clear &= missile || distance >= 350f; continue; }
                nearest = Mathf.Min(nearest, distance);
                clear &= distance >= (missile ? 3000f : 6000f);
            }
            if (clear) { position = point.ToGlobalPosition(); return true; }
            if (nearest > safety) { safety = nearest; safest = point; }
        }
        position = safest.ToGlobalPosition();   // the fight has reached our line: still get the pilot into the air
        return true;
    }
}
