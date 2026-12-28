using System;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Features.World.Domain;

namespace BoscaliSummer.Features.World.Runtime;

// What opens and shuts aboard the company's ship, and what is worked from her bridge and her decks: doors, her lift and stern ramp, the
// fire curtain, the horn, the sky. It sits on the rooms; their bundle says where each thing is (use/), which pieces move, shut (move/),
// and how those stand open (open/).
internal sealed class ClauseNineFittings : MonoBehaviour
{
    private const float RampHold = 2f, WaitSeconds = 1.6f, HornSeconds = 6f;
    private const float Beside = .38f, Waist = .9f;     // half the walker's breadth and height, and a little
    private const float Touch = .42f, LeanSeconds = .6f;

    // Pieces that move together: shut at 0, open at 1. On its way nothing is solid; shut everything is, and a door that stands open too.
    private sealed class Leaf
    {
        public readonly List<(Transform Body, Vector3 At, Quaternion Facing, Transform Open, BoxCollider Solid)> Pieces = new List<(Transform, Vector3, Quaternion, Transform, BoxCollider)>();
        public float Seconds = 1f, Open, Target;
        public bool Door, Settled;
        private float leant;

        public void Pose()
        {
            float f = Mathf.SmoothStep(0f, 1f, Open);
            foreach (var p in Pieces)
            {
                p.Body.SetLocalPositionAndRotation(Vector3.Lerp(p.At, p.Open.localPosition, f), Quaternion.Slerp(p.Facing, p.Open.localRotation, f));
                p.Body.localScale = Vector3.Lerp(Vector3.one, p.Open.localScale, f);
                p.Solid.enabled = false;
            }
            Settled = false;
        }

        // At rest it is solid as soon as nobody stands in it. A door that stands open gives way to somebody who keeps pushing: nobody is
        // ever shut in behind one.
        public void Rest(Vector3? feet, float dt)
        {
            if (!Settled)
            {
                bool solid = Open == 0f || (Door && Open == 1f);
                if (solid && Meets(feet, Beside)) return;
                foreach (var p in Pieces) p.Solid.enabled = solid;
                Settled = true;
            }
            else if (Door && Open == 1f)
            {
                leant = Meets(feet, Touch) ? leant + dt : 0f;
                if (leant < LeanSeconds) return;
                leant = 0f;
                foreach (var p in Pieces) p.Solid.enabled = false;
                Settled = false;
            }
        }

        public bool Meets(Vector3? feet, float beside)
        {
            if (!feet.HasValue) return false;
            foreach (var p in Pieces)
            {
                Vector3 off = p.Body.InverseTransformPoint(feet.Value + Vector3.up * Waist) - p.Solid.center, half = p.Solid.size * .5f, scale = p.Body.localScale;
                if (Mathf.Abs(off.x) < half.x + beside / scale.x && Mathf.Abs(off.y) < half.y + Waist / scale.y && Mathf.Abs(off.z) < half.z + beside / scale.z) return true;
            }
            return false;
        }
    }

    private readonly Dictionary<string, Leaf> byName = new Dictionary<string, Leaf>();
    private Leaf[] leaves;
    private Leaf barrier;
    private ClauseNineRooms rooms;
    private Airbase home;
    private Hangar lift;
    private UnitStorage garage;
    private Transform platform;
    private bool rampOut, liftOurs;
    private float nextHold, platformAt, hornUntil;
    private int sky;

    // The platform: on the hangar floor, flush with the flight deck, or under way.
    internal bool LiftDown => lift.doorState.openAmount >= 1f;
    internal bool LiftUp => lift.doorState.openAmount <= 0f;
    internal Transform Platform => platform;
    internal bool StripTaken => ClauseNine.StripTaken(home);

    internal void Fit(ClauseNineRooms owner)
    {
        rooms = owner;
        home = rooms.Ship.GetComponent<Airbase>();
        foreach (Hangar hangar in rooms.Ship.GetComponentsInChildren<Hangar>())
            if (hangar.doors.Length > 0) lift = hangar;
        garage = rooms.Ship.GetComponent<UnitStorage>();
        platform = lift.doors[0].transform;

        foreach (Transform body in transform.Find("move"))
        {
            string name = body.name.Split('-')[0];
            if (name == "tug" || name == "tiller" || name.StartsWith("cat_")) continue;     // ClauseNineTow, ClauseNineMachines and ClauseNineHome move those
            if (!byName.TryGetValue(name, out Leaf leaf)) byName[name] = leaf = new Leaf { Door = name.StartsWith("door_") };
            leaf.Pieces.Add((body, body.localPosition, body.localRotation, transform.Find("open/" + body.name), body.GetComponent<BoxCollider>()));
            if (leaf.Door) Door(body, leaf);
        }
        leaves = byName.Values.ToArray();
        barrier = byName["barrier"];
        Leaf curtain = byName["curtain"];
        curtain.Seconds = 12f;
        curtain.Open = curtain.Target = 1f;
        rooms.Sound.Hum("clause-motor", curtain.Pieces[0].Body.position, "hangar garage", () => curtain.Open != curtain.Target ? .8f : 0f, null, 5f);

        // She starts with the lift down: from the deck one looks into the hangar, from the hangar at the sky.
        lift.NetworkdoorState = new Hangar.DoorState { opening = true, openAmount = 1f };
        lift.doors[0].Move(1f);
        platformAt = platform.localPosition.y;
        barrier.Open = barrier.Target = 1f;
        foreach (Leaf leaf in leaves) leaf.Pose();

        foreach (string at in new[] { "lift_deck", "lift_hangar", "lift_winch" })
            rooms.Work(at, () => rooms.Aboard.Towing || (!lift.available && !liftOurs) ? "THE LIFT IS BUSY" : !rooms.Plant.Live ? "NO POWER" : lift.doorState.opening ? "RAISE THE LIFT" : "LOWER THE LIFT", WorkLift);
        foreach (string at in new[] { "curtain_hangar", "curtain_garage" })
            rooms.Work(at, () => curtain.Target > 0f ? "LOWER THE FIRE CURTAIN" : rooms.Plant.Live ? "RAISE THE FIRE CURTAIN" : "NO POWER", () =>
            {
                if (curtain.Target == 0f && !rooms.Plant.Live) return "STILL NO POWER";     // down it comes by itself
                curtain.Target = 1f - curtain.Target;
                return null;
            });
        rooms.Work("ramp", () => rampOut ? "RAISE THE STERN RAMP" : "LOWER THE STERN RAMP", () =>
        {
            rampOut = !rampOut;
            nextHold = 0f;
            if (!rampOut) garage.doorsLastOpened = -RampHold * 5f;  // else it waits 5 s
            return null;
        });
        rooms.Offer("phone", () => StripTaken ? "ORDER A HELICOPTER, THE STRIP IS TAKEN" : "ORDER AN AIRCRAFT", Order);
        rooms.Offer("horn", () => "SOUND THE HORN", () =>
        {
            if (Time.time < hornUntil) return;
            hornUntil = Time.time + HornSeconds;
            rooms.Sound.Play("clause-horn", rooms.World(123f, 11f, 45.2f), 1f, 90f);        // on the mast
        });
        rooms.Offer("map", () => "OPEN THE MAP", () => SceneSingleton<DynamicMap>.i.Maximize());
        rooms.Offer("weather", () => WeatherManager.Live != null && WeatherManager.Live.IsEnabled ? ClauseNineTexts.Forecast[sky].Wish : null, WaitForSky);
        rooms.Offer("chatter", () => !RadioState.Available ? null : RadioState.MilitaryChatterOn ? "TURN THE RADIO TRAFFIC OFF" : "TURN THE RADIO TRAFFIC ON", RadioState.ToggleMilitaryChatter);
        foreach (string at in new[] { "radio_hangar", "radio_mess" })
            rooms.Offer(at, () => !RadioState.ReceiverAvailable ? null : RadioState.ReceiverOn ? "TURN THE RADIO OFF" : "TURN THE RADIO ON", RadioState.ReceiverToggle);
    }

    // For what opens and shuts without a handle of its own, such as the door of a safe.
    internal void Swing(string name, bool open)
    {
        if (byName.TryGetValue(name, out Leaf leaf)) leaf.Target = open ? 1f : 0f;
    }

    // Worked at the middle of the leaf, at the height of the eyes, wherever it hangs.
    private void Door(Transform body, Leaf leaf)
    {
        var handle = new GameObject(body.name).transform;
        handle.SetParent(body, false);
        Vector3 middle = body.GetComponent<BoxCollider>().center;
        handle.localPosition = new Vector3(middle.x, 1.5f, middle.z);
        rooms.Offer(handle, () => leaf.Target > 0f ? "SHUT THE DOOR" : "OPEN THE DOOR", () =>
        {
            leaf.Target = 1f - leaf.Target;
            if (leaf.Target > 0f) Slam(handle, .5f);
        });
    }

    private void Slam(Transform at, float volume) => rooms.Sound.Play("clause-door", at.position, volume, 2f);

    private string WorkLift()
    {
        if (rooms.Aboard.Towing || (!lift.available && !liftOurs)) return "WAIT FOR IT";
        if (!rooms.Plant.Live) return "STILL NO POWER";
        bool was = lift.available;
        if (lift.doorState.opening) lift.CloseDoors().Forget();
        else lift.OpenDoors().Forget();
        lift.Networkavailable = was;    // opening marks it taken, as if an aircraft were on its way
        return null;
    }

    private void Order()
    {
        GameplayUI ui = SceneSingleton<GameplayUI>.i;
        if (ui == null || !GameManager.GetLocalPlayer(out Player player) || player.HQ == null || player.HQ != home.CurrentHQ) return;
        ui.homeAirbase = home;
        ui.SelectAircraft();
    }

    private void WaitForSky()
    {
        string wanted = ClauseNineTexts.Forecast[sky].Sky;
        for (byte i = 0; i < SkyLibrary.Count; i++)
            if (SkyLibrary.Get(i).Name == wanted) WeatherManager.Live.PinSky(i);
        sky = (sky + 1) % ClauseNineTexts.Forecast.Length;
        OnFootState.Blink(WaitSeconds);
    }

    // The game may bring no aircraft up on the lift while one of ours stands on it. The strip it minds by itself.
    internal void ReserveLift(bool taken)
    {
        if (taken ? !lift.available : !liftOurs) return;
        lift.Networkavailable = !taken;
        liftOurs = taken;
    }

    private void Update()
    {
        barrier.Target = LiftDown ? 1f : 0f;
        Vector3? feet = OnFootState.Walking && !OnFootState.Held ? OnFootState.Feet : (Vector3?)null;
        foreach (Leaf leaf in leaves)
        {
            if (leaf.Open == leaf.Target)
            {
                leaf.Rest(feet, Time.deltaTime);
                continue;
            }
            if (leaf.Target < leaf.Open && leaf.Meets(feet, Beside)) continue;      // it does not shut on anybody
            leaf.Open = Mathf.MoveTowards(leaf.Open, leaf.Target, Time.deltaTime / leaf.Seconds);
            leaf.Pose();
            if (leaf.Open == 0f) Slam(leaf.Pieces[0].Body, 1f);
        }
        if (rampOut && Time.time > nextHold)
        {
            nextHold = Time.time + RampHold;
            garage.OpenDoors();     // it shuts by itself 5 s after the last call
        }
    }

    private void FixedUpdate()
    {
        float by = platform.localPosition.y - platformAt;
        if (by == 0f) return;
        platformAt += by;
        rooms.Aboard.Carry(by);
    }
}
