using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Features.World.Domain;

namespace BoscaliSummer.Features.World.Runtime;

// Brings a parked aircraft to a spot: on the flight deck the tow robot takes its nose wheel and pushes it back, in the hangar a winch
// pulls it onto the lift. Sits on the rooms, beside ClauseNineFittings.
internal sealed class ClauseNineTow : MonoBehaviour
{
    private const float DriveSpeed = 5f, TowSpeed = 3.2f, WinchSpeed = 1.2f, Pull = .9f, TurnRate = 120f, Ahead = 3f;
    private const float Cell = 1f, Room = .72f;     // of the way round things: how finely it is looked for, and what the robot needs to either side
    private static readonly Collider[] inTheWay = new Collider[32];

    private ClauseNineRooms rooms;
    private Transform tug;
    private Vector3 tugHome, tugAt;
    private Quaternion tugFacing;
    private bool rolling;
    private LineRenderer cable;

    internal Aircraft Load { get; private set; }

    internal void Fit(ClauseNineRooms owner)
    {
        rooms = owner;
        tug = transform.Find("move/tug");
        tugHome = tugAt = tug.localPosition;
        tugFacing = tug.localRotation;
        rooms.Sound.Hum("clause-servo", tug.position, null, () => rolling ? .5f : 0f, null, 3f).SetParent(tug, true);
        rooms.Sound.Hum("clause-motor", rooms.World(52.3f, 6.5f, 11.2f), "hangar", () => cable != null ? .7f : 0f, null, 4f);
    }

    private void Update()
    {
        if (rooms == null) return;
        rolling = tug.localPosition != tugAt || tug.localRotation != tugFacing;
        tugAt = tug.localPosition;
        tugFacing = tug.localRotation;
    }

    // False when something stands in the way.
    internal bool Bring(Aircraft aircraft, Transform nose, Vector3 to, bool winch)
    {
        Vector3 from = Local(aircraft.transform.position);
        var path = new TowPath(from.x, from.z, aircraft.transform.eulerAngles.y - transform.eulerAngles.y, to.x, to.z);
        PutAwayGear(aircraft);
        for (float at = 0f; at < path.Length; at += 1.5f)
        {
            if (!Blocked(aircraft, path, at, from.y)) continue;
            aircraft.ShowGroundEquipment();
            return false;
        }
        StartCoroutine(Tow(aircraft, nose, path, winch));
        return true;
    }

    private Vector3 Local(Vector3 world) => transform.InverseTransformPoint(world);

    private bool Blocked(Aircraft aircraft, TowPath path, float metres, float height)
    {
        path.At(metres, out float x, out float z, out float heading);
        AircraftDefinition type = aircraft.definition;
        Quaternion facing = transform.rotation * Quaternion.Euler(0f, heading, 0f);
        float under = height - type.spawnOffset.y;
        int count = Physics.OverlapBoxNonAlloc(transform.TransformPoint(new Vector3(x, under + 1.7f, z)), new Vector3(type.width * .5f, .8f, type.length * .5f),
            inTheWay, facing, PhysicsLayers.OnlySolid, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
            if (!(inTheWay[i] is CharacterController) && inTheWay[i].transform != tug && AircraftParts.OwnerOf(inTheWay[i]) != aircraft) return true;
        return false;
    }

    // Ladder and chocks; as children of the aircraft they are set on the deck again where it stands then.
    private static void PutAwayGear(Aircraft aircraft)
    {
        foreach (GameObject gear in aircraft.groundEquipment)
        {
            if (gear == null) continue;
            gear.transform.SetParent(aircraft.transform, true);
            gear.SetActive(false);
        }
    }

    private IEnumerator Tow(Aircraft aircraft, Transform nose, TowPath path, bool winch)
    {
        Load = aircraft;
        Vector3 wheel = aircraft.transform.InverseTransformPoint(nose.position);
        float height = Local(aircraft.transform.position).y, deck = tugHome.y;
        if (winch) cable = Cable();
        else
        {
            float facing = aircraft.transform.eulerAngles.y - transform.eulerAngles.y;
            Vector3 fork = OnDeck(nose.position, deck);
            yield return Drive(fork + Quaternion.Euler(0f, facing, 0f) * Vector3.forward * Ahead, facing);
            while (tug.localPosition != fork)
            {
                tug.localPosition = Vector3.MoveTowards(tug.localPosition, fork, Time.deltaTime);
                yield return null;
            }
        }

        var step = new WaitForFixedUpdate();
        float done = 0f, speed = 0f, top = winch ? WinchSpeed : TowSpeed;
        while (done < path.Length && aircraft != null && !aircraft.disabled)
        {
            float dt = Time.fixedDeltaTime;
            speed = Mathf.Min(speed + Pull * dt, top, Mathf.Sqrt(2f * Pull * (path.Length - done)) + .05f);
            done = Mathf.Min(done + speed * dt, path.Length);
            path.At(done, out float x, out float z, out float heading);
            Quaternion turned = transform.rotation * Quaternion.Euler(0f, heading, 0f);
            Vector3 at = transform.TransformPoint(new Vector3(x, height, z));
            aircraft.rb.MovePosition(at);
            aircraft.rb.MoveRotation(turned);
            if (cable != null) cable.SetPosition(0, Local(at + turned * wheel));
            else tug.SetLocalPositionAndRotation(OnDeck(at + turned * wheel, deck), Quaternion.Euler(0f, heading, 0f));
            yield return step;
        }
        if (cable != null) Destroy(cable.gameObject);
        if (aircraft != null && !aircraft.disabled) aircraft.ShowGroundEquipment();
        Load = null;
        if (winch) yield break;
        yield return Leg(tug.localPosition + tug.localRotation * Vector3.forward * Ahead);      // out from between the wheels
        yield return Drive(tugHome, 0f);
    }

    private Vector3 OnDeck(Vector3 world, float deck)
    {
        Vector3 at = Local(world);
        at.y = deck;
        return at;
    }

    // Round what stands on deck, or through it when there is no way round, and turns to where it shall look.
    private IEnumerator Drive(Vector3 to, float facing)
    {
        List<(float X, float Z)> corners = DeckPath.Find((tug.localPosition.x, tug.localPosition.z), (to.x, to.z), Cell, Free);
        if (corners == null) yield return Leg(to);
        else
            foreach ((float x, float z) in corners) yield return Leg(new Vector3(x, to.y, z));
        yield return Turn(facing);
    }

    // It is flat: what hangs over it does not count.
    private bool Free(float x, float z)
    {
        if (!ClauseNineLayout.Drivable(103f - z, x, rooms.Fittings.LiftUp)) return false;
        int count = Physics.OverlapBoxNonAlloc(transform.TransformPoint(new Vector3(x, tugHome.y + .42f, z)), new Vector3(Room, .2f, Room), inTheWay,
            transform.rotation, PhysicsLayers.OnlySolid, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
            if (!(inTheWay[i] is CharacterController) && inTheWay[i].transform != tug) return false;
        return true;
    }

    // Turns on the spot and drives there, or straight back if that is less of a turn.
    private IEnumerator Leg(Vector3 to)
    {
        Vector3 way = to - tug.localPosition;
        if (way.sqrMagnitude > .01f)
        {
            float forward = Mathf.Atan2(way.x, way.z) * Mathf.Rad2Deg;
            bool ahead = Mathf.Abs(Mathf.DeltaAngle(tug.localEulerAngles.y, forward)) < 90f;
            yield return Turn(ahead ? forward : forward + 180f);
        }
        while (tug.localPosition != to)
        {
            tug.localPosition = Vector3.MoveTowards(tug.localPosition, to, DriveSpeed * Time.deltaTime);
            yield return null;
        }
    }

    private IEnumerator Turn(float facing)
    {
        Quaternion to = Quaternion.Euler(0f, facing, 0f);
        while (Quaternion.Angle(tug.localRotation, to) > .1f)
        {
            tug.localRotation = Quaternion.RotateTowards(tug.localRotation, to, TurnRate * Time.deltaTime);
            yield return null;
        }
    }

    // From the nose wheel to the forward edge of the lift.
    private LineRenderer Cable()
    {
        LineRenderer line = new GameObject("Winch cable").AddComponent<LineRenderer>();
        line.transform.SetParent(transform, false);
        line.useWorldSpace = false;
        line.sharedMaterial = tug.GetComponent<Renderer>().sharedMaterials[0];
        line.widthMultiplier = .03f;
        line.positionCount = 2;
        line.SetPosition(1, new Vector3(6.5f, 10.8f - 13.166f, 103f - 52.3f));
        return line;
    }
}
