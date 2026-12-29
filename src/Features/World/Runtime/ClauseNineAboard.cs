using System;
using System.Collections.Generic;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using NuclearOption.UI;
using UnityEngine;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Features.World.Domain;

namespace BoscaliSummer.Features.World.Runtime;

// Life aboard on the map of the company's ship. On the host: she lies still on the open sea with aircraft ready on deck, and the
// pilot is on foot aboard whenever not flying. The game seats a player only in an aircraft it has just spawned, so climbing into a
// parked one, and out of a landed one, swaps it for the same type in the same place.
// shortcut: only the host lives aboard, joining players get the game's own menus; widen it when walkers are networked.
internal sealed class ClauseNineAboard : MonoBehaviour, ITickRunner, ISceneService
{
    private const float TickSeconds = .2f, LossSeconds = 4.5f, MapShutSeconds = 3f, SettleSeconds = 2f, RefusalSeconds = 3f;
    private const float Reach = 3.2f, BesideSeat = 2.2f, BerthTaken = 8f, Never = -1000f;
    private const float Step = .25f;    // her stairs rise by .2 m, and her doors are low
    private const float DeckLevel = 5f; // from the ship: an aircraft standing higher is on the flight deck, a lower one in the hangar
    private const string Cricket = "COIN";
    private static readonly Vector3 Lift = new Vector3(6.5f, 0f, 42f);
    private static readonly int SheetId = Shader.PropertyToID("_Sheet");

    private sealed class Parked
    {
        public Aircraft Aircraft;
        public Transform Nose;          // its nose wheel
        public OnFootThing Climb, Tow;
        public float Since;
        public bool Dressed;
    }

    private static ClauseNineAboard active;

    private readonly List<Parked> parked = new List<Parked>();
    private readonly List<Transform> berths = new List<Transform>();
    private Ship ship;
    private Transform rooms;        // the Aboard prefab of the map's bundle, standing where she lies
    private ClauseNineRooms life;
    private ClauseNineFittings fittings;
    private ClauseNineTow tow;
    private Vector3 launch;         // where a Cricket has room to take off
    private string refusal;
    private float refusedUntil;
    private Aircraft leaving;
    private bool flown;
    private float nextTick, lostAt = Never, walkSince = Never, mapShutUntil = Never;
    private Vector3 feet;           // where the pilot last stood and looked, seen from the ship
    private float yaw;
    private int serial;

    private void Awake() => active = this;

    private void OnDestroy()
    {
        ResetForScene();
        if (ReferenceEquals(active, this)) active = null;
    }

    public void ResetForScene()
    {
        foreach (Parked p in parked) Forget(p);
        parked.Clear();
        berths.Clear();
        ship = null;
        rooms = null;
        life = null;
        fittings = null;
        tow = null;
        leaving = null;
        flown = false;
        nextTick = 0f;
        refusedUntil = 0f;
        lostAt = walkSince = mapShutUntil = Never;
    }

    private static void Forget(Parked p)
    {
        OnFootState.Things.Remove(p.Climb);
        OnFootState.Things.Remove(p.Tow);
    }

    void ITickRunner.Tick(float dt)
    {
        if (leaving != null) ClimbOut();
        if (!MissionManager.IsRunning) return;
        float now = Time.time;
        // The game opens its map just after the start; later on the pilot does.
        if (DynamicMap.mapMaximized && now < mapShutUntil) SceneSingleton<DynamicMap>.i.Minimize();
        if (now < nextTick) return;
        nextTick = now + TickSeconds;
        if (!GameAccess.IsServer()) return;
        MapEntry map = MapCatalog.Loaded();
        if (map == null || map.Manifest.id != ClauseNineLayout.Map || (ship == null && !Moor(map))) return;
        Tend();
        if (GameManager.GetLocalPlayer(out Player player)) Keep(player);
    }

    private bool Moor(MapEntry map)
    {
        Spawner spawner = NetworkSceneSingleton<Spawner>.i;
        if (spawner == null || Encyclopedia.i == null) return false;
        GameObject prefab = map.Bundle.LoadAsset<GameObject>("Aboard");
        ShipDefinition type = Encyclopedia.i.ships.Find(d => d != null && d.jsonKey == ClauseNineLayout.Key);
        if (prefab == null || type == null)
        {
            ModLog.WarnOnce("ClauseNineAboard.Moor", prefab == null ? "the map's bundle has no Aboard" : "there is no " + ClauseNineLayout.Key);
            return false;
        }

        BoscaliMission.DontAsk();
        ship = UnitRegistry.allUnits.Find(u => u is Ship && u.definition.jsonKey == ClauseNineLayout.Key) as Ship;
        if (ship == null)
        {
            FactionHQ side = FactionRegistry.HqFromName(SideNames.Pmc);
            if (side == null) side = FactionRegistry.HqFromName(SideNames.Bdf); // without the Mission module there is no Meridian
            ship = spawner.SpawnShip(type.unitPrefab, new GlobalPosition(0f, type.spawnOffset.y, 0f), Quaternion.identity, side, "Clause Nine", 1f, true);
        }
        ship.rb.isKinematic = true;     // at anchor: her rooms stand in the scene, not on her
        foreach (ParticleSystemRenderer foam in ship.GetComponentsInChildren<ParticleSystemRenderer>(true))
            if (foam.name.StartsWith("wakefoam") || foam.name.StartsWith("bowFoam") || foam.name.StartsWith("bowSpray")) foam.enabled = false;     // she makes no way, and it would drift through the rooms below her waterline
        rooms = Instantiate(prefab, ship.transform.position, ship.transform.rotation).transform;
        AssetStore.UseGameShaders(rooms.gameObject);
        ClauseNineStock.Place(rooms.Find("stock"));
        OpenUp();
        Furnish(map);
        Physics.SyncTransforms();

        launch = rooms.Find("marks/berth_COIN_c").localPosition;
        foreach (Transform mark in rooms.Find("marks"))
            if (mark.name.StartsWith("berth_")) berths.Add(mark);
        foreach (Unit unit in UnitRegistry.allUnits)    // a loaded save brings the parked aircraft with it
            if (unit is Aircraft a && !a.disabled && a.NetworkHQ == null && Aboard(At(a))) Stand(a);
        if (parked.Count == 0) Restock();
        Debug.Log("[ClauseNine] at anchor under " + (ship.NetworkHQ != null ? ship.NetworkHQ.faction.factionName : "no flag") + ", " + parked.Count + " aircraft ready");
        return true;
    }

    // What runs aboard, each part after those it asks for something.
    private void Furnish(MapEntry map)
    {
        GameObject on = rooms.gameObject;
        life = on.AddComponent<ClauseNineRooms>();
        life.Aboard = this;
        life.Ship = ship;
        life.View = on.AddComponent<ClauseNineView>();
        life.Sound = on.AddComponent<ClauseNineSound>();
        life.Machines = on.AddComponent<ClauseNineMachines>();
        life.Screens = on.AddComponent<ClauseNineScreens>();
        life.Fittings = fittings = on.AddComponent<ClauseNineFittings>();
        tow = on.AddComponent<ClauseNineTow>();
        life.View.Fit(life, map.Bundle);
        life.Sound.Fit(life);
        fittings.Fit(life);
        life.Light = ClauseNineLight.Over(rooms, fittings.Platform, ship.transform.Find("clause-nine/ramp_1"));
        foreach (Transform spot in rooms.Find("stock")) life.Light.Welcome(spot, new List<Renderer>(spot.GetComponentsInChildren<MeshRenderer>(true)));
        tow.Fit(life);
        life.Machines.Fit(life);
        life.Screens.Fit(life);
        on.AddComponent<ClauseNineShops>().Fit(life);
        on.AddComponent<ClauseNineHome>().Fit(life);
        on.AddComponent<ClauseNinePastimes>().Fit(life);
    }

    // Her own hull is painted shut and her collision shapes fill it; the ones the map brings leave room for the rooms.
    private void OpenUp()
    {
        Transform near = ship.transform.Find("clause-nine/near");
        if (near != null)
        {
            near.GetComponent<MeshFilter>().sharedMesh = rooms.Find("near").GetComponent<MeshFilter>().sharedMesh;
            var look = near.GetComponent<MeshRenderer>();
            Material[] paints = look.sharedMaterials;       // in the order ShipAuthor.cs merges them: the deck comes first
            Texture painted = paints[0].HasProperty(ShaderIds.BaseMap) ? paints[0].GetTexture(ShaderIds.BaseMap) : null;
            if (painted != null)
            {
                paints[0] = rooms.Find("near").GetComponent<MeshRenderer>().sharedMaterial;
                paints[0].SetTexture(SheetId, painted);
                look.sharedMaterials = paints;
            }
            else ModLog.WarnOnce("ClauseNineAboard.deck", "the ship's deck has no painted sheet");
        }
        foreach (Collider shape in ship.GetComponentsInChildren<Collider>())
            foreach (Transform mark in rooms.Find("marks"))
                if (mark.name.StartsWith("hollow_") && shape.ClosestPoint(mark.position) == mark.position) shape.enabled = false;
    }

    // A fresh aircraft on every free berth, but never more aboard than there are berths.
    private void Restock()
    {
        foreach (Transform berth in berths)
        {
            if (parked.Count >= berths.Count) return;
            if (parked.Exists(p => p.Aircraft != null && (p.Aircraft.transform.position - berth.position).sqrMagnitude < BerthTaken * BerthTaken)) continue;
            string key = berth.name.Split('_')[1];
            AircraftDefinition type = Encyclopedia.i.aircraft.Find(a => a != null && a.jsonKey == key);
            if (type != null) Park(type, berth.position + Vector3.up * type.spawnOffset.y, berth.rotation, default, null);
            else ModLog.WarnOnce("ClauseNineAboard." + key, "no aircraft is called " + key);
        }
    }

    // Without a side the game leaves an aircraft standing, brakes on.
    private void Park(AircraftDefinition type, Vector3 at, Quaternion facing, LiveryKey livery, Loadout loadout) =>
        Stand(NetworkSceneSingleton<Spawner>.i.SpawnAircraft(null, type.unitPrefab, loadout, 1f, livery, at.ToGlobalPosition(), facing,
            Vector3.zero, null, null, "Aboard_" + ++serial, .5f, .5f));

    private void Stand(Aircraft aircraft)
    {
        aircraft.NetworkIgnition = false;
        var p = new Parked { Aircraft = aircraft, Since = Time.time };
        Transform bestWheel = null;
        float bestZ = float.NegativeInfinity;
        List<LandingGear> gears = AircraftParts.Find<LandingGear>(aircraft, false);
        for (int g = 0; g < gears.Count; g++)
        {
            LandingGear gear = gears[g];
            if (gear == null || gear.wheels == null) continue;
            for (int w = 0; w < gear.wheels.Length; w++)
            {
                Transform wheel = gear.wheels[w];
                if (wheel == null) continue;
                float z = aircraft.transform.InverseTransformPoint(wheel.position).z;
                if (z > bestZ) { bestZ = z; bestWheel = wheel; }
            }
        }
        p.Nose = bestWheel;
        string climb = "CLIMB IN  " + aircraft.definition.unitName.ToUpperInvariant();
        p.Climb = new OnFootThing(aircraft.pilots[0].transform, Reach, () => tow.Load == aircraft || At(aircraft).y < DeckLevel ? null : climb, () => ClimbIn(p));
        p.Tow = new OnFootThing(p.Nose, Reach, () => TowLabel(p), () => Bring(p));
        OnFootState.Things.Add(p.Climb);
        OnFootState.Things.Add(p.Tow);
        parked.Add(p);
    }

    // What the deck crew offers at the nose wheel of a Cricket, or for a while why it does not.
    private string TowLabel(Parked p)
    {
        if (!p.Dressed || tow.Load != null || p.Aircraft.definition.jsonKey != Cricket) return null;
        if (Time.time < refusedUntil) return refusal;
        Vector3 at = At(p.Aircraft);
        if (at.y > DeckLevel) return Near(at, launch, 1f) ? null : "TOW TO THE LAUNCH SPOT";
        return Mathf.Abs(at.x - Lift.x) < 2f && !Near(at, Lift, 5f) ? "WINCH ONTO THE LIFT" : null;    // it only pulls straight ahead
    }

    private void Bring(Parked p)
    {
        Vector3 at = At(p.Aircraft);
        bool below = at.y < DeckLevel;
        Vector3 to = below ? Lift : launch;
        refusal = below && !fittings.LiftDown ? "LOWER THE LIFT FIRST"
            : !below && at.x > -3f && at.z > 30f && !fittings.LiftUp ? "RAISE THE LIFT FIRST"
            : Taken(to, below, p.Aircraft) ? (below ? "THE LIFT IS TAKEN" : "THE LAUNCH SPOT IS TAKEN")
            : tow.Bring(p.Aircraft, p.Nose, to, below) ? null : "SOMETHING STANDS IN THE WAY";
        refusedUntil = refusal != null ? Time.time + RefusalSeconds : 0f;
    }

    private bool Taken(Vector3 spot, bool below, Aircraft asking)
    {
        foreach (Aircraft other in UnitRegistry.allAircraft)
        {
            if (other == null || other == asking || other.disabled) continue;
            Vector3 at = At(other);
            if (Aboard(at) && at.y < DeckLevel == below && Near(at, spot, BerthTaken)) return true;
        }
        return false;
    }

    internal bool Towing => tow.Load != null;

    // Her lift has moved by so many metres: what stands parked on it goes along.
    internal void Carry(float by)
    {
        foreach (Parked p in parked)
            if (p.Dressed && p.Aircraft != null && Near(At(p.Aircraft), Lift, 6f)) p.Aircraft.rb.MovePosition(p.Aircraft.rb.position + Vector3.up * by);
    }

    // For the screens on her bridge: who stands on deck, and who is up.
    internal void Flights(List<(string Name, string State, float Fuel)> list)
    {
        foreach (Aircraft aircraft in UnitRegistry.allAircraft)
        {
            if (aircraft == null || aircraft.disabled) continue;
            Vector3 at = At(aircraft);
            bool aboard = Aboard(at);
            if (!aboard && aircraft.NetworkHQ != ship.NetworkHQ) continue;
            list.Add((aircraft.definition.unitName, tow.Load == aircraft ? "ON THE TUG" : !aboard ? "IN THE AIR" : at.y < DeckLevel ? "HANGAR" : aircraft.speed > 3f ? "MOVING" : "ON DECK", aircraft.GetFuelLevel()));
        }
    }

    // The game shuts the canopy of an aircraft that has just appeared, so the parked look waits for that.
    private void Tend()
    {
        bool onLift = false;
        for (int i = parked.Count - 1; i >= 0; i--)
        {
            Parked p = parked[i];
            if (p.Aircraft == null || p.Aircraft.disabled)
            {
                parked.RemoveAt(i);
                Forget(p);
                continue;
            }
            onLift |= Near(At(p.Aircraft), Lift, BerthTaken);
            if (!p.Dressed && Time.time - p.Since > SettleSeconds)
            {
                p.Dressed = true;
                p.Aircraft.OpenCanopies();
                p.Aircraft.ShowGroundEquipment();
                p.Aircraft.rb.isKinematic = true;
                foreach (Pilot pilot in p.Aircraft.pilots) pilot.TogglePilotVisibility(false);
                life.Light.Welcome(p.Aircraft.transform, AircraftParts.Find<Renderer>(p.Aircraft).FindAll(r => r is MeshRenderer or SkinnedMeshRenderer));
            }
        }
        fittings.ReserveLift(onLift);
    }

    private void Keep(Player player)
    {
        float now = Time.time;
        if (player.AircraftSpawnPending || (player.Aircraft != null && !player.Aircraft.disabled))
        {
            flown = true;
            return;
        }
        if (flown) lostAt = now;
        flown = false;

        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        if (OnFootState.Walking)
        {
            Vector3 at = OnFootState.Feet, drawn = life.Drawn(at);
            if (ClauseNineLayout.Overboard(drawn.x, drawn.y, drawn.z))
            {
                life.Sound.Play("clause-splash", at, 1f, 8f);
                Walk(feet, yaw);
            }
            else if (Physics.Raycast(at + Vector3.up * .3f, Vector3.down, .8f, PhysicsLayers.StaticsMask | PhysicsLayers.ShipsMask))
            {
                feet = rooms.InverseTransformPoint(at);
                yaw = cam.transform.eulerAngles.y - rooms.eulerAngles.y;
            }
        }
        else if (!OnFootState.Active && cam != null && cam.currentState != cam.selectionState &&
                 (player.HQ == null || !LeaderboardMenu.IsOpen()) && now - lostAt > LossSeconds)
        {
            if (lostAt != Never)
            {
                lostAt = Never;
                Restock();
                Walk("sickbay");
            }
            else if (walkSince != Never) Walk(feet, yaw);   // back from the aircraft menu
            else Walk("start");
        }
        if (player.HQ == null && OnFootState.Walking) SideJoin.Join(player, ship.NetworkHQ);
    }

    private void Walk(string mark)
    {
        Transform t = rooms.Find("marks/" + mark);
        Walk(rooms.InverseTransformPoint(t.position), t.eulerAngles.y - rooms.eulerAngles.y);
    }

    private void Walk(Vector3 at, float heading)
    {
        if (!OnFootState.Begin(new OnFootStart(rooms.TransformPoint(at), rooms.eulerAngles.y + heading, null, null, null, ship, Step))) return;
        feet = at;
        yaw = heading;
        if (walkSince == Never) mapShutUntil = Time.time + MapShutSeconds;
        walkSince = Time.time;
    }

    private void ClimbIn(Parked p)
    {
        if (p.Aircraft == null || !GameManager.GetLocalPlayer(out Player player) || player.HQ == null || player.Aircraft != null) return;
        Aircraft old = p.Aircraft;
        parked.Remove(p);
        Forget(p);
        OnFootState.End();
        foreach (GameObject gear in old.groundEquipment)
            if (gear != null) Destroy(gear);                // chocks and covers stand on the deck by themselves
        Vanish(old);
        NetworkSceneSingleton<Spawner>.i.SpawnAircraft(player, old.definition.unitPrefab, old.loadout, 1f, old.NetworkLiveryKey,
            old.transform.position.ToGlobalPosition(), old.transform.rotation, Vector3.zero, null, player.HQ, "Aboard_" + ++serial, .5f, .5f);
    }

    // From the eject key: true when the pilot is stopped on her deck and climbs out instead, which the next frame does.
    internal static bool ClimbsOut(Aircraft aircraft)
    {
        if (active == null || active.ship == null || !GameManager.IsLocalAircraft(aircraft) || aircraft.disabled || aircraft.HasEjected() ||
            aircraft.speed > 2f || aircraft.radarAlt > .5f || active.At(aircraft).y < DeckLevel || !Aboard(active.At(aircraft))) return false;
        active.leaving = aircraft;
        return true;
    }

    // A parked aircraft stays one rigid piece; the game would put each of its parts on joints as soon as the camera is near.
    internal static bool IsParked(Aircraft aircraft) => active != null && active.parked.Exists(p => ReferenceEquals(p.Aircraft, aircraft));

    // Places as seen from the ship: x to starboard, y up, z to the bow.
    private Vector3 At(Aircraft aircraft) => rooms.InverseTransformPoint(aircraft.transform.position);

    private static bool Aboard(Vector3 at) => Mathf.Abs(at.x) < 20f && Mathf.Abs(at.z) < 110f && at.y > -4f && at.y < 15f;

    private static bool Near(Vector3 at, Vector3 spot, float metres) => new Vector2(at.x - spot.x, at.z - spot.z).sqrMagnitude < metres * metres;

    // shortcut: the deck crew refuels, rearms and repairs at once; give it time and a fuel cart when that is worth watching.
    private void ClimbOut()
    {
        Aircraft aircraft = leaving;
        leaving = null;
        if (aircraft.disabled || !GameManager.GetLocalPlayer(out Player player)) return;
        foreach (Pilot pilot in aircraft.pilots) pilot.SwitchState(pilot.parkedState);
        aircraft.NetworkunitState = Unit.UnitState.Returned;    // flown home, so the wing offers no other aircraft
        player.RemoveAircraft(aircraft);
        SceneSingleton<CombatHUD>.i.RemoveAircraft();
        flown = false;

        Transform seat = aircraft.pilots[0].transform;
        Vector3 at = feet;
        foreach (float side in new[] { -BesideSeat, BesideSeat })
        {
            Vector3 beside = seat.position + aircraft.transform.right * side + Vector3.up;
            if (!Physics.Raycast(beside, Vector3.down, out RaycastHit deck, 8f, PhysicsLayers.StaticsMask | PhysicsLayers.ShipsMask)) continue;
            at = rooms.InverseTransformPoint(deck.point + Vector3.up * .05f);
            break;
        }
        Walk(at, aircraft.transform.eulerAngles.y - rooms.eulerAngles.y);   // first: the camera hangs in the cockpit
        Vanish(aircraft);
        Park(aircraft.definition, aircraft.transform.position, aircraft.transform.rotation, aircraft.NetworkLiveryKey, aircraft.loadout);
    }

    // Unity keeps a destroyed object until the frame ends; switched off, it does not touch the one that takes its place.
    private static void Vanish(Aircraft aircraft)
    {
        foreach (UnitPart part in aircraft.partLookup)
            if (part != null) part.gameObject.SetActive(false);     // in flight each part is an object of its own
        aircraft.gameObject.SetActive(false);
        GameAccess.Despawn(aircraft);
    }
}
