using System;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Features.World.Domain;

namespace BoscaliSummer.Features.World.Runtime;

// What moves and what can be used aboard the company's ship: doors, her lift and stern ramp, the fire curtain, the radio, a bunk, things
// to read. It sits on the rooms; their bundle says where each thing is (use/), which pieces move, shut (move/), and how those stand open (open/).
internal sealed class ClauseNineFittings : MonoBehaviour
{
    private const float Reach = 2.3f, RampHold = 2f, PageSeconds = 16f, Dusk = 20.5f, Dawn = 6.5f;

    // Pieces that move together: shut at 0, open at 1. Only shut are they solid.
    private sealed class Leaf
    {
        public readonly List<(Transform Body, Vector3 At, Quaternion Facing, Transform Open, Collider Solid)> Pieces = new List<(Transform, Vector3, Quaternion, Transform, Collider)>();
        public float Seconds = 1f, Open, Target;

        public void Pose()
        {
            float f = Mathf.SmoothStep(0f, 1f, Open);
            foreach (var p in Pieces)
            {
                p.Body.SetLocalPositionAndRotation(Vector3.Lerp(p.At, p.Open.localPosition, f), Quaternion.Slerp(p.Facing, p.Open.localRotation, f));
                p.Body.localScale = Vector3.Lerp(Vector3.one, p.Open.localScale, f);
                p.Solid.enabled = Open == 0f;
            }
        }
    }

    private readonly List<OnFootThing> things = new List<OnFootThing>();
    private readonly Dictionary<string, Leaf> byName = new Dictionary<string, Leaf>();
    private Leaf[] leaves;
    private Leaf barrier;
    private ClauseNineAboard aboard;
    private Airbase home;
    private Hangar lift;
    private UnitStorage garage;
    private Transform platform;
    private AudioSource latch, motor, horn;
    private AudioClip slam;
    private bool rampOut, liftOurs;
    private float nextHold, platformAt;
    private int sky;

    // The platform: on the hangar floor, flush with the flight deck, or under way.
    internal bool LiftDown => lift.doorState.openAmount >= 1f;
    internal bool LiftUp => lift.doorState.openAmount <= 0f;
    internal Transform Platform => platform;

    internal void Fit(ClauseNineAboard owner, Ship ship)
    {
        aboard = owner;
        home = ship.GetComponent<Airbase>();
        foreach (Hangar hangar in ship.GetComponentsInChildren<Hangar>())
            if (hangar.doors.Length > 0) lift = hangar;
        garage = ship.GetComponent<UnitStorage>();
        platform = lift.doors[0].transform;
        slam = SfxClips.Get("clause-door");
        latch = Voice("Latch", 2f, null);
        motor = Voice("Motor", 5f, SfxClips.Get("clause-motor"));
        motor.loop = true;
        horn = Voice("Horn", 90f, SfxClips.Get("clause-horn"));

        foreach (Transform body in transform.Find("move"))
        {
            string name = body.name.Split('-')[0];
            if (name == "tug") continue;    // ClauseNineTow drives it
            if (!byName.TryGetValue(name, out Leaf leaf)) byName[name] = leaf = new Leaf();
            leaf.Pieces.Add((body, body.localPosition, body.localRotation, transform.Find("open/" + body.name), body.GetComponent<Collider>()));
            if (name.StartsWith("door_")) Door(body, leaf);
        }
        leaves = byName.Values.ToArray();
        barrier = byName["barrier"];
        Leaf curtain = byName["curtain"];
        curtain.Seconds = 12f;
        curtain.Open = curtain.Target = 1f;
        motor.transform.position = curtain.Pieces[0].Body.position;

        // She starts with the lift down: from the deck one looks into the hangar, from the hangar at the sky.
        lift.NetworkdoorState = new Hangar.DoorState { opening = true, openAmount = 1f };
        lift.doors[0].Move(1f);
        platformAt = platform.localPosition.y;
        barrier.Open = barrier.Target = 1f;
        foreach (Leaf leaf in leaves) leaf.Pose();

        foreach (string at in new[] { "lift_deck", "lift_hangar" })
            Offer(at, () => aboard.Towing || (!lift.available && !liftOurs) ? "THE LIFT IS BUSY" : lift.doorState.opening ? "RAISE THE LIFT" : "LOWER THE LIFT", WorkLift);
        foreach (string at in new[] { "curtain_hangar", "curtain_garage" })
            Offer(at, () => curtain.Target > 0f ? "LOWER THE FIRE CURTAIN" : "RAISE THE FIRE CURTAIN", () => { curtain.Target = 1f - curtain.Target; motor.Play(); });
        Offer("ramp", () => rampOut ? "RAISE THE STERN RAMP" : "LOWER THE STERN RAMP", () =>
        {
            rampOut = !rampOut;
            nextHold = 0f;
            if (!rampOut) garage.doorsLastOpened = -RampHold * 5f;  // else it waits 5 s
        });
        Offer("phone", () => ClauseNine.StripTaken(home) ? "ORDER A HELICOPTER, THE STRIP IS TAKEN" : "ORDER AN AIRCRAFT", Order);
        Offer("horn", () => "SOUND THE HORN", () => { if (!horn.isPlaying) horn.Play(); });
        Offer("map", () => "OPEN THE MAP", () => SceneSingleton<DynamicMap>.i.Maximize());
        Offer("bunk", () => Night ? "SLEEP UNTIL MORNING" : "SLEEP UNTIL NIGHTFALL", () => { LevelInfo.i.SetTimeOfDay(Night ? Dawn : Dusk); aboard.WalkOn(); });
        Offer("weather", () => WeatherManager.Live != null && WeatherManager.Live.IsEnabled ? ClauseNineTexts.Forecast[sky].Wish : null, WaitForSky);
        Offer("chatter", () => !RadioState.Available ? null : RadioState.MilitaryChatterOn ? "TURN THE RADIO TRAFFIC OFF" : "TURN THE RADIO TRAFFIC ON", RadioState.ToggleMilitaryChatter);
        foreach (string at in new[] { "radio_hangar", "radio_mess" })
            Offer(at, () => !RadioState.ReceiverAvailable ? null : RadioState.ReceiverOn ? "TURN THE RADIO OFF" : "TURN THE RADIO ON", RadioState.ReceiverToggle);
        foreach (KeyValuePair<string, (string Prompt, string[] Pages)> text in ClauseNineTexts.Reading) Read(text.Key, text.Value.Prompt, text.Value.Pages);
    }

    private void OnDestroy()
    {
        foreach (OnFootThing thing in things) OnFootState.Things.Remove(thing);
    }

    private static bool Night => LevelInfo.i.timeOfDay is < 5.5f or > 18.5f;

    private void Offer(string name, Func<string> label, Action use)
    {
        Transform at = transform.Find("use/" + name);
        if (at == null) ModLog.WarnOnce("ClauseNineFittings." + name, "the map's bundle has no place called " + name);
        else Offer(at, label, use);
    }

    private void Offer(Transform at, Func<string> label, Action use)
    {
        var thing = new OnFootThing(at, Reach, label, use);
        things.Add(thing);
        OnFootState.Things.Add(thing);
    }

    // Worked at the middle of the leaf, at the height of the eyes, wherever it hangs.
    private void Door(Transform body, Leaf leaf)
    {
        var handle = new GameObject(body.name).transform;
        handle.SetParent(body, false);
        Vector3 middle = body.GetComponent<BoxCollider>().center;
        handle.localPosition = new Vector3(middle.x, 1.5f, middle.z);
        Offer(handle, () => leaf.Target > 0f ? "SHUT THE DOOR" : "OPEN THE DOOR", () =>
        {
            leaf.Target = 1f - leaf.Target;
            if (leaf.Target > 0f) Slam(handle, .5f);
        });
    }

    private void Slam(Transform at, float volume)
    {
        if (slam == null) return;
        latch.transform.position = at.position;
        latch.PlayOneShot(slam, volume);
    }

    // Each press turns a page; after the last one, or a while, only the prompt is left.
    private void Read(string name, string prompt, string[] pages)
    {
        int page = -1;
        float until = 0f;
        Offer(name, () => page >= 0 && Time.time < until ? pages[page] : prompt, () =>
        {
            page = Time.time < until ? page + 1 : 0;
            if (page == pages.Length) page = -1;
            until = Time.time + PageSeconds;
        });
    }

    private void WorkLift()
    {
        if (aboard.Towing || (!lift.available && !liftOurs)) return;
        bool was = lift.available;
        if (lift.doorState.opening) lift.CloseDoors().Forget();
        else lift.OpenDoors().Forget();
        lift.Networkavailable = was;    // opening marks it taken, as if an aircraft were on its way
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
        aboard.WalkOn();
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
        foreach (Leaf leaf in leaves)
        {
            if (leaf.Open == leaf.Target) continue;
            leaf.Open = Mathf.MoveTowards(leaf.Open, leaf.Target, Time.deltaTime / leaf.Seconds);
            leaf.Pose();
            if (leaf.Open == 0f) Slam(leaf.Pieces[0].Body, 1f);
            if (leaf.Open == leaf.Target && leaf.Seconds > 5f) motor.Stop();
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
        aboard.Carry(by);
    }

    private AudioSource Voice(string name, float near, AudioClip clip)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        if (name == "Horn") go.transform.localPosition = new Vector3(11f, 32f, -20f);  // on the mast
        AudioSource voice = go.AddComponent<AudioSource>();
        voice.clip = clip;
        voice.playOnAwake = false;
        voice.spatialBlend = 1f;
        voice.dopplerLevel = 0f;
        voice.minDistance = near;
        voice.maxDistance = near * 60f;
        if (SoundManager.i != null) voice.outputAudioMixerGroup = SoundManager.i.EffectsMixer;
        return voice;
    }
}
